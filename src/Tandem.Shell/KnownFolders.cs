using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace Tandem.Shell;

public sealed record KnownFolder(string Name, string Path, string Glyph);

/// <summary>The user's standard folders (Desktop, Downloads, ...), including ones moved to OneDrive or another drive.</summary>
public static class KnownFolders
{
    public static IReadOnlyList<KnownFolder> GetAll()
    {
        var list = new List<KnownFolder>();
        Add(list, "Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "");
        Add(list, "Downloads", GetDownloads(), "");
        Add(list, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "");
        Add(list, "Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "");
        Add(list, "Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "");
        Add(list, "Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "");
        return list;
    }

    private static void Add(List<KnownFolder> list, string name, string? path, string glyph)
    {
        if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            list.Add(new KnownFolder(name, path, glyph));
    }

    // .NET has no SpecialFolder for Downloads.
    private static string? GetDownloads()
    {
        if (PInvoke.SHGetKnownFolderPath(PInvoke.FOLDERID_Downloads, KNOWN_FOLDER_FLAG.KF_FLAG_DEFAULT, null, out var path).Failed)
            return null;
        using (path)
        {
            return path.DangerousGetHandle() == 0 ? null : Marshal.PtrToStringUni(path.DangerousGetHandle());
        }
    }
}
