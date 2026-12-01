using System.Globalization;

namespace Tandem.Core.Files;

/// <summary>
/// Explorer's "type to jump": typing letters quickly selects the next item whose name starts with
/// them ("rep" → "Report.docx"); typing the same letter again cycles through the items starting
/// with it; a pause starts a new search.
/// </summary>
public sealed class TypeAhead
{
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private static readonly CompareInfo Culture = CultureInfo.CurrentCulture.CompareInfo;

    private string _typed = "";
    private long _lastMs = long.MinValue / 2;

    /// <summary>Whether a search is in progress (then a space is part of the name, not a command).</summary>
    public bool IsActive(long nowMs) => _typed.Length > 0 && nowMs - _lastMs <= Pause.TotalMilliseconds;

    /// <summary>
    /// Adds a typed character and returns the index to select, or -1 if nothing matches.
    /// <paramref name="current"/> is the focused item (-1 if none).
    /// </summary>
    public int Type(char c, long nowMs, int count, Func<int, string> nameAt, int current)
    {
        if (!IsActive(nowMs)) _typed = "";
        _lastMs = nowMs;
        _typed += c;
        if (count == 0) return -1;

        // "r", "rr", "rrr": move on to the next item starting with "r" each time.
        // "re": keep the current item if it still matches, otherwise the next one that does.
        var cycling = _typed.All(ch => char.ToLowerInvariant(ch) == char.ToLowerInvariant(_typed[0]));
        var term = cycling ? _typed[..1] : _typed;
        var start = cycling ? current + 1 : Math.Max(current, 0);

        for (var i = 0; i < count; i++)
        {
            var index = (start + i) % count;
            if (index < 0) index += count;
            if (Culture.IsPrefix(nameAt(index), term, CompareOptions.IgnoreCase)) return index;
        }
        return -1;
    }

    public void Reset() => _typed = "";
}
