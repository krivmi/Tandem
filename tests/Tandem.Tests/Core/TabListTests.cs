using Tandem.Core.Navigation;
using Tandem.Core.Tabs;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class TabListTests
{
    private static string[] Locs(TabList list) => list.Tabs.Select(t => t.Location).ToArray();

    [TestMethod]
    public void StartsWithOneActiveTab()
    {
        var list = new TabList(@"C:\");
        Assert.AreEqual(1, list.Count);
        Assert.AreEqual(@"C:\", list.Active.Location);
    }

    [TestMethod]
    public void Add_InsertsRightAfterTheActiveTab()
    {
        var list = new TabList("A");
        var b = list.Add("B");
        list.Activate(list.Tabs[0]);
        list.Add("C");

        CollectionAssert.AreEqual(new[] { "A", "C", "B" }, Locs(list));
        Assert.AreEqual("C", list.Active.Location);
        Assert.AreSame(b, list.Tabs[2]);
    }

    [TestMethod]
    public void Add_InBackground_KeepsActiveTab()
    {
        var list = new TabList("A");
        list.Add("B", activate: false);
        Assert.AreEqual("A", list.Active.Location);
        Assert.AreEqual(2, list.Count);
    }

    [TestMethod]
    public void Close_ActiveTab_ActivatesRightNeighbourOrLeftAtTheEnd()
    {
        var list = new TabList("A");
        list.Add("B");
        list.Add("C");                       // A B [C]
        list.Activate(list.Tabs[1]);         // A [B] C

        Assert.IsTrue(list.Close(list.Active));
        Assert.AreEqual("C", list.Active.Location); // right neighbour

        Assert.IsTrue(list.Close(list.Active));
        Assert.AreEqual("A", list.Active.Location); // was last: left neighbour
    }

    [TestMethod]
    public void Close_InactiveTab_KeepsActiveTab()
    {
        var list = new TabList("A");
        list.Add("B");
        Assert.IsTrue(list.Close(list.Tabs[0]));
        Assert.AreEqual("B", list.Active.Location);
    }

    [TestMethod]
    public void Close_OnlyTab_IsRefused()
    {
        var list = new TabList("A");
        Assert.IsFalse(list.Close(list.Active));
        Assert.AreEqual(1, list.Count);
        Assert.IsFalse(list.CanReopenClosed);
    }

    [TestMethod]
    public void ReopenClosed_RestoresMostRecentFirst()
    {
        var list = new TabList("A");
        list.Add("B");
        list.Add("C");
        list.Close(list.Tabs[1]); // B
        list.Close(list.Tabs[1]); // C

        Assert.AreEqual("C", list.ReopenClosed()!.Location);
        Assert.AreEqual("B", list.ReopenClosed()!.Location);
        Assert.IsNull(list.ReopenClosed());
    }

    [TestMethod]
    public void Duplicate_OpensCopyNextToOriginal()
    {
        var list = new TabList("A");
        list.Add("B");
        var copy = list.Duplicate(list.Tabs[0]);

        CollectionAssert.AreEqual(new[] { "A", "A", "B" }, Locs(list));
        Assert.AreSame(copy, list.Active);
        Assert.AreNotEqual(list.Tabs[0].Id, copy.Id);
    }

    [TestMethod]
    public void CloseOthers_KeepsOnlyTheGivenTab()
    {
        var list = new TabList("A");
        var b = list.Add("B");
        list.Add("C");
        list.CloseOthers(b);

        CollectionAssert.AreEqual(new[] { "B" }, Locs(list));
        Assert.AreSame(b, list.Active);
    }

    [TestMethod]
    public void ActivateNext_WrapsAroundBothWays()
    {
        var list = new TabList("A");
        list.Add("B");
        list.Add("C"); // active C

        list.ActivateNext();
        Assert.AreEqual("A", list.Active.Location);
        list.ActivateNext(backwards: true);
        Assert.AreEqual("C", list.Active.Location);
    }

    [TestMethod]
    public void Move_ReordersAndClampsIndex()
    {
        var list = new TabList("A");
        list.Add("B");
        list.Add("C");

        list.Move(list.Tabs[2], 0);
        CollectionAssert.AreEqual(new[] { "C", "A", "B" }, Locs(list));
        list.Move(list.Tabs[0], 99);
        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, Locs(list));
        Assert.AreEqual("C", list.Active.Location); // moving doesn't change the active tab
    }

    [TestMethod]
    public void ActiveChanged_FiresOnlyOnRealChanges()
    {
        var list = new TabList("A");
        var fired = new List<string>();
        list.ActiveChanged += t => fired.Add(t.Location);

        list.Add("B");
        list.Activate(list.Active); // same tab: no event
        list.Close(list.Active);

        CollectionAssert.AreEqual(new[] { "B", "A" }, fired);
    }

    [TestMethod]
    public void ForeignTab_IsRejected()
    {
        var list = new TabList("A");
        Assert.ThrowsExactly<ArgumentException>(() => list.Activate(new TabState("X")));
    }

    [TestMethod]
    [DataRow("tandem:home", "Home")]
    [DataRow(@"C:\", "C:")]
    [DataRow(@"C:\Users\Me\Documents", "Documents")]
    [DataRow(@"\\nas\media", @"\\nas\media")]
    public void Title_IsShortAndReadable(string location, string title) =>
        Assert.AreEqual(title, new TabState(location).Title);

    [TestMethod]
    public void Title_FollowsLocation()
    {
        var tab = new TabState(Locations.Home);
        tab.Location = @"D:\Photos";
        Assert.AreEqual("Photos", tab.Title);
    }
}
