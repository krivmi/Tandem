using Tandem.Core.Files;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class NameFilterTests
{
    [TestMethod]
    [DataRow("Report.docx", "port", true)]
    [DataRow("Report.docx", "REP", true)]
    [DataRow("Report.docx", "pdf", false)]
    [DataRow("Report.docx", "", true)]
    [DataRow("Report.docx", "*.docx", true)]
    [DataRow("Report.docx", "*.pdf", false)]
    [DataRow("Report.docx", "Rep*", true)]
    [DataRow("Report.docx", "R?port.*", true)]
    [DataRow("Report.docx", "rep", true)]
    [DataRow("Résumé.pdf", "résumé", true)]
    [DataRow("file10.txt", "file1?.txt", true)]
    [DataRow("file2.txt", "file1?.txt", false)]
    public void Matches(string name, string filter, bool expected) =>
        Assert.AreEqual(expected, NameFilter.Matches(name, filter));
}
