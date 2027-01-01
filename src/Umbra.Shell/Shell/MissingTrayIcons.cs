using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Shell;

/// <summary>
/// Finds running applications that have a notification icon the bar never received, and asks each
/// of them for it.
/// </summary>
/// <remarks>
/// <para>
/// An icon that existed before the bar reaches it only if its owner answers <c>TaskbarCreated</c>,
/// and some do not: NVIDIA's is the one reported, and Cairo Shell found the same with it. Cairo reads
/// them out of Explorer's own tray, which on Windows 11 is no longer there to read.
/// </para>
/// <para>
/// <b>A broadcast does not reach every window.</b> It goes to top-level windows, and an application
/// may keep its icon on a message-only one, which never hears it even when the code to answer is
/// there. So the ones missing are asked at every message-only window they have. An application that
/// does not know the message ignores it.
/// </para>
/// <para>
/// Windows keeps a list of every icon it has ever shown, with the executable that owned it. Running
/// and on that list and not in the tray is what "missing" means here; it can include one that has
/// chosen to show no icon today, which is why this only asks and logs and never draws anything.
/// </para>
/// </remarks>
internal static class MissingTrayIcons
{
    /// <summary>How long applications get to answer before they are counted as missing.</summary>
    public static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(3);

    /// <summary>Logs who is missing and, when <paramref name="ask"/>, asks them. Not for the UI thread.</summary>
    public static void Check(IReadOnlyCollection<string> here, bool ask)
    {
        Dictionary<string, List<int>> running = Running();
        string[] missing = [.. Missing(Known(), here, running.Keys)];

        if (missing.Length == 0)
        {
            BringUpLog.Write("tray: every running application with a known icon has it on the bar");
            return;
        }

        int asked = ask ? Ask(missing.SelectMany(path => running[path])) : 0;
        BringUpLog.Write($"tray: no icon from {string.Join(", ", missing)}" +
                         (ask ? $"; asked {asked} message-only window(s) directly" : " after asking directly"));
    }

    /// <summary>The executables with a known icon that are running and have none here.</summary>
    /// <remarks>Explorer is left out: its indicators are ones the bar handles or draws itself.</remarks>
    internal static IEnumerable<string> Missing(
        IEnumerable<string> known, IEnumerable<string> here, IEnumerable<string> running)
    {
        HashSet<string> present = new(here, StringComparer.OrdinalIgnoreCase);
        HashSet<string> alive = new(running, StringComparer.OrdinalIgnoreCase);

        return known
            .Where(path => alive.Contains(path) && !present.Contains(path))
            .Where(path => !Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A path as Windows' list writes it, which may start with a known folder's ID in braces.
    /// </summary>
    internal static string? Expand(string? stored, Func<Guid, string?> folder)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        if (stored[0] != '{') return stored;

        int end = stored.IndexOf('}');
        if (end < 0 || !Guid.TryParse(stored[..(end + 1)], out Guid id) || folder(id) is not { } root) return null;
        return Path.Combine(root, stored[(end + 1)..].TrimStart('\\'));
    }

    private static IEnumerable<string> Known()
    {
        using RegistryKey? list = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        if (list is null) yield break;

        foreach (string name in list.GetSubKeyNames())
        {
            using RegistryKey? entry = list.OpenSubKey(name);
            if (Expand(entry?.GetValue("ExecutablePath") as string, KnownFolder) is { } path) yield return path;
        }
    }

    /// <summary>Every process whose executable can be read, including ones running as administrator.</summary>
    private static Dictionary<string, List<int>> Running()
    {
        Dictionary<string, List<int>> running = new(StringComparer.OrdinalIgnoreCase);
        char[] buffer = new char[1024];

        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                IntPtr handle = OpenProcess(QueryLimitedInformation, false, process.Id);
                if (handle == IntPtr.Zero) continue;

                try
                {
                    int length = buffer.Length;
                    if (!QueryFullProcessImageName(handle, 0, buffer, ref length)) continue;

                    string path = new(buffer, 0, length);
                    if (!running.TryGetValue(path, out List<int>? ids)) running[path] = ids = [];
                    ids.Add(process.Id);
                }
                finally { CloseHandle(handle); }
            }
        }

        return running;
    }

    /// <summary>Posts <c>TaskbarCreated</c> to every message-only window of the given processes.</summary>
    private static int Ask(IEnumerable<int> processes)
    {
        HashSet<int> ids = [.. processes];
        uint message = RegisterWindowMessage("TaskbarCreated");
        if (message == 0) return 0;

        int asked = 0;
        for (IntPtr window = IntPtr.Zero;
             (window = FindWindowEx(MessageOnly, window, null, null)) != IntPtr.Zero;)
        {
            GetWindowThreadProcessId(window, out int id);
            if (ids.Contains(id) && PostMessage(window, message, IntPtr.Zero, IntPtr.Zero)) asked++;
        }

        return asked;
    }

    internal static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out IntPtr path) != 0) return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    private static readonly IntPtr MessageOnly = new(-3);
    private const uint QueryLimitedInformation = 0x1000;

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int id);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
