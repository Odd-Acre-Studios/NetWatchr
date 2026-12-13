using System.Text.Json;
using System.Text.Json.Serialization;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Settings;

/// <summary>
/// What NetWatchr remembers between runs (<c>settings.json</c>): where its window was, how its panes were sized, the
/// game folders Matt added and how he last launched. Nothing about the games it watched is kept here; that's what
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

    /// <summary>The game folders Matt added, in his order.</summary>
    public IReadOnlyList<string> GameFolders { get; init; } = [];

    /// <summary>How games were last launched (clients, headless, bots, latency, loss).</summary>
    public LaunchPlan Launch { get; init; } = new();

    /// <summary>Which monitor client windows are tiled on (its index in Windows' list); null for the primary.</summary>
    public int? TileMonitor { get; init; }

    /// <inheritdoc />
    public bool Equals(AppSettings? other) =>
        other is not null && Window == other.Window && ProcessListWidth.Equals(other.ProcessListWidth)
        && GameFolders.SequenceEqual(other.GameFolders, StringComparer.OrdinalIgnoreCase) && Launch == other.Launch && TileMonitor == other.TileMonitor;

    public override int GetHashCode() => HashCode.Combine(Window, ProcessListWidth, GameFolders.Count, Launch, TileMonitor);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The settings in a file's text; anything unreadable or out of range falls back to its default.</summary>
    public static AppSettings FromJson(string json)
    {
        AppSettings? read;
        try
        {
            read = JsonSerializer.Deserialize<AppSettings>(json, Options);
        }
        catch (JsonException)
        {
            return Default;
        }
        if (read is null)
            return Default;
        double width = double.IsFinite(read.ProcessListWidth)
            ? Math.Clamp(read.ProcessListWidth, MinimumProcessListWidth, MaximumProcessListWidth)
            : DefaultProcessListWidth;
        return read with
        {
            Window = WindowPlacementRules.Normalize(read.Window),
            ProcessListWidth = width,
            GameFolders = (read.GameFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Launch = (read.Launch ?? new LaunchPlan()).Valid(),
            TileMonitor = read.TileMonitor is >= 0 and < 16 ? read.TileMonitor : null,
        };
    }
}

/// <summary>Where settings live (a file in the app, memory in tests).</summary>
public interface ISettingsStore
{
    AppSettings Load();

    /// <summary>False if they couldn't be written.</summary>
    bool Save(AppSettings settings);
}
