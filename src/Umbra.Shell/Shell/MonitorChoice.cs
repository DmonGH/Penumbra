using System.Runtime.InteropServices;
using ManagedShell.AppBar;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Shell;

/// <summary>An attached monitor: the name Windows gives it today, and an ID that stays with it.</summary>
internal readonly record struct AttachedMonitor(string DeviceName, string Id);

/// <summary>
/// Finds the monitor the settings name.
/// </summary>
/// <remarks>
/// <c>\\.\DISPLAY2</c> is a position in Windows' list rather than a monitor: a driver update, a
/// dock or a cable moved to another port can hand the name to a different screen, and the bar
/// then came up on the wrong one. So the monitor's own ID is stored beside the name and wins. The
/// name still decides when there is no ID, or when the ID is not attached, which is what settings
/// written before the ID have.
/// </remarks>
internal static class MonitorChoice
{
    /// <summary>The device name of the chosen monitor as it is attached now, or null if it is not.</summary>
    internal static string? Pick(string name, string id, IReadOnlyList<AttachedMonitor> attached)
    {
        // Empty is "the primary, whichever that is", and an ID left beside it means nothing.
        if (string.IsNullOrWhiteSpace(name)) return null;

        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (AttachedMonitor monitor in attached)
                if (string.Equals(monitor.Id, id, StringComparison.OrdinalIgnoreCase)) return monitor.DeviceName;
        }

        foreach (AttachedMonitor monitor in attached)
            if (string.Equals(monitor.DeviceName, name, StringComparison.OrdinalIgnoreCase)) return monitor.DeviceName;

        return null;
    }

    /// <summary>The screen the settings name, or null for the primary or one that is not attached.</summary>
    public static AppBarScreen? Resolve(string name, string id)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        try
        {
            List<AppBarScreen> screens = AppBarScreen.FromAllScreens();
            string? picked = Pick(name, id, [.. screens.Select(s => new AttachedMonitor(s.DeviceName, IdOf(s.DeviceName)))]);

            return screens.FirstOrDefault(s => string.Equals(s.DeviceName, picked, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException)
        {
            BringUpLog.Write(e, "could not enumerate monitors");
            return null;
        }
    }

    /// <summary>The ID of the monitor on a display device, or empty when Windows gives none.</summary>
    public static string IdOf(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return string.Empty;

        DisplayDevice monitor = new() { Size = Marshal.SizeOf<DisplayDevice>() };
        return EnumDisplayDevices(deviceName, 0, ref monitor, GetDeviceInterfaceName)
            ? monitor.DeviceId?.Trim() ?? string.Empty
            : string.Empty;
    }

    private const uint GetDeviceInterfaceName = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);
}
