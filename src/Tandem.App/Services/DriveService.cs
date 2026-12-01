using System.Collections.ObjectModel;
using Tandem.Models;
using Tandem.Shell.Drives;

namespace Tandem.Services;

/// <summary>The current drives, shared by the sidebar and the Home page. UI thread only.</summary>
public sealed class DriveService
{
    public static DriveService Instance { get; } = new();

    public ObservableCollection<DriveItem> Drives { get; } = [];

    public event Action? DrivesChanged;

    /// <summary>Re-reads the drive letters (cheap), then loads labels and free space in the background.</summary>
    public void Refresh()
    {
        var current = DriveList.GetDrives();
        var changed = current.Count != Drives.Count
            || current.Where((d, i) => d != Drives[i].Entry).Any();

        if (changed)
        {
            Drives.Clear();
            foreach (var d in current) Drives.Add(new DriveItem(d));
            DrivesChanged?.Invoke();
        }

        foreach (var drive in Drives)
            _ = drive.LoadDetailsAsync();
    }

    /// <summary>The drive that contains <paramref name="path"/>, if it is a lettered drive.</summary>
    public DriveItem? Find(string path) =>
        Drives.FirstOrDefault(d => path.StartsWith(d.Root[..2], StringComparison.OrdinalIgnoreCase));
}
