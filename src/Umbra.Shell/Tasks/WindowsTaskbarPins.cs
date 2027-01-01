using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tasks;

/// <summary>
/// One pin on Windows' own taskbar, as far as it has been read: either a shortcut file or a
/// packaged application in the Apps folder.
/// </summary>
/// <param name="LinkPath">The pin's <c>.lnk</c>, or null for a packaged application.</param>
/// <param name="AppsFolderId">The packaged application's app user model ID, or null for a shortcut.</param>
/// <param name="Target">The file the shortcut starts. Empty when it points at something that is not a file.</param>
/// <param name="Arguments">What the shortcut passes it.</param>
/// <param name="AppId">The shortcut's own <c>System.AppUserModel.ID</c>, or empty.</param>
/// <param name="Name">What Windows calls the pin.</param>
internal sealed record WindowsPin(
    string? LinkPath, string? AppsFolderId, string Target, string Arguments, string AppId, string Name);

/// <summary>
/// Reads the applications pinned to Windows' own taskbar, so a first launch starts with the same
/// row the user had, and so the bar's menu can bring them over later.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two places, and neither is enough alone.</b> Each pinned desktop application is a shortcut in
/// <see cref="FolderPath"/>, but the folder has no order and holds nothing for a packaged
/// application. The order, and the packaged pins, are in <c>Taskband\Favorites</c>: a version
/// byte, then for each pin a 32-bit length, an absolute item ID list of that length and one byte
/// that is <c>0x00</c> before another pin and <c>0xFF</c> after the last. The format is
/// undocumented; the item ID lists inside it are not, so the shell is asked what each one is and
/// nothing about them is parsed here. When the value cannot be read the folder's shortcuts are
/// taken in name order instead.
/// </para>
/// <para>
/// <b>A pin cannot always be an executable.</b> Windows pins a shortcut and launches the shortcut,
/// arguments and all: a Chrome profile, a web app, and Chrome's own pin, which passes
/// <c>--source-shortcut-location=taskbar</c>. Pinning only the target would open the wrong profile,
/// or the browser instead of the app, and would not match the windows those carry their own ID.
/// Such a pin keeps a copy of the shortcut (<see cref="ShortcutStore"/>), launches it, and is keyed
/// by the shortcut's app user model ID, which is what its windows carry. See <see cref="Decide"/>.
/// </para>
/// </remarks>
internal static class WindowsTaskbarPins
{
    /// <summary>Where Windows keeps a shortcut for each pinned desktop application.</summary>
    public static string FolderPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    /// <summary>Where Umbra keeps its copies of the shortcuts it pins.</summary>
    /// <remarks>
    /// A copy, not the original: the original is Windows' own file and goes when the user unpins it
    /// from Windows' taskbar, which should not take Umbra's pin with it.
    /// </remarks>
    public static string ShortcutStore => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Umbra", "pins");

    /// <summary>File Explorer's pin. Its shortcut points at the shell rather than at a file.</summary>
    internal const string ExplorerAppId = "Microsoft.Windows.Explorer";

    private const string TaskbandKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";

    /// <summary>The Apps folder's CLSID, which a packaged pin's parsing name may start with.</summary>
    private const string AppsFolderClsid = "::{4234D49B-0245-4DF3-B780-3893943456E1}\\";

    /// <summary>
    /// Reads Windows' pins and turns them into Umbra pins, in Windows' order. Shortcuts that need
    /// keeping are copied into <paramref name="store"/>. Never throws.
    /// </summary>
    public static IReadOnlyList<PinnedApp> Import(string? store = null)
    {
        store ??= ShortcutStore;
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

        List<PinnedApp> pins = [];
        foreach (WindowsPin pin in Read())
        {
            PinnedApp? made = Decide(pin, explorer, link => KeepShortcut(link, store), File.Exists, out string reason);
            BringUpLog.Write(made is null
                ? $"windows pin skipped: {pin.Name} ({reason})"
                : $"windows pin read: {pin.Name} -> {made.Key} | {made.Path}");

            if (made is not null && !pins.Any(p => AppIdentity.Same(p.Key, made.Key))) pins.Add(made);
        }

        return pins;
    }

    /// <summary>
    /// The Umbra pin for one Windows pin, or null with a reason when it cannot be one. Pure apart
    /// from the two delegates, so every rule can be tested without a taskbar.
    /// </summary>
    /// <param name="explorerPath">Where <c>explorer.exe</c> is: File Explorer's windows are keyed by it.</param>
    /// <param name="keepShortcut">Copies a shortcut somewhere Umbra owns and returns the copy's path.</param>
    /// <param name="fileExists">Whether a file exists.</param>
    internal static PinnedApp? Decide(
        WindowsPin pin, string explorerPath, Func<string, string?> keepShortcut, Func<string, bool> fileExists,
        out string reason)
    {
        reason = string.Empty;
        string name = string.IsNullOrWhiteSpace(pin.Name) ? "Application" : pin.Name.Trim();

        // File Explorer: its shortcut has no file target, and Umbra keys its windows by explorer.exe.
        if (AppIdentity.Same(pin.AppId, ExplorerAppId) || AppIdentity.Same(pin.AppsFolderId, ExplorerAppId))
            return new PinnedApp(explorerPath, explorerPath, name);

        if (!string.IsNullOrWhiteSpace(pin.AppsFolderId))
        {
            // A packaged application's ID has the shape Family!App, which is what ActivateApplication
            // starts and what PinPresence can look up. Anything else in the Apps folder is a desktop
            // application by an ID Umbra has no way to start.
            if (!TaskbarSlot.IsPackagedAppId(pin.AppsFolderId))
            {
                reason = "not a packaged app ID";
                return null;
            }

            return new PinnedApp(pin.AppsFolderId, PinnedApp.AppsFolderPrefix + pin.AppsFolderId, name);
        }

        bool hasTarget = !string.IsNullOrWhiteSpace(pin.Target);
        bool hasArguments = !string.IsNullOrWhiteSpace(pin.Arguments);

        // A bare executable needs no shortcut. See DesktopApp.
        if (string.IsNullOrWhiteSpace(pin.LinkPath) && (!hasTarget || hasArguments))
        {
            reason = "no shortcut";
            return null;
        }

        if (hasTarget && !fileExists(pin.Target))
        {
            reason = "target is missing";
            return null;
        }

        // Discord, Slack and the like: the shortcut starts an updater or a stand-in, and the window
        // belongs to another executable under an identity the shortcut does not have.
        if (SquirrelApp.ExecutableOf(pin.Target, pin.Arguments) is { } runs) return new PinnedApp(runs, runs, name);

        // An ordinary pin: the executable and nothing else, exactly what pinning a window makes.
        if (hasTarget && !hasArguments) return new PinnedApp(pin.Target, pin.Target, name);

        // Nothing to start and no identity to start it by.
        if (!hasTarget && string.IsNullOrWhiteSpace(pin.AppId))
        {
            reason = "points at something that is not a file, and has no app ID";
            return null;
        }

        string? copy = keepShortcut(pin.LinkPath!);
        if (copy is null)
        {
            reason = "could not keep a copy of the shortcut";
            return null;
        }

        // Keyed by the shortcut's own ID where it has one, because that is what its windows carry.
        // Without one, its windows carry nothing but their executable, so Windows groups them by
        // the target and so does this.
        string key = string.IsNullOrWhiteSpace(pin.AppId) ? pin.Target : pin.AppId.Trim();
        return new PinnedApp(key, copy, name);
    }

    /// <summary>
    /// The app user model ID in a shell parsing name of an Apps folder item, or null when it is
    /// not one.
    /// </summary>
    internal static string? AppsFolderIdOf(string? parsingName)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;

        foreach (string prefix in new[] { PinnedApp.AppsFolderPrefix, AppsFolderClsid })
        {
            if (parsingName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && parsingName.Length > prefix.Length)
                return parsingName[prefix.Length..];
        }

        return null;
    }

    /// <summary>
    /// The item ID lists in a <c>Taskband\Favorites</c> value, in order. Stops at the first thing
    /// that does not fit rather than reading past it, and returns what it had by then.
    /// </summary>
    internal static List<byte[]> SplitFavorites(byte[]? blob)
    {
        List<byte[]> lists = [];
        if (blob is null || blob.Length < 1 + 4) return lists;

        int at = 1; // the version byte
        while (at + 4 <= blob.Length)
        {
            int length = BitConverter.ToInt32(blob, at);
            at += 4;

            // An item ID list ends with a two-byte zero, so anything shorter than that is not one.
            if (length < 2 || at + length > blob.Length) break;

            lists.Add(blob[at..(at + length)]);
            at += length;

            if (at >= blob.Length || blob[at] != 0x00) break;
            at++;
        }

        return lists;
    }

    /// <summary>Windows' pins, read from the registry's order or, failing that, the folder.</summary>
    internal static List<WindowsPin> Read()
    {
        List<WindowsPin> pins = [];
        bool missed = false;

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(TaskbandKey);
            foreach (byte[] list in SplitFavorites(key?.GetValue("Favorites") as byte[]))
            {
                if (FromItemIdList(list) is { } pin) pins.Add(pin);
                else missed = true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            BringUpLog.Write(e, "windows pins: Taskband could not be read");
        }

        if (pins.Count > 0 && !missed) return pins;

        // No order to be had: the shortcuts themselves, by name. After the ones that were read,
        // when Windows lists some that could not be: one bad entry used to lose its pin for good.
        try
        {
            if (!Directory.Exists(FolderPath)) return pins;

            foreach (string file in Directory.EnumerateFiles(FolderPath, "*.lnk").Order(StringComparer.OrdinalIgnoreCase))
            {
                if (pins.Any(p => AppIdentity.Same(p.LinkPath, file))) continue;
                if (FromShortcut(file, Path.GetFileNameWithoutExtension(file)) is { } pin) pins.Add(pin);
            }

            if (pins.Count > 0)
                BringUpLog.Write(missed
                    ? "windows pins: an entry could not be read, so the folder was read as well"
                    : "windows pins: read from the folder, in name order");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "windows pins: folder could not be read");
        }

        return pins;
    }

    private static WindowsPin? FromItemIdList(byte[] list)
    {
        string? parsing = NameOf(list, SigdnDesktopAbsoluteParsing);
        string name = NameOf(list, SigdnNormalDisplay) ?? string.Empty;

        if (AppsFolderIdOf(parsing) is { } appId)
        {
            WindowsPin listed = new(null, appId, string.Empty, string.Empty, string.Empty, name);
            return TaskbarSlot.IsPackagedAppId(appId) || AppIdentity.Same(appId, ExplorerAppId)
                ? listed
                : DesktopApp(appId, name) ?? listed;
        }

        if (parsing is not null && parsing.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(parsing))
            return FromShortcut(parsing, name.Length > 0 ? name : Path.GetFileNameWithoutExtension(parsing));

        BringUpLog.Write($"windows pins: an entry the shell names '{parsing}' is neither a shortcut nor a packaged app");
        return null;
    }

    /// <summary>
    /// A desktop application Windows pinned out of the Apps folder, as something Umbra can start.
    /// </summary>
    /// <remarks>
    /// The Apps folder lists the Start Menu, under an ID that is either the shortcut's own or, when
    /// it has none, the executable below a known folder:
    /// <c>{6D809377-6AF0-444B-8957-A3773F02200E}\7-Zip\7zFM.exe</c>. Both lead back to the program.
    /// They used to be skipped, so these pins never came over.
    /// </remarks>
    private static WindowsPin? DesktopApp(string appId, string name)
    {
        if (MissingTrayIcons.Expand(appId, MissingTrayIcons.KnownFolder) is { } path && File.Exists(path))
            return new WindowsPin(null, null, path, string.Empty, string.Empty, name);

        foreach (string root in ShortcutResolver.DefaultRoots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;

                foreach (string file in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    if (FromShortcut(file, name) is { } pin && AppIdentity.Same(pin.AppId, appId)) return pin;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                BringUpLog.Write(e, $"windows pins: could not search {root}");
            }
        }

        return null;
    }

    private static WindowsPin? FromShortcut(string file, string name)
    {
        try
        {
            object? link = ShellLinkInterop.Create();
            if (link is null) return null;

            ((ShellLinkInterop.IPersistFile)link).Load(file, 0);

            (string target, string arguments, _, _) = ShellLinkInterop.Describe(link);
            string appId = ShellLinkInterop.AppUserModelId(link);

            return new WindowsPin(file, null, target, arguments, appId, name);
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            BringUpLog.Write(e, $"windows pins: shortcut could not be read: {file}");
            return null;
        }
    }

    /// <summary>
    /// Copies a shortcut into <paramref name="store"/> under a name not already taken, and returns
    /// the copy's path, or null when it could not be copied.
    /// </summary>
    internal static string? KeepShortcut(string link, string store)
    {
        try
        {
            Directory.CreateDirectory(store);

            string stem = Path.GetFileNameWithoutExtension(link);
            string copy = Path.Combine(store, stem + ".lnk");
            for (int n = 2; File.Exists(copy); n++) copy = Path.Combine(store, $"{stem} ({n}).lnk");

            File.Copy(link, copy);
            return copy;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            BringUpLog.Write(e, $"windows pins: could not copy {link}");
            return null;
        }
    }

    /// <summary>
    /// Deletes the copies in <paramref name="store"/> that no pin names any more: left by an unpin,
    /// a dead-pin removal, or an import whose pin was already there.
    /// </summary>
    /// <returns>How many were deleted.</returns>
    internal static int ForgetUnusedShortcuts(IEnumerable<PinnedApp> pins, string? store = null)
    {
        store ??= ShortcutStore;
        if (!Directory.Exists(store)) return 0;

        HashSet<string> used = new(pins.Select(p => p.Path), StringComparer.OrdinalIgnoreCase);
        int deleted = 0;

        try
        {
            foreach (string file in Directory.EnumerateFiles(store, "*.lnk"))
            {
                if (used.Contains(file)) continue;

                File.Delete(file);
                deleted++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "windows pins: could not tidy the shortcut copies");
        }

        return deleted;
    }

    private const int SigdnNormalDisplay = 0;
    private const int SigdnDesktopAbsoluteParsing = unchecked((int)0x80028000);

    private static string? NameOf(byte[] list, int sigdn)
    {
        IntPtr pidl = Marshal.AllocCoTaskMem(list.Length);
        try
        {
            Marshal.Copy(list, 0, pidl, list.Length);
            if (SHGetNameFromIDList(pidl, sigdn, out IntPtr name) != 0 || name == IntPtr.Zero) return null;

            try
            {
                return Marshal.PtrToStringUni(name);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(IntPtr pidl, int sigdn, out IntPtr name);
}
