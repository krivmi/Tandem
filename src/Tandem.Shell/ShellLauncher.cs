using System.ComponentModel;
using System.Diagnostics;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell;

/// <summary>Opens files with their default app, exactly like double-clicking in Explorer.</summary>
public static class ShellLauncher
{
    private const int ErrorNoAssociation = 1155;
    private const int ErrorCancelled = 1223;

    /// <summary>
    /// Opens the file. Runs off the UI thread because some apps block ShellExecute for a while.
    /// Files without an associated app get the "How do you want to open this file?" dialog.
    /// Returns an error message to show the user, or null on success.
    /// </summary>
    public static Task<string?> OpenAsync(string path) => Task.Run(() =>
    {
        try
        {
            Start(path, verb: null);
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorNoAssociation)
        {
            try
            {
                Start(path, verb: "openas");
                return null;
            }
            catch (Win32Exception inner)
            {
                return Describe(inner, path);
            }
        }
        catch (Win32Exception ex)
        {
            return Describe(ex, path);
        }
    });

    /// <summary>
    /// Opens File Explorer at a folder (or This PC for null), selecting <paramref name="select"/> if given.
    /// Returns an error message, or null.
    /// </summary>
    public static string? OpenInExplorer(string? folder, string? select)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            if (select is not null) psi.Arguments = $"/select,\"{select}\"";
            else if (folder is not null) psi.Arguments = $"\"{folder}\"";
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Win32Exception ex)
        {
            Log.Warn($"Could not start File Explorer: {ex.Message}");
            return $"Couldn't open File Explorer: {ex.Message}";
        }
    }

    private static void Start(string path, string? verb)
    {
        var psi = new ProcessStartInfo(path)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(path) ?? "",
        };
        if (verb is not null) psi.Verb = verb;
        Process.Start(psi)?.Dispose();
    }

    private static string? Describe(Win32Exception ex, string path)
    {
        if (ex.NativeErrorCode == ErrorCancelled) return null; // user cancelled a UAC prompt or dialog
        Log.Warn($"Could not open {path}: {ex.Message} ({ex.NativeErrorCode})");
        return $"Couldn't open \"{Path.GetFileName(path)}\": {ex.Message}";
    }
}
