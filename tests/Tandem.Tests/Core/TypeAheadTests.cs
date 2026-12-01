using Tandem.Core.Files;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class TypeAheadTests
{
    private static readonly string[] Names = ["alpha", "beta", "big.txt", "file2.txt", "file10.txt", "Report.docx", "résumé.pdf"];

    private static int Type(TypeAhead t, string text, long at, int current)
    {
        var index = current;
        foreach (var c in text) index = t.Type(c, at, Names.Length, i => Names[i], index);
        return index;
    }

    [TestMethod]
    public void FirstLetterJumpsToTheFirstMatch() =>
        Assert.AreEqual(1, Type(new TypeAhead(), "b", 0, current: 0));

    [TestMethod]
    public void SameLetterAgainCyclesAndWraps()
    {
        var t = new TypeAhead();
        Assert.AreEqual(1, t.Type('b', 0, Names.Length, i => Names[i], 0));
        Assert.AreEqual(2, t.Type('b', 100, Names.Length, i => Names[i], 1));
        Assert.AreEqual(1, t.Type('b', 200, Names.Length, i => Names[i], 2)); // wraps around
    }

    [TestMethod]
    public void TypingQuicklyMatchesAPrefix() =>
        Assert.AreEqual(2, Type(new TypeAhead(), "bi", 0, current: 0));

    [TestMethod]
    public void CaseDoesNotMatter() =>
        Assert.AreEqual(5, Type(new TypeAhead(), "REP", 0, current: 0));

    [TestMethod]
    public void APauseStartsANewSearch()
    {
        var t = new TypeAhead();
        Assert.AreEqual(3, t.Type('f', 0, Names.Length, i => Names[i], 0));
        // More than a second later "a" is a new search, not "fa".
        Assert.AreEqual(0, t.Type('a', 1500, Names.Length, i => Names[i], 3));
    }

    [TestMethod]
    public void NoMatchReturnsMinusOne() =>
        Assert.AreEqual(-1, Type(new TypeAhead(), "z", 0, current: 0));

    [TestMethod]
    public void SpaceOnlyCountsDuringASearch()
    {
        var t = new TypeAhead();
        Assert.IsFalse(t.IsActive(0));
        t.Type('f', 0, Names.Length, i => Names[i], -1);
        Assert.IsTrue(t.IsActive(500));
        Assert.IsFalse(t.IsActive(1500));
    }

    [TestMethod]
    public void AccentedNamesMatch() =>
        Assert.AreEqual(6, Type(new TypeAhead(), "ré", 0, current: 0));
}
