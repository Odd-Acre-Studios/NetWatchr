using System.Text.Json;
using System.Text.Json.Serialization;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Settings;

/// <summary>
/// What NetWatchr remembers between runs (<c>settings.json</c>): where its window was, how its panes were sized, the
/// folders with games and apps, the games found there and how Matt last launched. Nothing about the games it watched is kept here; that's what
/// recordings are for.
/// </summary>
public sealed record AppSettings
{
    public const double DefaultProcessListWidth = 360;
    public const double MinimumProcessListWidth = 220;
    public const double MaximumProcessListWidth = 900;

    public static readonly AppSettings Default = new();

    /// <summary>The main window's placement, or null for the default (centered).</summary>
    public WindowPlacement? Window { get; init; }

    /// <summary>The process list's width (the splitter).</summary>
    public double ProcessListWidth { get; init; } = DefaultProcessListWidth;

    /// <summary>The one folder Matt's games are in, each in a folder of its own; null until it's known.</summary>
    public string? GamesFolder { get; init; }

    /// <summary>The one folder his apps are in; null until it's known.</summary>
    public string? AppsFolder { get; init; }

    /// <summary>The listed games' folders, in his order: those found, and any from before that sit elsewhere.</summary>
    public IReadOnlyList<string> GameFolders { get; init; } = [];

    /// <summary>
    /// Each game folder's product name when last read, so a game whose folder has gone (deleted, cloned again
    /// elsewhere) is known again in its new folder and keeps its place (Matt, 2026-12-20).
    /// </summary>
    public IReadOnlyDictionary<string, string> GameNames { get; init; } = new Dictionary<string, string>();

    /// <summary>The listed games Matt hid. Saved under the name it had when they were removed instead.</summary>
    [JsonPropertyName("removedGames")]
    public IReadOnlyList<string> HiddenGames { get; init; } = [];

    /// <summary>How games were last launched (clients, headless, bots, latency, loss).</summary>
    public LaunchPlan Launch { get; init; } = new();

    /// <summary>Which monitor client windows are tiled on (its index in Windows' list); null for the primary.</summary>
    public int? TileMonitor { get; init; }

    /// <summary>Whether the Games page starts a multiplayer session (a server and clients) rather than single player.</summary>
    public bool Multiplayer { get; init; }

    /// <summary>
    /// Each game's Build first choice (no, development, release), by its folder: kept, so it isn't silently back to
    /// "no" the next time (Matt played a stale build that way, 2026-12-16).
    /// </summary>
    public IReadOnlyDictionary<string, string> BuildFirst { get; init; } = new Dictionary<string, string>();

    /// <inheritdoc />
    public bool Equals(AppSettings? other) =>
        other is not null && Window == other.Window && ProcessListWidth.Equals(other.ProcessListWidth)
        && GameFolders.SequenceEqual(other.GameFolders, StringComparer.OrdinalIgnoreCase)
        && GamesFolder == other.GamesFolder && AppsFolder == other.AppsFolder && HiddenGames.SequenceEqual(other.HiddenGames, StringComparer.OrdinalIgnoreCase)
        && Launch == other.Launch && TileMonitor == other.TileMonitor
        && Multiplayer == other.Multiplayer && BuildFirst.Count == other.BuildFirst.Count && GameNames.Count == other.GameNames.Count
        && GameNames.All(pair => other.GameNames.TryGetValue(pair.Key, out string? name) && name == pair.Value)
        && BuildFirst.All(pair => other.BuildFirst.TryGetValue(pair.Key, out string? value) && value == pair.Value);

    public override int GetHashCode() => HashCode.Combine(Window, ProcessListWidth, GameFolders.Count, Launch, TileMonitor, Multiplayer, BuildFirst.Count);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The settings in a file's text, or null when it's damaged; a value out of range falls back to its default.</summary>
    public static AppSettings? FromJson(string json)
    {
        AppSettings? read;
        try
        {
            read = JsonSerializer.Deserialize<AppSettings>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
        if (read is null)
            return null;
        double width = double.IsFinite(read.ProcessListWidth)
            ? Math.Clamp(read.ProcessListWidth, MinimumProcessListWidth, MaximumProcessListWidth)
            : DefaultProcessListWidth;
        return read with
        {
            Window = WindowPlacementRules.Normalize(read.Window),
            ProcessListWidth = width,
            GameFolders = (read.GameFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            GamesFolder = string.IsNullOrWhiteSpace(read.GamesFolder) ? null : read.GamesFolder,
            AppsFolder = string.IsNullOrWhiteSpace(read.AppsFolder) ? null : read.AppsFolder,
            HiddenGames = (read.HiddenGames ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Launch = (read.Launch ?? new LaunchPlan()).Valid(),
            TileMonitor = read.TileMonitor is >= 0 and < 16 ? read.TileMonitor : null,
            GameNames = (read.GameNames ?? new Dictionary<string, string>())
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase),
            BuildFirst = (read.BuildFirst ?? new Dictionary<string, string>())
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is "no" or "development" or "release")
                .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase),
        };
    }
}

/// <summary>A settings file that couldn't be read.</summary>
/// <param name="KeptAs">Where it was moved, or null when it couldn't be (then nothing is saved over it).</param>
public sealed record SettingsProblem(string? KeptAs);

/// <summary>Where settings live (a file in the app, memory in tests).</summary>
public interface ISettingsStore
{
    AppSettings Load();

    /// <summary>Why <see cref="Load"/> gave the defaults though there was a file; null when all is well.</summary>
    SettingsProblem? Problem { get; }

    /// <summary>False if they couldn't be written.</summary>
    bool Save(AppSettings settings);
}
