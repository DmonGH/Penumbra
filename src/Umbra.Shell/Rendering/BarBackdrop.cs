using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Settings;

namespace Umbra.Shell.Rendering;

/// <summary>
/// What is behind the bar's content: black, the desktop, or the desktop blurred.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not <c>AllowsTransparency</c>.</b> That makes the window layered and redraws all of it in
/// software on every change, and it can only be chosen before the window exists, so the setting
/// would need a restart. The window stays an ordinary one: WPF clears it to transparent and the
/// desktop compositor puts the backdrop underneath. Clicks on an empty part still land on the bar.
/// </para>
/// <para>
/// <b>Transparent is the documented glass call</b>, <c>DwmExtendFrameIntoClientArea</c> over the
/// whole window. <b>Frosted is not documented</b>: Windows 11's own backdrop attribute draws a solid
/// colour on a window that is not active, and the bar never is, so this is the composition
/// attribute every tool of this kind uses. If Windows refuses it the bar is transparent instead.
/// With "Transparency effects" off in Windows' settings, Windows draws the frost as a flat colour.
/// </para>
/// </remarks>
internal static class BarBackdrop
{
    /// <summary>Puts <paramref name="background"/> behind the window. Safe to call again, live.</summary>
    public static void Apply(HwndSource source, BarBackground background)
    {
        bool seeThrough = background != BarBackground.Black;
        if (source.CompositionTarget is { } target)
            target.BackgroundColor = seeThrough ? Colors.Transparent : Colors.Black;

        bool frosted = SetAccent(source.Handle, background == BarBackground.Frosted ? AccentAcrylic : AccentDisabled)
                       && background == BarBackground.Frosted;

        // Glass over the whole window, except under the frost, which replaces it.
        int margin = seeThrough && !frosted ? -1 : 0;
        Margins margins = new() { Left = margin, Right = margin, Top = margin, Bottom = margin };
        int result = DwmExtendFrameIntoClientArea(source.Handle, ref margins);

        BringUpLog.Write($"bar background: {background}, frost {(frosted ? "on" : "off")}, glass margin {margin}, result 0x{result:X8}");
    }

    private const int AccentDisabled = 0;
    private const int AccentAcrylic = 4;
    private const int WcaAccentPolicy = 19;

    /// <summary>The faintest tint the frost accepts; at none at all it is not drawn. The bar's own shade darkens it.</summary>
    private const uint FaintestTint = 0x01000000;

    private static bool SetAccent(IntPtr window, int state)
    {
        AccentPolicy policy = new() { State = state, Colour = state == AccentDisabled ? 0 : FaintestTint };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, data, fDeleteOld: false);
            CompositionAttribute attribute = new() { Attribute = WcaAccentPolicy, Data = data, Size = size };
            return SetWindowCompositionAttribute(window, ref attribute);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int State; public int Flags; public uint Colour; public int Animation; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionAttribute { public int Attribute; public IntPtr Data; public int Size; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(IntPtr window, ref CompositionAttribute attribute);
}
