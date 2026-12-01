using System.Globalization;
using System.IO.Enumeration;

namespace Tandem.Core.Files;

/// <summary>
/// The filter box's matching: plain text matches anywhere in the name ("port" finds
/// "Report.docx"), ignoring case; with * or ? it's a wildcard pattern on the whole name ("*.pdf").
/// </summary>
public static class NameFilter
{
    private static readonly CompareInfo Culture = CultureInfo.CurrentCulture.CompareInfo;

    public static bool Matches(string name, string filter)
    {
        if (string.IsNullOrEmpty(filter)) return true;
        return filter.AsSpan().IndexOfAny('*', '?') >= 0
            ? FileSystemName.MatchesSimpleExpression(filter, name, ignoreCase: true)
            : Culture.IndexOf(name, filter, CompareOptions.IgnoreCase) >= 0;
    }
}
