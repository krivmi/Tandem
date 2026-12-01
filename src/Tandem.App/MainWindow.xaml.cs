using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Diagnostics;
using Tandem.Shell.Drives;
using Windows.Graphics;

namespace Tandem;

public sealed partial class MainWindow : Window
{
    public List<DriveItem> Drives { get; } = DriveList.GetDrives().Select(d => new DriveItem(d)).ToList();

    public MainWindow()
    {
        InitializeComponent();
        DriveItems.ItemsSource = Drives;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets\\Tandem.ico");

        SizeAndCenter();
        Root.Loaded += (_, _) => CompositionTarget.Rendering += OnFirstFrame;
    }

    /// <summary>Opens at 75% x 80% of the screen's work area, centered. Works at any DPI.</summary>
    private void SizeAndCenter()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = (int)(area.Width * 0.75);
        var height = (int)(area.Height * 0.8);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width,
            height));
    }

    /// <summary>Measures the time from process start to the first rendered frame.</summary>
    private void OnFirstFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        var elapsed = DateTime.Now - Process.GetCurrentProcess().StartTime;
        // A NativeAOT build is a single native exe; a normal build ships a managed Tandem.dll next to it.
        var mode = File.Exists(Path.Combine(AppContext.BaseDirectory, "Tandem.dll")) ? "JIT" : "NativeAOT";
        StatusText.Text = $"Ready in {elapsed.TotalMilliseconds:0} ms ({mode})  ·  {Drives.Count} drives";
        Log.Info($"Startup: first frame after {elapsed.TotalMilliseconds:0} ms ({mode})");
    }
}

/// <summary>Sidebar entry for one drive.</summary>
public sealed partial class DriveItem(DriveEntry entry)
{
    public string Root { get; } = entry.Root;

    public string Label { get; } = entry.Kind switch
    {
        DriveKind.Removable => $"USB drive ({entry.Letter})",
        DriveKind.Network => $"Network drive ({entry.Letter})",
        DriveKind.Optical => $"DVD drive ({entry.Letter})",
        _ => $"Local disk ({entry.Letter})",
    };

    public string Glyph { get; } = entry.Kind switch
    {
        DriveKind.Removable => "", // USB
        DriveKind.Network => "",   // MapDrive
        DriveKind.Optical => "",   // Disc
        _ => "",                   // HardDrive
    };
}
