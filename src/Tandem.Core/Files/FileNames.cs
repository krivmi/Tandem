namespace Tandem.Core.Files;

/// <summary>Rules for names the user types (rename, new folder).</summary>
public static class FileNames
{
    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Returns null if <paramref name="name"/> is a valid file or folder name, otherwise why not.</summary>
    public static string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name can't be empty.";
        if (name.IndexOfAny(Invalid) >= 0 || name.Any(c => c < 32))
            return "A name can't contain any of these characters: \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "A name can't end with a dot or a space.";
        if (name is "." or "..") return "That name is reserved.";
        var stem = name.Split('.')[0].TrimEnd();
        if (Reserved.Contains(stem)) return $"\"{stem}\" is a reserved name in Windows.";
        if (name.Length > 255) return "The name is too long.";
        return null;
    }

    /// <summary>"New folder", or "New folder (2)", "(3)"… when taken. <paramref name="exists"/> checks a full path.</summary>
    public static string Unique(string folder, string baseName, Func<string, bool> exists)
    {
        if (!exists(Path.Combine(folder, baseName))) return baseName;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!exists(Path.Combine(folder, candidate))) return candidate;
        }
    }

    /// <summary>
    /// The part of a file name to pre-select when renaming: everything before the extension
    /// ("report.final.docx" → "report.final"); the whole name for folders and dot-files.
    /// </summary>
    public static int StemLength(string name, bool isDirectory)
    {
        if (isDirectory) return name.Length;
        var dot = name.LastIndexOf('.');
        return dot > 0 ? dot : name.Length;
    }
}
