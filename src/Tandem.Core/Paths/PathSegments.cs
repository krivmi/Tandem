namespace Tandem.Core.Paths;

/// <summary>One clickable part of a breadcrumb, e.g. "Users" → "C:\Users".</summary>
public readonly record struct PathSegment(string Name, string FullPath);

/// <summary>Splits file-system paths into breadcrumb segments and normalizes them.</summary>
public static class PathSegments
{
    private const string LongPrefix = @"\\?\";
    private const string LongUncPrefix = @"\\?\UNC\";

    /// <summary>
    /// Removes the long-path prefix (<c>\\?\</c>) and turns forward slashes into backslashes,
    /// so the path can be shown to the user and compared.
    /// </summary>
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = path.Trim().Replace('/', '\\');

        if (p.StartsWith(LongUncPrefix, StringComparison.OrdinalIgnoreCase))
            p = @"\\" + p[LongUncPrefix.Length..];
        else if (p.StartsWith(LongPrefix, StringComparison.Ordinal))
            p = p[LongPrefix.Length..];

        // "C:" means the current directory on C: in Win32, which is never what a user wants.
        if (p.Length == 2 && p[1] == ':')
            p += '\\';

        return p;
    }

    /// <summary>
    /// Splits a path into breadcrumb segments.
    /// <c>C:\Users\Me</c> → [C: → C:\] [Users → C:\Users] [Me → C:\Users\Me].
    /// <c>\\nas\share\dir</c> → [\\nas\share → \\nas\share\] [dir → \\nas\share\dir].
    /// </summary>
    public static IReadOnlyList<PathSegment> Split(string path)
    {
        var p = Normalize(path);
        if (p.Length == 0)
            return [];

        var result = new List<PathSegment>();
        string root;
        int rest;

        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // UNC root is "\\server\share".
            var parts = p[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                return [];
            if (parts.Length == 1)
                return [new PathSegment(@"\\" + parts[0], @"\\" + parts[0])];

            root = $@"\\{parts[0]}\{parts[1]}";
            result.Add(new PathSegment(root, root + '\\'));
            rest = root.Length;
        }
        else if (p.Length >= 2 && p[1] == ':')
        {
            root = char.ToUpperInvariant(p[0]) + ":";
            result.Add(new PathSegment(root, root + '\\'));
            rest = 2;
        }
        else
        {
            // Relative or unknown form: show it as a single segment.
            return [new PathSegment(p, p)];
        }

        var current = result[0].FullPath.TrimEnd('\\');
        foreach (var part in p[rest..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current + '\\' + part;
            result.Add(new PathSegment(part, current));
        }

        return result;
    }

    /// <summary>The parent folder, or null at a drive or share root.</summary>
    public static string? GetParent(string path)
    {
        var segments = Split(path);
        return segments.Count >= 2 ? segments[^2].FullPath : null;
    }
}
