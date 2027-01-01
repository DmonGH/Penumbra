using System.IO;

namespace Umbra.Shell.Tests;

/// <summary>A save that does not finish must leave the file that was there.</summary>
public sealed class AtomicFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"umbra-atomic-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Writes_The_Lines_And_Leaves_Nothing_Beside_Them()
    {
        File.WriteAllText(_path, "something longer than what replaces it");

        AtomicFile.WriteAllLines(_path, ["one", "two"]);

        Assert.Equal(["one", "two"], File.ReadAllLines(_path));
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void A_Write_That_Fails_Halfway_Keeps_The_Old_File()
    {
        File.WriteAllLines(_path, ["old"]);

        static IEnumerable<string> Broken()
        {
            yield return "new";
            throw new IOException("the disk is full");
        }

        Assert.Throws<IOException>(() => AtomicFile.WriteAllLines(_path, Broken()));
        Assert.Equal(["old"], File.ReadAllLines(_path));
        Assert.False(File.Exists(_path + ".tmp"));
    }
}
