using System.Text.Json.Nodes;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Driving;

/// <summary>
/// Playing a release, which has no kit in it. Windows hands a mouse and keys only to the desktop somebody is looking at, so nothing outside the game can press anything in
/// it. So a copy of the release is played, with the kit beside the game's own files: Unity is told of it in the two lists of what it loads and starts.
/// </summary>
public static class ReleasePlay
{
    public const string FolderName = "release";
    public const string KitFile = GameProject.KitAssembly + ".dll";

    /// <summary>The type Unity gives every assembly of a game's own.</summary>
    private const int GameAssembly = 16;

    private const int BeforeTheFirstScene = 1;
    private const int BeforeAnythingElse = 4;

    public static string DataFolder(string build, GameProject game) => Path.Combine(build, game.Product + "_Data");

    public static string AssembliesFolder(string build, GameProject game) => Path.Combine(DataFolder(build, game), "Managed");

    /// <summary>Why these steps can't be done in a release, or null.</summary>
    public static string? Problem(IReadOnlyList<DriveStep> steps) => steps.FirstOrDefault(each => each.OnServer || each is CommandStep or EventStep) switch
    {
        null => null,
        EventStep step => "\"" + step.Text + "\": a release doesn't tell NetWatchr its events. Wait for words instead, with see or gone.",
        { } step => "\"" + step.Text + "\": a release has no F1 commands.",
    };

    /// <summary><c>ScriptingAssemblies.json</c> with the kit in it.</summary>
    public static string WithAssembly(string json)
    {
        JsonNode list = JsonNode.Parse(json)!;
        list["names"]!.AsArray().Add(KitFile);
        list["types"]!.AsArray().Add(GameAssembly);
        return list.ToJsonString();
    }

    /// <summary><c>RuntimeInitializeOnLoads.json</c> with the kit's silence and its start in it.</summary>
    public static string WithStarts(string json)
    {
        JsonNode list = JsonNode.Parse(json)!;
        foreach ((string type, string method, int when) in new[] { ("GameKit", "HushFirst", BeforeAnythingElse), ("Attached", "Begin", BeforeTheFirstScene) })
        {
            list["root"]!.AsArray().Add(new JsonObject
            {
                ["assemblyName"] = GameProject.KitAssembly, ["nameSpace"] = "OddAcre.NetWatchr", ["className"] = type, ["methodName"] = method, ["loadTypes"] = when, ["isUnityClass"] = false,
            });
        }
        return list.ToJsonString();
    }

    /// <summary>What the compiler is asked: the kit against the release's own assemblies, so that one that doesn't fit them never starts.</summary>
    public static string CompilerAnswers(string output, IEnumerable<string> assemblies, IEnumerable<string> sources) => string.Join('\n',
    [
        "-target:library", "-nostdlib+", "-langversion:9.0", "-nullable:enable", "-optimize+", "-deterministic", "-nologo", "-nowarn:1701,1702,0649",
        "-define:UNITY_STANDALONE_WIN;NETWATCHR_ATTACHED", "-out:\"" + output + "\"",
        .. assemblies.Select(each => "-r:\"" + each + "\""), .. sources.Select(each => "\"" + each + "\""),
    ]);
}
