using System.Runtime.InteropServices;
using System.Windows.Interop;
using Umbra.Shell.Diagnostics;

namespace Umbra.Shell.Picker;

/// <summary>
/// Fades a whole window, live thumbnails included.
/// </summary>
/// <remarks>
/// <para>
/// <b>WPF's <c>Opacity</c> cannot do this here.</b> On a window without <c>AllowsTransparency</c>
/// it only blends our own content against the window's background, and DWM draws the thumbnails over
/// that at full strength. The preview's fade-out was written that way, and filmed frame by frame it
/// did nothing: the panel stayed fully lit and then vanished.
/// </para>
/// <para>
/// So the window is layered with one constant alpha (<c>LWA_ALPHA</c>), which DWM applies to the
/// finished window. This is not the layering <see cref="DwmThumbnail"/> warns about:
/// <c>AllowsTransparency</c> uses <c>UpdateLayeredWindow</c>, and thumbnails do not appear on that.
/// </para>
/// <para>
/// <b>WPF takes the layered style off again</b> while handling <c>WM_STYLECHANGING</c>, for any
/// window it did not make transparent itself, so that one message is answered here first.
/// </para>
/// </remarks>
internal sealed class WindowFade
{
    private readonly IntPtr _window;
    private readonly bool _works;

    /// <summary>Takes over the window's opacity, which starts at <paramref name="opacity"/>.</summary>
    /// <param name="source">The window, before it has been shown.</param>
    /// <param name="opacity">0 to 1.</param>
    public WindowFade(HwndSource source, double opacity)
    {
        _window = source.Handle;
        source.AddHook(KeepLayered);

        long style = GetWindowLongPtr(_window, GwlExStyle).ToInt64();
        SetWindowLongPtr(_window, GwlExStyle, new IntPtr(style | WsExLayered));

        _works = IsLayered(_window) && SetLayeredWindowAttributes(_window, 0, Alpha(opacity), LwaAlpha);
        if (_works) return;

        // Still a working preview, only one that appears and goes at once. The style has to come
        // off: a layered window whose opacity was never set is not drawn at all.
        BringUpLog.Write($"picker: window opacity unavailable, error {Marshal.GetLastWin32Error()}");
        source.RemoveHook(KeepLayered);
        SetWindowLongPtr(_window, GwlExStyle, new IntPtr(style & ~WsExLayered));
    }

    /// <summary>Sets the window's opacity, 0 to 1. Does nothing where the system refused it.</summary>
    public void Set(double opacity)
    {
        if (_works) SetLayeredWindowAttributes(_window, 0, Alpha(opacity), LwaAlpha);
    }

    /// <summary>The opacity as the byte Windows takes.</summary>
    internal static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0.0, 1.0) * 255.0);

    /// <summary>Whether a window carries the layered style.</summary>
    internal static bool IsLayered(IntPtr window) =>
        (GetWindowLongPtr(window, GwlExStyle).ToInt64() & WsExLayered) != 0;

    private static IntPtr KeepLayered(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmStyleChanging || wParam.ToInt64() != GwlExStyle) return IntPtr.Zero;

        // STYLESTRUCT: the old style, then the new one, which the receiver may change.
        int requested = Marshal.ReadInt32(lParam, sizeof(int));
        Marshal.WriteInt32(lParam, sizeof(int), requested | WsExLayered);
        handled = true;
        return IntPtr.Zero;
    }

    private const int WmStyleChanging = 0x007C;
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const uint LwaAlpha = 0x00000002;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
}
