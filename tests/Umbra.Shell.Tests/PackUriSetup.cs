using System.Runtime.CompilerServices;
using System.Windows;

namespace Umbra.Shell.Tests;

/// <summary>
/// Teaches WPF its own <c>pack:</c> addresses before the first test runs.
/// </summary>
/// <remarks>
/// WPF registers them in <see cref="Application"/>'s static constructor, and no test creates an
/// <see cref="Application"/>. Until something happens to touch that type, loading any XAML from the
/// assembly throws "The URI prefix is not recognized", so a run whose first tests open a window or
/// a theme failed them all and the next run passed. Captured 2027-01-01 in one run of five; the
/// earlier runs that failed every settings-window test at once fit the same cause, but their
/// message was not kept.
/// </remarks>
internal static class PackUriSetup
{
    [ModuleInitializer]
    internal static void Register() => RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
}
