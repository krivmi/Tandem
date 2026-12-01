using Tandem.Core.Files;
using Tandem.Shell;
using Tandem.Shell.Files;
using Tandem.Shell.Icons;

namespace Tandem.Tests.Shell;

[TestClass]
public sealed class FilesTests
{
    private string _dir = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "tandem-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var f in Directory.EnumerateFileSystemEntries(_dir, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_dir, recursive: true);
    }

    private static readonly ReadOptions ShowAll = new(ShowHidden: true, ShowProtectedSystemFiles: true);
    private static readonly ReadOptions Default = new(ShowHidden: false, ShowProtectedSystemFiles: false);

    [TestMethod]
    public void Read_ReturnsFilesAndFoldersWithDetails()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "hello");

        var entries = DirectoryReader.Read(_dir, ShowAll, CancellationToken.None).OrderBy(e => e.Name).ToList();

        Assert.HasCount(2, entries);
        Assert.AreEqual("a.txt", entries[0].Name);
        Assert.IsFalse(entries[0].IsDirectory);
        Assert.AreEqual(5, entries[0].Size);
        Assert.AreEqual(Path.Combine(_dir, "a.txt"), entries[0].FullPath);
        Assert.IsTrue(entries[1].IsDirectory);
        Assert.IsTrue((DateTime.UtcNow - entries[0].LastWriteTimeUtc).TotalMinutes < 5);
    }

    [TestMethod]
    public void Read_HidesHiddenAndProtectedFilesLikeExplorer()
    {
        File.WriteAllText(Path.Combine(_dir, "visible.txt"), "");
        var hidden = Path.Combine(_dir, "hidden.txt");
        var system = Path.Combine(_dir, "system.txt");
        var both = Path.Combine(_dir, "protected.txt");
        foreach (var f in new[] { hidden, system, both }) File.WriteAllText(f, "");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.System);
        File.SetAttributes(both, FileAttributes.Hidden | FileAttributes.System);

        string[] Names(ReadOptions o) => DirectoryReader.Read(_dir, o, CancellationToken.None).Select(e => e.Name).Order().ToArray();

        CollectionAssert.AreEqual(new[] { "system.txt", "visible.txt" }, Names(Default));
        CollectionAssert.AreEqual(new[] { "hidden.txt", "system.txt", "visible.txt" }, Names(new ReadOptions(true, false)));
        CollectionAssert.AreEqual(new[] { "hidden.txt", "protected.txt", "system.txt", "visible.txt" }, Names(ShowAll));
    }

    [TestMethod]
    public void Read_MissingFolder_IsClassifiedAsNotFound()
    {
        var ex = Assert.ThrowsExactly<FolderReadException>(() =>
            DirectoryReader.Read(Path.Combine(_dir, "nope"), ShowAll, CancellationToken.None));
        Assert.AreEqual(FolderError.NotFound, ex.Error);
    }

    [TestMethod]
    public void Read_MalformedPath_IsClassifiedAsNotFound()
    {
        var ex = Assert.ThrowsExactly<FolderReadException>(() =>
            DirectoryReader.Read(_dir + @"C:\Users", ShowAll, CancellationToken.None));
        Assert.AreEqual(FolderError.NotFound, ex.Error);
    }

    [TestMethod]
    public void Read_File_IsClassifiedAsNotAFolder()
    {
        var file = Path.Combine(_dir, "f.txt");
        File.WriteAllText(file, "");
        var ex = Assert.ThrowsExactly<FolderReadException>(() => DirectoryReader.Read(file, ShowAll, CancellationToken.None));
        Assert.AreEqual(FolderError.NotAFolder, ex.Error);
    }

    [TestMethod]
    public void Read_ManyFiles_IsFast()
    {
        for (var i = 0; i < 5000; i++) File.WriteAllBytes(Path.Combine(_dir, $"file{i}.bin"), []);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var entries = DirectoryReader.Read(_dir, ShowAll, CancellationToken.None);
        FileEntryComparer.Sort(entries, SortOrder.Default);
        sw.Stop();

        Assert.HasCount(5000, entries);
        Assert.AreEqual("file0.bin", entries[0].Name);
        Assert.AreEqual("file2.bin", entries[2].Name); // natural order: file2 before file10
        Assert.IsLessThan(1000, sw.ElapsedMilliseconds, $"Reading + sorting 5,000 files took {sw.ElapsedMilliseconds} ms");
    }

    [TestMethod]
    public void ReadOne_ReturnsEntryOrNull()
    {
        var file = Path.Combine(_dir, "one.txt");
        File.WriteAllText(file, "123");
        Assert.AreEqual(3, DirectoryReader.ReadOne(file, ShowAll)!.Size);
        Assert.IsNull(DirectoryReader.ReadOne(Path.Combine(_dir, "missing.txt"), ShowAll));
    }

    [TestMethod]
    public async Task Watcher_ReportsCreatedAndDeletedFiles()
    {
        var batches = new System.Collections.Concurrent.BlockingCollection<FolderChanges>();
        using var watcher = FolderWatcher.TryStart(_dir, batches.Add);
        Assert.IsNotNull(watcher);

        var file = Path.Combine(_dir, "new.txt");
        await File.WriteAllTextAsync(file, "x");
        Assert.IsTrue(batches.TryTake(out var created, TimeSpan.FromSeconds(5)), "no change reported");
        Assert.Contains("new.txt", created.Names);

        while (batches.TryTake(out _, 300)) { } // drain follow-up "changed" events
        File.Delete(file);
        Assert.IsTrue(batches.TryTake(out var deleted, TimeSpan.FromSeconds(5)), "no delete reported");
        Assert.Contains("new.txt", deleted.Names);
    }

    [TestMethod]
    public void TypeNames_AreFilledFromTheShell()
    {
        var entries = new List<FileEntry>
        {
            new() { Name = "a.txt", FullPath = @"C:\a.txt" },
            new() { Name = "dir", FullPath = @"C:\dir", IsDirectory = true },
            new() { Name = "x.tandemunknownext", FullPath = @"C:\x.tandemunknownext" },
        };

        FileTypeNames.Fill(entries);

        Assert.IsFalse(string.IsNullOrEmpty(entries[0].TypeName));
        Assert.AreEqual(FileTypeNames.Folder, entries[1].TypeName);
        Assert.AreEqual("TANDEMUNKNOWNEXT File", entries[2].TypeName);
    }

    [TestMethod]
    public async Task Icons_AreExtractedAsPremultipliedPixels()
    {
        var icon = await ShellThread.InvokeAsync(() => IconExtractor.GetSmallIcon("", ".txt", isDirectory: false, perFile: false));

        Assert.IsNotNull(icon);
        Assert.IsGreaterThanOrEqualTo(16, icon.Width);
        Assert.AreEqual(icon.Width * icon.Height * 4, icon.Bgra.Length);
        for (var i = 0; i < icon.Bgra.Length; i += 4)
            Assert.IsLessThanOrEqualTo(icon.Bgra[i + 3], icon.Bgra[i], "colour exceeds alpha: not premultiplied");
    }

    [TestMethod]
    public void IconKeys_ShareByExtensionExceptPerFileIcons()
    {
        Assert.AreEqual(".txt", IconExtractor.GetCacheKey(@"C:\a.txt", ".txt", false, FileAttributes.Normal));
        Assert.AreEqual(@"C:\app.exe", IconExtractor.GetCacheKey(@"C:\app.exe", ".exe", false, FileAttributes.Normal));
        Assert.AreEqual("<folder>", IconExtractor.GetCacheKey(@"C:\d", "", true, FileAttributes.Directory));
        Assert.AreEqual(@"C:\Users", IconExtractor.GetCacheKey(@"C:\Users", "", true, FileAttributes.Directory | FileAttributes.ReadOnly));
        Assert.IsTrue(IconExtractor.IsPerFileKey(@"C:\app.exe"));
        Assert.IsFalse(IconExtractor.IsPerFileKey(".txt"));
        Assert.IsFalse(IconExtractor.IsPerFileKey("<folder>"));
    }
}
