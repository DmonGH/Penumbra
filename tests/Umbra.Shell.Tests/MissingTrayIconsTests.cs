using Umbra.Shell.Rendering;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>Which applications are asked for an icon the bar never received.</summary>
public class MissingTrayIconsTests
{
    private const string Nvidia = @"C:\Program Files\NVIDIA\app.exe";
    private const string Discord = @"C:\Users\me\Discord.exe";
    private const string Closed = @"C:\Program Files\Closed.exe";

    [Fact]
    public void Only_What_Is_Running_And_Not_Here_Is_Missing()
    {
        Assert.Equal([Nvidia], MissingTrayIcons.Missing(
            known: [Nvidia, Discord, Closed, Nvidia.ToUpperInvariant()],
            here: [Discord.ToUpperInvariant()],
            running: [Nvidia, Discord, @"C:\other.exe"]));
    }

    [Fact]
    public void Windows_Own_Indicators_Are_Not_Asked_For() =>
        Assert.Empty(MissingTrayIcons.Missing([@"C:\Windows\explorer.exe"], [], [@"C:\Windows\explorer.exe"]));

    [Theory]
    [InlineData(@"C:\a\b.exe", @"C:\a\b.exe")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\NVIDIA\app.exe", @"C:\Program Files\NVIDIA\app.exe")]
    [InlineData(@"{00000000-0000-0000-0000-000000000001}\x.exe", null)]
    [InlineData(@"{broken\x.exe", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_Stored_Path_Is_Expanded(string? stored, string? expected) =>
        Assert.Equal(expected, MissingTrayIcons.Expand(stored,
            id => id == new Guid("6D809377-6AF0-444B-8957-A3773F02200E") ? @"C:\Program Files" : null));

    /// <summary>The import said nothing at all when there was nothing to add.</summary>
    [Theory]
    [InlineData(0, 0, "Windows' taskbar has no pins to import")]
    [InlineData(0, 5, "Your Windows pins are already on the bar")]
    [InlineData(1, 5, "Added 1 pin from the Windows taskbar")]
    [InlineData(4, 5, "Added 4 pins from the Windows taskbar")]
    public void Importing_Pins_Always_Says_What_Happened(int added, int found, string expected) =>
        Assert.Equal(expected, SettingsHint.ImportMessage(added, found));
}
