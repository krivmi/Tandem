using Tandem.Core;
using Tandem.Core.Session;

namespace Tandem.Services;

/// <summary>The app-wide settings (settings.json). Change them on the UI thread with <see cref="SettingsStore.Update"/>.</summary>
public static class AppSettingsService
{
    public static SettingsStore Store { get; } = new(AppPaths.SettingsFile);

    public static AppSettings Current => Store.Current;
}
