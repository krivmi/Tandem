using Tandem.Core.Diagnostics;
using Tandem.Shell.Interop;

namespace Tandem.Shell.Files;

/// <summary>Windows shortcuts (.lnk): where they point, so shortcuts to folders open inside Tandem.</summary>
public static unsafe class Shortcuts
{
    private const uint STGM_READ = 0;

    /// <summary>The shortcut's target path, or null if it has none (e.g. points to a virtual item) or can't be read. Run on an STA thread.</summary>
    public static string? GetTarget(string lnkPath)
    {
        try
        {
            var link = ShellCom.CreateShellLink();
            fixed (char* path = lnkPath) ((IPersistFile)link).Load(path, STGM_READ);

            var buffer = new char[32768];
            fixed (char* target = buffer) link.GetPath(target, buffer.Length, 0, 0);
            var result = new string(buffer, 0, Array.IndexOf(buffer, '\0'));
            return result.Length > 0 ? result : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"Can't read shortcut {lnkPath}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Creates a shortcut (used by tests; "Create shortcut" can come later).</summary>
    public static void Create(string lnkPath, string target)
    {
        var link = ShellCom.CreateShellLink();
        fixed (char* t = target) link.SetPath(t);
        fixed (char* path = lnkPath) ((IPersistFile)link).Save(path, true);
    }
}
