using System.IO;
using System.Text.RegularExpressions;

namespace Umbra.Shell.Tasks;

/// <summary>
/// Applications installed by Squirrel (Discord, Slack, GitHub Desktop), whose shortcut does not
/// start the program that ends up running.
/// </summary>
/// <remarks>
/// <para>
/// Squirrel installs each release into <c>root\app-1.2.3\</c> beside <c>root\Update.exe</c>. The
/// shortcut starts either <c>Update.exe --processStart Discord.exe</c> or a small stand-in at
/// <c>root\slack.exe</c>, and the window belongs to <c>root\app-1.2.3\Discord.exe</c>.
/// </para>
/// <para>
/// <b>Discord's window does not carry the ID its shortcut does.</b> Measured: the bar knows a running
/// Discord by its path. A pin made of the shortcut, or of either launcher, would never match that
/// window, and the bar would draw Discord twice. So such a shortcut is pinned as the executable it
/// ends in, exactly what pinning the open window makes.
/// </para>
/// </remarks>
internal static class SquirrelApp
{
    // Nothing may follow the executable: what does is passed on to the application, and a pin of
    // the executable would lose it.
    private static readonly Regex ProcessStart = new(
        @"^\s*--processStart[=\s]+(?:""(?<exe>[^""\\/]+\.exe)""|(?<exe>[^""\s\\/]+\.exe))\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The executable a Squirrel shortcut ends up running, in the newest version installed, or null
    /// when the shortcut is not a Squirrel one.
    /// </summary>
    public static string? ExecutableOf(string? target, string? arguments)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;

        try
        {
            string? root = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(root)) return null;

            string file = Path.GetFileName(target);
            if (AppIdentity.Same(file, "Update.exe"))
            {
                Match start = ProcessStart.Match(arguments ?? string.Empty);
                return start.Success ? NewestIn(root, start.Groups["exe"].Value) : null;
            }

            // The stand-in beside Update.exe. With arguments it is the user's own shortcut, which
            // is kept whole like any other.
            if (!string.IsNullOrWhiteSpace(arguments)) return null;
            return File.Exists(Path.Combine(root, "Update.exe")) ? NewestIn(root, file) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The newest installed version of a Squirrel application's executable, or null when the path
    /// is not one or is already the newest.
    /// </summary>
    /// <remarks>
    /// Squirrel can leave the previous version's folder behind, so a pin's file still existing does
    /// not mean it is the version to start.
    /// </remarks>
    public static string? NewerThan(string? path) =>
        Split(path) is { } old && NewestIn(old.Root, old.File) is { } newest && IsNewer(path, newest) ? newest : null;

    /// <summary>Whether two paths are one Squirrel application and the second is a later version.</summary>
    public static bool IsNewer(string? path, string? other) =>
        IsSameApplication(path, other) && Split(other)!.Value.Version > Split(path)!.Value.Version;

    /// <summary>Whether two paths are the same executable of one Squirrel application, in any versions.</summary>
    public static bool IsSameApplication(string? a, string? b) =>
        Split(a) is { } one && Split(b) is { } two
        && AppIdentity.Same(one.Root, two.Root) && AppIdentity.Same(one.File, two.File);

    private static string? NewestIn(string root, string file)
    {
        try
        {
            if (!Directory.Exists(root)) return null;

            return Directory.EnumerateDirectories(root, "app-*")
                .Select(folder => Path.Combine(folder, file))
                .Where(File.Exists)
                .Select(path => (Path: path, Split(path)?.Version))
                .Where(found => found.Version is not null)
                .OrderByDescending(found => found.Version)
                .Select(found => found.Path)
                .FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary><c>root\app-1.2.3\file.exe</c> taken apart, or null when a path is not that shape.</summary>
    private static (string Root, Version Version, string File)? Split(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            string? folder = Path.GetDirectoryName(path);
            string? root = Path.GetDirectoryName(folder);
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(root)) return null;

            string name = Path.GetFileName(folder);
            if (!name.StartsWith("app-", StringComparison.OrdinalIgnoreCase)) return null;

            // A pre-release suffix (app-3.4.0-beta1) is not part of a Version.
            string number = name[4..].Split('-')[0];
            return Version.TryParse(number, out Version? version) ? (root, version, Path.GetFileName(path)) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
