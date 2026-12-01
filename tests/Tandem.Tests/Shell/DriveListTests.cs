using Tandem.Shell.Drives;

namespace Tandem.Tests.Shell;

[TestClass]
public sealed class DriveListTests
{
    [TestMethod]
    public void GetDrives_IncludesSystemDrive_AsFixed()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory)!; // e.g. "C:\"
        var drives = DriveList.GetDrives();

        var entry = drives.Single(d => string.Equals(d.Root, system, StringComparison.OrdinalIgnoreCase));
        Assert.AreEqual(DriveKind.Fixed, entry.Kind);
        Assert.AreEqual(system[..2], entry.Letter);
    }

    [TestMethod]
    public void GetDrives_AreSortedAndUnique()
    {
        var roots = DriveList.GetDrives().Select(d => d.Root).ToList();
        CollectionAssert.AreEqual(roots.Order(StringComparer.Ordinal).ToList(), roots);
        CollectionAssert.AllItemsAreUnique(roots);
    }
}
