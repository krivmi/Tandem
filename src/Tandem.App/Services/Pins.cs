using Tandem.Core;
using Tandem.Core.Session;
using Tandem.Shell;

namespace Tandem.Services;

/// <summary>The app-wide pinned folders (sidebar and Home page). Use on the UI thread.</summary>
public static class Pins
{
    private const string FolderGlyph = "";

    /// <summary>Until the user changes something: the standard folders, as before pinning existed.</summary>
    public static PinnedFolderStore Store { get; } = new(AppPaths.PinnedFoldersFile,
        () => KnownFolders.GetAll().Select(k => new PinnedFolder(k.Name, k.Path)));

    /// <summary>The standard folder's icon (Downloads arrow, Music note, ...), or a plain folder.</summary>
    public static string GlyphFor(string path)
    {
        var key = path.TrimEnd('\\');
        foreach (var known in KnownFolders.GetAll())
        {
            if (string.Equals(known.Path.TrimEnd('\\'), key, StringComparison.OrdinalIgnoreCase)) return known.Glyph;
        }
        return FolderGlyph;
    }
}
