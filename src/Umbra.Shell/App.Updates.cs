using System.Windows.Threading;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Shell;
using Umbra.Shell.Update;

namespace Umbra.Shell;

/// <summary>Updating from inside Umbra. The rules are in <see cref="UpdateService"/>; this ties it to the bars.</summary>
public partial class App
{
    private UpdateService? _updates;
    private DispatcherTimer? _updateTick;
    private DispatcherTimer? _announceTick;

    private void StartUpdates()
    {
        _updates = new UpdateService(new UpdateWorld(WaitForFullScreenAsync, () => HandoverCurtain.Describe(_bars.Select(bar => bar.PhysicalPlace)), LeaveFor), UpdateState.Load())
        {
#if DEBUG
            DownloadsUnder = UpdateWorld.DevFeed is { } feed ? new Uri(feed).GetLeftPart(UriPartial.Authority) + "/"
                                                             : ReleaseFeed.Repository + "/releases/download/",
#endif
        };
        _updates.Changed += OnUpdatesChanged;

        if (UpdateHandover.IsRunningDownload) SettleIn(_updates);
        else _ = Task.Run(UpdateHandover.CleanUp);

        if (_updates.TakeFailure()) After(TimeSpan.FromSeconds(3), () => _bar?.ShowUpdateCard(_updates));

        TimeSpan first = TimeSpan.FromSeconds(20);
#if DEBUG
        if (UpdateWorld.DevFeed is not null) first = TimeSpan.FromSeconds(4);
#endif
        After(first, () => LookForUpdate(starting: true));

        // Hourly, to notice that a day has gone by; a timer of a day would not count the hours asleep.
        _updateTick = new DispatcherTimer(
            TimeSpan.FromHours(1), DispatcherPriority.Background, (_, _) => LookForUpdate(starting: false), Dispatcher);
    }

    private void LookForUpdate(bool starting)
    {
        // Not over the word that the last one failed, which has only just gone up.
        if (starting && _updates?.Stage == UpdateStage.Failed) return;

        if (Settings.CheckForUpdates && _updates is not null) _ = _updates.CheckIfDueAsync(starting);
    }

    private void OnUpdatesChanged()
    {
        if (_updates is null) return;

        foreach (BarWindow bar in _bars) bar.ShowUpdateInMenu(_updates, OnUpdateChosen);
        if (_updates.ShouldAnnounce) Announce();
    }

    /// <summary>Once for each version, and only when it will be seen; until then it is tried again.</summary>
    private void Announce()
    {
        _announceTick?.Stop();
        if (_updates is not { ShouldAnnounce: true } || _bar is null) return;

        // Settings shows the same thing, and someone who has just pressed "Check now" is looking at it.
        if (_settingsWindow is not null)
        {
            _updates.MarkAnnounced();
            return;
        }

        if (_bar.CanShowUpdate)
        {
            _bar.ShowUpdateCard(_updates);
            _updates.MarkAnnounced();
            return;
        }

        _announceTick ??= new DispatcherTimer(
            TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => Announce(), Dispatcher);
        _announceTick.Start();
    }

    /// <summary>The menu's line was clicked, which is a yes.</summary>
    private void OnUpdateChosen()
    {
        if (_updates is null) return;

        _bar?.ShowUpdateCard(_updates);
        if (_updates.CanInstall) _ = _updates.InstallAsync();
    }

    /// <summary>An update never takes the bar away from under a game; it waits for the game to end.</summary>
    private async Task WaitForFullScreenAsync()
    {
        while (_bars.Any(bar => bar.IsBehindFullScreen)) await Task.Delay(1000);
    }

    /// <summary>The new version is loaded and waiting: leave the desktop to it.</summary>
    private void LeaveFor(int newBar, Version version)
    {
        // All of them, so not Any, which stops at the first.
        if (_bars.Count(bar => bar.CloseOpenPanels()) > 0)
        {
            After(BarWindow.PanelsCloseIn, () => LeaveFor(newBar, version));
            return;
        }

        UpdateHandover.Record(newBar, version);
        ExitIntent.Declare("update");
        BringUpLog.Write($"update: leaving for {version}");

        // After the record, which is what tells the guard that this was meant.
        _host?.HandOverExplorer();
        Shutdown();
    }

    /// <summary>This is a new version running from its download: prove it works, then install it.</summary>
    private void SettleIn(UpdateService updates)
    {
        BringUpLog.Write($"update: {updates.Current} has taken over, to be installed as {UpdateHandover.HomePath ?? "unknown"}");
        After(TimeSpan.FromSeconds(1.5), () => _bar?.ShowUpdateCard(updates, done: true));

        After(UpdateHandover.ProvenAfter, () =>
        {
            UpdateHandover.DeclareProven();

            // The old version's guard needs a moment to leave; another user running the same exe
            // needs longer, and is waited for as long as this bar is up.
            int tries = 0;
            DispatcherTimer install = new() { Interval = TimeSpan.FromSeconds(1) };
            install.Tick += async (_, _) =>
            {
                install.Stop();
                if (await Task.Run(UpdateHandover.Install)) return;

                install.Interval = ++tries < 20 ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(5);
                install.Start();
            };
            install.Start();
        });
    }

    private static void After(TimeSpan delay, Action action)
    {
        DispatcherTimer once = new() { Interval = delay };
        once.Tick += (_, _) =>
        {
            once.Stop();
            action();
        };
        once.Start();
    }

#if DEBUG
    /// <summary>
    /// <c>--update-feed URL</c> reads releases from a test server, and <c>--update-unsigned</c>
    /// accepts exes that carry no signature. <b>Debug builds only</b>: neither exists in a release.
    /// </summary>
    private static void ReadUpdateFlags(string[] args)
    {
        int feed = Array.IndexOf(args, "--update-feed");
        if (feed >= 0 && feed + 1 < args.Length) UpdateWorld.DevFeed = args[feed + 1];
        UpdateWorld.DevUnsigned = args.Contains("--update-unsigned");
    }
#endif
}
