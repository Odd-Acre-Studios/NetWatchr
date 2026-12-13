using System.Globalization;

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
/// A single-player session, as the Odd Acre template's <c>play.ps1</c> ran it: the player in a 1600x900 window (or full
/// screen, or headless), its gameplay lines (<c>[play]</c> events) and errors shown as they happen and saved, with its
/// full player log, in the game's <c>Logs/playtests/&lt;UTC time&gt;.log</c>; the newest 20 kept.
/// </summary>
public static class PlayRules
{
    public const int SessionsKept = 20;
    public const string PlayPrefix = "[play] ";

    public static string BuildFolder(GameProject game, Backend backend) =>
        backend == Backend.Il2Cpp ? Path.Combine(game.Folder, "Build", "Win64-IL2CPP") : game.BuildFolder;

    public static string Executable(GameProject game, Backend backend) => Path.Combine(BuildFolder(game, backend), game.Product + ".exe");

    /// <summary>What a playtest builds: a development build for a networked game (its F1 latency needs one), else the normal one.</summary>
    public static BuildKind BuildFor(GameProject game, Backend backend) =>
        backend == Backend.Il2Cpp ? BuildKind.Il2Cpp : game.Networked ? BuildKind.Development : BuildKind.Release;

    public static IReadOnlyList<string> Arguments(GameProject game, PlayPlan plan, string? headlessLog)
    {
        var arguments = new List<string>();
        if (plan.Headless)
            arguments.AddRange(["-batchmode", "-nographics", "-logFile", headlessLog ?? HeadlessLog(game)]);
        else if (plan.Fullscreen)
            arguments.AddRange(["-screen-fullscreen", "1"]);
        else
            arguments.AddRange(["-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900"]);
        if (plan.Seed is int seed)
            arguments.AddRange(["-seed", seed.ToString(CultureInfo.InvariantCulture)]);
        arguments.AddRange(plan.Extra);
        if (game.Networked)
            arguments.AddRange(["--loadNetworkSimulatorJsonFile", LaunchRules.SimulatorProfilePath(game)]);
        return arguments;
    }

    /// <summary>A headless check's own log, never the player log a played session writes.</summary>
    public static string HeadlessLog(GameProject game) => Path.Combine(game.LogsFolder, "player-headless.log");

    /// <summary>The game's own events, and anything that looks like a problem.</summary>
    public static bool IsShown(string line) =>
        line.StartsWith(PlayPrefix, StringComparison.Ordinal) || line.Contains("Exception", StringComparison.Ordinal)
        || line.Contains("error", StringComparison.Ordinal) || line.Contains("Error", StringComparison.Ordinal);

    /// <summary>Not one of the game's events: shown as a problem.</summary>
    public static bool IsProblem(string line) => !line.StartsWith(PlayPrefix, StringComparison.Ordinal);

    /// <summary>How a shown line is saved: an event without its prefix ("12.3 node.gathered ..."), anything else as it is.</summary>
    public static string SessionText(string line) => line.StartsWith(PlayPrefix, StringComparison.Ordinal) ? line[PlayPrefix.Length..] : line;

    public static string Stamp(DateTimeOffset startedUtc) => startedUtc.UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

    public static string Header(GameProject game, DateTimeOffset startedUtc, string repository, string commit, bool dirty, Backend backend) =>
        "# Playtest of " + game.Product + ", started " + startedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC\n"
        + "# Repo " + repository + " at " + commit + (dirty ? " (with uncommitted changes)" : "") + "; game version " + game.Version + "; "
        + (backend == Backend.Il2Cpp ? "IL2CPP" : "Mono") + " build\n"
        + "# Times are seconds since the session started.";

    /// <summary>
    /// Which saved sessions to delete before a new one starts, so the newest <see cref="SessionsKept"/> remain with
    /// it: by their file names (<c>&lt;UTC&gt;.log</c>), oldest first.
    /// </summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<string> sessionNames) =>
        sessionNames.OrderByDescending(name => name, StringComparer.Ordinal).Skip(SessionsKept - 1).ToList();
}
