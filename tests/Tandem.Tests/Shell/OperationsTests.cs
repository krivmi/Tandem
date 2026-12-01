using Tandem.Shell.Operations;

namespace Tandem.Tests.Shell;

/// <summary>Runs Windows' real copy engine (silently) on temporary folders.</summary>
[TestClass]
public sealed class OperationsTests
{
    private string _dir = "";
    private string _src = "";
    private string _dst = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"));
        _src = Directory.CreateDirectory(Path.Combine(_dir, "src")).FullName;
        _dst = Directory.CreateDirectory(Path.Combine(_dir, "dst")).FullName;
        File.WriteAllText(Path.Combine(_src, "a.txt"), "alpha");
        Directory.CreateDirectory(Path.Combine(_src, "sub"));
        File.WriteAllText(Path.Combine(_src, "sub", "inner.txt"), "inner");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string Src(string name) => Path.Combine(_src, name);
    private string Dst(string name) => Path.Combine(_dst, name);

    [TestMethod]
    public async Task Copy_CopiesFilesAndFoldersRecursively()
    {
        var result = await FileOperations.CopyAsync([Src("a.txt"), Src("sub")], _dst, owner: 0, silent: true);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual("alpha", File.ReadAllText(Dst("a.txt")));
        Assert.AreEqual("inner", File.ReadAllText(Path.Combine(_dst, "sub", "inner.txt")));
        Assert.IsTrue(File.Exists(Src("a.txt")), "source must stay");
    }

    [TestMethod]
    public async Task Copy_IntoSameFolder_MakesADuplicate()
    {
        var result = await FileOperations.CopyAsync([Src("a.txt")], _src, owner: 0, silent: true);

        Assert.IsTrue(result.Succeeded, result.Error);
        var copies = Directory.GetFiles(_src, "a*.txt");
        Assert.HasCount(2, copies, string.Join(", ", copies));
    }

    [TestMethod]
    public async Task Move_MovesAndRemovesSource()
    {
        var result = await FileOperations.MoveAsync([Src("a.txt"), Src("sub")], _dst, owner: 0, silent: true);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsTrue(File.Exists(Dst("a.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(_dst, "sub", "inner.txt")));
        Assert.IsFalse(File.Exists(Src("a.txt")));
        Assert.IsFalse(Directory.Exists(Src("sub")));
    }

    [TestMethod]
    public async Task Move_IntoSameFolder_DoesNothing()
    {
        var result = await FileOperations.MoveAsync([Src("a.txt")], _src, owner: 0, silent: true);
        Assert.IsTrue(result.Succeeded);
        Assert.IsTrue(File.Exists(Src("a.txt")));
    }

    [TestMethod]
    public async Task Rename_RenamesFile()
    {
        var result = await FileOperations.RenameAsync(Src("a.txt"), "renamed.txt", owner: 0, silent: true);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsTrue(File.Exists(Src("renamed.txt")));
        Assert.IsFalse(File.Exists(Src("a.txt")));
    }

    [TestMethod]
    public async Task NewFolder_CreatesFolder()
    {
        var result = await FileOperations.NewFolderAsync(_src, "Fresh", owner: 0, silent: true);
        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsTrue(Directory.Exists(Src("Fresh")));
    }

    [TestMethod]
    public async Task DeletePermanently_RemovesItems()
    {
        var result = await FileOperations.DeleteAsync([Src("a.txt"), Src("sub")], permanently: true, owner: 0, silent: true);

        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.IsFalse(File.Exists(Src("a.txt")));
        Assert.IsFalse(Directory.Exists(Src("sub")));
    }

    [TestMethod]
    public async Task MissingSource_ReportsFailureInsteadOfThrowing()
    {
        var result = await FileOperations.CopyAsync([Src("missing.txt")], _dst, owner: 0, silent: true);
        Assert.IsFalse(result.Succeeded);
        Assert.IsNotNull(result.Error);
    }

    [TestMethod]
    public void DropFiles_RoundTrips()
    {
        string[] paths = [@"C:\a b\c.txt", @"\\nas\share\ünïcode ✓.pdf", @"D:\"];
        CollectionAssert.AreEqual(paths, DropFiles.Decode(DropFiles.Encode(paths)));
    }

    [TestMethod]
    public void DropFiles_HeaderMatchesExplorerLayout()
    {
        var data = DropFiles.Encode([@"C:\x"]);
        Assert.AreEqual(20, BitConverter.ToInt32(data, 0)); // pFiles
        Assert.AreEqual(1, BitConverter.ToInt32(data, 16)); // fWide
        Assert.AreEqual(20 + (4 + 2) * 2, data.Length);     // "C:\x" + 2 nulls, UTF-16
    }

    [TestMethod]
    public void DropFiles_GarbageDecodesToNothing()
    {
        Assert.IsEmpty(DropFiles.Decode(new byte[] { 1, 2, 3 }));
        Assert.IsEmpty(DropFiles.Decode(new byte[40]));
    }
}
