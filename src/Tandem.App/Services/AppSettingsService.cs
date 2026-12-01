using Tandem.Core;
using Tandem.Core.Session;
using Tandem.Shell.Files;

namespace Tandem.Services;

/// <summary>The app-wide settings (settings.json). Change them on the UI thread with <see cref="SettingsStore.Update"/>.</summary>
public static class AppSettingsService
{
    public static SettingsStore Store { get; } = new(AppPaths.SettingsFile);

    public static AppSettings Current => Store.Current;

    /// <summary>Whether hidden files are listed: Tandem's own choice, or Explorer's setting.</summary>
    public static bool ShowHidden => Current.HiddenFiles switch
    {
        ExplorerOverride.Show => true,
        ExplorerOverride.Hide => false,
        _ => ExplorerSettings.ShowHidden,
    };

    /// <summary>Whether known extensions (".txt") are hidden: Tandem's own choice, or Explorer's setting.</summary>
    public static bool HideKnownExtensions => Current.FileExtensions switch
    {
        ExplorerOverride.Show => false,
        ExplorerOverride.Hide => true,
        _ => ExplorerSettings.HideKnownExtensions,
    };

    /// <summary>What to list in folders (protected system files always follow Explorer).</summary>
    public static ReadOptions ReadOptions() => new(ShowHidden, ExplorerSettings.ShowProtectedSystemFiles);
}
