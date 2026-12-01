using System.ComponentModel;
using System.Diagnostics;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell;

/// <summary>Opens PowerShell in a folder: PowerShell 7 (pwsh) when installed, otherwise Windows PowerShell.</summary>
public static class Terminal
{
    /// <summary>Returns an error message to show, or null on success.</summary>
    public static string? OpenPowerShell(string folder)
    {
        var exe = FindPwsh() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        try
        {
            // A console app started through ShellExecute gets its own window (or a Windows Terminal
            // tab when that is the default terminal), starting in the working directory.
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = folder,
            };
            psi.ArgumentList.Add("-NoLogo");
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn($"Could not start PowerShell in {folder}: {ex.Message}");
            return $"Couldn't open PowerShell: {ex.Message}";
        }
    }

    private static string? FindPwsh()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, "pwsh.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // a malformed PATH entry
            }
        }
        var programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe");
        return File.Exists(programFiles) ? programFiles : null;
    }
}
