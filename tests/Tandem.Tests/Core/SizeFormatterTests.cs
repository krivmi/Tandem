using System.Globalization;
using Tandem.Core.Formatting;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class SizeFormatterTests
{
    private static string F(long bytes) => SizeFormatter.Format(bytes, CultureInfo.InvariantCulture);

    [TestMethod]
    [DataRow(0L, "0 bytes")]
    [DataRow(1L, "1 byte")]
    [DataRow(1023L, "1023 bytes")]
    [DataRow(1024L, "1.00 KB")]
    [DataRow(1536L, "1.50 KB")]
    [DataRow(12_700L, "12.4 KB")]
    [DataRow(1_048_575L, "0.99 MB")]
    [DataRow(1_023_999L, "999 KB")]
    [DataRow(1_048_576L, "1.00 MB")]
    [DataRow(4_404_019L, "4.19 MB")]
    [DataRow(1_099_511_627_776L, "1.00 TB")]
    public void Format_UsesThreeSignificantDigits(long bytes, string expected) =>
        Assert.AreEqual(expected, F(bytes));

    [TestMethod]
    public void Format_NeverRoundsUpIntoTheNextUnit()
    {
        // 1023.99 KB must not be rounded up to "1.00 MB" (or shown as a 4-digit "1024 KB").
        Assert.AreEqual("0.99 MB", F(1_048_570));
        Assert.AreEqual("9.99 KB", F(10_239));
    }

    [TestMethod]
    public void Format_Negative_IsZero() => Assert.AreEqual("0 bytes", F(-5));
}
