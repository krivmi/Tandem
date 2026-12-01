using Tandem.Core.Files;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class FileNamesTests
{
    [TestMethod]
    [DataRow("report.docx")]
    [DataRow("My folder")]
    [DataRow(".gitignore")]
    [DataRow("console.log")]  // "con" is reserved only as the whole stem
    public void Validate_AcceptsValidNames(string name) => Assert.IsNull(FileNames.Validate(name));

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("a/b")]
    [DataRow("what?")]
    [DataRow("trailing.")]
    [DataRow("trailing ")]
    [DataRow("NUL")]
    [DataRow("com1.txt")]
    [DataRow("con.txt.bak")]  // reserved stem, whatever the extensions
    [DataRow("..")]
    public void Validate_RejectsInvalidNames(string name) => Assert.IsNotNull(FileNames.Validate(name));

    [TestMethod]
    public void Unique_AddsNumberWhenTaken()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\x\New folder", @"C:\x\New folder (2)" };
        Assert.AreEqual("New folder (3)", FileNames.Unique(@"C:\x", "New folder", taken.Contains));
        Assert.AreEqual("Other", FileNames.Unique(@"C:\x", "Other", taken.Contains));
    }

    [TestMethod]
    [DataRow("report.final.docx", false, 12)]
    [DataRow("Makefile", false, 8)]
    [DataRow(".gitignore", false, 10)]
    [DataRow("my.folder", true, 9)]
    public void StemLength_SelectsNameWithoutExtension(string name, bool isDirectory, int expected) =>
        Assert.AreEqual(expected, FileNames.StemLength(name, isDirectory));
}
