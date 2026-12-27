using System.Runtime.InteropServices;
using System.Windows.Interop;
using Umbra.Shell.Picker;

namespace Umbra.Shell.Tests;

/// <summary>
/// The preview's fade, which has to act on the whole window. WPF's own opacity leaves the live
/// thumbnails at full strength, and WPF removes the style the real one needs.
/// </summary>
public class WindowFadeTests
{
    [Fact]
    public void The_Window_Itself_Fades_And_Stays_Fadeable()
    {
        OnSta(() =>
        {
            using HwndSource source = new(new HwndSourceParameters("umbra fade test", 40, 40) { WindowStyle = 0 });

            WindowFade fade = new(source, 0.0);
            Assert.Equal(0, AlphaOf(source.Handle));

            fade.Set(0.5);
            Assert.Equal(128, AlphaOf(source.Handle));

            // The picker sets its no-activate style after this, and every such change passes
            // through WPF, which strips the layered style unless it is stopped.
            const int noActivate = 0x08000000;
            SetWindowLongPtr(source.Handle, -20, new IntPtr(noActivate));
            Assert.True(WindowFade.IsLayered(source.Handle));

            fade.Set(1.0);
            Assert.Equal(255, AlphaOf(source.Handle));
        });
    }

    [Theory]
    [InlineData(-0.2, 0)]
    [InlineData(0.0, 0)]
    [InlineData(1.0, 255)]
    [InlineData(1.3, 255)]
    public void Opacity_Is_Held_To_What_A_Window_Can_Have(double opacity, int alpha) =>
        Assert.Equal(alpha, WindowFade.Alpha(opacity));

    private static int AlphaOf(IntPtr window)
    {
        Assert.True(GetLayeredWindowAttributes(window, out _, out byte alpha, out _), "not a fading window");
        return alpha;
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() => { try { body(); } catch (Exception e) { failure = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    [DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
