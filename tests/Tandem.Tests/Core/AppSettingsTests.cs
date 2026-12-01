using Tandem.Core.Session;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class AppSettingsTests
{
    private string _file = "";

    [TestInitialize]
    public void Setup() => _file = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"), "settings.json");

    [TestCleanup]
    public void Cleanup()
    {
        var dir = Path.GetDirectoryName(_file)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [TestMethod]
    public void DefaultsFollowExplorer()
    {
        var s = new SettingsStore(_file).Current;
        Assert.AreEqual(ExplorerOverride.FollowExplorer, s.HiddenFiles);
        Assert.AreEqual(ShellChoice.Automatic, s.Shell);
        Assert.AreEqual(StartupMode.RestoreTabs, s.Startup);
        Assert.AreEqual(AppSettings.DefaultSidebarWidth, s.SidebarWidth);
        Assert.IsFalse(s.ConfirmRecycle);
    }

    [TestMethod]
    public void ChangesAreSavedAndAnnounced()
    {
        var store = new SettingsStore(_file);
        var changes = 0;
        store.Changed += () => changes++;
        store.Update(s =>
        {
            s.HiddenFiles = ExplorerOverride.Show;
            s.CustomNames[AppSettings.Key(@"c:\")] = "System";
        });
        store.UpdateQuietly(s => s.SidebarWidth = 300);
        Assert.AreEqual(1, changes);

        var reopened = new SettingsStore(_file).Current;
        Assert.AreEqual(ExplorerOverride.Show, reopened.HiddenFiles);
        Assert.AreEqual(300, reopened.SidebarWidth);
        Assert.AreEqual("System", reopened.CustomName(@"C:\"));
    }

    [TestMethod]
    public void SanitizeClampsAndRepairs()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.GetDirectoryName(_file)!).FullName, "settings.json"),
            """{ "SidebarWidth": 5000, "HiddenFiles": "Show", "DriveOrder": ["c:\\", "C:", "", "d:\\"], "CustomNames": { "x:\\": "  " } }""");
        var s = new SettingsStore(_file).Current;
        Assert.AreEqual(AppSettings.MaxSidebarWidth, s.SidebarWidth);
        CollectionAssert.AreEqual(new[] { "C:", "D:" }, s.DriveOrder);
        Assert.HasCount(0, s.CustomNames);
    }

    [TestMethod]
    public void UnreadableFileGivesDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, "{ nope");
        Assert.AreEqual(ExplorerOverride.FollowExplorer, new SettingsStore(_file).Current.HiddenFiles);
    }

    [TestMethod]
    public void SidebarOrderPutsSavedFirstAndNewOnesLast()
    {
        var shown = SidebarOrder.Apply(new[] { @"C:\", @"D:\", @"C:\OneDrive", @"E:\" }, p => p, new[] { @"C:\ONEDRIVE", "D:" });
        CollectionAssert.AreEqual(new[] { @"C:\OneDrive", @"D:\", @"C:\", @"E:\" }, shown);
    }

    [TestMethod]
    public void SidebarMoveSwapsNeighbours()
    {
        var shown = new[] { @"C:\", @"D:\", @"C:\OneDrive" };
        CollectionAssert.AreEqual(new[] { "D:", "C:", @"C:\ONEDRIVE" }, SidebarOrder.Move(shown, @"c:\", +1));
        Assert.IsNull(SidebarOrder.Move(shown, @"C:\", -1));
        Assert.IsNull(SidebarOrder.Move(shown, @"Z:\", 1));
    }
}
