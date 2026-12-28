using System.Threading;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Shell;

/// <summary>Ends a process that has finished leaving and is still there.</summary>
/// <remarks>
/// <para>
/// Measured: told to leave with an icon's menu open, the bar handed everything back, returned from
/// <c>OnExit</c>, and then never came back out of WPF's own shutdown. Nothing showed, but its exe
/// stayed in use, so an update that had taken over from it could never be installed.
/// </para>
/// <para>
/// The menu is closed first now, and given time to go (<see cref="BarWindow.CloseOpenPanels"/>). This is for whatever
/// else can do the same: armed when nothing is left to lose, so ending the process costs nothing.
/// </para>
/// </remarks>
internal static class LastResort
{
    /// <summary>Far longer than the tenth of a second the rest of an exit takes.</summary>
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(5);

    /// <summary>Call last, once Explorer has its taskbar and the lock is free.</summary>
    /// <remarks>A background thread, so it does not itself keep the process alive.</remarks>
    public static void Arm(TimeSpan? after = null, Action? end = null) => new Thread(() =>
    {
        Thread.Sleep(after ?? After);
        BringUpLog.Write("still here after leaving; ending the process");
        (end ?? End)();
    })
    { IsBackground = true, Name = "Umbra last resort" }.Start();

    // Not Environment.Exit, which waits for the very things that may be stuck.
    private static void End()
    {
        using System.Diagnostics.Process self = System.Diagnostics.Process.GetCurrentProcess();
        self.Kill();
    }
}