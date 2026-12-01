using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core;
using Tandem.Services;
using Tandem.Shell.Drives;

namespace Tandem.Views;

/// <summary>The Settings page (title bar gear): network drives and information; more settings will join it.</summary>
public sealed partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        var version = typeof(SettingsView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+'); // drop the build metadata (commit hash)
        VersionText.Text = $"Tandem {(plus > 0 ? version[..plus] : version)}";
        DataFolderText.Text = AppPaths.DataDirectory;
    }

    /// <summary>The user wants to leave the page.</summary>
    public event Action? CloseRequested;

    /// <summary>The user wants to see a folder (in a new tab).</summary>
    public event Action<string>? OpenFolderRequested;

    /// <summary>Puts keyboard focus on the page (so Esc works right away).</summary>
    public void FocusPage() => BackButton.Focus(FocusState.Programmatic);

    private void OnBackClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (NetworkDrives.ShowConnectDialog(WindowHandle.Value)) DriveService.Instance.Refresh();
    }

    private void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        if (NetworkDrives.ShowDisconnectDialog(WindowHandle.Value)) DriveService.Instance.Refresh();
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        OpenFolderRequested?.Invoke(AppPaths.DataDirectory);
    }
}
