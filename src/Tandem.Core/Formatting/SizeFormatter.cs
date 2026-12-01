using System.Globalization;

namespace Tandem.Core.Formatting;

public static class SizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB"];

    /// <summary>
    /// Formats a byte count with three significant digits, like Windows does:
    /// 0 bytes, 999 bytes, 1.00 KB, 12.3 KB, 123 KB, 4.20 MB.
    /// </summary>
    public static string Format(long bytes, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (bytes < 0) bytes = 0;
        if (bytes < 1024)
            return string.Format(culture, "{0} {1}", bytes, bytes == 1 ? "byte" : "bytes");

        double value = bytes;
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        }
        while (value >= 1000 && unit < Units.Length - 1);

        // Truncate (not round) so "1023.9 KB" never shows as "1,024 KB" or "1.00 MB" too early.
        var (shown, digits) = value switch
        {
            < 10 => (Math.Floor(value * 100) / 100, "0.00"),
            < 100 => (Math.Floor(value * 10) / 10, "0.0"),
            _ => (Math.Floor(value), "0"),
        };
        return shown.ToString(digits, culture) + " " + Units[unit];
    }
}
