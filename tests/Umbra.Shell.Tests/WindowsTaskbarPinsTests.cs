using System.IO;
using Umbra.Core.Layout;
using Umbra.Shell.Shell;
using Umbra.Shell.Tasks;

namespace Umbra.Shell.Tests;

/// <summary>
/// Bringing Windows' own taskbar over: its pins on a first launch and from the bar's menu, and its
/// alignment on a first launch.
/// </summary>
/// <remarks>
/// Reported after 0.7.0 (everbass, KBA297 on r/OLED_Gaming): "your pinned programs disappear",
/// "I also have my file explorer pinned which doesn't seem to work". Umbra started with an empty
/// pin list. The shapes below are the ones read off the development laptop: File Explorer's pin
/// has no file target and the ID <c>Microsoft.Windows.Explorer</c>; Chrome's own pin passes
/// <c>--source-shortcut-location=taskbar</c> and carries the ID <c>Chrome</c>.
/// </remarks>
public sealed class WindowsTaskbarPinsTests : IDisposable
{
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string ChromeExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Link = @"C:\Users\x\AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\Pin.lnk";
    private const string Copy = @"C:\Users\x\AppData\Local\Umbra\pins\Pin.lnk";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"umbra-winpins-{Guid.NewGuid():N}");

    public WindowsTaskbarPinsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private int _kept;

    private PinnedApp? Decide(WindowsPin pin, params string[] existing)
    {
        HashSet<string> files = new(existing, StringComparer.OrdinalIgnoreCase);
        return WindowsTaskbarPins.Decide(pin, Explorer, _ => { _kept++; return Copy; }, files.Contains, out _);
    }

    private static WindowsPin Shortcut(string target, string arguments = "", string appId = "", string name = "Pin") =>
        new(Link, null, target, arguments, appId, name);

    // ------------------------------------------------------------------ deciding one pin

    [Fact]
    public void File_Explorer_Becomes_The_Explorer_Pin_The_Bar_Already_Keys_Its_Windows_By()
    {
        PinnedApp? pin = Decide(Shortcut("", appId: "Microsoft.Windows.Explorer", name: "File Explorer"));

        Assert.Equal(new PinnedApp(Explorer, Explorer, "File Explorer"), pin);
        Assert.Equal(0, _kept);
    }

    [Fact]
    public void A_Plain_Shortcut_Becomes_A_Pin_Of_Its_Executable()
    {
        PinnedApp? pin = Decide(Shortcut(@"C:\Apps\Tool.exe", name: "Tool"), @"C:\Apps\Tool.exe");

        Assert.Equal(new PinnedApp(@"C:\Apps\Tool.exe", @"C:\Apps\Tool.exe", "Tool"), pin);
        Assert.False(pin!.IsShortcut);
        Assert.Equal(0, _kept);
    }

    /// <summary>
    /// Chrome's own pin, and the shape of a profile's or a web app's: launched as the shortcut,
    /// keyed by the ID its windows carry. Pinning the bare executable would open the default
    /// profile, or the browser instead of the app.
    /// </summary>
    [Fact]
    public void A_Shortcut_With_Arguments_Keeps_The_Shortcut_And_Its_Id()
    {
        PinnedApp? pin = Decide(Shortcut(ChromeExe, "--source-shortcut-location=taskbar", "Chrome", "Google Chrome"), ChromeExe);

        Assert.Equal(new PinnedApp("Chrome", Copy, "Google Chrome"), pin);
        Assert.True(pin!.IsShortcut);
        Assert.Equal(1, _kept);
    }

    /// <summary>Without an ID its windows carry only their executable, which is how Windows groups them too.</summary>
    [Fact]
    public void A_Shortcut_With_Arguments_And_No_Id_Is_Keyed_By_Its_Target()
    {
        PinnedApp? pin = Decide(Shortcut(@"C:\Apps\Tool.exe", "--mode=x"), @"C:\Apps\Tool.exe");

        Assert.Equal(new PinnedApp(@"C:\Apps\Tool.exe", Copy, "Pin"), pin);
    }

    [Fact]
    public void A_Shortcut_To_Something_Not_A_File_Is_Kept_When_It_Has_An_Id()
    {
        PinnedApp? pin = Decide(Shortcut("", appId: "Contoso.Panel"));

        Assert.Equal(new PinnedApp("Contoso.Panel", Copy, "Pin"), pin);
    }

    [Fact]
    public void A_Shortcut_To_Something_Not_A_File_And_No_Id_Is_Skipped()
    {
        Assert.Null(Decide(Shortcut("")));
        Assert.Equal(0, _kept);
    }

    [Fact]
    public void A_Shortcut_Whose_Target_Is_Missing_Is_Skipped_Before_Anything_Is_Copied()
    {
        Assert.Null(Decide(Shortcut(@"C:\Gone\Gone.exe", "--x", "Gone")));
        Assert.Null(Decide(Shortcut(@"C:\Gone\Gone.exe")));
        Assert.Equal(0, _kept);
    }

    [Fact]
    public void A_Shortcut_That_Could_Not_Be_Copied_Is_Skipped()
    {
        PinnedApp? pin = WindowsTaskbarPins.Decide(
            Shortcut(ChromeExe, "--x", "Chrome"), Explorer, _ => null, _ => true, out string reason);

        Assert.Null(pin);
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void A_Packaged_App_Becomes_The_Apps_Folder_Pin_Umbra_Already_Launches()
    {
        const string id = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App";
        PinnedApp? pin = Decide(new WindowsPin(null, id, "", "", "", "WhatsApp"));

        Assert.Equal(new PinnedApp(id, @"shell:AppsFolder\" + id, "WhatsApp"), pin);
        Assert.True(pin!.IsPackaged);
    }

    /// <summary>A desktop application pinned out of the Apps folder is its executable, shortcut or not.</summary>
    [Fact]
    public void A_Bare_Executable_Needs_No_Shortcut()
    {
        PinnedApp? pin = Decide(new WindowsPin(null, null, @"C:\Apps\Tool.exe", "", "", "Tool"), @"C:\Apps\Tool.exe");

        Assert.Equal(new PinnedApp(@"C:\Apps\Tool.exe", @"C:\Apps\Tool.exe", "Tool"), pin);
    }

    [Fact]
    public void File_Explorer_Comes_Over_From_The_Apps_Folder_Too() =>
        Assert.Equal(Explorer, Decide(new WindowsPin(null, WindowsTaskbarPins.ExplorerAppId, "", "", "", "File Explorer"))?.Key);

    /// <summary>ActivateApplication starts packaged IDs only, and PinPresence can look up nothing else.</summary>
    [Fact]
    public void An_Apps_Folder_Entry_That_Is_Not_A_Packaged_Id_Is_Skipped()
    {
        Assert.Null(Decide(new WindowsPin(null, "Chrome", "", "", "", "Google Chrome")));
    }

    [Theory]
    [InlineData(@"shell:AppsFolder\Contoso.App_abc!App", "Contoso.App_abc!App")]
    [InlineData(@"::{4234D49B-0245-4DF3-B780-3893943456E1}\Contoso.App_abc!App", "Contoso.App_abc!App")]
    [InlineData(@"C:\Users\x\Pinned\Tool.lnk", null)]
    [InlineData(@"shell:AppsFolder\", null)]
    [InlineData(null, null)]
    public void An_Apps_Folder_Id_Is_Read_From_Either_Spelling(string? parsing, string? id)
    {
        Assert.Equal(id, WindowsTaskbarPins.AppsFolderIdOf(parsing));
    }

    // ------------------------------------------------------------------ the order Windows keeps

    private static byte[] ItemIdList(byte marker) => [6, 0, marker, 0xAA, 0xBB, 0xCC, 0, 0];

    private static byte[] Favorites(params byte[][] lists)
    {
        List<byte> blob = [0x00];
        for (int i = 0; i < lists.Length; i++)
        {
            blob.AddRange(BitConverter.GetBytes(lists[i].Length));
            blob.AddRange(lists[i]);
            blob.Add(i == lists.Length - 1 ? (byte)0xFF : (byte)0x00);
        }

        return [.. blob];
    }

    [Fact]
    public void The_Favorites_Value_Splits_Into_Its_Pins_In_Order()
    {
        List<byte[]> lists = WindowsTaskbarPins.SplitFavorites(Favorites(ItemIdList(1), ItemIdList(2), ItemIdList(3)));

        Assert.Equal([1, 2, 3], lists.Select(l => (int)l[2]));
        Assert.All(lists, l => Assert.Equal(8, l.Length));
    }

    [Fact]
    public void A_Cut_Short_Favorites_Value_Gives_What_It_Had_And_Never_Reads_Past_The_End()
    {
        byte[] whole = Favorites(ItemIdList(1), ItemIdList(2));

        Assert.Single(WindowsTaskbarPins.SplitFavorites(whole[..^3]));
        Assert.Empty(WindowsTaskbarPins.SplitFavorites(whole[..3]));
        Assert.Empty(WindowsTaskbarPins.SplitFavorites(null));
    }

    /// <summary>0xFF after a pin means it was the last; whatever follows is not a pin.</summary>
    [Fact]
    public void Nothing_After_The_End_Marker_Is_Read()
    {
        byte[] blob = Favorites(ItemIdList(1), ItemIdList(2));
        blob[1 + 4 + 8] = 0xFF;

        Assert.Single(WindowsTaskbarPins.SplitFavorites(blob));
    }

    [Fact]
    public void A_Length_Past_The_End_Stops_The_Split()
    {
        byte[] blob = Favorites(ItemIdList(1), ItemIdList(2));
        BitConverter.GetBytes(10_000).CopyTo(blob, 1 + 4 + 8 + 1);

        Assert.Single(WindowsTaskbarPins.SplitFavorites(blob));
    }

    // ------------------------------------------------------------------ adding them to the pin file

    private PinSettings PinFile(params PinnedApp[] pins)
    {
        string path = Path.Combine(_dir, "pinned-apps.txt");
        File.WriteAllLines(path, ["# key|path|name", .. pins.Select(p => $"{p.Key}|{p.Path}|{p.Name}")]);
        return new PinSettings(path);
    }

    [Fact]
    public void Imported_Pins_Go_To_The_End_In_Windows_Order_And_Nothing_Already_There_Moves()
    {
        PinSettings pins = PinFile(new PinnedApp("Mine", @"C:\Mine.exe", "Mine"));

        int added = pins.AddImported([
            new PinnedApp("B", @"C:\B.exe", "B"),
            new PinnedApp("A", @"C:\A.exe", "A"),
        ]);

        Assert.Equal(2, added);
        Assert.Equal(["Mine", "B", "A"], pins.Pins.Select(p => p.Key));
        Assert.Equal(["Mine", "B", "A"], new PinSettings(Path.Combine(_dir, "pinned-apps.txt")).Pins.Select(p => p.Key));
    }

    /// <summary>
    /// The owner's own file: Chrome pinned from its window is keyed "Chrome", File Explorer by
    /// explorer.exe. Importing again from the menu must not draw either twice.
    /// </summary>
    [Fact]
    public void A_Pin_Already_There_By_Key_Or_By_Executable_Is_Not_Added_Again()
    {
        PinSettings pins = PinFile(
            new PinnedApp(Explorer, Explorer, "Windows Explorer"),
            new PinnedApp("Chrome", ChromeExe, "Google Chrome"),
            new PinnedApp("Contoso.Tool", @"C:\Apps\Tool.exe", "Tool"));

        int added = pins.AddImported([
            new PinnedApp(Explorer, Explorer, "File Explorer"),
            new PinnedApp("Chrome", Copy, "Google Chrome"),
            new PinnedApp(@"C:\Apps\Tool.exe", @"C:\Apps\Tool.exe", "Tool"),
        ]);

        Assert.Equal(0, added);
        Assert.Equal(3, pins.Pins.Count);
    }

    [Fact]
    public void Importing_Nothing_New_Does_Not_Write_The_File()
    {
        PinSettings pins = PinFile(new PinnedApp("A", @"C:\A.exe", "A"));
        string path = Path.Combine(_dir, "pinned-apps.txt");
        DateTime before = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, before.AddHours(-1));

        Assert.Equal(0, pins.AddImported([new PinnedApp("A", @"C:\A.exe", "A")]));
        Assert.Equal(before.AddHours(-1), File.GetLastWriteTimeUtc(path));
    }

    /// <summary>
    /// A Chrome profile's window runs chrome.exe. "Healing" the pin to that would turn it into a
    /// plain Chrome pin that opens the default profile.
    /// </summary>
    [Fact]
    public void A_Running_Window_Does_Not_Overwrite_A_Shortcut_Pins_Shortcut()
    {
        PinSettings pins = PinFile(new PinnedApp("Chrome.Profile2", Copy, "Work"));

        Assert.False(pins.UpdatePath("Chrome.Profile2", ChromeExe));
        Assert.Equal(Copy, pins.Pins[0].Path);
    }

    [Fact]
    public void A_Shortcut_Pin_Launches_Its_Shortcut()
    {
        string link = Path.Combine(_dir, "Work.lnk");
        File.WriteAllBytes(link, []);

        TaskbarSlot slot = new("Chrome.Profile2", new PinnedApp("Chrome.Profile2", link, "Work"));

        Assert.Equal((link, string.Empty), slot.LaunchTarget);
    }

    // ------------------------------------------------------------------ Discord, Slack: Squirrel

    /// <summary>Lays out <c>root\Update.exe</c>, <c>root\Chat.exe</c> and a Chat.exe per version.</summary>
    private string Squirrel(params string[] versions)
    {
        string root = Path.Combine(_dir, "Chat");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "Update.exe"), []);
        File.WriteAllBytes(Path.Combine(root, "Chat.exe"), []);
        foreach (string version in versions)
        {
            Directory.CreateDirectory(Path.Combine(root, "app-" + version));
            File.WriteAllBytes(Path.Combine(root, "app-" + version, "Chat.exe"), []);
        }

        return root;
    }

    private static PinnedApp? DecideOnDisk(WindowsPin pin) =>
        WindowsTaskbarPins.Decide(pin, Explorer, _ => Copy, File.Exists, out _);

    /// <summary>
    /// Discord's shape. Its window is known to the bar as app-1.0.9258\Discord.exe, not by the ID
    /// its shortcut carries, so a pin of the shortcut drew Discord twice. 1.0.10 is newer than 1.0.9,
    /// which a comparison of the folder names as text gets wrong.
    /// </summary>
    [Theory]
    [InlineData("--processStart Chat.exe")]
    [InlineData("--processStart=\"Chat.exe\"")]
    public void An_Updater_Shortcut_Is_Pinned_As_The_Newest_Executable_It_Starts(string arguments)
    {
        string root = Squirrel("1.0.9", "1.0.10");
        string runs = Path.Combine(root, "app-1.0.10", "Chat.exe");

        PinnedApp? pin = DecideOnDisk(Shortcut(Path.Combine(root, "Update.exe"), arguments, "com.squirrel.Chat.Chat", "Chat"));

        Assert.Equal(new PinnedApp(runs, runs, "Chat"), pin);
    }

    /// <summary>Slack's and GitHub Desktop's shape: a stand-in beside the updater.</summary>
    [Fact]
    public void A_Stand_In_Beside_The_Updater_Is_Pinned_As_What_It_Starts()
    {
        string root = Squirrel("4.1.0");
        string runs = Path.Combine(root, "app-4.1.0", "Chat.exe");

        Assert.Equal(runs, DecideOnDisk(Shortcut(Path.Combine(root, "Chat.exe")))?.Path);
    }

    [Fact]
    public void An_Updater_Shortcut_That_Passes_More_Or_Finds_Nothing_Keeps_The_Shortcut()
    {
        string root = Squirrel("1.0.0");
        string update = Path.Combine(root, "Update.exe");

        Assert.Equal(Copy, DecideOnDisk(Shortcut(update, "--processStart Chat.exe --process-start-args x", "Id"))?.Path);
        Assert.Equal(Copy, DecideOnDisk(Shortcut(update, "--processStart Other.exe", "Id"))?.Path);
    }

    [Fact]
    public void A_Pin_Of_Another_Version_Of_The_Same_Application_Is_Not_Added_Again()
    {
        string root = Squirrel("1.0.9", "1.0.10");
        string old = Path.Combine(root, "app-1.0.9", "Chat.exe");
        string now = Path.Combine(root, "app-1.0.10", "Chat.exe");
        PinSettings pins = PinFile(new PinnedApp(old, old, "Chat"));

        Assert.Equal(0, pins.AddImported([new PinnedApp(now, now, "Chat")]));
    }

    [Fact]
    public void A_Pin_Of_A_Version_Left_Behind_Launches_The_Newest()
    {
        string root = Squirrel("1.0.9", "1.0.10");
        string old = Path.Combine(root, "app-1.0.9", "Chat.exe");
        string now = Path.Combine(root, "app-1.0.10", "Chat.exe");

        Assert.Equal((now, string.Empty), new TaskbarSlot(old, new PinnedApp(old, old, "Chat")).LaunchTarget);
        Assert.Equal((now, string.Empty), new TaskbarSlot(now, new PinnedApp(now, now, "Chat")).LaunchTarget);
        Assert.True(SquirrelApp.IsNewer(old, now));
        Assert.False(SquirrelApp.IsNewer(now, old));
    }

    // ------------------------------------------------------------------ a shortcut running under its path

    [Fact]
    public void A_Shortcut_Pin_Takes_Its_Targets_Identity_Only_When_That_Is_What_Runs()
    {
        const string tool = @"C:\Apps\Tool.exe";

        Assert.Equal(tool, AppIdentity.ShortcutRunningAs("Tool.Id", tool, [tool, "Chrome"], []));

        Assert.Null(AppIdentity.ShortcutRunningAs("Tool.Id", tool, ["Chrome"], []));
        Assert.Null(AppIdentity.ShortcutRunningAs("Tool.Id", tool, [tool, "Tool.Id"], []));
        Assert.Null(AppIdentity.ShortcutRunningAs("Tool.Id", tool, [tool], [tool]));
        Assert.Null(AppIdentity.ShortcutRunningAs("Tool.Id", string.Empty, [tool], []));
    }

    private string RealShortcut(string name, string arguments)
    {
        string link = Path.Combine(_dir, name + ".lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic made = shell.CreateShortcut(link);
        made.TargetPath = Notepad;
        made.Arguments = arguments;
        made.Save();
        return link;
    }

    /// <summary>After the re-key above the pin's key is the path, and the menu's import still says the ID.</summary>
    [Fact]
    public void A_Re_Keyed_Shortcut_Pin_Is_Not_Imported_Again_But_Another_Shortcut_Is()
    {
        PinSettings pins = PinFile(new PinnedApp(Notepad, RealShortcut("have", "--a"), "Tool"));

        Assert.Equal(0, pins.AddImported([new PinnedApp("Tool.Id", RealShortcut("again", "--a"), "Tool")]));
        Assert.Equal(1, pins.AddImported([new PinnedApp("Tool.Other", RealShortcut("other", "--b"), "Other")]));
    }

    // ------------------------------------------------------------------ the copies

    [Fact]
    public void Copies_Never_Overwrite_One_Another()
    {
        string link = Path.Combine(_dir, "Pin.lnk");
        File.WriteAllText(link, "one");
        string store = Path.Combine(_dir, "pins");

        string? first = WindowsTaskbarPins.KeepShortcut(link, store);
        string? second = WindowsTaskbarPins.KeepShortcut(link, store);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first) && File.Exists(second));
    }

    [Fact]
    public void Copies_No_Pin_Names_Are_Deleted_And_The_Rest_Are_Kept()
    {
        string store = Path.Combine(_dir, "pins");
        Directory.CreateDirectory(store);
        string used = Path.Combine(store, "Used.lnk");
        string unused = Path.Combine(store, "Unused.lnk");
        File.WriteAllBytes(used, []);
        File.WriteAllBytes(unused, []);

        int deleted = WindowsTaskbarPins.ForgetUnusedShortcuts([new PinnedApp("Used", used, "Used")], store);

        Assert.Equal(1, deleted);
        Assert.True(File.Exists(used));
        Assert.False(File.Exists(unused));
    }

    // ------------------------------------------------------------------ is it still installed

    private static PinPresence Presence(Func<string, string?> target)
    {
        ShortcutResolver shortcuts = new(Path.Combine(Path.GetTempPath(), $"umbra-empty-{Guid.NewGuid():N}"));
        shortcuts.Resolve(null, null);
        return new PinPresence(new PackagedExecutable(new NoPackages()), shortcuts, target);
    }

    private string Lnk()
    {
        string link = Path.Combine(_dir, $"{Guid.NewGuid():N}.lnk");
        File.WriteAllBytes(link, []);
        return link;
    }

    private static string Notepad => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private sealed class NoPackages : IPackageFolders
    {
        public IEnumerable<string> FoldersOf(string familyName) => [];
        public bool? AnyInstalled(string familyName) => null;
    }

    [Fact]
    public void A_Shortcut_Pin_Whose_Target_Is_There_Is_Present()
    {
        Assert.Equal(Tasks.Presence.Present, Presence(_ => Notepad).Of(new PinnedApp("X", Lnk(), "X")));
    }

    [Fact]
    public void A_Shortcut_Pin_Whose_Target_Has_Gone_Is_Gone()
    {
        string gone = Path.Combine(_dir, "Gone", "Gone.exe");
        Assert.Equal(Tasks.Presence.Gone, Presence(_ => gone).Of(new PinnedApp("X", Lnk(), "X")));
    }

    [Fact]
    public void A_Shortcut_Pin_Whose_Copy_Has_Gone_Is_Gone()
    {
        string missing = Path.Combine(_dir, "missing.lnk");
        Assert.Equal(Tasks.Presence.Gone, Presence(_ => Notepad).Of(new PinnedApp("X", missing, "X")));
    }

    /// <summary>File Explorer's kind: nothing to check, so it is never the evidence that removes a pin.</summary>
    [Fact]
    public void A_Shortcut_Pin_To_Something_Not_A_File_Is_Present()
    {
        Assert.Equal(Tasks.Presence.Present, Presence(_ => string.Empty).Of(new PinnedApp("X", Lnk(), "X")));
    }

    [Fact]
    public void A_Shortcut_That_Cannot_Be_Read_Is_Unknown()
    {
        Assert.Equal(Tasks.Presence.Unknown, Presence(_ => null).Of(new PinnedApp("X", Lnk(), "X")));
    }

    [Fact]
    public void A_Real_Shortcut_Is_Read_For_Its_Target()
    {
        string link = Path.Combine(_dir, "Notepad.lnk");
        object shell = ShellLinkInterop.Create()!;
        ((ShellLinkInterop.IShellLinkW)shell).SetPath(Notepad);
        ((ShellLinkInterop.IPersistFile)shell).Save(link, true);

        Assert.Equal(Notepad, ShortcutResolver.TargetOf(link), ignoreCase: true);
    }

    // ------------------------------------------------------------------ alignment

    /// <summary>Windows 11 writes TaskbarAl only once the user changes it; its default is centred.</summary>
    [Theory]
    [InlineData(null, Alignment.Center)]
    [InlineData(0, Alignment.Start)]
    [InlineData(1, Alignment.Center)]
    public void The_Row_Follows_Windows_Alignment(int? taskbarAl, Alignment expected)
    {
        Assert.Equal(expected, App.AlignmentFromWindows(taskbarAl));
    }
}
