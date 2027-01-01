using System.IO;
using System.Runtime.InteropServices;
using ManagedShell.WindowsTasks;
using Umbra.Shell.Shell;
using Umbra.Shell.Tasks;

namespace Umbra.Shell.Tests;

/// <summary>
/// Another copy of an application that is running, not pinned, and not in the Start Menu: a
/// portable program, or one started from a build folder.
/// </summary>
/// <remarks>
/// Its path was handed to <c>ActivateApplication</c>, which takes only app IDs, so a middle click,
/// Shift+click and the application's entry in its own menu did nothing. Seen live, 2027-01-01.
/// </remarks>
public class NewCopyTests
{
    private static readonly string Explorer =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [Fact]
    public void A_Running_Program_With_No_Pin_Or_Shortcut_Starts_From_Its_Own_File()
    {
        // A real window, so ManagedShell reads a real path from it: the desktop, which is Explorer's.
        string empty = Directory.CreateTempSubdirectory("umbra-no-shortcuts-").FullName;
        try
        {
            TaskbarSlot slot = new(Explorer, pin: null, new ShortcutResolver(empty));
            Assert.Null(slot.LaunchTarget);

            slot.SetWindows([new ApplicationWindow(null!, GetShellWindow())]);

            Assert.Equal(Explorer, slot.LaunchTarget?.Path, ignoreCase: true);
            slot.Detach();
        }
        finally
        {
            Directory.Delete(empty);
        }
    }

    [Fact]
    public void A_Packaged_Application_Is_Still_Started_By_Its_Id() =>
        Assert.Null(TaskbarSlot.RunningExecutableFor("Contoso.App_8wekyb3d8bbwe!App", Explorer));

    [Fact]
    public void The_Frame_Host_Is_Never_Started()
    {
        string host = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "ApplicationFrameHost.exe");
        Assert.True(File.Exists(host));

        Assert.Null(TaskbarSlot.RunningExecutableFor("anything", host));
    }

    [Fact]
    public void A_File_That_Is_Gone_Is_Not_A_Target() =>
        Assert.Null(TaskbarSlot.RunningExecutableFor(@"C:\gone\app.exe", @"C:\gone\app.exe"));
}
