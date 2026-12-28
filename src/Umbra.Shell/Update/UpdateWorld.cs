using System.IO;
using System.Net.Http;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>
/// The updater's real surroundings: GitHub, the disk, and the bar that has to make way.
/// </summary>
/// <remarks>
/// <b>What GitHub learns</b> is what any website does, an address and that something called Umbra
/// asked. No version, no identifier and nothing about the machine is sent.
/// </remarks>
internal sealed class UpdateWorld(Func<Task> untilConvenient, Func<string> barPlaces, Action<int, Version> leave) : IUpdateWorld
{
    private static readonly HttpClient Client = MakeClient();

    private string? _publisher;
    private bool? _canInstall;

    public Version Current => UpdateService.OwnVersion;

#if DEBUG
    // A pretend release from a test server, and builds that are not signed.
    internal static string? DevFeed { get; set; }
    internal static bool DevUnsigned { get; set; }
#endif

    public static string FeedUrl =>
#if DEBUG
        DevFeed ??
#endif
        ReleaseFeed.Url;

    /// <summary>
    /// The standalone exe, signed, in a folder that can be written to, and not one that a package
    /// manager keeps the books on.
    /// </summary>
    /// <remarks>
    /// Off the UI thread, and only once there is something to install: verifying the running exe
    /// hashes all 73 MB of it and may ask the network about its certificate.
    /// </remarks>
    public async Task<bool> CanInstallAsync() => _canInstall ??= await Task.Run(Decide);

    private bool Decide()
    {
        // Verified only for a copy that could use the answer.
        if (IsStandalone && Environment.ProcessPath is { } path) _publisher = UpdateSignature.PublisherOf(path);

        string? home = UpdateHandover.HomePath;
        string? against =
            home is null ? "its place is not known"
            : !IsStandalone ? "it is not the standalone exe"
            : home.Contains(@"\WinGet\", StringComparison.OrdinalIgnoreCase) ? "winget installed it"
            : !Trusted ? "it is not signed"
            : !CanWriteBeside(home) ? "its folder cannot be written to"
            : null;

        if (against is not null) BringUpLog.Write($"update: this copy cannot update itself, {against}");
        return against is null;
    }

    private bool Trusted =>
#if DEBUG
        DevUnsigned ||
#endif
        _publisher is not null;

#pragma warning disable IL3000 // Empty inside a single file, which is the question.
    private static bool IsStandalone => typeof(UpdateWorld).Assembly.Location.Length == 0;
#pragma warning restore IL3000

    internal static bool CanWriteBeside(string path)
    {
        string probe = path + ".probe";
        try
        {
            using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<string> FetchReleasesAsync()
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        return await Client.GetStringAsync(FeedUrl, limit.Token).ConfigureAwait(false);
    }

    public Task DownloadAsync(Release release, string path, IProgress<double> progress, CancellationToken cancel) =>
        Task.Run(async () =>
        {
            using HttpResponseMessage response = await Client
                .GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using Stream body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            await UpdateDownload.SaveAsync(body, release, path, progress, cancel).ConfigureAwait(false);
        }, cancel);

    public Task<string?> RefusalAsync(string path, Release release) => Task.Run(() =>
    {
        Version? version = UpdateSignature.VersionOf(path);
        if (version != release.Version) return $"it says it is {version?.ToString() ?? "no version"}";
#if DEBUG
        if (DevUnsigned) return null;
#endif
        string? publisher = UpdateSignature.PublisherOf(path);
        return UpdateSignature.IsSamePublisher(_publisher, publisher) ? null : $"its publisher is '{publisher}'";
    });

    public async Task<bool> HandOverAsync(string path, Release release)
    {
        if (UpdateHandover.HomePath is not { } home) return false;

        // Before the new version is started, not after: it waits ten seconds for this one to leave.
        await untilConvenient();

        string extra = $"{HandoverCurtain.Flag} {barPlaces()}";
#if DEBUG
        if (DevFeed is not null) extra += $" --update-feed {DevFeed}{(DevUnsigned ? " --update-unsigned" : string.Empty)}";
#endif
        if (await UpdateHandover.StartWaitingAsync(path, home, extra) is not { } newBar) return false;

        leave(newBar, release.Version);
        return true;
    }

    private static HttpClient MakeClient()
    {
        HttpClient client = new();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Umbra");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
