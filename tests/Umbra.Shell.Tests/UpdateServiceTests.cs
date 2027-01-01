using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using Umbra.Core.Layout;
using Umbra.Shell.Update;
using Rect = System.Windows.Rect;

namespace Umbra.Shell.Tests;

/// <summary>What the updater does with a release, and how the desktop passes from one version to the next.</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("umbra-update-").FullName;
    private readonly World _world = new();
    private readonly UpdateState _state;
    private readonly UpdateService _service;

    public UpdateServiceTests()
    {
        _state = new UpdateState(Path.Combine(_folder, "updates.txt"));
        _service = new UpdateService(_world, _state);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class World : IUpdateWorld
    {
        public string Tag = "v0.9.0";
        public bool Installable = true;
        public Exception? FetchFails;
        public Func<CancellationToken, Task> Download = _ => Task.CompletedTask;
        public string? Refusal;
        public bool Starts = true;
        public List<string> Did = [];

        public Version Current => new(0, 8, 0);
        public Task<bool> CanInstallAsync() => Task.FromResult(Installable);

        public Task<string> FetchReleasesAsync() => FetchFails is { } e ? Task.FromException<string>(e) : Task.FromResult($$"""
            [{"tag_name":"{{Tag}}","assets":[{"name":"Umbra.exe","size":9,"browser_download_url":"{{ReleaseFeed.Repository}}/releases/download/{{Tag}}/Umbra.exe"}]}]
            """);

        public Task DownloadAsync(Release release, string path, IProgress<double> progress, CancellationToken cancel)
        {
            Did.Add("download");
            return Download(cancel);
        }

        public Task<string?> RefusalAsync(string path, Release release)
        {
            Did.Add("verify");
            return Task.FromResult(Refusal);
        }

        public Task<bool> HandOverAsync(string path, Release release)
        {
            Did.Add("hand over");
            return Task.FromResult(Starts);
        }
    }

    [Fact]
    public async Task Finding_An_Update_Does_Nothing_But_Offer_It()
    {
        await _service.CheckAsync();

        Assert.Equal(UpdateStage.Available, _service.Stage);
        Assert.Empty(_world.Did);
    }

    [Fact]
    public async Task Installing_Verifies_Before_It_Hands_Over()
    {
        await _service.CheckAsync();
        await _service.InstallAsync();

        Assert.Equal(["download", "verify", "hand over"], _world.Did);
    }

    [Fact]
    public async Task A_Download_That_Is_Not_Ours_Is_Never_Started()
    {
        _world.Refusal = "its publisher is 'someone'";
        await _service.CheckAsync();
        await _service.InstallAsync();

        Assert.DoesNotContain("hand over", _world.Did);
        Assert.Equal(UpdateStage.Failed, _service.Stage);
    }

    [Fact]
    public async Task A_Copy_That_Cannot_Update_Itself_Never_Downloads()
    {
        _world.Installable = false;
        await _service.CheckAsync();
        await _service.InstallAsync();

        Assert.Equal(UpdateStage.Available, _service.Stage);
        Assert.Empty(_world.Did);
    }

    [Fact]
    public async Task Failures_Leave_The_Release_On_Offer_And_Can_Be_Tried_Again()
    {
        await _service.CheckAsync();

        _world.Download = _ => throw new HttpRequestException("gone");
        await _service.InstallAsync();
        Assert.Equal("The connection was lost.", _service.Problem);

        _world.Download = _ => throw new IOException("full", unchecked((int)0x80070070));
        await _service.InstallAsync();
        Assert.Contains("disk space", _service.Problem);

        _world.Download = _ => Task.CompletedTask;
        _world.Starts = false;
        await _service.InstallAsync();
        Assert.Equal(UpdateStage.Failed, _service.Stage);
        Assert.Contains("wouldn't start", _service.Problem);
        Assert.NotNull(_service.Release);
    }

    [Fact]
    public async Task Trying_Again_Looks_The_Release_Up_Afresh()
    {
        await _service.CheckAsync();
        _world.Download = _ => throw new InvalidDataException("hash");
        await _service.InstallAsync();

        _world.Tag = "v0.9.1";
        _world.Download = _ => Task.CompletedTask;
        await _service.RetryAsync();
        Assert.Equal(new Version(0, 9, 1), _service.Release!.Version);
        Assert.Equal("hand over", _world.Did[^1]);
    }

    [Fact]
    public async Task Trying_Again_Offline_Says_So()
    {
        _state.Failed = new Version(0, 9, 0);
        _service.TakeFailure();
        _world.FetchFails = new HttpRequestException("offline");

        await _service.RetryAsync();
        Assert.Equal(UpdateStage.Failed, _service.Stage);
        Assert.Equal("The connection was lost.", _service.Problem);
    }

    [Fact]
    public async Task Cancelling_Goes_Back_To_The_Offer()
    {
        _world.Download = cancel => Task.Delay(Timeout.Infinite, cancel);
        await _service.CheckAsync();

        Task install = _service.InstallAsync();
        Assert.Equal(UpdateStage.Downloading, _service.Stage);
        _service.Cancel();
        await install;

        Assert.Equal(UpdateStage.Available, _service.Stage);
        Assert.DoesNotContain("verify", _world.Did);
    }

    [Fact]
    public async Task A_Version_Is_Announced_Once_And_The_Next_One_Again()
    {
        await _service.CheckAsync();
        Assert.True(_service.ShouldAnnounce);
        _service.MarkAnnounced();

        UpdateService later = new(_world, UpdateState.Load(Path.Combine(_folder, "updates.txt")));
        await later.CheckAsync();
        Assert.False(later.ShouldAnnounce);

        _world.Tag = "v0.9.1";
        await later.CheckAsync();
        Assert.True(later.ShouldAnnounce);
    }

    [Fact]
    public async Task Losing_The_Connection_Does_Not_Withdraw_What_Was_On_Offer()
    {
        _world.FetchFails = new HttpRequestException("offline");
        await _service.CheckAsync();
        Assert.Equal(UpdateStage.Unreachable, _service.Stage);
        Assert.Null(_state.LastCheckUtc);

        _world.FetchFails = null;
        await _service.CheckAsync();
        _world.FetchFails = new HttpRequestException("offline");
        await _service.CheckAsync();
        Assert.Equal(UpdateStage.Available, _service.Stage);
    }

    [Fact]
    public void A_Version_That_Died_Is_Reported_Once()
    {
        _state.Failed = new Version(0, 9, 0);

        Assert.True(_service.TakeFailure());
        Assert.Contains("0.8.0 is back", _service.Problem);
        Assert.False(_service.TakeFailure());
        Assert.Null(UpdateState.Load(Path.Combine(_folder, "updates.txt")).Failed);
    }

    // ---- the handover ----

    [Fact]
    public void A_Download_Knows_Whose_Place_It_Takes()
    {
        string running = Path.Combine(_folder, "0.9.0", "Umbra.exe");
        Assert.Equal(@"C:\Apps\Umbra.exe", UpdateHandover.HomeOf(@"C:\Apps\Umbra.exe", _folder));
        Assert.Null(UpdateHandover.HomeOf(running, _folder));

        File.WriteAllText(Path.Combine(_folder, "home.txt"), @"C:\Apps\Umbra 0.8.exe");
        Assert.Equal(@"C:\Apps\Umbra 0.8.exe", UpdateHandover.HomeOf(running, _folder));

        // Never a download's own path: it would be registered to start at sign-in, then deleted.
        File.WriteAllText(Path.Combine(_folder, "home.txt"), running);
        Assert.Null(UpdateHandover.HomeOf(running, _folder));
    }

    [Fact]
    public void Installing_Replaces_The_Exe_Or_Leaves_It_Alone()
    {
        string home = Path.Combine(_folder, "Umbra-0.8.0-win-x64.exe");
        string download = Path.Combine(_folder, "Umbra.exe");
        File.WriteAllText(home, "old");
        File.WriteAllText(download, "new");

        using (File.Open(home, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(UpdateHandover.Replace(download, home));
        Assert.Equal("old", File.ReadAllText(home));
        Assert.False(File.Exists(home + ".new"));

        Assert.True(UpdateHandover.Replace(download, home));
        Assert.Equal("new", File.ReadAllText(home));
        Assert.False(File.Exists(home + ".new"));
    }

    private static Process Child(string command) => Process.Start(new ProcessStartInfo("cmd.exe", $"/c {command}")
    {
        UseShellExecute = false,
        CreateNoWindow = true,
    })!;

    [Fact]
    public void A_New_Version_That_Dies_Gives_The_Old_One_Back()
    {
        using Process dies = Child("exit 3");
        UpdateHandover.Record(dies.Id, new Version(0, 9, 0), oldBar: 77, _folder);
        string? started = null;

        Assert.Equal(UpdateHandover.Handover.TakenBack, UpdateHandover.GuardNewBar(
            77, arguments => { started = arguments; return true; }, _folder, _state));

        Assert.Equal($"--wait-for {dies.Id}", started);
        Assert.Equal(new Version(0, 9, 0), UpdateState.Load(Path.Combine(_folder, "updates.txt")).Failed);
        Assert.Equal(UpdateHandover.Handover.None, UpdateHandover.GuardNewBar(77, _ => throw new InvalidOperationException(), _folder, _state));
    }

    [Fact]
    public void A_New_Version_That_Proves_Itself_Keeps_The_Desktop()
    {
        using Process lives = Child("ping -n 30 127.0.0.1 >nul");
        try
        {
            UpdateHandover.Record(lives.Id, new Version(0, 9, 0), oldBar: 78, _folder);
            using EventWaitHandle proven = new(false, EventResetMode.ManualReset, UpdateHandover.ProvenName(lives.Id));
            using Timer declares = new(_ => proven.Set(), null, 300, Timeout.Infinite);

            Assert.Equal(UpdateHandover.Handover.TakenOver, UpdateHandover.GuardNewBar(
                78, _ => throw new InvalidOperationException("started the old one"), _folder, _state));
            Assert.Null(_state.Failed);
        }
        finally { lives.Kill(entireProcessTree: true); }
    }

    /// <summary>
    /// Found live: Exit two seconds after an update brought the old version back, because its guard
    /// took the exit for a crash.
    /// </summary>
    [Fact]
    public void Leaving_On_Purpose_Is_Not_Dying_Unless_No_Bar_Ever_Came_Up()
    {
        using EventWaitHandle proven = new(false, EventResetMode.ManualReset, UpdateHandover.ProvenName(Environment.ProcessId));

        UpdateHandover.LeaveOnPurpose(runningDownload: true, barWasUp: false);
        UpdateHandover.LeaveOnPurpose(runningDownload: false, barWasUp: true);
        Assert.False(proven.WaitOne(0));

        UpdateHandover.LeaveOnPurpose(runningDownload: true, barWasUp: true);
        Assert.True(proven.WaitOne(0));
    }

    /// <summary>Explorer's taskbar is hidden for it all this time, so it cannot be waited on for good.</summary>
    [Fact]
    public void A_New_Version_That_Hangs_Is_Ended_And_The_Old_One_Comes_Back()
    {
        using Process hangs = Child("ping -n 30 127.0.0.1 >nul");
        UpdateHandover.Record(hangs.Id, new Version(0, 9, 0), oldBar: 81, _folder);
        bool goneFirst = false;

        Assert.Equal(UpdateHandover.Handover.TakenBack, UpdateHandover.GuardNewBar(
            81, _ => goneFirst = hangs.HasExited, _folder, _state, TimeSpan.FromMilliseconds(400)));
        Assert.True(goneFirst, "the old version was started beside the hung one");
    }

    [Fact]
    public void The_Bars_Places_Survive_The_Command_Line()
    {
        Int32Rect[] places = [new(0, 0, 84, 1504), new(-1920, 1032, 1920, 48)];
        string text = HandoverCurtain.Describe(places);

        Assert.DoesNotContain(' ', text);
        Assert.Equal(places, HandoverCurtain.Parse(text));
        Assert.Empty(HandoverCurtain.Parse("nonsense;1,2,3;1,2,0,5"));
    }

    [Fact]
    public void An_Ordinary_Exit_Is_No_Handover()
    {
        Assert.Equal(UpdateHandover.Handover.None, UpdateHandover.GuardNewBar(79, _ => throw new InvalidOperationException(), _folder, _state));

        // Another bar's record, left behind by something.
        UpdateHandover.Record(1, new Version(0, 9, 0), oldBar: 80, _folder);
        Assert.Equal(UpdateHandover.Handover.None, UpdateHandover.GuardNewBar(79, _ => throw new InvalidOperationException(), _folder, _state));
    }

    // ---- the card ----

    [Theory]
    [InlineData(BarEdge.Bottom, false)]
    [InlineData(BarEdge.Top, false)]
    [InlineData(BarEdge.Left, true)]
    [InlineData(BarEdge.Left, false)]
    [InlineData(BarEdge.Right, true)]
    [InlineData(BarEdge.Right, false)]
    public void The_Card_Sits_By_The_Trays_End_Clear_Of_The_Bar(BarEdge edge, bool trayAtStart)
    {
        Rect screen = new(0, 0, 1504, 1003);
        Rect bar = edge switch
        {
            BarEdge.Bottom => new Rect(0, 955, 1504, 48),
            BarEdge.Top => new Rect(0, 0, 1504, 48),
            BarEdge.Left => new Rect(0, 0, 56, 1003),
            _ => new Rect(1448, 0, 56, 1003),
        };
        Size size = new(356, 130);
        Rect card = new(UpdateCard.Placement(bar, edge, trayAtStart, size), size);

        Assert.True(screen.Contains(card), $"{card} runs off the screen");
        Assert.False(card.IntersectsWith(bar), $"{card} covers the bar");
        if (edge is BarEdge.Left or BarEdge.Right)
            Assert.Equal(UpdateCard.Gap, trayAtStart ? card.Top : screen.Bottom - card.Bottom, 3);
        else
            Assert.Equal(UpdateCard.Gap, screen.Right - card.Right, 3);
    }

    [Fact]
    public void The_Button_Can_Be_Read_On_Any_Accent()
    {
        Assert.Equal(Brushes.Black, UpdateCard.TextOn(Color.FromRgb(0xB0, 0xF7, 0xFB)));
        Assert.Equal(Brushes.White, UpdateCard.TextOn(Color.FromRgb(0x07, 0x70, 0x89)));
    }

    [Fact]
    public void The_Card_Follows_The_Update_And_Never_Takes_The_Keyboard() => OnSta(() =>
    {
        _service.CheckAsync().Wait();
        UpdateCard card = new(_service);
        try
        {
            card.ShowBeside(new Rect(-30000, -30000, 1504, 48), BarEdge.Bottom, false);
            Assert.False(card.IsActive);
            Assert.Equal("Penumbra 0.9.0 is out", card.Heading.Text);
            Assert.Equal("Update now", card.MainButton.Content);
            Assert.Equal(VerticalAlignment.Bottom, card.Panel.VerticalAlignment);
            Assert.True(card.Panel.ActualHeight < card.ActualHeight - 2 * UpdateCard.Gap, "the card does not fit its window");
            Assert.Equal(new Thickness(UpdateCard.Gap), card.Panel.Margin);

            _world.Refusal = "no";
            _service.InstallAsync().Wait();
            Assert.Equal("Penumbra wasn't updated", card.Heading.Text);
            Assert.Equal("Try again", card.MainButton.Content);
            Assert.Equal(RingMark.Alert, card.Ring.Mark);
        }
        finally { card.Close(); }
    });

    [Fact]
    public void A_Copy_That_Cannot_Update_Itself_Is_Sent_To_The_Page() => OnSta(() =>
    {
        _world.Installable = false;
        _service.CheckAsync().Wait();
        UpdateCard card = new(_service);
        try
        {
            card.ShowBeside(new Rect(-30000, -30000, 1504, 48), BarEdge.Bottom, false);
            Assert.Equal("Open the page", card.MainButton.Content);
        }
        finally { card.Close(); }
    });

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
