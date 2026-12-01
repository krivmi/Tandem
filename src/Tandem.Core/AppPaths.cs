namespace Tandem.Core;

/// <summary>Where Tandem keeps its own files (session, logs, later settings and history).</summary>
public static class AppPaths
{
    /// <summary>
    /// %LOCALAPPDATA%\Tandem; or, for the portable version (a "portable" file next to Tandem.exe),
    /// a "data" folder next to Tandem.exe; or the folder in the TANDEM_DATA_DIR environment
    /// variable (tests use it for an isolated profile).
    /// </summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static string SessionFile => Path.Combine(DataDirectory, "session.json");

    public static string FolderViewsFile => Path.Combine(DataDirectory, "folder-views.json");

    public static string PinnedFoldersFile => Path.Combine(DataDirectory, "pinned.json");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    /// <summary>The portable zip has a file named "portable" next to Tandem.exe: everything stays in that folder.</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable"));

    private static string ResolveDataDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable("TANDEM_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden)) return Path.GetFullPath(overridden);
        if (IsPortable) return Path.Combine(AppContext.BaseDirectory, "data");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tandem");
    }
}
