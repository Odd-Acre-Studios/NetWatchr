using System.Text.Json;

namespace NetWatchr.Core.Games;

/// <summary>Reads an Unreal project's files (their text; Platform does the reading from disk).</summary>
public static class UnrealProjectReader
{
    private const string ProjectSection = "[/Script/EngineSettings.GeneralProjectSettings]";

    /// <summary>The project, or null with why it isn't one.</summary>
    /// <param name="name">The <c>.uproject</c> file's name without its extension, which its build targets are named for.</param>
    /// <param name="project">The <c>.uproject</c>'s text.</param>
    /// <param name="gameSettings"><c>Config/DefaultGame.ini</c>'s text, or null without one.</param>
    /// <param name="hasServer">Whether it has a dedicated server target (<c>Source/&lt;name&gt;Server.Target.cs</c>).</param>
    /// <param name="netwatchr">Its <c>netwatchr.json</c>'s text, or null without one.</param>
    /// <param name="engineFolder">Where an engine version is installed, or null when it isn't.</param>
    public static (GameProject? Game, string? Problem) Read(string folder, string name, string project, string? gameSettings, bool hasServer,
        string? netwatchr, Func<string, string?> engineFolder)
    {
        string? version;
        try
        {
            using JsonDocument document = JsonDocument.Parse(project);
            version = document.RootElement.TryGetProperty("EngineAssociation", out JsonElement engine) ? engine.GetString() : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return (null, name + ".uproject can't be read: " + exception.Message);
        }
        if (string.IsNullOrWhiteSpace(version))
            return (null, name + ".uproject names no engine version (EngineAssociation)");
        GameManifest ours = GameManifest.None;
        if (netwatchr is not null)
        {
            (GameManifest? parsed, string? problem) = GameManifest.Parse(netwatchr);
            if (parsed is null)
                return (null, problem);
            ours = parsed;
        }
        return (new GameProject(folder, Setting(gameSettings, "ProjectName") ?? name, Setting(gameSettings, "CompanyName") ?? "",
            Setting(gameSettings, "ProjectVersion") ?? "?", version, hasServer)
        {
            Engine = GameEngine.Unreal,
            EngineFolder = engineFolder(version) ?? "",
            ProjectName = name,
            Manifest = ours,
        }, null);
    }

    /// <summary>A value of the project's own section of <c>DefaultGame.ini</c>, or null.</summary>
    public static string? Setting(string? gameSettings, string key)
    {
        bool inside = false;
        foreach (string line in (gameSettings ?? "").Split('\n').Select(each => each.Trim()))
        {
            if (line.StartsWith('['))
                inside = line == ProjectSection;
            else if (inside && line.StartsWith(key + "=", StringComparison.Ordinal) && line.Length > key.Length + 1)
                return line[(key.Length + 1)..].Trim('"');
        }
        return null;
    }
}
