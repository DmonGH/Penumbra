using System.Globalization;
using System.IO;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Update;

/// <summary>
/// What the updater remembers between runs: <c>%LOCALAPPDATA%\Umbra\updates.txt</c>.
/// </summary>
/// <remarks>
/// Not in <c>settings.txt</c>: the settings window saves its own copy of that file whole, so
/// anything the bar noted while the window was open would be put back.
/// </remarks>
internal sealed class UpdateState(string? path = null)
{
    private readonly string _path = path ?? DefaultPath;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Umbra", "updates.txt");

    /// <summary>When GitHub last answered.</summary>
    public DateTime? LastCheckUtc { get; set; }

    /// <summary>The newest version seen there, if it was newer than the one running.</summary>
    public Version? Available { get; set; }

    /// <summary>The version the user has been told about. Each is announced once.</summary>
    public Version? Announced { get; set; }

    /// <summary>A version that was started and did not come up, until the user has been told.</summary>
    public Version? Failed { get; set; }

    public static UpdateState Load(string? path = null)
    {
        UpdateState state = new(path);
        try
        {
            if (!File.Exists(state._path)) return state;

            foreach (string line in File.ReadAllLines(state._path))
            {
                int split = line.IndexOf('=');
                if (split <= 0) continue;

                string value = line[(split + 1)..].Trim();
                switch (line[..split].Trim())
                {
                    case "lastCheck":
                        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime at))
                            state.LastCheckUtc = at.ToUniversalTime();
                        break;
                    case "available": state.Available = ReleaseFeed.ParseVersion(value); break;
                    case "announced": state.Announced = ReleaseFeed.ParseVersion(value); break;
                    case "failed": state.Failed = ReleaseFeed.ParseVersion(value); break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "update: could not read updates.txt");
        }

        return state;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllLines(_path,
            [
                "# What Penumbra's updater remembers. Safe to delete.",
                $"lastCheck = {LastCheckUtc?.ToString("O", CultureInfo.InvariantCulture)}",
                $"available = {Available}",
                $"announced = {Announced}",
                $"failed = {Failed}",
            ]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BringUpLog.Write(e, "update: could not write updates.txt");
        }
    }

    /// <summary>
    /// Whether to ask GitHub now: once a day, and at every start while an update is waiting, since
    /// what it is has to be read again.
    /// </summary>
    public bool IsDue(DateTime nowUtc, Version current, bool starting) =>
        LastCheckUtc is not { } last || nowUtc < last || nowUtc - last >= TimeSpan.FromDays(1) ||
        (starting && Available > current);
}
