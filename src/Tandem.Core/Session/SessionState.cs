using System.Text.Json;
using System.Text.Json.Serialization;
using Tandem.Core.Diagnostics;
using Tandem.Core.Navigation;

namespace Tandem.Core.Session;

/// <summary>Everything needed to reopen Tandem the way it was: panes, tabs and window placement.</summary>
public sealed class SessionState
{
    public bool DualPane { get; set; }

    /// <summary>0 = left pane, 1 = right pane.</summary>
    public int ActivePane { get; set; }

    /// <summary>Width of the left pane as a fraction of both panes (0.15–0.85).</summary>
    public double LeftPaneFraction { get; set; } = 0.5;

    public List<PaneSession> Panes { get; set; } = [];

    public WindowPlacement? Window { get; set; }

    /// <summary>Repairs anything a hand-edited or partly written file could contain.</summary>
    public SessionState Sanitize()
    {
        Panes = Panes.Where(p => p is not null).Take(2).Select(p => p.Sanitize()).ToList();
        if (Panes.Count == 0) Panes.Add(new PaneSession());
        if (DualPane && Panes.Count < 2) Panes.Add(new PaneSession());
        if (!DualPane && Panes.Count > 1) Panes.RemoveRange(1, Panes.Count - 1);
        ActivePane = Math.Clamp(ActivePane, 0, Panes.Count - 1);
        LeftPaneFraction = double.IsFinite(LeftPaneFraction) ? Math.Clamp(LeftPaneFraction, 0.15, 0.85) : 0.5;
        if (Window is { Width: < 200 } or { Height: < 150 }) Window = null;
        return this;
    }
}

public sealed class PaneSession
{
    public List<string> Tabs { get; set; } = [Locations.Home];

    public int ActiveTab { get; set; }

    public PaneSession Sanitize()
    {
        Tabs = (Tabs ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Take(50).ToList();
        if (Tabs.Count == 0) Tabs.Add(Locations.Home);
        ActiveTab = Math.Clamp(ActiveTab, 0, Tabs.Count - 1);
        return this;
    }
}

/// <summary>Window position and size in physical pixels, plus whether it was maximized.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SessionState))]
internal sealed partial class SessionJsonContext : JsonSerializerContext;

/// <summary>
/// Saves and loads <see cref="SessionState"/> as JSON. Writes go to a temporary file first and
/// then replace the old one, so a crash mid-write can never leave a broken session behind.
/// </summary>
public static class SessionStore
{
    public static SessionState? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, SessionJsonContext.Default.SessionState)?.Sanitize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Ignoring unreadable session file {path}: {ex.Message}");
            return null;
        }
    }

    public static void Save(string path, SessionState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, SessionJsonContext.Default.SessionState));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not save session to {path}: {ex.Message}");
        }
    }
}
