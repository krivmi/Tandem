namespace Tandem.Core;

/// <summary>Where Tandem keeps its own files (session, logs, later settings and history).</summary>
public static class AppPaths
{
    /// <summary>
    /// %LOCALAPPDATA%\Tandem, or the folder in the TANDEM_DATA_DIR environment variable.
    /// The override gives tests (and a future portable mode) an isolated profile.
    /// </summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static string SessionFile => Path.Combine(DataDirectory, "session.json");

    public static string FolderViewsFile => Path.Combine(DataDirectory, "folder-views.json");

    public static string PinnedFoldersFile => Path.Combine(DataDirectory, "pinned.json");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    private static string ResolveDataDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable("TANDEM_DATA_DIR");
        return !string.IsNullOrWhiteSpace(overridden)
            ? Path.GetFullPath(overridden)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tandem");
    }
}
