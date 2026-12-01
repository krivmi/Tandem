using Tandem.Core.Files;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class FileEntryComparerTests
{
    private static FileEntry File(string name, long size = 0, int day = 1, string type = "") =>
        new() { Name = name, FullPath = @"C:\x\" + name, Size = size, LastWriteTimeUtc = new DateTime(2026, 1, day), TypeName = type };

    private static FileEntry Dir(string name, int day = 1) =>
        new() { Name = name, FullPath = @"C:\x\" + name, IsDirectory = true, LastWriteTimeUtc = new DateTime(2026, 1, day) };

    private static string[] Sorted(SortOrder order, params FileEntry[] items) =>
        items.Order(new FileEntryComparer(order)).Select(e => e.Name).ToArray();

    [TestMethod]
    public void Name_IsNaturalAndCaseInsensitive()
    {
        var result = Sorted(SortOrder.Default, File("file10.txt"), File("File2.txt"), File("file1.txt"), File("apple.txt"));
        CollectionAssert.AreEqual(new[] { "apple.txt", "file1.txt", "File2.txt", "file10.txt" }, result);
    }

    [TestMethod]
    public void FoldersComeFirst_EvenWhenDescending()
    {
        var result = Sorted(new SortOrder(SortColumn.Name, Descending: true), File("a.txt"), Dir("zeta"), Dir("alpha"), File("b.txt"));
        CollectionAssert.AreEqual(new[] { "zeta", "alpha", "b.txt", "a.txt" }, result);
    }

    [TestMethod]
    public void Size_SortsBySizeThenName()
    {
        var result = Sorted(new SortOrder(SortColumn.Size, false), File("big", 900), File("b-small", 10), File("a-small", 10));
        CollectionAssert.AreEqual(new[] { "a-small", "b-small", "big" }, result);
    }

    [TestMethod]
    public void Ties_StayInNameOrder_EvenWhenDescending()
    {
        var result = Sorted(new SortOrder(SortColumn.Size, Descending: true), Dir("beta"), Dir("alpha"), File("z", 5), File("b", 5), File("big", 50));
        CollectionAssert.AreEqual(new[] { "alpha", "beta", "big", "b", "z" }, result);
    }

    [TestMethod]
    public void Date_SortsByLastWrite()
    {
        var result = Sorted(new SortOrder(SortColumn.DateModified, true), File("old", day: 1), File("new", day: 20), File("mid", day: 10));
        CollectionAssert.AreEqual(new[] { "new", "mid", "old" }, result);
    }

    [TestMethod]
    public void Type_SortsByTypeName()
    {
        var result = Sorted(new SortOrder(SortColumn.Type, false), File("z.txt", type: "Text Document"), File("a.png", type: "PNG File"));
        CollectionAssert.AreEqual(new[] { "a.png", "z.txt" }, result);
    }

    [TestMethod]
    public void Toggle_FlipsSameColumn_AndPicksSensibleDefaultForNewColumn()
    {
        var order = SortOrder.Default;
        Assert.AreEqual(new SortOrder(SortColumn.Name, true), order.Toggle(SortColumn.Name));
        Assert.AreEqual(new SortOrder(SortColumn.Size, true), order.Toggle(SortColumn.Size));
        Assert.AreEqual(new SortOrder(SortColumn.Type, false), order.Toggle(SortColumn.Type));
    }

    [TestMethod]
    public void FastKeySort_MatchesDirectCultureComparison()
    {
        string[] samples = ["Ärger", "apple", "Apple", "Zebra", "file-2", "file_2", "file 2", "file10", "FILE9", "émile", "Emil", "x.TXT", "x.txt", "a1b2", "a1b10", "123", "45", "_x", "~y"];
        var names = Enumerable.Range(0, 3000).Select(i => samples[i % samples.Length] + (i % 7 == 0 ? $" ({i})" : $"{i % 13}")).ToList();
        var entries = names.Select(n => File(n)).ToList();

        FileEntryComparer.Sort(entries, SortOrder.Default); // parallel key path (> 2,000 entries)

        // Every neighbour must be in order by the direct culture comparison. (Names equal
        // ignoring case may come in either order; a real folder can't contain both anyway.)
        for (var i = 1; i < entries.Count; i++)
        {
            Assert.IsLessThanOrEqualTo(0, FileEntryComparer.CompareNames(entries[i - 1].Name, entries[i].Name),
                $"'{entries[i - 1].Name}' sorted before '{entries[i].Name}'");
        }
    }

    [TestMethod]
    public void Extension_IsLowerCaseAndEmptyForFolders()
    {
        Assert.AreEqual(".txt", File("Notes.TXT").Extension);
        Assert.AreEqual("", Dir("my.folder").Extension);
        Assert.AreEqual("", File("Makefile").Extension);
    }
}
