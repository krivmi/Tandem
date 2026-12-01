using Tandem.Core.Paths;

namespace Tandem.Core.Navigation;

/// <summary>Special, non-file-system locations and helpers for comparing locations.</summary>
public static class Locations
{
    public const string Home = "tandem:home";

    public static bool IsHome(string location) => string.Equals(location, Home, StringComparison.OrdinalIgnoreCase);

    /// <summary>Case-insensitive, ignores trailing separators: "C:\Temp\" equals "c:\temp".</summary>
    public static bool AreSame(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// If <paramref name="child"/> is inside <paramref name="parent"/>, returns the name of the
    /// first folder below parent on the way to child ("C:\a" + "C:\a\b\c" → "b"). Used to
    /// re-select the folder you came from after going up or back.
    /// </summary>
    public static string? ChildOnPath(string parent, string child)
    {
        if (IsHome(parent) || IsHome(child)) return null;
        var p = PathSegments.Split(parent);
        var c = PathSegments.Split(child);
        if (p.Count == 0 || c.Count <= p.Count) return null;
        return AreSame(p[^1].FullPath, c[p.Count - 1].FullPath) ? c[p.Count].Name : null;
    }

    private static string Key(string location) =>
        IsHome(location) ? Home : PathSegments.Normalize(location).TrimEnd('\\');
}
