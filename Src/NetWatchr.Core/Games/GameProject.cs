using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>The engine a game is made with: what builds it, and the command lines its processes take.</summary>
public enum GameEngine
{
    Unity,
    Unreal,
    Godot,
}

/// <summary>
/// A game NetWatchr knows: a project's folder, read from its own project files (never from
/// NetWatchr's settings, so a version bump or an engine upgrade shows at once).
/// </summary>
/// <param name="Folder">The project's root (where <c>ProjectSettings/</c> or the <c>.uproject</c> is).</param>
/// <param name="Product">The player's name (<c>productName</c>; Unreal's <c>ProjectName</c>); a Unity player's executable has it too.</param>
/// <param name="Version">The game's version (<c>bundleVersion</c>; Unreal's <c>ProjectVersion</c>).</param>
/// <param name="EngineVersion">The engine it's built with (<c>ProjectVersion.txt</c>; the <c>.uproject</c>'s <c>EngineAssociation</c>).</param>
/// <param name="Networked">Whether it uses Unity Netcode, or has an Unreal server target: only then is there a server and clients to launch.</param>
/// <param name="Tooling">
/// The namespace of the game's shared tooling assemblies (its build script in <c>.Editor</c>, NetWatchr's telemetry in
/// <c>.Telemetry</c>), read from its assembly definitions or its <c>netwatchr.json</c>: a game's own, such as
/// <c>OddAcre.FireflyRow.Tooling</c>.
/// </param>
public sealed record GameProject(string Folder, string Product, string Company, string Version, string EngineVersion, bool Networked,
    string Tooling = GameProject.TemplateTooling)
{
    /// <summary>The tooling namespace of the Odd Acre game template (unity-game-template), for a project that names none.</summary>
    public const string TemplateTooling = "OddAcre.Template.Tooling";

    public GameEngine Engine { get; init; } = GameEngine.Unity;

    /// <summary>Why NetWatchr can't build or start it, or null when it can: Godot games are only found so far (2027-01-01).</summary>
    public string? Unsupported => Engine == GameEngine.Godot ? "NetWatchr can't build or start Godot games yet." : null;

    /// <summary>Unreal: where its engine is installed (empty when it isn't).</summary>
    public string EngineFolder { get; init; } = "";

    /// <summary>Unreal: its <c>.uproject</c>'s name, which its build targets are named for.</summary>
    public string ProjectName { get; init; } = "";

    public string ProjectFile => Path.Combine(Folder, ProjectName + ".uproject");

    public string EngineBinaries => Path.Combine(EngineFolder, "Engine", "Binaries", "Win64");

    /// <summary>The class whose static methods make each kind of build (<c>-executeMethod</c>).</summary>
    public string BuildScript => Tooling + ".Editor.BuildScript";

    /// <summary>The assembly that is NetWatchr's telemetry: in a development build and in no other.</summary>
    public string TelemetryAssembly => HasKit ? KitAssembly : Tooling + ".Telemetry";

    /// <summary>The Unity kit's assembly, and each kit's folder in a game.</summary>
    public const string KitAssembly = "OddAcre.NetWatchr.Kit";
    public const string UnityKitFolder = "Packages/com.oddacre.netwatchr";
    public const string UnrealKitFolder = "Plugins/" + UnrealKit;

    /// <summary>The Unreal kit's plugin and module.</summary>
    public const string UnrealKit = "OddAcreNetWatchr";

    /// <summary>Whether NetWatchr's kit is installed in it (<c>netwatchr-cli kit install</c>).</summary>
    public bool HasKit { get; init; }

    /// <summary>
    /// Where the Odd Acre build script puts the Windows player (BuildScript.OutputFolder), or Unreal its modules.
    /// </summary>
    public string BuildFolder => Engine == GameEngine.Unreal ? Path.Combine(Folder, "Binaries", "Win64") : Path.Combine(Folder, "Build", "Win64");

    /// <summary>What a client runs: the Unity player, or the Unreal engine (given the project).</summary>
    public string Executable => Engine == GameEngine.Unreal ? Path.Combine(EngineBinaries, "UnrealEditor.exe") : Path.Combine(BuildFolder, Product + ".exe");

    /// <summary>The file that's there once the game is built, as new as its last build: Unity's player, or <see cref="UnrealBuilder"/>'s mark.</summary>
    public string BuildOutput => Engine == GameEngine.Unreal ? Path.Combine(BuildFolder, "netwatchr-build.txt") : Executable;

    /// <summary>
    /// Where a networked game's Linux dedicated server goes (BuildScript.LinuxServerOutputFolder): run in a container,
    /// never as a Windows process (Matt, 2026-12-14).
    /// </summary>
    public string ServerBuildFolder => Path.Combine(Folder, "Build", "LinuxServer");

    /// <summary>The server's executable, inside its folder, as the container runs it.</summary>
    public string ServerExecutableName => Engine == GameEngine.Unreal ? ProjectName + "/Binaries/Linux/" + ProjectName + "Server" : Product + ".x86_64";

    /// <summary>Where the release's server goes: with Unity into the game's folder, for people who run one.</summary>
    public string ShippedServerFolder => Engine == GameEngine.Unreal ? Path.Combine(Folder, "Build", "LinuxServer-Release") : Path.Combine(BuildFolder, "LinuxServer");

    /// <summary>Unreal: where its packaged Windows game goes, a development one and what ships.</summary>
    public string PackageFolder(bool release) => Path.Combine(Folder, "Build", release ? "Release" : "WindowsClient");

    /// <summary>
    /// Where a networked game's Linux client goes (BuildScript.LinuxClientOutputFolder): the bots of a check on Linux,
    /// in containers beside the server (CI's Linux runner).
    /// </summary>
    public string LinuxClientBuildFolder => Path.Combine(Folder, "Build", "LinuxClient");

    /// <summary>The project's own Logs/ (ignored by git), where its scripts keep build logs.</summary>
    public string LogsFolder => Path.Combine(Folder, "Logs");

    /// <summary>
    /// Where this game's playtest sessions go: NetWatchr's own data folder, under the game's product name, never the
    /// project's folder (Matt, 2026-12-20: "I should be able to blow away the repo, reclone it somewhere else on the
    /// machine, and NetWatchr shouldn't even notice"). Set when the project is loaded (<c>GameProjectLoader</c>).
    /// </summary>
    public string PlaytestsFolder { get; init; } = "";

    /// <summary>What the game's <c>netwatchr.json</c> says (<see cref="GameManifest.None"/> without one).</summary>
    public GameManifest Manifest { get; init; } = GameManifest.None;
}

/// <summary>Reads a Unity project's files (their text; Platform does the reading from disk).</summary>
public static partial class GameProjectReader
{
    /// <summary>The project, or null with why it isn't one.</summary>
    /// <param name="assemblies">The names of the project's assembly definitions (<c>Assets/**/*.asmdef</c>), to find its tooling.</param>
    /// <param name="netwatchr">Its <c>netwatchr.json</c>'s text (<see cref="GameManifest"/>), or null without one.</param>
    public static (GameProject? Game, string? Problem) Read(string folder, string? projectVersion, string? projectSettings, string? manifest,
        IEnumerable<string>? assemblies = null, string? netwatchr = null)
    {
        if (projectVersion is null || projectSettings is null)
            return (null, "not a Unity project (no ProjectSettings/ProjectVersion.txt or ProjectSettings.asset)");
        string? unity = EditorVersion(projectVersion);
        string? product = Setting(projectSettings, "productName");
        if (unity is null || string.IsNullOrWhiteSpace(product))
            return (null, "its project settings have no editor version or product name");
        GameManifest ours = GameManifest.None;
        if (netwatchr is not null)
        {
            (GameManifest? parsed, string? problem) = GameManifest.Parse(netwatchr);
            if (parsed is null)
                return (null, problem);
            ours = parsed;
        }
        return (new GameProject(folder, product, Setting(projectSettings, "companyName") ?? "", Setting(projectSettings, "bundleVersion") ?? "?",
            unity, manifest is not null && UsesNetcode(manifest), ours.Tooling ?? ToolingOf(assemblies ?? [])) { Manifest = ours }, null);
    }

    /// <summary>
    /// The tooling namespace: the one assembly named <c>&lt;tooling&gt;.Telemetry</c> (the template's layout), else the
    /// template's own name, so a project that can't be read that way builds as before.
    /// </summary>
    public static string ToolingOf(IEnumerable<string> assemblies)
    {
        const string suffix = ".Telemetry";
        List<string> found = assemblies.Where(name => name.EndsWith(suffix, StringComparison.Ordinal))
            .Select(name => name[..^suffix.Length]).Distinct(StringComparer.Ordinal).ToList();
        return found.Count == 1 ? found[0] : GameProject.TemplateTooling;
    }

    public static string? EditorVersion(string projectVersion) =>
        EditorVersionLine().Match(projectVersion) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>A top-level player setting (<c>  productName: Firefly Row</c>).</summary>
    public static string? Setting(string projectSettings, string name)
    {
        foreach (string line in projectSettings.Split('\n'))
        {
            string trimmed = line.TrimEnd('\r');
            string prefix = "  " + name + ": ";
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
                return trimmed[prefix.Length..].Trim();
        }
        return null;
    }

    public static bool UsesNetcode(string manifest) => manifest.Contains("\"com.unity.netcode\"", StringComparison.Ordinal);

    [GeneratedRegex(@"^m_EditorVersion:\s*(\S+)", RegexOptions.Multiline)]
    private static partial Regex EditorVersionLine();
}
