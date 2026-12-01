using Tandem.Core.Navigation;
using Tandem.Core.Session;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class SessionTests
{
    private string _file = "";

    [TestInitialize]
    public void Setup() => _file = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"), "session.json");

    [TestCleanup]
    public void Cleanup()
    {
        var dir = Path.GetDirectoryName(_file)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [TestMethod]
    public void SaveThenLoad_RoundTripsEverything()
    {
        var state = new SessionState
        {
            DualPane = true,
            ActivePane = 1,
            LeftPaneFraction = 0.4,
            Panes =
            [
                new PaneSession { Tabs = [@"C:\", @"D:\Photos"], ActiveTab = 1 },
                new PaneSession { Tabs = [Locations.Home], ActiveTab = 0 },
            ],
            Window = new WindowPlacement(10, 20, 1200, 800, Maximized: true),
        };

        SessionStore.Save(_file, state);
        var loaded = SessionStore.Load(_file)!;

        Assert.IsTrue(loaded.DualPane);
        Assert.AreEqual(1, loaded.ActivePane);
        Assert.AreEqual(0.4, loaded.LeftPaneFraction);
        CollectionAssert.AreEqual(new[] { @"C:\", @"D:\Photos" }, loaded.Panes[0].Tabs);
        Assert.AreEqual(1, loaded.Panes[0].ActiveTab);
        Assert.AreEqual(new WindowPlacement(10, 20, 1200, 800, true), loaded.Window);
        Assert.IsFalse(File.Exists(_file + ".tmp"), "temporary file left behind");
    }

    [TestMethod]
    public void Load_MissingFile_ReturnsNull() => Assert.IsNull(SessionStore.Load(_file));

    [TestMethod]
    public void Load_CorruptFile_ReturnsNull()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, "{ \"panes\": [ { \"tabs\": ");
        Assert.IsNull(SessionStore.Load(_file));
    }

    [TestMethod]
    public void Sanitize_RepairsOutOfRangeValues()
    {
        var state = new SessionState
        {
            DualPane = true,
            ActivePane = 7,
            LeftPaneFraction = double.NaN,
            Panes = [new PaneSession { Tabs = ["", "  ", @"C:\"], ActiveTab = 9 }],
            Window = new WindowPlacement(0, 0, 10, 10, false),
        }.Sanitize();

        Assert.HasCount(2, state.Panes);                 // dual pane needs two panes
        Assert.AreEqual(1, state.ActivePane);
        Assert.AreEqual(0.5, state.LeftPaneFraction);
        CollectionAssert.AreEqual(new[] { @"C:\" }, state.Panes[0].Tabs);
        Assert.AreEqual(0, state.Panes[0].ActiveTab);
        CollectionAssert.AreEqual(new[] { Locations.Home }, state.Panes[1].Tabs);
        Assert.IsNull(state.Window);                     // a 10x10 window is not worth restoring
    }

    [TestMethod]
    public void Sanitize_SinglePane_DropsExtraPanes()
    {
        var state = new SessionState { DualPane = false, Panes = [new PaneSession(), new PaneSession()] }.Sanitize();
        Assert.HasCount(1, state.Panes);
        Assert.AreEqual(0, state.ActivePane);
    }

    [TestMethod]
    public void Sanitize_EmptyState_GetsOneHomeTab()
    {
        var state = new SessionState().Sanitize();
        Assert.HasCount(1, state.Panes);
        CollectionAssert.AreEqual(new[] { Locations.Home }, state.Panes[0].Tabs);
    }
}
