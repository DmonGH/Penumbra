using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Umbra.Shell.Update;

/// <summary>A release newer than the one running, and where its standalone exe is.</summary>
/// <param name="Version">MAJOR.MINOR.PATCH.</param>
/// <param name="PageUrl">The release's page, for "What's new" and for copies that cannot update themselves.</param>
/// <param name="DownloadUrl">The standalone exe.</param>
/// <param name="Size">Its size in bytes, as GitHub reports it.</param>
/// <param name="Sha256">Its SHA-256 in lower-case hex, or null when GitHub gave none.</param>
/// <param name="Notes">The release notes' list items, as plain text.</param>
internal sealed record Release(
    Version Version, string PageUrl, string DownloadUrl, long Size, string? Sha256, IReadOnlyList<string> Notes);

/// <summary>
/// Reads GitHub's list of releases and picks the one to offer.
/// </summary>
/// <remarks>
/// <para>
/// <b>The list, not <c>/releases/latest</c>.</b> Every Umbra release so far is marked as a
/// pre-release, and GitHub's "latest" leaves those out: asked for Umbra's, it answers 404.
/// </para>
/// <para>
/// <b>Nothing in the answer is trusted further than it has to be.</b> The page address is built
/// here from the tag, the download has to be one of this owner's own, and what is downloaded
/// is checked again by <see cref="UpdateSignature"/> before it is ever run.
/// </para>
/// </remarks>
internal static partial class ReleaseFeed
{
    /// <summary>GitHub sends this on to the new name once the repository is renamed Penumbra.</summary>
    public const string Repository = "https://github.com/DmonGH/Umbra";

    /// <summary>
    /// What a download address has to begin with. The owner and not the repository: GitHub sends a
    /// renamed repository's feed on from the old address, but the downloads in it carry the new name.
    /// </summary>
    public const string DownloadsUnder = "https://github.com/DmonGH/";

    public const string Url = "https://api.github.com/repos/DmonGH/Umbra/releases?per_page=10";

    /// <summary>The newest release above <paramref name="current"/> that can be downloaded, or null.</summary>
    /// <param name="json">GitHub's answer.</param>
    /// <param name="current">The version running.</param>
    /// <param name="downloadsUnder">What a download address has to begin with.</param>
    /// <exception cref="JsonException">The answer is not a list of releases.</exception>
    public static Release? Newest(string json, Version current, string downloadsUnder = DownloadsUnder)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("not a list of releases");

        Release? newest = null;
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            if (Read(entry, downloadsUnder) is not { } release) continue;
            if (release.Version <= current || release.Version <= newest?.Version) continue;
            newest = release;
        }

        return newest;
    }

    // Null for a draft, a tag that is no version, and a release whose exe is not there yet: one is
    // published before its 73 MB have finished uploading, and is offered at the next look instead.
    private static Release? Read(JsonElement entry, string downloadsUnder)
    {
        if (entry.ValueKind != JsonValueKind.Object) return null;
        if (entry.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (ParseVersion(Text(entry, "tag_name")) is not { } version) return null;
        if (!entry.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array) return null;

        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (!IsStandalone(Text(asset, "name"), version)) continue;
            if (Text(asset, "state") is { } state && state != "uploaded") continue;
            if (Text(asset, "browser_download_url") is not { } url) continue;
            if (!url.StartsWith(downloadsUnder, StringComparison.OrdinalIgnoreCase)) continue;
            if (!asset.TryGetProperty("size", out JsonElement size) || !size.TryGetInt64(out long bytes) || bytes <= 0) continue;

            const string prefix = "sha256:";
            string? digest = Text(asset, "digest");
            string? sha = digest?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
                ? digest[prefix.Length..].ToLowerInvariant()
                : null;

            return new Release(version, $"{Repository}/releases/tag/v{version}", url, bytes, sha, NotesFrom(Text(entry, "body")));
        }

        return null;
    }

    /// <summary>Every name the standalone exe has had: with the version in it up to 0.7.0, plain since, Penumbra now.</summary>
    private static bool IsStandalone(string? name, Version version) =>
        string.Equals(name, "Penumbra.exe", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Umbra.exe", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, $"Umbra-{version}-win-x64.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>MAJOR.MINOR.PATCH with an optional v, and nothing else.</summary>
    public static Version? ParseVersion(string? text)
    {
        Match match = VersionPattern().Match(text ?? string.Empty);
        if (!match.Success) return null;

        int[] parts = new int[3];
        for (int i = 0; i < 3; i++)
            if (!int.TryParse(match.Groups[i + 1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out parts[i]))
                return null;

        return new Version(parts[0], parts[1], parts[2]);
    }

    /// <summary>The list items of a release's notes, without their Markdown, down to its list of downloads.</summary>
    public static IReadOnlyList<string> NotesFrom(string? body)
    {
        List<string> notes = [];
        foreach (string line in (body ?? string.Empty).Split('\n'))
        {
            string text = line.Trim();
            if (text.StartsWith('#') && text.Contains("download", StringComparison.OrdinalIgnoreCase)) break;
            if (text.Length < 3 || text[0] is not ('-' or '*') || text[1] != ' ') continue;

            text = LinkPattern().Replace(text[2..], "$1");
            notes.Add(text.Replace("**", string.Empty).Replace("`", string.Empty).Trim());
        }

        return notes;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"\Av?(\d+)\.(\d+)\.(\d+)\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkPattern();
}
