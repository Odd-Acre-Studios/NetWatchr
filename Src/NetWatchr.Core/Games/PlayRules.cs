using System.Globalization;
using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>Which player build: the normal one (Mono), or the occasional IL2CPP check build.</summary>
public enum Backend
{
    Mono,
    Il2Cpp,
}

/// <summary>How to start a single-player session.</summary>
public sealed record PlayPlan
{
    public Backend Backend { get; init; } = Backend.Mono;

    public bool Fullscreen { get; init; }

    /// <summary>Replays a session's random rolls (the seed its session.started line logged).</summary>
    public int? Seed { get; init; }

    /// <summary>No window, no graphics: Claude's check that the game starts, never a playtest.</summary>
    public bool Headless { get; init; }

    /// <summary>More arguments for the player.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];
}

/// <summary>
/// A single-player session: the player in a window (1600x900 unless its <c>netwatchr.json</c> says otherwise) (or full screen, or headless), its gameplay lines
/// (<c>[play]</c> events) and errors shown as they happen and saved in its own folder among the game's playtests
/// (<see cref="PlaytestsOf"/>): <c>&lt;UTC time&gt;/session.log</c>, with the full player log (<c>player.log</c>), a
/// networked game's background server (<c>server.log</c>) and whatever the game saves there itself (its screenshots,
/// told the folder with <c>-session</c>); the newest 20 kept.
/// </summary>
public static partial class PlayRules
{
    public const int SessionsKept = 20;
    public const string PlayPrefix = "[play] ";

    public static string BuildFolder(GameProject game, Backend backend) =>
        backend == Backend.Il2Cpp ? Path.Combine(game.Folder, "Build", "Win64-IL2CPP") : game.BuildFolder;

    public static string Executable(GameProject game, Backend backend) =>
        game.Engine == GameEngine.Unreal ? game.Executable : Path.Combine(BuildFolder(game, backend), game.Product + ".exe");

    /// <summary>The file that's there once this build is made (<see cref="GameProject.BuildOutput"/>).</summary>
    public static string BuildOutput(GameProject game, Backend backend) =>
        game.Engine == GameEngine.Unreal ? game.BuildOutput : Executable(game, backend);

    /// <summary>What a playtest builds: a development build for a networked game (its F1 latency needs one), else the normal one.</summary>
    public static BuildKind BuildFor(GameProject game, Backend backend) =>
        backend == Backend.Il2Cpp ? BuildKind.Il2Cpp : game.Networked || game.Engine == GameEngine.Unreal ? BuildKind.Development : BuildKind.Release;

    /// <param name="sessionFolder">The session's own folder, passed to the game as <c>-session</c> (not for a headless check).</param>
    public static IReadOnlyList<string> Arguments(GameProject game, PlayPlan plan, string? headlessLog, string? sessionFolder = null)
    {
        if (game.Engine == GameEngine.Unreal)
        {
            string? log = plan.Headless ? headlessLog ?? HeadlessLog(game) : sessionFolder is null ? headlessLog : Path.Combine(sessionFolder, PlayerLogName);
            return UnrealRules.Play(game, plan, log, plan.Headless ? null : sessionFolder);
        }
        var arguments = new List<string>();
        // A watched session's player writes its log into the session's folder, beside its screenshots and its background
        // server's log (which goes beside the player's), so everything of a session is in one place while it runs.
        if (!plan.Headless && sessionFolder is not null)
            arguments.AddRange(["-session", sessionFolder, "-logFile", Path.Combine(sessionFolder, PlayerLogName)]);
        if (plan.Headless)
            arguments.AddRange(["-batchmode", "-nographics", "-logFile", headlessLog ?? HeadlessLog(game)]);
        else if (plan.Fullscreen)
            arguments.AddRange(["-screen-fullscreen", "1"]);
        else
            arguments.AddRange(["-screen-fullscreen", "0", "-screen-width", game.Manifest.WindowWidth.ToString(CultureInfo.InvariantCulture),
                "-screen-height", game.Manifest.WindowHeight.ToString(CultureInfo.InvariantCulture)]);
        if (plan.Seed is int seed)
            arguments.AddRange(["-seed", seed.ToString(CultureInfo.InvariantCulture)]);
        arguments.AddRange(plan.Extra);
        if (game.Networked)
            arguments.AddRange(["--loadNetworkSimulatorJsonFile", LaunchRules.SimulatorProfilePath(game)]);
        return arguments;
    }

    /// <summary>A headless check's own log, never the player log a played session writes: among the game's playtests.</summary>
    public static string HeadlessLog(GameProject game) => Path.Combine(PlaytestsOf(game), "player-headless.log");

    /// <summary>
    /// The folder of the game's playtest sessions (<see cref="GameProject.PlaytestsFolder"/>); a project made without a
    /// loader (a test) uses a "playtests" folder in the system's temporary folder, never the project's own folder.
    /// </summary>
    public static string PlaytestsOf(GameProject game) =>
        game.PlaytestsFolder.Length > 0 ? game.PlaytestsFolder : Path.Combine(Path.GetTempPath(), "NetWatchr", "playtests", game.Product);

    /// <summary>The player's log in a session's folder.</summary>
    public const string PlayerLogName = "player.log";

    /// <summary>A single-player session's folder, named for its UTC start.</summary>
    public static string SessionFolder(GameProject game, string stamp) => Path.Combine(PlaytestsOf(game), stamp);

    /// <summary>What a line of the game's log shows (an event without its prefix, or a problem), or null for the rest.</summary>
    public static PlayLine? Shown(GameProject game, string line) =>
        game.Engine == GameEngine.Unreal ? UnrealRules.Shown(line)
            : line.Length > 0 && IsShown(line) ? new PlayLine(SessionText(line), IsProblem(line)) : null;

    /// <summary>The game's own events, and anything that looks like a problem.</summary>
    public static bool IsShown(string line) =>
        line.StartsWith(PlayPrefix, StringComparison.Ordinal) || ((line.Contains("Exception", StringComparison.Ordinal)
        || line.Contains("error", StringComparison.Ordinal) || line.Contains("Error", StringComparison.Ordinal)) && !IsOnlyTrace(line));

    /// <summary>
    /// A line of a stack trace, whose method may be named for errors without one having happened: Unity writes the trace of ordinary messages
    /// too (Unity.Entities.World:GetOrCreateSystemsAndLogException). Its own Debug:LogError stays: the error's text may not say that it is one.
    /// </summary>
    private static bool IsOnlyTrace(string line) => TraceLine().IsMatch(line) && !line.Contains("Debug:Log", StringComparison.Ordinal);

    [GeneratedRegex(@"^[\w.+`/<>\[\]]+:[\w.`<>\[\],]+ ?\(.*\)")]
    private static partial Regex TraceLine();

    /// <summary>Not one of the game's events: shown as a problem.</summary>
    public static bool IsProblem(string line) => !line.StartsWith(PlayPrefix, StringComparison.Ordinal);

    /// <summary>How a shown line is saved: an event without its prefix ("12.3 node.gathered ..."), anything else as it is.</summary>
    public static string SessionText(string line) => line.StartsWith(PlayPrefix, StringComparison.Ordinal) ? line[PlayPrefix.Length..] : line;

    public static string Stamp(DateTimeOffset startedUtc) => startedUtc.UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

    /// <summary>What the folder of a multiplayer session ends in.</summary>
    public const string NetSuffix = "-net";

    /// <summary>What the folder of a driven game ends in (<see cref="Driving.DriveSession"/>).</summary>
    public const string DriveSuffix = "-drive";

    /// <summary>Whether a folder is a single-player session's: only those count toward <see cref="SessionsKept"/>.</summary>
    public static bool IsSinglePlayer(string folderName) =>
        StartedAt(folderName) is not null && !folderName.EndsWith(NetSuffix, StringComparison.Ordinal) && !folderName.EndsWith(DriveSuffix, StringComparison.Ordinal);

    /// <summary>When the session whose folder has this name started, whichever kind it is; null for any other folder.</summary>
    public static DateTimeOffset? StartedAt(string folderName) =>
        DateTime.TryParseExact(Unsuffixed(folderName), "yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime started)
            ? new DateTimeOffset(started, TimeSpan.Zero)
            : null;

    private static string Unsuffixed(string folderName) =>
        new[] { NetSuffix, DriveSuffix }.FirstOrDefault(each => folderName.EndsWith(each, StringComparison.Ordinal)) is { } suffix ? folderName[..^suffix.Length] : folderName;

    public static string Header(GameProject game, DateTimeOffset startedUtc, string repository, string commit, bool dirty, Backend backend) =>
        "# Playtest of " + game.Product + ", started " + startedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC\n"
        + "# Repo " + repository + " at " + commit + (dirty ? " (with uncommitted changes)" : "") + "; game version " + game.Version + "; "
        + (game.Engine == GameEngine.Unreal ? "Unreal" : backend == Backend.Il2Cpp ? "IL2CPP" : "Mono") + " build\n"
        + "# Times are seconds since the session started.";

    /// <summary>
    /// Which saved sessions to delete before a new one starts, so the newest <see cref="SessionsKept"/> remain with
    /// it: by their file names (<c>&lt;UTC&gt;.log</c>), oldest first.
    /// </summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<string> sessionNames) =>
        sessionNames.OrderByDescending(name => name, StringComparer.Ordinal).Skip(SessionsKept - 1).ToList();
}
