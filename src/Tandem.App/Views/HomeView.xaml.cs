using Microsoft.UI.Xaml.Controls;
using Tandem.Models;
using Tandem.Services;

namespace Tandem.Views;

/// <summary>Start page: drives with usage bars. Pinned and recent items come in M5.</summary>
public sealed partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        DriveGrid.ItemsSource = DriveService.Instance.Drives;
    }

    public event Action<string>? LocationInvoked;

    private void OnDriveClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DriveItem drive) LocationInvoked?.Invoke(drive.Root);
    }
}
