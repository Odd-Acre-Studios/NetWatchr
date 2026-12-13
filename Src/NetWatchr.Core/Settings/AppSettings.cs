using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetWatchr.Core.Settings;

/// <summary>
/// What NetWatchr remembers between runs (<c>settings.json</c>): where its window was and how its panes were sized.
/// Nothing about the games it watched is kept here; that's what recordings are for.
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
        return read with { Window = WindowPlacementRules.Normalize(read.Window), ProcessListWidth = width };
    }
}

/// <summary>Where settings live (a file in the app, memory in tests).</summary>
public interface ISettingsStore
{
    AppSettings Load();

    /// <summary>False if they couldn't be written.</summary>
    bool Save(AppSettings settings);
}
