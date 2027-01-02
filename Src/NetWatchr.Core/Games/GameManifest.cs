using System.Text.Json;
using NetWatchr.Core.Checks;

namespace NetWatchr.Core.Games;

/// <summary>
/// What a game says about itself to NetWatchr, in <c>netwatchr.json</c> at its repository's root (Matt, 2026-12-21:
/// NetWatchr finds games and their settings on its own). Everything in it is optional: a game without one is checked
/// by the generic rules only, uses the tooling namespace read from its assemblies, and plays in a 1600 x 900 window.
/// </summary>
/// <param name="Checks">The gameplay check rules it turns on (<see cref="NetworkCheck.OptionalRules"/>).</param>
/// <param name="Tooling">Its tooling namespace, when its assemblies can't say (<see cref="GameProject.Tooling"/>).</param>
/// <param name="WindowWidth">A watched player's window size.</param>
/// <param name="SinglePlayerOnServer">
/// Whether its single player is a dedicated server and one client (<c>"singlePlayer": "server"</c>): a game that is only ever
/// played on a server (Matt, 2026-12-27). Without it, the game is started by itself and does as it likes.
/// </param>
public sealed record GameManifest(IReadOnlySet<string> Checks, string? Tooling = null, int WindowWidth = GameManifest.DefaultWidth,
    int WindowHeight = GameManifest.DefaultHeight, bool SinglePlayerOnServer = false)
{
    public const string FileName = "netwatchr.json";

    /// <summary>
    /// Folders, from the repository's root, with tests that run in plain .NET without the engine (<c>"dotnetTests": ["tools/rules-tests"]</c>).
    /// </summary>
    public IReadOnlyList<string> DotnetTests { get; init; } = [];

    /// <summary>
    /// Names of the game's own code, such as an assembly or a class, that only development builds may hold (<c>"developmentOnly": ["DebugPanel"]</c>).
    /// NetWatchr's telemetry needs no mention.
    /// </summary>
    public IReadOnlyList<string> DevelopmentOnly { get; init; } = [];

    /// <summary>
    /// Unreal: whether the packaged Windows game carries its own dedicated server for playing alone (<c>"builtInServer": true</c>; Matt, 2027-01-01). A Unity game says
    /// it by declaring a server part in <c>architecture/modules.json</c>.
    /// </summary>
    public bool BuiltInServer { get; init; }

    public const int DefaultWidth = 1600;
    public const int DefaultHeight = 900;

    /// <summary>A game without a manifest.</summary>
    public static GameManifest None { get; } = new(new HashSet<string>(StringComparer.Ordinal));

    /// <summary>The manifest in a <c>netwatchr.json</c>'s text, or null and what's wrong with it.</summary>
    public static (GameManifest? Manifest, string? Problem) Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException exception)
        {
            return (null, FileName + " isn't JSON: " + exception.Message);
        }
        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, FileName + " must be one JSON object");

            var checks = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("checks", out JsonElement list))
            {
                if (list.ValueKind != JsonValueKind.Array)
                    return (null, FileName + ": checks must be a list of rule names");
                foreach (JsonElement item in list.EnumerateArray())
                {
                    string? name = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                    if (name is null || !NetworkCheck.OptionalRules.ContainsKey(name))
                        return (null, FileName + ": unknown check rule " + (name is null ? item.ToString() : "'" + name + "'")
                            + " (known: " + string.Join(", ", NetworkCheck.OptionalRules.Keys) + ")");
                    checks.Add(name);
                }
            }

            string? tooling = null;
            if (root.TryGetProperty("tooling", out JsonElement toolingElement))
            {
                tooling = toolingElement.ValueKind == JsonValueKind.String ? toolingElement.GetString() : null;
                if (string.IsNullOrWhiteSpace(tooling))
                    return (null, FileName + ": tooling must be a namespace, such as OddAcre.FireflyRow.Tooling");
            }

            bool onServer = false;
            if (root.TryGetProperty("singlePlayer", out JsonElement single))
            {
                onServer = single.ValueKind == JsonValueKind.String && single.GetString() == "server";
                if (!onServer)
                    return (null, FileName + ": singlePlayer can only be \"server\" (leave it out for a game that runs by itself)");
            }

            int width = DefaultWidth, height = DefaultHeight;
            if (root.TryGetProperty("window", out JsonElement window))
            {
                if (window.ValueKind != JsonValueKind.Object || !Size(window, "width", out width) || !Size(window, "height", out height))
                    return (null, FileName + ": window must be { \"width\": 640 to 7680, \"height\": 360 to 4320 }");
            }

            bool builtInServer = false;
            if (root.TryGetProperty("builtInServer", out JsonElement builtIn))
            {
                if (builtIn.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return (null, FileName + ": builtInServer must be true or false");
                builtInServer = builtIn.GetBoolean();
            }

            List<string> dotnetTests = [];
            if (root.TryGetProperty("dotnetTests", out JsonElement folders))
            {
                if (folders.ValueKind != JsonValueKind.Array)
                    return (null, FileName + ": dotnetTests must be a list of folders");
                foreach (JsonElement item in folders.EnumerateArray())
                {
                    string folder = item.ValueKind == JsonValueKind.String ? item.GetString()! : "";
                    if (folder.Length == 0 || folder.Contains('\\') || folder.Contains(':') || folder.Split('/').Any(part => part is "" or "." or ".."))
                        return (null, FileName + ": dotnetTests must be folders in the repository, with forward slashes, such as tools/rules-tests");
                    dotnetTests.Add(folder);
                }
            }

            List<string> developmentOnly = [];
            if (root.TryGetProperty("developmentOnly", out JsonElement names))
            {
                if (names.ValueKind != JsonValueKind.Array || names.EnumerateArray().Any(each => each.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(each.GetString())))
                    return (null, FileName + ": developmentOnly must be a list of names in the game's code, such as DebugPanel");
                developmentOnly.AddRange(names.EnumerateArray().Select(each => each.GetString()!));
            }
            return (new GameManifest(checks, tooling, width, height, onServer) { DotnetTests = dotnetTests, DevelopmentOnly = developmentOnly, BuiltInServer = builtInServer }, null);
        }
    }

    private static bool Size(JsonElement window, string name, out int value)
    {
        value = 0;
        if (!window.TryGetProperty(name, out JsonElement element) || !element.TryGetInt32(out value))
            return false;
        return name == "width" ? value is >= 640 and <= 7680 : value is >= 360 and <= 4320;
    }
}
