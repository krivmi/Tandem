using Tandem.Core.Navigation;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class NavigationTests
{
    [TestMethod]
    public void BackAndForward_WorkLikeABrowser()
    {
        var h = new NavigationHistory(Locations.Home);
        h.Navigate(@"C:\");
        h.Navigate(@"C:\Users");

        Assert.AreEqual(@"C:\", h.GoBack());
        Assert.AreEqual(Locations.Home, h.GoBack());
        Assert.IsFalse(h.CanGoBack);
        Assert.AreEqual(@"C:\", h.GoForward());
        Assert.IsTrue(h.CanGoForward);

        h.Navigate(@"D:\"); // a new branch drops the forward list
        Assert.IsFalse(h.CanGoForward);
        Assert.AreEqual(@"C:\", h.PeekBack());
    }

    [TestMethod]
    public void Navigate_ToSameLocation_DoesNotAddHistory()
    {
        var h = new NavigationHistory(@"C:\Temp");
        h.Navigate(@"c:\temp\");
        Assert.IsFalse(h.CanGoBack);
    }

    [TestMethod]
    public void GoBack_WhenEmpty_Throws()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => new NavigationHistory(Locations.Home).GoBack());
    }

    [TestMethod]
    public void History_IsCapped()
    {
        var h = new NavigationHistory(@"C:\0");
        for (var i = 1; i <= 150; i++) h.Navigate($@"C:\{i}");
        Assert.HasCount(100, h.BackEntries);
    }

    [TestMethod]
    public void AreSame_IgnoresCaseAndTrailingSeparator()
    {
        Assert.IsTrue(Locations.AreSame(@"C:\Temp\", @"c:\temp"));
        Assert.IsTrue(Locations.AreSame(Locations.Home, "TANDEM:HOME"));
        Assert.IsFalse(Locations.AreSame(@"C:\Temp", @"C:\Temp2"));
    }

    [TestMethod]
    public void ChildOnPath_FindsFolderToReselect()
    {
        Assert.AreEqual("Users", Locations.ChildOnPath(@"C:\", @"C:\Users\Me\Docs"));
        Assert.AreEqual("Me", Locations.ChildOnPath(@"C:\Users", @"C:\Users\Me"));
        Assert.IsNull(Locations.ChildOnPath(@"C:\Users", @"D:\Users\Me"));
        Assert.IsNull(Locations.ChildOnPath(@"C:\Users\Me", @"C:\Users"));
        Assert.IsNull(Locations.ChildOnPath(Locations.Home, @"C:\Users"));
    }
}
