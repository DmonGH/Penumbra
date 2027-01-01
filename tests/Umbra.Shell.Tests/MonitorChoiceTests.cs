using System.IO;
using Umbra.Shell.Settings;
using Umbra.Shell.Shell;

namespace Umbra.Shell.Tests;

/// <summary>The chosen monitor stays chosen when Windows renumbers the displays or it goes away.</summary>
public sealed class MonitorChoiceTests : IDisposable
{
    private const string One = @"\\.\DISPLAY1";
    private const string Two = @"\\.\DISPLAY2";
    private const string Left = @"\\?\DISPLAY#DEL4123#5&1a2b&0&UID4352#{e6f07b5f}";
    private const string Right = @"\\?\DISPLAY#GSM5B08#5&1a2b&0&UID4353#{e6f07b5f}";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"umbra-monitor-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void A_Renumbered_Monitor_Is_Found_By_Its_Id() =>
        Assert.Equal(One, MonitorChoice.Pick(Two, Right, [new(One, Right), new(Two, Left)]));

    [Fact]
    public void Settings_Without_An_Id_Go_By_Name() =>
        Assert.Equal(Two, MonitorChoice.Pick(Two, "", [new(One, Left), new(Two, Right)]));

    [Fact]
    public void A_Monitor_That_Is_Away_Is_Nobody_Elses() =>
        Assert.Null(MonitorChoice.Pick(Two, Right, [new(One, Left)]));

    [Fact]
    public void Empty_Is_The_Primary_Whatever_Id_Is_Left_Over() =>
        Assert.Null(MonitorChoice.Pick("", Right, [new(One, Left), new(Two, Right)]));

    [Fact]
    public void The_Id_Survives_A_Round_Trip()
    {
        new UmbraSettings { Monitor = Two, MonitorId = Right }.Save(_path);
        UmbraSettings loaded = UmbraSettings.Load(_path).Clone();

        Assert.Equal((Two, Right), (loaded.Monitor, loaded.MonitorId));
    }
}
