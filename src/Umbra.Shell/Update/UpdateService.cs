using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>Where an update has got to.</summary>
internal enum UpdateStage
{
    /// <summary>Nothing is known yet.</summary>
    Unknown,
    Checking,
    UpToDate,

    /// <summary>GitHub could not be asked.</summary>
    Unreachable,
    Available,
    Downloading,

    /// <summary>Downloaded and checked; the new version is loading behind the bar.</summary>
    Starting,

    /// <summary>It did not work, and the version running is unharmed. <see cref="UpdateService.Problem"/> says why.</summary>
    Failed,
}

/// <summary>What the updater needs from outside, so its rules can be tested without a network or a bar.</summary>
internal interface IUpdateWorld
{
    Version Current { get; }

    /// <summary>Whether this copy can replace itself. False gives the user the download page instead.</summary>
    Task<bool> CanInstallAsync();

    Task<string> FetchReleasesAsync();

    Task DownloadAsync(Release release, string path, IProgress<double> progress, CancellationToken cancel);

    /// <summary>Null when the file may be run, and otherwise why not.</summary>
    Task<string?> RefusalAsync(string path, Release release);

    /// <summary>Starts the new version and leaves. False when it would not start, and nothing has changed.</summary>
    Task<bool> HandOverAsync(string path, Release release);
}

/// <summary>
/// Looks for a newer Umbra, and fetches and starts it when the user asks.
/// </summary>
/// <remarks>
/// Lives on the UI thread: everything here runs there apart from the work inside
/// <see cref="IUpdateWorld"/>. It never downloads and never restarts by itself.
/// </remarks>
internal sealed class UpdateService(IUpdateWorld world, UpdateState state)
{
    private CancellationTokenSource? _download;

    /// <summary>Raised on the UI thread whenever anything below changes.</summary>
    public event Action? Changed;

    public UpdateStage Stage { get; private set; }

    /// <summary>The release on offer, kept through a download and a failure.</summary>
    public Release? Release { get; private set; }

    /// <summary>0 to 1, while downloading.</summary>
    public double Progress { get; private set; }

    /// <summary>Why it failed, as a sentence for the user.</summary>
    public string Problem { get; private set; } = string.Empty;

    public Version Current => world.Current;

    /// <summary>Whether this copy can replace itself. Known once a release is on offer.</summary>
    public bool CanInstall { get; private set; }

    public DateTime? LastCheckUtc => state.LastCheckUtc;

    /// <summary>Whether a release is on offer that the user has not been told about.</summary>
    public bool ShouldAnnounce => Stage == UpdateStage.Available && Release is { } r && state.Announced != r.Version;

    private bool Busy => Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Starting;

    /// <summary>Records that the user has been told, so the same version is not announced twice.</summary>
    public void MarkAnnounced()
    {
        if (Release is null) return;
        state.Announced = Release.Version;
        state.Save();
    }

    /// <summary>The automatic look: only when one is due. See <see cref="UpdateState.IsDue"/>.</summary>
    public Task CheckIfDueAsync(bool starting) =>
        state.IsDue(DateTime.UtcNow, Current, starting) ? CheckAsync() : Task.CompletedTask;

    /// <summary>Asks GitHub now.</summary>
    public async Task CheckAsync()
    {
        if (Busy) return;
        UpdateStage before = Stage;
        Move(UpdateStage.Checking);

        try
        {
            string json = await world.FetchReleasesAsync();
            Release? found = ReleaseFeed.Newest(json, Current, DownloadsUnder);

            if (found is not null) CanInstall = await world.CanInstallAsync();

            Release = found;
            state.LastCheckUtc = DateTime.UtcNow;
            state.Available = found?.Version;
            state.Save();

            BringUpLog.Write(found is null ? $"update: {Current} is the newest" : $"update: {found.Version} is available");
            Move(found is null ? UpdateStage.UpToDate : UpdateStage.Available);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            BringUpLog.Write($"update: could not ask GitHub, {e.Message}");

            // What was on offer still is.
            Move(Release is null ? UpdateStage.Unreachable : before == UpdateStage.Failed ? before : UpdateStage.Available);
        }
    }

    /// <summary>Where downloads have to come from.</summary>
    internal string DownloadsUnder { get; init; } = ReleaseFeed.Repository + "/releases/download/";

    /// <summary>Fetches the release on offer, checks it and hands over to it.</summary>
    public async Task InstallAsync()
    {
        if (Busy || Release is not { } release || !CanInstall) return;

        Progress = 0;
        Move(UpdateStage.Downloading);
        string path = UpdateHandover.DownloadPath(release.Version);

        try
        {
            using (_download = new CancellationTokenSource())
            {
                Progress<double> progress = new(p =>
                {
                    if (Stage != UpdateStage.Downloading) return;
                    Progress = p;
                    Changed?.Invoke();
                });
                await world.DownloadAsync(release, path, progress, _download.Token);
            }

            _download = null;
            Move(UpdateStage.Starting);

            if (await world.RefusalAsync(path, release) is { } refusal)
            {
                BringUpLog.Write($"update: refused {release.Version}, {refusal}");
                Fail("The download isn't a genuine Umbra release, so it was not used.");
                return;
            }

            if (!await world.HandOverAsync(path, release))
                Fail($"Umbra {release.Version} wouldn't start, so nothing was changed.");
        }
        catch (OperationCanceledException)
        {
            BringUpLog.Write("update: download cancelled");
            Move(UpdateStage.Available);
        }
        catch (Exception e)
        {
            // Anything at all: a failed update must never take the bar down with it.
            BringUpLog.Write(e, "update: failed");
            Fail(Explain(e));
        }
        finally
        {
            _download = null;
        }
    }

    /// <summary>
    /// After a failure: looks the release up again, since it may have been put right in the
    /// meantime, and installs it.
    /// </summary>
    public async Task RetryAsync()
    {
        await CheckAsync();
        if (Stage == UpdateStage.Unreachable) Fail("The connection was lost.");
        else await InstallAsync();
    }

    /// <summary>Stops a download. The release stays on offer.</summary>
    public void Cancel() => _download?.Cancel();

    /// <summary>Takes note of a version that was started and died, if there is one the user has not heard of.</summary>
    /// <returns>True when there was.</returns>
    public bool TakeFailure()
    {
        if (state.Failed is not { } failed) return false;

        state.Failed = null;
        state.Announced = failed;
        state.Save();

        Fail($"Umbra {failed} didn't start properly, so {Current} is back.");
        return true;
    }

    internal static string Explain(Exception e) => e switch
    {
        IOException { HResult: unchecked((int)0x80070070) } => "There isn't enough free disk space.",
        InvalidDataException => "The download arrived damaged.",
        HttpRequestException or TimeoutException or HttpIOException => "The connection was lost.",
        _ => "Something went wrong. Nothing was changed.",
    };

    private void Fail(string problem)
    {
        Problem = problem;
        Move(UpdateStage.Failed);
    }

    private void Move(UpdateStage stage)
    {
        Stage = stage;
        Changed?.Invoke();
    }

    /// <summary>The version stamped into this build, 1.0.0 for one that was not given any.</summary>
    public static Version OwnVersion { get; } =
        ReleaseFeed.ParseVersion(typeof(UpdateService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0])
        ?? new Version(1, 0, 0);
}
