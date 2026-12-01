using System.Text.Json;
using System.Text.Json.Serialization;
using Tandem.Core.Diagnostics;

namespace Tandem.Core.Session;

/// <summary>Follow Explorer's own setting, or override it in Tandem.</summary>
public enum ExplorerOverride
{
    FollowExplorer,
    Show,
    Hide,
}

public enum ShellChoice
{
    /// <summary>PowerShell 7 when installed, otherwise Windows PowerShell.</summary>
    Automatic,
    PowerShell7,
    WindowsPowerShell,
}

public enum StartupMode
{
    /// <summary>Reopen the tabs from last time.</summary>
    RestoreTabs,
    Home,
}

/// <summary>The user's preferences (Settings page and a few remembered layout choices).</summary>
public sealed class AppSettings
{
    public const double DefaultSidebarWidth = 248;
    public const double MinSidebarWidth = 160;
    public const double MaxSidebarWidth = 520;

    public double SidebarWidth { get; set; } = DefaultSidebarWidth;

    /// <summary>The user's order of drives and cloud folders in the sidebar (paths; unknown ones go last).</summary>
    public List<string> DriveOrder { get; set; } = [];

    /// <summary>Names the user gave to drives and cloud folders in the sidebar, by path.</summary>
    public Dictionary<string, string> CustomNames { get; set; } = [];

    public ExplorerOverride HiddenFiles { get; set; }

    public ExplorerOverride FileExtensions { get; set; }

    public ShellChoice Shell { get; set; }

    public StartupMode Startup { get; set; }

    /// <summary>The preview pane (Alt+P) is open, and how wide it is.</summary>
    public bool PreviewPane { get; set; }

    public double PreviewWidth { get; set; } = 360;

    /// <summary>Ask before moving files to the Recycle Bin (Explorer stopped asking by default).</summary>
    public bool ConfirmRecycle { get; set; }

    public string? CustomName(string path) =>
        CustomNames.TryGetValue(Key(path), out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;

    public static string Key(string path) => path.TrimEnd('\\').ToUpperInvariant();

    public AppSettings Sanitize()
    {
        SidebarWidth = double.IsFinite(SidebarWidth) ? Math.Clamp(SidebarWidth, MinSidebarWidth, MaxSidebarWidth) : DefaultSidebarWidth;
        PreviewWidth = double.IsFinite(PreviewWidth) ? Math.Clamp(PreviewWidth, 200, 1200) : 360;
        DriveOrder = (DriveOrder ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(Key).Distinct().ToList();
        CustomNames = (CustomNames ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .GroupBy(p => Key(p.Key)).ToDictionary(g => g.Key, g => g.Last().Value.Trim());
        if (!Enum.IsDefined(HiddenFiles)) HiddenFiles = ExplorerOverride.FollowExplorer;
        if (!Enum.IsDefined(FileExtensions)) FileExtensions = ExplorerOverride.FollowExplorer;
        if (!Enum.IsDefined(Shell)) Shell = ShellChoice.Automatic;
        if (!Enum.IsDefined(Startup)) Startup = StartupMode.RestoreTabs;
        return this;
    }
}

/// <summary>Loads settings.json, applies changes and saves them right away; tells listeners.</summary>
public sealed class SettingsStore
{
    private readonly string _file;

    public SettingsStore(string file)
    {
        _file = file;
        Current = Load(file) ?? new AppSettings();
    }

    public AppSettings Current { get; }

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    public void Update(Action<AppSettings> change)
    {
        change(Current);
        Current.Sanitize();
        Save();
        Changed?.Invoke();
    }

    /// <summary>Changes something that doesn't need listeners (e.g. the sidebar width while dragging).</summary>
    public void UpdateQuietly(Action<AppSettings> change)
    {
        change(Current);
        Current.Sanitize();
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJsonContext.Default.AppSettings));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not save settings: {ex.Message}");
        }
    }

    private static AppSettings? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJsonContext.Default.AppSettings)?.Sanitize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Ignoring unreadable settings {file}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Orders sidebar entries by the user's saved order; new ones keep their natural place at the end.</summary>
public static class SidebarOrder
{
    public static List<T> Apply<T>(IEnumerable<T> items, Func<T, string> path, IReadOnlyList<string> saved)
    {
        var rank = new Dictionary<string, int>();
        for (var i = 0; i < saved.Count; i++) rank.TryAdd(saved[i], i);
        return items
            .Select((item, index) => (item, index, rank: rank.TryGetValue(AppSettings.Key(path(item)), out var r) ? r : int.MaxValue))
            .OrderBy(x => x.rank).ThenBy(x => x.index)
            .Select(x => x.item)
            .ToList();
    }

    /// <summary>The new saved order after moving <paramref name="path"/> by <paramref name="delta"/> places, or null if it can't move.</summary>
    public static List<string>? Move(IReadOnlyList<string> shownPaths, string path, int delta)
    {
        var keys = shownPaths.Select(AppSettings.Key).ToList();
        var index = keys.IndexOf(AppSettings.Key(path));
        var target = index + delta;
        if (index < 0 || delta == 0 || target < 0 || target >= keys.Count) return null;
        var key = keys[index];
        keys.RemoveAt(index);
        keys.Insert(target, key);
        return keys;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
