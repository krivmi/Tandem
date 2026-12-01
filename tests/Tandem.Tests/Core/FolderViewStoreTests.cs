using Tandem.Core.Files;
using Tandem.Core.Session;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class FolderViewStoreTests
{
    private string _file = "";

    [TestInitialize]
    public void Setup() => _file = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"), "folder-views.json");

    [TestCleanup]
    public void Cleanup()
    {
        var dir = Path.GetDirectoryName(_file)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [TestMethod]
    public void Remembers_PerFolder_IgnoringCaseAndTrailingSlash()
    {
        var store = new FolderViewStore(_file);
        store.Set(@"C:\Photos\", new FolderView(ViewMode.LargeIcons, SortColumn.DateModified, true));

        Assert.AreEqual(new FolderView(ViewMode.LargeIcons, SortColumn.DateModified, true), store.Get(@"c:\photos"));
        Assert.IsNull(store.Get(@"C:\Other"));
    }

    [TestMethod]
    public void SurvivesRestart()
    {
        var store = new FolderViewStore(_file);
        store.Set(@"D:\Music", new FolderView(ViewMode.MediumIcons, SortColumn.Size, false));
        store.SaveNow();

        var reloaded = new FolderViewStore(_file);
        Assert.AreEqual(ViewMode.MediumIcons, reloaded.Get(@"D:\Music")!.View);
        Assert.AreEqual(SortColumn.Size, reloaded.Get(@"D:\Music")!.SortColumn);
    }

    [TestMethod]
    public void IsBounded_ForgettingTheLeastRecentlyUsed()
    {
        var store = new FolderViewStore(_file);
        store.Set(@"C:\keep", FolderView.Default with { View = ViewMode.LargeIcons });
        for (var i = 0; i < FolderViewStore.Capacity + 5; i++)
        {
            store.Set($@"C:\f{i}", FolderView.Default);
            if (i % 100 == 0) store.Get(@"C:\keep"); // keep using it
        }

        Assert.IsLessThanOrEqualTo(FolderViewStore.Capacity, store.Count);
        Assert.IsNotNull(store.Get(@"C:\keep"), "a recently used folder was forgotten");
        Assert.IsNull(store.Get(@"C:\f0"), "the oldest folder should have been forgotten");
    }

    [TestMethod]
    public void CorruptFile_StartsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, "{ broken");
        Assert.AreEqual(0, new FolderViewStore(_file).Count);
    }
}
