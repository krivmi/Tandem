using Tandem.Core.Session;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class PinnedFolderStoreTests
{
    private string _file = "";

    private static readonly PinnedFolder[] Defaults =
    [
        new("Desktop", @"C:\Users\me\Desktop"),
        new("Music", @"C:\Users\me\Music"),
    ];

    [TestInitialize]
    public void Setup() => _file = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"), "pinned.json");

    [TestCleanup]
    public void Cleanup()
    {
        var dir = Path.GetDirectoryName(_file)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private PinnedFolderStore Open() => new(_file, () => Defaults);

    [TestMethod]
    public void StartsWithTheDefaults() =>
        CollectionAssert.AreEqual(Defaults, Open().Items.ToArray());

    [TestMethod]
    public void UnpinningADefaultSticksAfterRestart()
    {
        Assert.IsTrue(Open().Unpin(@"C:\Users\me\Music\"));
        var reopened = Open();
        Assert.HasCount(1, reopened.Items);
        Assert.IsFalse(reopened.IsPinned(@"c:\users\me\music"));
    }

    [TestMethod]
    public void UnpinningEverythingStaysEmpty()
    {
        var store = Open();
        foreach (var pin in store.Items) store.Unpin(pin.Path);
        Assert.HasCount(0, Open().Items);
    }

    [TestMethod]
    public void PinAddsAtTheEndOnce()
    {
        var store = Open();
        var changes = 0;
        store.Changed += () => changes++;
        Assert.IsTrue(store.Pin(@"D:\Projects"));
        Assert.IsFalse(store.Pin(@"d:\projects\"));
        Assert.AreEqual(1, changes);
        Assert.AreEqual(new PinnedFolder("Projects", @"D:\Projects"), Open().Items[^1]);
    }

    [TestMethod]
    public void DriveRootsAreNamedByLetter()
    {
        Assert.AreEqual("D:", PinnedFolderStore.DefaultName(@"D:\"));
        Assert.AreEqual("Projects", PinnedFolderStore.DefaultName(@"D:\Projects\"));
    }

    [TestMethod]
    public void MoveReordersWithinBounds()
    {
        var store = Open();
        Assert.IsFalse(store.Move(@"C:\Users\me\Desktop", -1));
        Assert.IsTrue(store.Move(@"C:\Users\me\Desktop", +1));
        Assert.IsFalse(store.Move(@"C:\Users\me\Desktop", +1));
        CollectionAssert.AreEqual(new[] { "Music", "Desktop" }, Open().Items.Select(p => p.Name).ToArray());
    }

    [TestMethod]
    public void RenameSticksAndEmptyRestoresTheFolderName()
    {
        var store = Open();
        Assert.IsTrue(store.Rename(@"C:\Users\me\Music", "  Tunes "));
        Assert.AreEqual("Tunes", Open().Items[1].Name);
        Assert.IsTrue(Open().Rename(@"C:\Users\me\Music", ""));
        Assert.AreEqual("Music", Open().Items[1].Name);
        Assert.IsFalse(Open().Rename(@"C:\Nowhere", "x"));
    }

    [TestMethod]
    public void UnreadableFileFallsBackToDefaults()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, "{ not json");
        CollectionAssert.AreEqual(Defaults, Open().Items.ToArray());
    }
}
