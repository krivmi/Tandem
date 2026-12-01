using Tandem.Core.Files;
using Tandem.Shell.Files;

namespace Tandem.Tests.Core;

[TestClass]
public sealed class CloudStatusTests
{
    // Attribute values as OneDrive leaves them on disk (checked against the shell's
    // System.StorageProviderState on a real OneDrive folder).
    private const FileAttributes Archive = FileAttributes.Archive;
    private const FileAttributes Placeholder = FileAttributes.ReparsePoint;

    [TestMethod]
    public void OnlineOnlyFile() =>
        Assert.AreEqual(CloudStatus.OnlineOnly, CloudStatuses.FromAttributes((FileAttributes)0x401620, isDirectory: false));

    [TestMethod]
    public void DownloadedFile()
    {
        Assert.AreEqual(CloudStatus.Available, CloudStatuses.FromAttributes(Archive | Placeholder, isDirectory: false));
        // Windows hides the placeholder's reparse point from most apps: still a guess of "available".
        Assert.AreEqual(CloudStatus.Available, CloudStatuses.FromAttributes(Archive, isDirectory: false));
    }

    [TestMethod]
    public void PinnedFile() =>
        Assert.AreEqual(CloudStatus.AlwaysAvailable, CloudStatuses.FromAttributes((FileAttributes)0x80420, isDirectory: false));

    [TestMethod]
    public void ProtectedSystemFilesShowNothing() =>
        Assert.AreEqual(CloudStatus.None, CloudStatuses.FromAttributes((FileAttributes)0x180026, isDirectory: false));

    [TestMethod]
    public void FoldersShowOnlyPinnedOrOnlineOnly()
    {
        Assert.AreEqual(CloudStatus.None, CloudStatuses.FromAttributes(FileAttributes.Directory | Placeholder, isDirectory: true));
        Assert.AreEqual(CloudStatus.AlwaysAvailable, CloudStatuses.FromAttributes(FileAttributes.Directory | Placeholder | (FileAttributes)0x80000, isDirectory: true));
        Assert.AreEqual(CloudStatus.OnlineOnly, CloudStatuses.FromAttributes(FileAttributes.Directory | Placeholder | (FileAttributes)0x40000, isDirectory: true));
    }

    [TestMethod]
    public void SortsByStatusThenName()
    {
        FileEntry E(string name, CloudStatus status) => new() { Name = name, FullPath = @"C:\x\" + name, CloudStatus = status };
        var list = new List<FileEntry>
        {
            E("b.txt", CloudStatus.OnlineOnly), E("a.txt", CloudStatus.OnlineOnly),
            E("c.txt", CloudStatus.Available), E("d.txt", CloudStatus.AlwaysAvailable),
        };
        FileEntryComparer.Sort(list, new SortOrder(SortColumn.Status, false));
        CollectionAssert.AreEqual(new[] { "d.txt", "c.txt", "a.txt", "b.txt" }, list.Select(e => e.Name).ToArray());
    }

    [TestMethod]
    public void ProviderStatesMapToStatuses()
    {
        Assert.AreEqual(CloudStatus.OnlineOnly, CloudState.FromProviderState(1));
        Assert.AreEqual(CloudStatus.Available, CloudState.FromProviderState(2));
        Assert.AreEqual(CloudStatus.AlwaysAvailable, CloudState.FromProviderState(3));
        Assert.AreEqual(CloudStatus.SyncPending, CloudState.FromProviderState(10));
        Assert.AreEqual(CloudStatus.Problem, CloudState.FromProviderState(7));
        Assert.AreEqual(CloudStatus.None, CloudState.FromProviderState(9));
    }

    [TestMethod]
    public void ShellReportsNoStateOutsideSyncedFolders()
    {
        CloudStatus? result = null;
        var thread = new Thread(() =>
        {
            result = CloudState.Query(Path.GetTempPath());
            // On a PC signed in to OneDrive, its folder has a state (and asking must not throw).
            foreach (var folder in CloudFolders.OneDrive()) CloudState.Query(folder.Path);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.AreEqual(CloudStatus.None, result);
    }

    [TestMethod]
    public void OrdinaryFoldersAreNotSynced()
    {
        Assert.IsFalse(CloudFolders.IsInSyncRoot(@"C:\Windows"));
        Assert.IsFalse(CloudFolders.IsInSyncRoot(Path.GetTempPath()));
    }

    [TestMethod]
    public void OneDriveFoldersAreSyncRoots()
    {
        // Only meaningful on a PC signed in to OneDrive.
        foreach (var folder in CloudFolders.OneDrive())
        {
            Assert.IsTrue(Directory.Exists(folder.Path), folder.Path);
            Assert.IsTrue(CloudFolders.IsInSyncRoot(folder.Path), folder.Path);
            Assert.IsTrue(CloudFolders.IsInSyncRoot(Path.Combine(folder.Path, "Some folder")), folder.Path);
            Assert.IsFalse(CloudFolders.IsInSyncRoot(folder.Path + " (copy)"), folder.Path);
        }
    }
}
