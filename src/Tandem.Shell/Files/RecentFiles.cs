using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Files;

public sealed record RecentFile(string Path, DateTime LastUsedUtc);

/// <summary>
/// Recently used files, from Windows' own list (%APPDATA%\Microsoft\Windows\Recent): files
/// opened in Tandem, Explorer or any app that reports them, like Explorer's Quick access.
/// </summary>
public static class RecentFiles
{
    /// <summary>The newest files that still exist, newest first. Resolves shortcuts: run on an STA thread.</summary>
    public static List<RecentFile> Read(int max)
    {
        var result = new List<RecentFile>();
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            if (!Directory.Exists(folder)) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Each use rewrites the shortcut, so its date is when the file was last used.
            foreach (var link in new DirectoryInfo(folder).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc).Take(max * 4))
            {
                string? target;
                try { target = Shortcuts.GetTarget(link.FullName); }
                catch (Exception) { continue; }

                // Folders are listed too; Home shows them as pins instead.
                if (string.IsNullOrEmpty(target) || !File.Exists(target) || !seen.Add(target)) continue;
                result.Add(new RecentFile(target, link.LastWriteTimeUtc));
                if (result.Count == max) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read recent files: {ex.Message}");
        }
        return result;
    }
}
