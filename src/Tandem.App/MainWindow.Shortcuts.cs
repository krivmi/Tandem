using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Tandem;

/// <summary>The keyboard shortcut cheat sheet (F1, or Settings → Keyboard shortcuts).</summary>
public sealed partial class MainWindow
{
    private static readonly (string Group, (string Keys, string What)[] Items)[] ShortcutGroups =
    [
        ("Navigate", [
            ("Enter", "Open"),
            ("Backspace  ·  Alt+Up", "Up one folder"),
            ("Alt+Left  ·  Alt+Right", "Back  ·  Forward"),
            ("Ctrl+L  ·  Alt+D  ·  F4", "Type a path"),
            ("Ctrl+R", "Refresh"),
            ("Type letters", "Jump to a name"),
            ("Ctrl+F", "Filter this folder"),
        ]),
        ("Tabs and panes", [
            ("Ctrl+T", "New tab"),
            ("Ctrl+W  ·  Ctrl+F4", "Close tab"),
            ("Ctrl+Shift+T", "Reopen closed tab"),
            ("Ctrl+Tab  ·  Ctrl+Shift+Tab", "Next  ·  previous tab"),
            ("Middle-click a folder", "Open in new tab"),
            ("Ctrl+\\", "Dual pane on / off"),
            ("Tab", "Switch pane"),
        ]),
        ("Files", [
            ("Ctrl+C  ·  Ctrl+X  ·  Ctrl+V", "Copy  ·  Cut  ·  Paste"),
            ("F5  ·  F6", "Copy  ·  Move to the other pane"),
            ("F2", "Rename"),
            ("Delete  ·  Shift+Delete", "Recycle  ·  Delete permanently"),
            ("Ctrl+Shift+N", "New folder"),
            ("Ctrl+Shift+C", "Copy path"),
            ("Alt+Enter", "Properties"),
            ("Menu key  ·  Shift+F10", "Right-click menu"),
        ]),
        ("View and app", [
            ("Ctrl+Shift+6  ·  3  ·  2", "Details  ·  Medium  ·  Large icons"),
            ("Alt+P", "Preview pane"),
            ("Ctrl+Shift+E", "Open the folder in File Explorer"),
            ("Ctrl+,", "Settings"),
            ("F1", "This list"),
        ]),
    ];

    private bool _dialogOpen;

    private async void ShowShortcuts()
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            CloseSettings();
            var columns = new Grid { ColumnSpacing = 32 };
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { Spacing = 14 };
            var right = new StackPanel { Spacing = 14 };
            Grid.SetColumn(right, 1);
            columns.Children.Add(left);
            columns.Children.Add(right);

            for (var g = 0; g < ShortcutGroups.Length; g++)
            {
                var (group, items) = ShortcutGroups[g];
                var section = new StackPanel { Spacing = 4 };
                section.Children.Add(new TextBlock { Text = group, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                foreach (var (keys, what) in items)
                {
                    var row = new Grid { ColumnSpacing = 12 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(new TextBlock
                    {
                        Text = keys,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
                    });
                    var label = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap };
                    Grid.SetColumn(label, 1);
                    row.Children.Add(label);
                    section.Children.Add(row);
                }
                (g < 2 ? left : right).Children.Add(section);
            }

            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = "Keyboard shortcuts",
                Content = new ScrollViewer { Content = columns, MaxHeight = 560 },
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
            };
            dialog.Resources["ContentDialogMaxWidth"] = 900.0;
            Views.PreviewView.SetSuppressed(true);
            await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
            Views.PreviewView.SetSuppressed(Settings.Visibility == Visibility.Visible);
        }
    }
}
