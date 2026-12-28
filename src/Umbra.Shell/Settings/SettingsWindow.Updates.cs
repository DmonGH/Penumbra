using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Umbra.Shell.Rendering.Themes;
using Umbra.Shell.Update;

namespace Umbra.Shell.Settings;

/// <summary>The Updates page: this version, whether there is a newer one, and what is in it.</summary>
internal partial class SettingsWindow
{
    private UpdateService? _updates;
    private string? _listedNotes;

    /// <summary>Connects the page to the updater. Without it the page shows the version and nothing to press.</summary>
    internal void AttachUpdates(UpdateService updates)
    {
        _updates = updates;
        updates.Changed += ShowUpdates;
        Closed += (_, _) => updates.Changed -= ShowUpdates;
        UpdateButton.Visibility = Visibility.Visible;
        ShowUpdates();
    }

    private void ShowUpdates()
    {
        if (_updates is not { } updates) return;
        UpdateStage stage = updates.Stage;
        Release? release = updates.Release;

        UpdateStatus.Text = StatusOf(updates, DateTime.UtcNow);
        UpdateStatus.SetResourceReference(TextBlock.ForegroundProperty,
            stage == UpdateStage.Failed ? ThemeResources.Warning : ThemeResources.TextHint);

        UpdateRing.Progress = stage == UpdateStage.Downloading ? updates.Progress : 1;
        UpdateButton.Content = stage switch
        {
            UpdateStage.Downloading => "Cancel",
            _ when release is null => "Check now",
            _ when !updates.CanInstall => "Open the page",
            UpdateStage.Failed => "Try again",
            _ => "Update now",
        };
        UpdateButton.IsEnabled = stage is not (UpdateStage.Checking or UpdateStage.Starting);

        string? notes = release?.Version.ToString();
        UpdateNotes.Visibility = release is { Notes.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (notes == _listedNotes) return;

        _listedNotes = notes;
        UpdateNotesTitle.Text = $"What's new in {notes}";
        UpdateNotesList.Children.Clear();
        foreach (string note in release?.Notes ?? [])
        {
            Grid row = new() { Margin = new Thickness(0, 0, 8, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            row.ColumnDefinitions.Add(new ColumnDefinition());

            System.Windows.Shapes.Ellipse dot = new()
            {
                Width = 4, Height = 4, Margin = new Thickness(1, 7, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ThemeResources.Accent);

            TextBlock text = new() { Text = note, TextWrapping = TextWrapping.Wrap, FontSize = 12, LineHeight = 18 };
            Grid.SetColumn(text, 1);
            row.Children.Add(dot);
            row.Children.Add(text);
            UpdateNotesList.Children.Add(row);
        }
    }

    internal static string StatusOf(UpdateService updates, DateTime nowUtc) => updates.Stage switch
    {
        UpdateStage.Checking => "Checking…",
        UpdateStage.Unreachable => "Couldn't reach GitHub. Check your connection and try again.",
        UpdateStage.Downloading => $"Downloading {updates.Release?.Version}, {UpdateCard.Amount(updates.Progress, updates.Release?.Size ?? 0)}",
        UpdateStage.Starting => $"Starting {updates.Release?.Version}…",
        UpdateStage.Failed => updates.Problem,
        UpdateStage.Available when !updates.CanInstall =>
            $"{updates.Release?.Version} is out. This copy can't update itself, so get it from the download page.",
        UpdateStage.Available => $"{updates.Release?.Version} is out.",
        _ when updates.LastCheckUtc is { } last => $"Up to date, checked {Ago(nowUtc - last)}.",
        _ => "Not checked yet.",
    };

    internal static string Ago(TimeSpan ago) => ago.TotalMinutes switch
    {
        < 2 => "just now",
        < 60 => string.Create(CultureInfo.CurrentCulture, $"{ago.TotalMinutes:0} minutes ago"),
        < 120 => "an hour ago",
        < 60 * 24 => string.Create(CultureInfo.CurrentCulture, $"{Math.Floor(ago.TotalHours):0} hours ago"),
        < 60 * 48 => "yesterday",
        _ => string.Create(CultureInfo.CurrentCulture, $"{Math.Floor(ago.TotalDays):0} days ago"),
    };

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_updates is not { } updates) return;

        if (updates.Stage == UpdateStage.Downloading) updates.Cancel();
        else if (updates.Release is not { } release) await updates.CheckAsync();
        else if (!updates.CanInstall) UpdateCard.OpenPage(release.PageUrl);
        else if (updates.Stage == UpdateStage.Failed) await updates.RetryAsync();
        else await updates.InstallAsync();
    }
}
