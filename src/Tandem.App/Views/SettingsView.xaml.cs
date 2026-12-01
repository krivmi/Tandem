using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core;
using Tandem.Core.Session;
using Tandem.Services;
using Tandem.Shell.Drives;
using Tandem.Shell.Files;

namespace Tandem.Views;

/// <summary>The Settings page (title bar gear, Ctrl+,). Every change is saved and applied at once.</summary>
public sealed partial class SettingsView : UserControl
{
    private bool _loading;

    public SettingsView()
    {
        InitializeComponent();
        var version = typeof(SettingsView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+'); // drop the build metadata (commit hash)
        VersionText.Text = $"Tandem {(plus > 0 ? version[..plus] : version)}";
        DataFolderText.Text = AppPaths.DataDirectory;

        // Item order = enum order (FollowExplorer, Show, Hide / Automatic, ... / RestoreTabs, Home).
        HiddenBox.ItemsSource = new[] { $"Same as File Explorer ({(ExplorerSettings.ShowHidden ? "shown" : "hidden")})", "Show", "Hide" };
        ExtensionsBox.ItemsSource = new[] { $"Same as File Explorer ({(ExplorerSettings.HideKnownExtensions ? "hidden" : "shown")})", "Show", "Hide" };
        StartupBox.ItemsSource = new[] { "Reopen the tabs from last time", "Open Home" };
        ShellBox.ItemsSource = new[] { "PowerShell 7 if installed", "PowerShell 7", "Windows PowerShell" };
        ShellDescription.Text = Tandem.Shell.Terminal.IsPowerShell7Installed
            ? "The toolbar's >_ button. PowerShell 7 is installed."
            : "The toolbar's >_ button. PowerShell 7 isn't installed, so Windows PowerShell opens.";
        LoadValues();
    }

    /// <summary>The user wants to leave the page.</summary>
    public event Action? CloseRequested;

    /// <summary>The user wants to see a folder (in a new tab).</summary>
    public event Action<string>? OpenFolderRequested;

    /// <summary>The user wants the keyboard shortcuts.</summary>
    public event Action? ShortcutsRequested;

    /// <summary>Shows the current values and puts keyboard focus on the page (so Esc works right away).</summary>
    public void FocusPage()
    {
        LoadValues();
        BackButton.Focus(FocusState.Programmatic);
    }

    private void LoadValues()
    {
        _loading = true;
        var s = AppSettingsService.Current;
        HiddenBox.SelectedIndex = (int)s.HiddenFiles;
        ExtensionsBox.SelectedIndex = (int)s.FileExtensions;
        StartupBox.SelectedIndex = (int)s.Startup;
        ShellBox.SelectedIndex = (int)s.Shell;
        ConfirmRecycleSwitch.IsOn = s.ConfirmRecycle;
        _loading = false;
    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettingsService.Store.Update(s =>
        {
            s.HiddenFiles = (ExplorerOverride)Math.Max(0, HiddenBox.SelectedIndex);
            s.FileExtensions = (ExplorerOverride)Math.Max(0, ExtensionsBox.SelectedIndex);
            s.Startup = (StartupMode)Math.Max(0, StartupBox.SelectedIndex);
            s.Shell = (ShellChoice)Math.Max(0, ShellBox.SelectedIndex);
            s.ConfirmRecycle = ConfirmRecycleSwitch.IsOn;
        });
    }

    private void OnBackClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnShortcutsClick(object sender, RoutedEventArgs e) => ShortcutsRequested?.Invoke();

    private void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (NetworkDrives.ShowConnectDialog(WindowHandle.Value)) DriveService.Instance.Refresh();
    }

    private void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        if (NetworkDrives.ShowDisconnectDialog(WindowHandle.Value)) DriveService.Instance.Refresh();
    }

    private void OnResetSidebarClick(object sender, RoutedEventArgs e) =>
        AppSettingsService.Store.Update(s =>
        {
            s.DriveOrder.Clear();
            s.CustomNames.Clear();
        });

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        OpenFolderRequested?.Invoke(AppPaths.DataDirectory);
    }
}
