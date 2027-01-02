using System.Text.RegularExpressions;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Projects;

/// <summary>What CI says about the run it is in: GitHub's own variables, and the repository's <c>ITCH_TARGET</c>.</summary>
public sealed record ReleasePlace(bool InCi, string? Ref, string? Event, string? ItchTarget);

/// <summary>
/// When a version is released, and what may go. A release is the build that CI tested, from <c>main</c>, once for each version: the tag <c>v0.2.0</c> says that it
/// went, and is made only after the upload.
/// </summary>
public static partial class ReleaseRules
{
    public const string TargetName = "ITCH_TARGET", KeyName = "BUTLER_API_KEY", Channel = "windows";

    /// <summary>A game's own folder in the Windows game with a server, when it is split into a server and a client.</summary>
    private static readonly string[] s_servers = ["Server", "LinuxServer"];

    /// <summary>Why this run releases nothing, whatever the version is, or null.</summary>
    public static string? NotHere(ReleasePlace place) =>
        !place.InCi ? "only CI releases, with the build it tested."
            : string.IsNullOrWhiteSpace(place.ItchTarget) ? "no itch.io page is set up for this repository (" + TargetName + " is empty). release setup does that."
            : place.Ref != "refs/heads/main" || place.Event is not ("push" or "workflow_dispatch")
                ? "only a push to main or a run by hand on main releases (this is " + place.Event + " on " + place.Ref + ")."
            : IsTarget(place.ItchTarget) ? null : TargetName + " is " + place.ItchTarget + ", which isn't user/game.";

    /// <summary>Why this version isn't released again, or null when it is new.</summary>
    /// <param name="tags">The release tags at <c>origin</c>.</param>
    public static string? NotNew(string version, IReadOnlyList<string> tags) =>
        tags.Contains("v" + version) ? "version " + version + " is released already. bump raises it."
            : VersionBump.Last(tags) is { } last && Version.Parse(version) < last ? "version " + version + " is lower than the last release, " + last + "."
            : null;

    public static bool IsTarget(string target) => Target().IsMatch(target);

    public static string PageOf(string target) => "https://" + target.Split('/')[0] + ".itch.io/" + target.Split('/')[1];

    /// <summary>Why these files can't be what players get, or null.</summary>
    /// <param name="files">All of the build's files, from its folder, with forward slashes.</param>
    /// <param name="split">Whether the game declares a server part: then both of its servers go with it.</param>
    /// <param name="read">Reads one of them.</param>
    public static string? Unfit(GameProject game, IReadOnlyCollection<string> files, bool split, Func<string, byte[]?> read)
    {
        if (files.FirstOrDefault(each => Path.GetFileName(each).Equals(game.TelemetryAssembly + ".dll", StringComparison.OrdinalIgnoreCase)) is { } named)
            return "the build contains NetWatchr's telemetry (" + named + "), so it is a development build.";
        if (TelemetryTrace.Find(files, read) is { } telemetry)
            return "the build contains NetWatchr's telemetry (" + telemetry + "), so it is a development build.";
        if (game.Engine == GameEngine.Unreal && game.Manifest.BuiltInServer && !files.Any(each => each.StartsWith(UnrealPackager.BuiltInServerFolder + "/", StringComparison.Ordinal) && each.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            return "the build has no " + UnrealPackager.BuiltInServerFolder + " folder with the game's own server, which " + GameManifest.FileName + " says it has.";
        if (game.Engine == GameEngine.Unreal)
            return files.Any(each => !each.Contains('/', StringComparison.Ordinal) && each.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ? null : "the build has no program.";
        foreach (string folder in split ? s_servers.Select(each => each + "/").Prepend("") : [""])
        {
            string program = folder + game.Product + (folder == "LinuxServer/" ? ".x86_64" : ".exe");
            if (!files.Contains(program))
                return "the build has no " + program + ".";
            // Another one is left from when the product had another name.
            string[] players = [.. files.Where(each => each.StartsWith(folder, StringComparison.Ordinal)).Select(each => each[folder.Length..].Split('/')).Where(each => each.Length > 1 && each[0].EndsWith("_Data", StringComparison.Ordinal))
                .Select(each => each[0]).Distinct(StringComparer.Ordinal)];
            if (players.Length != 1)
                return "the build holds " + players.Length + " games (" + string.Join(", ", players) + "), not one.";
        }
        return null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_-]*/[A-Za-z0-9_][A-Za-z0-9_-]*\z")]
    private static partial Regex Target();
}
