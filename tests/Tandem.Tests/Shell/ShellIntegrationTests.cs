using Tandem.Shell.Files;
using Tandem.Shell.Icons;
using Tandem.Shell.Menus;

namespace Tandem.Tests.Shell;

/// <summary>Real Windows shell calls (COM), each on an STA thread as the shell requires.</summary>
[TestClass]
public sealed class ShellIntegrationTests
{
    // A valid 2x2 red PNG.
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFklEQVR4nGP8z8DAwMDAxMDAwMDAAAANHQEDasKb6QAAAABJRU5ErkJggg==";

    private string _dir = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "folder"));
        File.WriteAllText(Path.Combine(_dir, "note.txt"), "hello");
        File.WriteAllBytes(Path.Combine(_dir, "red.png"), Convert.FromBase64String(TinyPng));
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new AssertFailedException("STA work failed: " + error, error);
        return result;
    }

    [TestMethod]
    public void Shortcut_RoundTripsItsTarget()
    {
        var lnk = Path.Combine(_dir, "to folder.lnk");
        var target = Path.Combine(_dir, "folder");

        var resolved = OnSta(() =>
        {
            Shortcuts.Create(lnk, target);
            return Shortcuts.GetTarget(lnk);
        });

        Assert.IsTrue(File.Exists(lnk));
        Assert.AreEqual(target, resolved, ignoreCase: true);
    }

    [TestMethod]
    public void Shortcut_UnreadableFile_ReturnsNull()
    {
        var bogus = Path.Combine(_dir, "bogus.lnk");
        File.WriteAllText(bogus, "not a shortcut");
        Assert.IsNull(OnSta(() => Shortcuts.GetTarget(bogus)));
    }

    [TestMethod]
    public void ContextMenu_ForAFile_OffersTheStandardVerbs()
    {
        var verbs = OnSta(() => ShellContextMenu.ListVerbs(0, [Path.Combine(_dir, "note.txt")], _dir));

        foreach (var expected in new[] { "copy", "cut", "delete", "properties" })
            Assert.Contains(expected, verbs, $"verbs offered: {string.Join(", ", verbs)}");
    }

    [TestMethod]
    public void ContextMenu_ForSeveralItems_Works()
    {
        var verbs = OnSta(() => ShellContextMenu.ListVerbs(0, [Path.Combine(_dir, "note.txt"), Path.Combine(_dir, "folder")], _dir));
        Assert.Contains("delete", verbs, $"verbs offered: {string.Join(", ", verbs)}");
    }

    [TestMethod]
    public void ContextMenu_ForAFolderBackground_IsAvailable()
    {
        var verbs = OnSta(() => ShellContextMenu.ListVerbs(0, [], _dir));
        Assert.IsNotEmpty(verbs, "the folder background menu offered no verbs");
    }

    [TestMethod]
    public void Thumbnail_OfAnImage_HasPixels()
    {
        var pixels = OnSta(() => Thumbnails.Get(Path.Combine(_dir, "red.png"), 64));
        Assert.IsNotNull(pixels);
        Assert.IsGreaterThan(0, pixels.Width);
        Assert.AreEqual(pixels.Width * pixels.Height * 4, pixels.Bgra.Length);
    }

    [TestMethod]
    public void Thumbnail_OfATextFile_FallsBackToItsIcon()
    {
        var pixels = OnSta(() => Thumbnails.Get(Path.Combine(_dir, "note.txt"), 64));
        Assert.IsNotNull(pixels);
    }

    [TestMethod]
    public void Thumbnail_OfAMissingFile_IsNull()
    {
        Assert.IsNull(OnSta(() => Thumbnails.Get(Path.Combine(_dir, "missing.png"), 64)));
    }
}
