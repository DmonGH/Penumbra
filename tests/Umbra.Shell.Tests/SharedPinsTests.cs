using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Data;
using Umbra.Shell.Tasks;

namespace Umbra.Shell.Tests;

/// <summary>
/// With a bar on every monitor the rows share one pin list. Each used to keep its own and write it
/// whole, so a pin made on one bar was lost the next time another bar saved.
/// </summary>
public sealed class SharedPinsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"umbra-shared-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_path);

    private static TaskbarModel Row(PinSettings pins) =>
        new(new ListCollectionView(new ObservableCollection<object>()), pins);

    private static string[] Keys(TaskbarModel row) => [.. row.Slots.Select(s => s.Key)];

    private PinSettings Seeded(params string[] keys)
    {
        // Packaged, so that nothing is looked for on this machine's disk.
        File.WriteAllLines(_path, keys.Select(k => $"{k}|{PinnedApp.AppsFolderPrefix}{k}|{k}"));
        return new PinSettings(_path);
    }

    [Fact]
    public void A_Pin_Removed_On_One_Bar_Leaves_The_Other()
    {
        PinSettings pins = Seeded("a", "b", "c");
        using TaskbarModel one = Row(pins);
        using TaskbarModel two = Row(pins);

        pins.Unpin("b");

        Assert.Equal(["a", "c"], Keys(one));
        Assert.Equal(["a", "c"], Keys(two));
    }

    [Fact]
    public void A_Drag_On_One_Bar_Is_Followed_And_Not_Undone()
    {
        PinSettings pins = Seeded("a", "b", "c");
        using TaskbarModel one = Row(pins);
        using TaskbarModel two = Row(pins);

        Assert.True(two.Move("c", 0, persist: false));
        two.PersistOrder();
        Assert.Equal(["c", "a", "b"], Keys(one));

        // What any window opening does.
        one.Recheck();
        two.Recheck();

        Assert.Equal(["c", "a", "b"], Keys(one));
        Assert.Equal(["c", "a", "b"], Keys(two));
        Assert.Equal(["c", "a", "b"], new PinSettings(_path).Pins.Select(p => p.Key));
    }

    [Fact]
    public void A_New_Key_Keeps_Its_Place_On_Every_Bar()
    {
        PinSettings pins = Seeded("a", "b", "c");
        using TaskbarModel one = Row(pins);
        using TaskbarModel two = Row(pins);

        pins.Rekey("a", "z", PinnedApp.AppsFolderPrefix + "z");
        one.Recheck();
        two.Recheck();

        Assert.Equal(["z", "b", "c"], Keys(one));
        Assert.Equal(["z", "b", "c"], Keys(two));
    }
}
