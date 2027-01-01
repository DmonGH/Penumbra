using System.IO;

namespace Umbra.Shell.Tasks;

/// <summary>
/// Applications whose windows are drawn by a helper beside them rather than by themselves.
/// </summary>
/// <remarks>
/// Steam is <c>Steam\steam.exe</c>, and that is what is pinned and started, but every window it
/// shows belongs to <c>Steam\bin\cef\cef.win64\steamwebhelper.exe</c>. Keyed by its executable such
/// a window is a stranger to the pin that opened it, and was drawn as a second icon beside it.
/// </remarks>
internal static class HelperApp
{
    /// <summary>How far above the helper its application may be: Steam's is three folders up.</summary>
    private const int Levels = 5;

    /// <summary>
    /// The application a helper draws for, or null when the executable is not one. Both the name
    /// and the place have to fit: <c>{app}webhelper.exe</c> or <c>{app}helper.exe</c>, with
    /// <c>{app}.exe</c> there in its folder or one above.
    /// </summary>
    public static string? OwnerOf(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;

        try
        {
            if (!Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            string stem = Path.GetFileNameWithoutExtension(executable);

            string? app = null;
            foreach (string suffix in new[] { "webhelper", "helper" })
            {
                if (!stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                app = stem[..^suffix.Length].TrimEnd(' ', '-', '_', '.');
                break;
            }

            if (string.IsNullOrEmpty(app)) return null;

            string? folder = Path.GetDirectoryName(executable);
            for (int i = 0; i < Levels && !string.IsNullOrEmpty(folder); i++, folder = Path.GetDirectoryName(folder))
            {
                string owner = Path.Combine(folder, app + ".exe");
                if (File.Exists(owner)) return owner;
            }
        }
        catch (ArgumentException)
        {
            // Not path-shaped.
        }

        return null;
    }
}
