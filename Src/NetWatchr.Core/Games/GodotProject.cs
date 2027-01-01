using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>Reads a Godot project's <c>project.godot</c> (its text; Platform does the reading from disk).</summary>
public static partial class GodotProjectReader
{
    public const string FileName = "project.godot";

    /// <summary>The project, or null with why it isn't one.</summary>
    /// <param name="project">The <c>project.godot</c>'s text.</param>
    /// <param name="netwatchr">Its <c>netwatchr.json</c>'s text, or null without one.</param>
    public static (GameProject? Game, string? Problem) Read(string folder, string project, string? netwatchr)
    {
        string? name = Setting(project, "config/name");
        if (string.IsNullOrWhiteSpace(name))
            return (null, FileName + " has no name (config/name)");
        GameManifest ours = GameManifest.None;
        if (netwatchr is not null)
        {
            (GameManifest? parsed, string? problem) = GameManifest.Parse(netwatchr);
            if (parsed is null)
                return (null, problem);
            ours = parsed;
        }
        string engine = EngineVersion().Match(project) is { Success: true } match ? match.Groups[1].Value : "?";
        return (new GameProject(folder, name, "", Setting(project, "config/version") ?? "?", engine, Networked: false)
        {
            Engine = GameEngine.Godot,
            Manifest = ours,
        }, null);
    }

    /// <summary>A text value of the project (<c>config/name="Example"</c>), or null.</summary>
    private static string? Setting(string project, string key)
    {
        string prefix = key + "=\"";
        string? line = project.Split('\n').Select(each => each.TrimEnd('\r', ' ')).FirstOrDefault(each => each.StartsWith(prefix, StringComparison.Ordinal));
        return line is { } found && found.Length > prefix.Length && found.EndsWith('"') ? found[prefix.Length..^1].Replace("\\\"", "\"") : null;
    }

    /// <summary>Godot lists its version among the project's features: <c>config/features=PackedStringArray("4.5", "Forward Plus")</c>.</summary>
    [GeneratedRegex(@"^config/features=.*?""(\d+\.\d+[^""]*)""", RegexOptions.Multiline)]
    private static partial Regex EngineVersion();
}
