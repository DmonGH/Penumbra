using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows.Data;
using ManagedShell.WindowsTasks;
using Umbra.Shell.Tasks;

namespace Umbra.Shell.Tests;

/// <summary>A pinned application's window belongs to its pin, and is not a second icon beside it.</summary>
public sealed class PinnedWindowTests : IDisposable
{
    private const string NotepadId = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
    private const string NotepadExe = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.1.0.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

    private static readonly PinnedApp Notepad = new(NotepadId, PinnedApp.AppsFolderPrefix + NotepadId, "Notepad");

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"umbra-window-{Guid.NewGuid():N}.txt");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"umbra-helper-{Guid.NewGuid():N}");

    public void Dispose()
    {
        File.Delete(_path);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_Packaged_Window_Without_An_Id_Goes_To_The_Pin_Its_Process_Names() =>
        Assert.Equal(NotepadId, AppIdentity.PinOf(NotepadExe, NotepadExe, NotepadId, [Notepad]));

    [Fact]
    public void A_Window_Not_Given_Its_Id_Yet_Goes_To_The_Pin_Of_Its_Executable() =>
        Assert.Equal("Chrome", AppIdentity.PinOf(Chrome, Chrome, null, [new("Chrome", Chrome, "Chrome")]));

    /// <summary>An installed web application is not the browser, and Windows shows it apart too.</summary>
    [Fact]
    public void A_Window_With_An_Id_Of_Its_Own_Stays_Apart() =>
        Assert.Null(AppIdentity.PinOf("Chrome._crx_x", Chrome, null, [new("Chrome", Chrome, "Chrome")]));

    /// <summary>A profile's pin is a shortcut, and a bare browser window is not its.</summary>
    [Fact]
    public void A_Shortcut_Pin_Takes_No_Window_By_Its_Executable() =>
        Assert.Null(AppIdentity.PinOf(Chrome, Chrome, null, [new("Chrome.Work", @"C:\pins\Work.lnk", "Work")]));

    [Fact]
    public void A_Web_Application_Never_Takes_The_Browsers_Pin() =>
        Assert.Null(AppIdentity.RunningIdentityFor(Chrome, [("Chrome._crx_x", Chrome)]));

    [Fact]
    public void The_Row_Draws_One_Icon_For_A_Pinned_Packaged_App_That_Is_Running()
    {
        File.WriteAllLines(_path, [$"{NotepadId}|{Notepad.Path}|Notepad"]);

        ApplicationWindow window = new(null!, 0x1234);
        Set(window, "_winFileName", NotepadExe);
        Set(window, "_showInTaskbar", true);

        // Blank is no ID, and keeps the window from being asked: there is none behind this handle.
        Set(window, "_appUserModelId", " ");

        using TaskbarModel row = new(
            new ListCollectionView(new ObservableCollection<object> { window }), new PinSettings(_path),
            processAppId: _ => NotepadId);

        TaskbarSlot slot = Assert.Single(row.Slots);
        Assert.Equal(NotepadId, slot.Key);
        Assert.Same(window, Assert.Single(slot.Windows));
    }

    /// <summary>Reported with Steam: clicking its pin opened a second Steam icon beside it.</summary>
    [Theory]
    [InlineData(" ")]
    [InlineData("Some.Steam.Id")]
    public void A_Window_Drawn_By_The_Applications_Helper_Joins_Its_Pin(string appId)
    {
        (string steam, string helper) = Steam();
        File.WriteAllLines(_path, [$"{steam}|{steam}|Steam"]);

        using TaskbarModel row = RowWith(helper, appId);

        TaskbarSlot slot = Assert.Single(row.Slots);
        Assert.Single(slot.Windows);
        Assert.Equal(steam, slot.Pin?.Path);
        Assert.Equal(steam, slot.ExecutablePath);
    }

    /// <summary>What pinning the second icon left behind.</summary>
    [Fact]
    public void A_Pin_Of_The_Helper_Is_Folded_Into_The_Applications()
    {
        (string steam, string helper) = Steam();
        File.WriteAllLines(_path, [$"{steam}|{steam}|Steam", $"{helper}|{helper}|Steam Client WebHelper"]);

        using TaskbarModel row = RowWith(helper, " ");

        Assert.Single(row.Slots);
        Assert.Equal(new PinnedApp(steam, steam, "Steam"), Assert.Single(new PinSettings(_path).Pins));
    }

    /// <summary>A game lives in Steam's folder and can be named after it, and is still a game.</summary>
    [Fact]
    public void A_Game_In_Steams_Folder_Is_Not_Steam()
    {
        (string steam, _) = Steam();
        string game = Path.Combine(Path.GetDirectoryName(steam)!, "steamapps", "common", "Dig", "SteamWorldDig.exe");

        Assert.Null(HelperApp.OwnerOf(game));
        Assert.Null(HelperApp.OwnerOf(steam));
    }

    /// <summary>The ID a shortcut declares is the one its windows carry, whichever program draws them.</summary>
    [Fact]
    public void A_Window_Carrying_The_Id_Of_The_Pins_Shortcut_Joins_It()
    {
        PinnedApp tool = new(@"C:\Tool\launcher.exe", @"C:\Tool\launcher.exe", "Tool");

        Assert.Equal(tool.Key, AppIdentity.PinOf("Contoso.Tool", @"C:\Tool\ui.exe", null, [tool],
            startsAs: (exe, id) => exe == tool.Path && id == "Contoso.Tool"));
    }

    private (string Steam, string Helper) Steam()
    {
        string steam = Path.Combine(_folder, "steam.exe");
        string helper = Path.Combine(_folder, "bin", "cef", "cef.win64", "steamwebhelper.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(helper)!);
        File.WriteAllText(steam, "");
        File.WriteAllText(helper, "");
        return (steam, helper);
    }

    private TaskbarModel RowWith(string executable, string appId)
    {
        ApplicationWindow window = new(null!, 0x1234);
        Set(window, "_winFileName", executable);
        Set(window, "_showInTaskbar", true);
        Set(window, "_appUserModelId", appId);

        return new TaskbarModel(
            new ListCollectionView(new ObservableCollection<object> { window }), new PinSettings(_path), processAppId: _ => null);
    }

    private static void Set(ApplicationWindow window, string field, object value) =>
        typeof(ApplicationWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
}
