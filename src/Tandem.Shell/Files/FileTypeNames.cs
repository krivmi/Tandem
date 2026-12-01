using System.Collections.Concurrent;
using Tandem.Core.Files;
using Tandem.Shell.Interop;

namespace Tandem.Shell.Files;

/// <summary>
/// Friendly type names ("Text Document", "PNG File") from the shell, cached per extension.
/// The lookup uses SHGFI_USEFILEATTRIBUTES, so it reads the registry only and never touches the file.
/// </summary>
public static class FileTypeNames
{
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string Folder { get; } = Lookup("folder", isDirectory: true);

    /// <summary>Fills <see cref="FileEntry.TypeName"/> for all entries. Unknown extensions are resolved on the shell thread in one batch.</summary>
    public static void Fill(IReadOnlyList<FileEntry> entries)
    {
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (!e.IsDirectory && !Cache.ContainsKey(e.Extension))
                missing.Add(e.Extension);
        }

        if (missing.Count > 0)
        {
            ShellThread.InvokeAsync(() =>
            {
                foreach (var ext in missing)
                    Cache.TryAdd(ext, Lookup(ext.Length == 0 ? "file" : "file" + ext, isDirectory: false));
                return true;
            }).GetAwaiter().GetResult();
        }

        foreach (var e in entries)
            e.TypeName = e.IsDirectory ? Folder : Cache.GetValueOrDefault(e.Extension, "File");
    }

    public static string Get(FileEntry entry)
    {
        if (entry.IsDirectory) return Folder;
        return Cache.TryGetValue(entry.Extension, out var name) ? name : FallbackName(entry.Extension);
    }

    private static unsafe string Lookup(string fakePath, bool isDirectory)
    {
        var info = default(Shell32.SHFILEINFOW);
        var attr = isDirectory ? Shell32.FILE_ATTRIBUTE_DIRECTORY : Shell32.FILE_ATTRIBUTE_NORMAL;
        var ok = Shell32.SHGetFileInfo(fakePath, attr, &info, (uint)sizeof(Shell32.SHFILEINFOW),
            Shell32.SHGFI_TYPENAME | Shell32.SHGFI_USEFILEATTRIBUTES);

        var name = ok != 0 ? new string(info.szTypeName) : "";
        return name.Length > 0 ? name : isDirectory ? "File folder" : FallbackName(Path.GetExtension(fakePath));
    }

    private static string FallbackName(string extension) =>
        extension.Length > 1 ? extension[1..].ToUpperInvariant() + " File" : "File";
}
