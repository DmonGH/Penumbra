using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Umbra.Shell.Settings;
using Umbra.Shell.Update;

namespace Umbra.Shell.Tests;

/// <summary>Which release is offered, and what is accepted as its download.</summary>
public class UpdateFeedTests
{
    private static readonly Version Current = new(0, 8, 0);
    private const string Downloads = ReleaseFeed.Repository + "/releases/download/";

    private static object Entry(string tag, string? asset = "Umbra.exe", bool draft = false, bool pre = true,
                                string? url = null, string state = "uploaded", string? body = null) => new
    {
        tag_name = tag,
        draft,
        prerelease = pre,
        body = body ?? "- One\n- Two",
        assets = asset is null ? [] : new object[]
        {
            new { name = "Umbra-win-x64.zip", state = "uploaded", size = 5, browser_download_url = Downloads + "z.zip" },
            new { name = asset, state, size = 100, digest = "sha256:ABCD", browser_download_url = url ?? $"{Downloads}{tag}/{asset}" },
        },
    };

    private static Release? Newest(params object[] entries) => ReleaseFeed.Newest(JsonSerializer.Serialize(entries), Current);

    /// <summary>Every Umbra release has been a pre-release, so leaving those out would offer nothing, ever.</summary>
    [Fact]
    public void A_Prerelease_Is_Offered()
    {
        Release found = Newest(Entry("v0.9.0"))!;

        Assert.Equal(new Version(0, 9, 0), found.Version);
        Assert.Equal(ReleaseFeed.Repository + "/releases/tag/v0.9.0", found.PageUrl);
        Assert.Equal(Downloads + "v0.9.0/Umbra.exe", found.DownloadUrl);
        Assert.Equal(100, found.Size);
        Assert.Equal("abcd", found.Sha256);
    }

    [Fact]
    public void The_Highest_Version_Wins_Whatever_The_Order_And_As_Numbers() =>
        Assert.Equal(new Version(0, 10, 0), Newest(Entry("v0.9.0"), Entry("v0.10.0"), Entry("v0.8.1"))!.Version);

    [Theory]
    [InlineData("v0.8.0")]
    [InlineData("v0.7.0")]
    [InlineData("nightly")]
    [InlineData("v0.9.0-beta")]
    public void Nothing_That_Is_Not_Newer_Is_Offered(string tag) => Assert.Null(Newest(Entry(tag)));

    [Fact]
    public void A_Release_That_Cannot_Be_Downloaded_Yet_Is_Passed_Over()
    {
        Assert.Equal(new Version(0, 9, 0), Newest(
            Entry("v0.9.3", draft: true),
            Entry("v0.9.2", asset: null),
            Entry("v0.9.1", state: "starter"),
            Entry("v0.9.0"))!.Version);
    }

    [Theory]
    [InlineData("https://example.com/Umbra.exe")]
    [InlineData("http://github.com/DmonGH/Penumbra/releases/download/v0.9.0/Umbra.exe")]
    [InlineData("https://github.com/alharethh/Umbra/releases/download/v0.9.0/Umbra.exe")]
    [InlineData("https://github.com/DmonGHx/Umbra/releases/download/v0.9.0/Umbra.exe")]
    [InlineData("https://github.com/someone/Umbra/releases/download/v0.9.0/Umbra.exe")]
    public void A_Download_From_Anywhere_Else_Is_Refused(string url) => Assert.Null(Newest(Entry("v0.9.0", url: url)));

    [Fact]
    public void A_Renamed_Repository_Still_Updates() => Assert.NotNull(
        Newest(Entry("v0.9.0", url: "https://github.com/DmonGH/NewName/releases/download/v0.9.0/Umbra.exe")));

    // Copies from before the rename look for Umbra.exe, so a release carries both.
    [Theory]
    [InlineData("Penumbra.exe")]
    [InlineData("Umbra.exe")]
    public void Either_Name_Is_An_Update(string name) => Assert.NotNull(Newest(Entry("v0.9.0", name)));

    [Fact]
    public void The_Old_Versioned_Name_Still_Works()
    {
        Assert.NotNull(Newest(Entry("v0.9.0", "Umbra-0.9.0-win-x64.exe")));
        Assert.Null(Newest(Entry("v0.9.0", "Umbra-0.8.0-win-x64.exe")));
    }

    [Fact]
    public void The_Notes_Lose_Their_Markdown_And_End_At_The_Downloads() =>
        Assert.Equal(["Icons grow.", "See the page, run Umbra.exe."], ReleaseFeed.NotesFrom(
            "Hello\r\n- **Icons** grow.\r\n* See [the page](https://x.y/z), run `Umbra.exe`.\r\n\r\n## Downloads\r\n\r\n- **Umbra.exe** (73 MB)"));

    [Fact]
    public void An_Answer_That_Is_No_List_Is_An_Error_Not_No_Update() =>
        Assert.ThrowsAny<JsonException>(() => ReleaseFeed.Newest("{\"message\":\"rate limited\"}", Current));

    // ---- the download ----

    private static readonly byte[] Content = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];

    private static Release For(byte[] content) => new(
        new Version(0, 9, 0), "p", "d", content.Length, Convert.ToHexStringLower(SHA256.HashData(content)), []);

    private static async Task InFolder(Func<string, Task> body)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"umbra-update-{Guid.NewGuid():N}");
        try { await body(Path.Combine(folder, "Umbra.exe")); }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public Task A_Whole_Download_Is_Kept() => InFolder(async path =>
    {
        await UpdateDownload.SaveAsync(new MemoryStream(Content), For(Content), path, null, default);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + ".part"));
    });

    [Fact]
    public Task A_Damaged_Cut_Off_Or_Swollen_Download_Leaves_Nothing_Behind() => InFolder(async path =>
    {
        byte[] flipped = [.. Content];
        flipped[1234] ^= 1;

        foreach (byte[] bad in new[] { flipped, Content[..^1], [.. Content, 0] })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                UpdateDownload.SaveAsync(new MemoryStream(bad), For(Content), path, null, default));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!));
        }
    });

    /// <summary>GitHub gives a hash today. Without one the size still has to be right.</summary>
    [Fact]
    public Task A_Download_Cut_Off_Is_Noticed_Without_A_Hash_Too() => InFolder(async path =>
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdateDownload.SaveAsync(
            new MemoryStream(Content[..^1]), For(Content) with { Sha256 = null }, path, null, default));
    });

    [Fact]
    public Task A_Connection_That_Goes_Quiet_Is_Given_Up() => InFolder(async path =>
    {
        await Assert.ThrowsAsync<TimeoutException>(() => UpdateDownload.SaveAsync(
            new SilentStream(), For(Content), path, null, default, TimeSpan.FromMilliseconds(100)));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!));
    });

    private sealed class SilentStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            return 0;
        }
    }

    // ---- the signature ----

    private static string SignedFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");

    [Fact]
    public Task A_Signature_Names_Its_Publisher_And_One_Changed_Byte_Voids_It() => InFolder(async path =>
    {
        Assert.Equal(".NET", UpdateSignature.PublisherOf(SignedFile));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] exe = await File.ReadAllBytesAsync(SignedFile);
        exe[exe.Length / 2] ^= 1;
        await File.WriteAllBytesAsync(path, exe);
        Assert.Null(UpdateSignature.PublisherOf(path));

        await File.WriteAllBytesAsync(path, Content);
        Assert.Null(UpdateSignature.PublisherOf(path));
    });

    [Theory]
    [InlineData("A", "A", true)]
    [InlineData("A", "B", false)]
    [InlineData("A", null, false)]
    [InlineData(null, "A", false)]
    [InlineData(null, null, false)]
    public void Only_The_Same_Publisher_May_Replace_This_Copy(string? own, string? other, bool may) =>
        Assert.Equal(may, UpdateSignature.IsSamePublisher(own, other));

    [Theory]
    [InlineData("A", "A", null, true)]
    [InlineData("A", null, "abc", false)]
    [InlineData("A", "B", "abc", false)]
    [InlineData(null, null, "abc", true)]
    [InlineData(null, null, null, false)]
    public void An_Unsigned_Copy_Goes_By_The_Hash_And_A_Signed_One_Never_Does(string? own, string? other, string? sha, bool may) =>
        Assert.Equal(may, UpdateSignature.Refusal(own, other, sha) is null);

    /// <summary>The test server and the way round the signature must not exist in a release.</summary>
    [Fact]
    public void The_Test_Hooks_Exist_Only_In_Debug()
    {
#if DEBUG
        const bool debug = true;
#else
        const bool debug = false;
#endif
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        Assert.Equal(debug, typeof(UpdateWorld).GetProperty("DevFeed", any) is not null);
        Assert.Equal(debug, typeof(UpdateWorld).GetProperty("DevUnsigned", any) is not null);
        Assert.Equal(ReleaseFeed.Url, UpdateWorld.FeedUrl);
    }

    // ---- the setting and the memory ----

    [Fact]
    public void Checking_Is_On_Until_Switched_Off_And_The_Switch_Is_Kept()
    {
        Assert.True(new UmbraSettings().CheckForUpdates);
        Assert.False(new UmbraSettings { CheckForUpdates = false }.Clone().CheckForUpdates);
        Assert.Contains("checkForUpdates = false", new UmbraSettings { CheckForUpdates = false }.Serialise());
    }

    [Fact]
    public Task What_It_Remembers_Survives_A_Restart() => InFolder(path =>
    {
        DateTime at = new(2026, 12, 28, 9, 30, 0, DateTimeKind.Utc);
        new UpdateState(path) { LastCheckUtc = at, Announced = new Version(0, 9, 0), Failed = new Version(0, 9, 1) }.Save();

        UpdateState read = UpdateState.Load(path);
        Assert.Equal(at, read.LastCheckUtc);
        Assert.Equal(new Version(0, 9, 0), read.Announced);
        Assert.Equal(new Version(0, 9, 1), read.Failed);
        Assert.Null(read.Available);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(null, null, false, true)]    // never asked
    [InlineData(1.0, null, true, false)]     // asked an hour ago, nothing found
    [InlineData(1.0, "0.9.0", true, true)]   // something was waiting when the bar was restarted
    [InlineData(1.0, "0.9.0", false, false)]
    [InlineData(1.0, "0.8.0", true, false)]  // it was, and is installed now
    [InlineData(25.0, null, false, true)]
    [InlineData(-5.0, null, false, true)]    // the clock went back
    public void It_Asks_Once_A_Day(double? hoursAgo, string? available, bool starting, bool due)
    {
        DateTime now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        UpdateState state = new("unused")
        {
            LastCheckUtc = hoursAgo is { } h ? now.AddHours(-h) : null,
            Available = ReleaseFeed.ParseVersion(available),
        };
        Assert.Equal(due, state.IsDue(now, Current, starting));
    }
}
