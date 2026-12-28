using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>
/// Passes the desktop from the old version to the new one, and back if the new one fails.
/// </summary>
/// <remarks>
/// <para>
/// <b>The new version runs before it is installed.</b> The download is started from
/// <see cref="Folder"/> while the old bar is still up. It loads, says it is ready and waits, and
/// only then does the old bar leave, so the gap is no longer than a restart's. The old exe has not
/// been touched yet: a new version that cannot even start costs the user nothing, and one that dies
/// in its first seconds is replaced by the old version, which is still where it was.
/// </para>
/// <para>
/// <b>The old bar's crash guard does the watching</b> (<see cref="GuardNewBar"/>). It outlives the
/// old bar anyway, and nothing in the new version can be relied on to report that the new version
/// does not work.
/// </para>
/// <para>
/// <b>Then the new bar puts itself where the old one was</b> (<see cref="Install"/>), with one
/// rename over a file nobody is running any more. Overwriting it any earlier would be wrong as well
/// as risky: a single-file exe reads its own assemblies out of its path as it needs them, and would
/// find another version's there.
/// </para>
/// </remarks>
internal static class UpdateHandover
{
    /// <summary>How long a new version has to be up before it counts as working.</summary>
    public static readonly TimeSpan ProvenAfter = TimeSpan.FromSeconds(8);

    /// <summary>How long the new version gets to load. A first start is scanned by the antivirus.</summary>
    public static readonly TimeSpan ReadyWithin = TimeSpan.FromSeconds(90);

    /// <summary>How long a new version has to prove itself. One that is still not up by then is ended.</summary>
    private static readonly TimeSpan GuardFor = TimeSpan.FromMinutes(2);

    // Held for the life of the process, so the guard can still find it set.
    private static EventWaitHandle? _proven;

    /// <summary>Where downloads are kept until they are installed.</summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Umbra", "updates");

    private static string HomeFile(string folder) => Path.Combine(folder, "home.txt");

    private static string RecordFile(string folder) => Path.Combine(folder, "handover.txt");

    /// <summary>The download's path. Named plainly, whatever the user's own copy is called.</summary>
    public static string DownloadPath(Version version) => Path.Combine(Folder, version.ToString(), "Umbra.exe");

    /// <summary>Whether this process is a new version that is still running from its download.</summary>
    public static bool IsRunningDownload => IsUnder(Environment.ProcessPath, Folder);

    internal static bool IsUnder(string? path, string folder) =>
        path?.StartsWith(folder.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The exe the user has: what starts at sign-in and what an update replaces. Null when this is a
    /// download that does not know whose place it is taking.
    /// </summary>
    public static string? HomePath => HomeOf(Environment.ProcessPath, Folder);

    internal static string? HomeOf(string? processPath, string folder)
    {
        if (!IsUnder(processPath, folder)) return processPath;

        try
        {
            string home = File.ReadAllText(HomeFile(folder)).Trim();
            return Path.IsPathFullyQualified(home) && !IsUnder(home, folder) ? home : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "update: the download does not know where it belongs");
            return null;
        }
    }

    /// <summary>Whether <see cref="Install"/> has put this version where it belongs.</summary>
    public static bool Installed { get; private set; }

    /// <summary>What a restart should start: the installed exe once there is one.</summary>
    public static string? RestartPath => Installed ? HomePath : Environment.ProcessPath;

    // ---- the old bar --------------------------------------------------------------------------

    /// <summary>
    /// Starts the new version and waits until it is loaded and waiting for this one to leave.
    /// </summary>
    /// <returns>The new process's id, or null when it did not get that far; nothing has changed then.</returns>
    public static async Task<int?> StartWaitingAsync(string download, string home, string extraArguments)
    {
        await File.WriteAllTextAsync(HomeFile(Folder), home).ConfigureAwait(false);

        int own = Environment.ProcessId;
        using EventWaitHandle ready = new(false, EventResetMode.ManualReset, ReadyName(own));
        using Process? started = Process.Start(new ProcessStartInfo(download)
        {
            UseShellExecute = false,
            Arguments = string.Create(CultureInfo.InvariantCulture, $"--wait-for {own} {extraArguments}").TrimEnd(),
        });
        if (started is null) return null;

        BringUpLog.Write($"update: started the new version as {started.Id}, waiting for it to load");
        long since = Environment.TickCount64;

        while (Environment.TickCount64 - since < ReadyWithin.TotalMilliseconds)
        {
            if (ready.WaitOne(0))
            {
                BringUpLog.Write($"update: the new version loaded in {Environment.TickCount64 - since} ms");
                return started.Id;
            }

            if (started.HasExited)
            {
                BringUpLog.Write($"update: the new version exited with {started.ExitCode} before it was ready");
                return null;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        BringUpLog.Write("update: the new version never got ready; ending it");
        try { started.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            BringUpLog.Write(e, "update: could not end it");
        }

        return null;
    }

    /// <summary>Tells this bar's guard which process takes over. Written just before the bar leaves.</summary>
    public static void Record(int newBar, Version version, int? oldBar = null, string? folder = null) =>
        File.WriteAllText(RecordFile(folder ?? Folder), string.Create(
            CultureInfo.InvariantCulture, $"{oldBar ?? Environment.ProcessId} {newBar} {version}"));

    // ---- the new bar --------------------------------------------------------------------------

    /// <summary>Says that this process is loaded and only waiting for <paramref name="oldBar"/> to leave.</summary>
    public static void DeclareReady(int oldBar)
    {
        if (!EventWaitHandle.TryOpenExisting(ReadyName(oldBar), out EventWaitHandle? ready)) return;
        ready.Set();
        ready.Dispose();
    }

    /// <summary>Says that this version works, which releases the old one's guard.</summary>
    public static void DeclareProven()
    {
        _proven ??= new EventWaitHandle(false, EventResetMode.ManualReset, ProvenName(Environment.ProcessId));
        _proven.Set();
    }

    /// <summary>
    /// The bar is leaving because it was told to: Exit, Restart, or the end of the session.
    /// </summary>
    /// <remarks>
    /// The old one's guard cannot tell that from a crash. Left to wait, it answered an Exit in the
    /// first seconds after an update by starting the old version. A new version that never got a bar
    /// up has proved nothing, however tidily it leaves, so that one is still taken back.
    /// </remarks>
    public static void LeaveOnPurpose(bool barWasUp) => LeaveOnPurpose(IsRunningDownload, barWasUp);

    internal static void LeaveOnPurpose(bool runningDownload, bool barWasUp)
    {
        if (runningDownload && barWasUp) DeclareProven();
    }

    /// <summary>
    /// Puts the running download where the old exe is. False while something still runs from there,
    /// which is the old guard for a moment, or another signed-in user for longer.
    /// </summary>
    public static bool Install()
    {
        if (Installed) return true;
        if (!IsRunningDownload || HomePath is not { } home) return false;

        Installed = Replace(Environment.ProcessPath!, home);
        return Installed;
    }

    /// <summary>
    /// Copies <paramref name="source"/> beside <paramref name="home"/> and renames it over it, so
    /// at every moment <paramref name="home"/> is a whole exe, the old one or the new one.
    /// </summary>
    internal static bool Replace(string source, string home)
    {
        string incoming = home + ".new";
        try
        {
            File.Copy(source, incoming, overwrite: true);
            File.Move(incoming, home, overwrite: true);
            BringUpLog.Write($"update: installed as {home}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write($"update: not installed yet, {e.Message}");
            try { File.Delete(incoming); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { /* Overwritten next time. */ }
            return false;
        }
    }

    /// <summary>Deletes finished downloads. Not while running from one.</summary>
    public static void CleanUp()
    {
        if (IsRunningDownload || !Directory.Exists(Folder)) return;

        try { Directory.Delete(Folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The guard of the bar this one replaced may still be running from there.
            BringUpLog.Write($"update: downloads left for the next start, {e.Message}");
        }
    }

    // ---- the old bar's guard -------------------------------------------------------------------

    /// <summary>What became of a handover.</summary>
    public enum Handover
    {
        /// <summary>The bar did not leave for an update.</summary>
        None,

        /// <summary>The new version works.</summary>
        TakenOver,

        /// <summary>The new version died before it had proved itself; the old one has been started again.</summary>
        TakenBack,
    }

    /// <summary>
    /// Run by the old bar's guard once the old bar has gone: watches the version that took over, and
    /// starts the old one again if it dies, or hangs, before it has proved itself.
    /// </summary>
    /// <param name="startOld">Starts the old exe with the arguments it is given.</param>
    public static Handover GuardNewBar(
        int oldBar, Func<string, bool> startOld, string? folder = null, UpdateState? state = null, TimeSpan? limit = null)
    {
        string record = RecordFile(folder ?? Folder);
        int newBar;
        Version version;

        try
        {
            if (!File.Exists(record)) return Handover.None;

            string[] parts = File.ReadAllText(record).Split(' ');
            if (parts.Length != 3 || parts[0] != oldBar.ToString(CultureInfo.InvariantCulture) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out newBar) ||
                ReleaseFeed.ParseVersion(parts[2]) is not { } parsed)
            {
                return Handover.None;
            }

            version = parsed;
            File.Delete(record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "crash guard: could not read the handover");
            return Handover.None;
        }

        using EventWaitHandle proven = new(false, EventResetMode.ManualReset, ProvenName(newBar));
        if (Proved(newBar, proven, limit ?? GuardFor)) return Handover.TakenOver;

        BringUpLog.Write($"crash guard: version {version} went away before it had proved itself; starting the old one again");
        state ??= UpdateState.Load();
        state.Failed = version;
        state.Save();

        // Told to wait, so it is given a few seconds for the lock: the new version's own guard may
        // be holding it to put Explorer's taskbar back.
        startOld(string.Create(CultureInfo.InvariantCulture, $"--wait-for {newBar}"));
        return Handover.TakenBack;
    }

    private static bool Proved(int processId, EventWaitHandle proven, TimeSpan limit)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            long since = Environment.TickCount64;

            while (Environment.TickCount64 - since < limit.TotalMilliseconds)
            {
                if (proven.WaitOne(0)) return true;
                if (process.WaitForExit(100)) return proven.WaitOne(0);
            }

            // Hung on its way up, with the taskbar hidden for it.
            BringUpLog.Write("crash guard: the new version never got going; ending it");
            process.Kill();
            process.WaitForExit(5000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Gone already, as a rule.
        }

        return proven.WaitOne(0);
    }

    private static string ReadyName(int oldBar) =>
        string.Create(CultureInfo.InvariantCulture, $@"Local\Umbra.UpdateReady.{oldBar}");

    /// <summary>
    /// For the guard of <paramref name="bar"/>, which runs the same exe: the word that this version
    /// works, or null when the bar is not a new version running from its download.
    /// </summary>
    public static EventWaitHandle? WatchProven(int bar) => IsRunningDownload
        ? new EventWaitHandle(false, EventResetMode.ManualReset, ProvenName(bar))
        : null;

    internal static string ProvenName(int newBar) =>
        string.Create(CultureInfo.InvariantCulture, $@"Local\Umbra.UpdateProven.{newBar}");
}
