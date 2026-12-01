using Microsoft.Win32;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Files;

/// <summary>A signed-in OneDrive folder (or a SharePoint library synced next to it).</summary>
public sealed record CloudFolder(string Name, string Path, bool IsLibrary);

/// <summary>
/// OneDrive accounts and every cloud sync root registered with Windows (OneDrive, Synology Drive,
/// Dropbox, ...). Read from the registry, the same places Explorer uses.
/// </summary>
public static class CloudFolders
{
    private const string OneDriveAccounts = @"Software\Microsoft\OneDrive\Accounts";
    private const string SyncRootManager = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager";
    private const long RootsLifetimeMs = 30_000;

    private static readonly Lock Gate = new();
    private static string[] _roots = [];
    private static long _rootsReadAt = long.MinValue / 2;

    /// <summary>The OneDrive folders to show in the sidebar: personal first, then work or school accounts.</summary>
    public static IReadOnlyList<CloudFolder> OneDrive()
    {
        var result = new List<CloudFolder>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(OneDriveAccounts);
            var names = accounts?.GetSubKeyNames() ?? [];
            // "Personal", then "Business1", "Business2", ...
            foreach (var name in names
                .OrderBy(n => n.StartsWith("Business", StringComparison.OrdinalIgnoreCase))
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                using var account = accounts!.OpenSubKey(name);
                if (account?.GetValue("UserFolder") is not string folder || !Directory.Exists(folder)) continue;
                var personal = name.Equals("Personal", StringComparison.OrdinalIgnoreCase);
                if (seen.Add(folder))
                    result.Add(new CloudFolder(personal ? "OneDrive - Personal" : System.IO.Path.GetFileName(folder.TrimEnd('\\')), folder, false));

                // SharePoint / Teams libraries synced for this account: value names are their folders.
                using var tenants = account.OpenSubKey("Tenants");
                foreach (var tenant in tenants?.GetSubKeyNames() ?? [])
                {
                    using var tenantKey = tenants!.OpenSubKey(tenant);
                    foreach (var path in tenantKey?.GetValueNames() ?? [])
                    {
                        if (System.IO.Path.IsPathFullyQualified(path) && Directory.Exists(path) && seen.Add(path))
                            result.Add(new CloudFolder(System.IO.Path.GetFileName(path.TrimEnd('\\')), path, true));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't read the OneDrive accounts: {ex.Message}");
        }

        // No registry entries (an older OneDrive): fall back to the environment variables it sets.
        if (result.Count == 0)
        {
            foreach (var (variable, name) in new (string, string?)[] { ("OneDriveConsumer", "OneDrive - Personal"), ("OneDriveCommercial", null), ("OneDrive", null) })
            {
                var folder = Environment.GetEnvironmentVariable(variable);
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || !seen.Add(folder)) continue;
                result.Add(new CloudFolder(name ?? System.IO.Path.GetFileName(folder.TrimEnd('\\')), folder, false));
            }
        }
        return result;
    }

    /// <summary>Whether <paramref name="path"/> is a synced cloud folder or inside one (cheap: the roots are cached).</summary>
    public static bool IsInSyncRoot(string path)
    {
        foreach (var root in Roots())
        {
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && (path.Length == root.Length || path[root.Length] == '\\'))
                return true;
        }
        return false;
    }

    private static string[] Roots()
    {
        lock (Gate)
        {
            if (Environment.TickCount64 - _rootsReadAt < RootsLifetimeMs) return _roots;
            _rootsReadAt = Environment.TickCount64;
            _roots = ReadRoots();
            return _roots;
        }
    }

    /// <summary>
    /// Every cloud folder to list with the drives: OneDrive first (with its synced libraries), then
    /// the other providers registered with Windows (Synology Drive, Dropbox, ...), by the name
    /// they registered, as Explorer shows them.
    /// </summary>
    public static IReadOnlyList<CloudFolder> All()
    {
        var result = new List<CloudFolder>(OneDrive());
        var seen = new HashSet<string>(result.Select(f => f.Path.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        var explorerNames = ExplorerNames();
        foreach (var root in RegisteredRoots())
        {
            if (!seen.Add(root.Path.TrimEnd('\\')) || !Directory.Exists(root.Path)) continue;
            result.Add(explorerNames.TryGetValue(root.Path.TrimEnd('\\'), out var name) ? root with { Name = name } : root);
        }
        return result;
    }

    private const string ExplorerNameSpace = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Desktop\NameSpace";

    /// <summary>
    /// The names Explorer's navigation pane uses for cloud providers ("Synology Drive - DS923"),
    /// by folder. Some providers point that entry at a folder of shortcuts to their sync roots
    /// (Synology: "My Drive", "web"); those roots get the entry's name plus the shortcut's.
    /// Resolves shortcuts: call on an STA thread (the UI thread is one).
    /// </summary>
    private static Dictionary<string, string> ExplorerNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var nameSpace = Registry.CurrentUser.OpenSubKey(ExplorerNameSpace);
            foreach (var clsid in nameSpace?.GetSubKeyNames() ?? [])
            {
                using var cls = Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\" + clsid);
                using var bag = cls?.OpenSubKey(@"Instance\InitPropertyBag");
                if (cls?.GetValue(null) is not string name || bag?.GetValue("TargetFolderPath") is not string target || !Directory.Exists(target))
                    continue;
                names[target.TrimEnd('\\')] = name;

                var links = new List<(string Label, string Target)>();
                foreach (var link in Directory.EnumerateFiles(target, "*.lnk"))
                {
                    try
                    {
                        if (Shortcuts.GetTarget(link) is { } linked && Directory.Exists(linked))
                            links.Add((System.IO.Path.GetFileNameWithoutExtension(link), linked.TrimEnd('\\')));
                    }
                    catch (Exception)
                    {
                        // an unreadable shortcut: skip it
                    }
                }
                foreach (var (label, linked) in links)
                    names.TryAdd(linked, links.Count == 1 ? name : $"{name} ({label})");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn($"Couldn't read Explorer's cloud folder names: {ex.Message}");
        }
        return names;
    }

    /// <summary>Sync roots registered for the current user (SyncRootManager), with their display names.</summary>
    private static List<CloudFolder> RegisteredRoots()
    {
        var result = new List<CloudFolder>();
        try
        {
            var mySid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            using var manager = Registry.LocalMachine.OpenSubKey(SyncRootManager);
            foreach (var id in manager?.GetSubKeyNames() ?? [])
            {
                using var root = manager!.OpenSubKey(id);
                using var users = root?.OpenSubKey("UserSyncRoots");
                foreach (var sid in users?.GetValueNames() ?? [])
                {
                    if (mySid is not null && !string.Equals(sid, mySid, StringComparison.OrdinalIgnoreCase)) continue;
                    if (users!.GetValue(sid) is not string path || path.Length <= 3) continue;
                    // A plain name, or "@dll,-id" (a resource string): then the folder's own name.
                    var name = root!.GetValue("DisplayNameResource") as string;
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@'))
                        name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
                    result.Add(new CloudFolder(name, path.TrimEnd('\\'), false));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't read the cloud sync roots: {ex.Message}");
        }
        return result;
    }

    private static string[] ReadRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in RegisteredRoots()) roots.Add(root.Path);
        foreach (var folder in OneDrive()) roots.Add(folder.Path.TrimEnd('\\'));
        return [.. roots];
    }
}
