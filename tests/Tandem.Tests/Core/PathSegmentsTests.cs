using Tandem.Core.Paths;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class PathSegmentsTests
{
    [TestMethod]
    public void Split_LocalPath_ReturnsDriveThenEachFolder()
    {
        var s = PathSegments.Split(@"C:\Users\Me\Documents");

        CollectionAssert.AreEqual(
            new[] { "C:", "Users", "Me", "Documents" },
            s.Select(x => x.Name).ToArray());
        CollectionAssert.AreEqual(
            new[] { @"C:\", @"C:\Users", @"C:\Users\Me", @"C:\Users\Me\Documents" },
            s.Select(x => x.FullPath).ToArray());
    }

    [TestMethod]
    public void Split_DriveRoot_ReturnsSingleSegment()
    {
        var s = PathSegments.Split(@"d:\");
        Assert.HasCount(1, s);
        Assert.AreEqual(new PathSegment("D:", @"D:\"), s[0]);
    }

    [TestMethod]
    public void Split_BareDriveLetter_IsTreatedAsRoot()
    {
        Assert.AreEqual(@"D:\", PathSegments.Split("D:").Single().FullPath);
    }

    [TestMethod]
    public void Split_TrailingAndDoubleSeparators_AreIgnored()
    {
        var s = PathSegments.Split(@"C:\Temp\\Logs\");
        CollectionAssert.AreEqual(new[] { "C:", "Temp", "Logs" }, s.Select(x => x.Name).ToArray());
        Assert.AreEqual(@"C:\Temp\Logs", s[^1].FullPath);
    }

    [TestMethod]
    public void Split_ForwardSlashes_AreNormalized()
    {
        Assert.AreEqual(@"C:\a\b", PathSegments.Split("C:/a/b")[^1].FullPath);
    }

    [TestMethod]
    public void Split_UncPath_UsesServerAndShareAsRoot()
    {
        var s = PathSegments.Split(@"\\nas\media\Movies");

        Assert.HasCount(2, s);
        Assert.AreEqual(new PathSegment(@"\\nas\media", @"\\nas\media\"), s[0]);
        Assert.AreEqual(new PathSegment("Movies", @"\\nas\media\Movies"), s[1]);
    }

    [TestMethod]
    public void Split_ServerOnly_ReturnsServer()
    {
        Assert.AreEqual(@"\\nas", PathSegments.Split(@"\\nas").Single().FullPath);
    }

    [TestMethod]
    public void Normalize_RemovesLongPathPrefixes()
    {
        Assert.AreEqual(@"C:\very\long", PathSegments.Normalize(@"\\?\C:\very\long"));
        Assert.AreEqual(@"\\nas\share\x", PathSegments.Normalize(@"\\?\UNC\nas\share\x"));
    }

    [TestMethod]
    public void Split_Empty_ReturnsNothing()
    {
        Assert.IsEmpty(PathSegments.Split("   "));
    }

    [TestMethod]
    public void GetParent_ReturnsParentOrNullAtRoot()
    {
        Assert.AreEqual(@"C:\Users", PathSegments.GetParent(@"C:\Users\Me"));
        Assert.AreEqual(@"C:\", PathSegments.GetParent(@"C:\Users"));
        Assert.IsNull(PathSegments.GetParent(@"C:\"));
        Assert.AreEqual(@"\\nas\share\", PathSegments.GetParent(@"\\nas\share\dir"));
        Assert.IsNull(PathSegments.GetParent(@"\\nas\share"));
    }
}
