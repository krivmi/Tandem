using Microsoft.Win32;

namespace Tandem.Shell.Files;

/// <summary>
/// Reads the user's File Explorer view settings, so Tandem shows the same files by default.
/// (A Tandem-specific toggle comes with the settings page in M6.)
/// </summary>
public static class ExplorerSettings
{
    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    /// <summary>"Show hidden files, folders and drives".</summary>
    public static bool ShowHidden => ReadDword("Hidden", 2) == 1;

    /// <summary>"Hide protected operating system files" turned off.</summary>
    public static bool ShowProtectedSystemFiles => ReadDword("ShowSuperHidden", 0) == 1;

    /// <summary>"Hide extensions for known file types".</summary>
    public static bool HideKnownExtensions => ReadDword("HideFileExt", 1) == 1;

    private static int ReadDword(string name, int fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AdvancedKey);
            return key?.GetValue(name) is int value ? value : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
