using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Umbra.Shell.Diagnostics;
using Umbra.Shell.Update;

namespace Umbra.Shell;

/// <summary>The update notice, and the update's line in the bar's menu.</summary>
internal partial class BarWindow
{
    private UpdateCard? _updateCard;
    private MenuItem? _updateItem;

    /// <summary>Whether a notice would be seen now: not behind a game, not on a bar gone black.</summary>
    public bool CanShowUpdate => _concededTo is null && !_away.IsAway;

    /// <summary>Whether something fullscreen has the bar's screen.</summary>
    public bool IsBehindFullScreen => _concededTo is not null;

    /// <summary>Where the bar is, in physical pixels.</summary>
    public Int32Rect PhysicalPlace
    {
        get
        {
            GetWindowRect(new System.Windows.Interop.WindowInteropHelper(this).Handle, out PixelRect r);
            return new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out PixelRect rect);

    /// <summary>Shows the update card, or leaves the one that is up.</summary>
    /// <param name="done">True for the word that this is the new version.</param>
    public void ShowUpdateCard(UpdateService updates, bool done = false)
    {
        if (_updateCard is not null) return;
        _settingsHint?.Close();

        UpdateCard card = new(updates, done);
        _updateCard = card;
        card.Closed += (_, _) => { if (ReferenceEquals(_updateCard, card)) _updateCard = null; };
        card.ShowBeside(new Rect(Left, Top, ActualWidth, ActualHeight), Metrics.Edge, TrayPinnedAtChevron);
        BringUpLog.Write($"update: card shown on {Metrics.Edge} at {card.Left:F0},{card.Top:F0}");
    }

    /// <summary>
    /// Keeps the menu's update line in step: at the top while a version is on offer, and gone
    /// otherwise.
    /// </summary>
    /// <remarks>Built in code, styled from the window: see <see cref="MenuStyle"/>.</remarks>
    public void ShowUpdateInMenu(UpdateService updates, Action chosen)
    {
        ItemCollection items = ContentRoot.ContextMenu.Items;
        string? header = updates.Release is not { } release ? null : updates.Stage switch
        {
            UpdateStage.Downloading => $"Downloading Penumbra {release.Version}",
            UpdateStage.Starting => $"Starting Penumbra {release.Version}",
            _ => $"Update to Penumbra {release.Version}",
        };

        if (header is null)
        {
            if (_updateItem is null) return;
            items.RemoveAt(1);
            items.RemoveAt(0);
            _updateItem = null;
            return;
        }

        if (_updateItem is null)
        {
            EclipseRing mark = new() { Width = 15, Height = 15 };
            mark.SetResourceReference(EclipseRing.LitProperty, Rendering.Themes.ThemeResources.Accent);

            _updateItem = new MenuItem { Style = MenuStyle("DarkMenuItem"), Icon = mark };
            _updateItem.Click += (_, _) => chosen();
            items.Insert(0, _updateItem);
            items.Insert(1, Separator());
        }

        _updateItem.Header = header;
        _updateItem.IsEnabled = updates.Stage is not (UpdateStage.Downloading or UpdateStage.Starting);
    }
}
