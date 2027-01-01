using NetWatchr.Core.Games;

namespace NetWatchr.Core.Driving;

/// <summary>How a game is driven.</summary>
public sealed record DrivePlan(IReadOnlyList<DriveStep> Steps)
{
    public int Width { get; init; } = 1920;

    public int Height { get; init; } = 1080;

    /// <summary>More arguments for the game; <see cref="DriveRules.RunMark"/> in one stands for the run's folder.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];

    /// <summary>How long the steps may take, from the moment the game can be asked things.</summary>
    public TimeSpan Most { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>Where a driven game's files go, and which games can be driven.</summary>
public static class DriveRules
{
    public const string RunMark = "{run}";
    public const string Player = "player1";
    public const string SheetName = "sheet.png";

    /// <summary>The commands that take a picture, the usual one first.</summary>
    public static readonly IReadOnlyList<string> PictureCommands = ["screen.shot", "screenshot"];

    /// <summary>A run's own folder among the game's playtests: everything of it is in there, its saves and settings too.</summary>
    public static string RunFolder(GameProject game, DateTimeOffset startedUtc) =>
        Path.Combine(PlayRules.PlaytestsOf(game), PlayRules.Stamp(startedUtc) + PlayRules.DriveSuffix);

    /// <summary>Where the run's own processes register, so that no other game is ever taken for one of them.</summary>
    public static string SessionsFolder(string runFolder) => Path.Combine(runFolder, "sessions");

    public static string PicturesFolder(string runFolder) => Path.Combine(runFolder, "shots");

    /// <summary>Why this game can't be driven yet, or null when it can.</summary>
    public static string? Problem(GameProject game) =>
        game.Engine != GameEngine.Unreal ? "NetWatchr can only drive Unreal games so far."
            : game.Manifest.SinglePlayerOnServer ? "NetWatchr can't drive a game that is only played on a server yet."
            : null;

    /// <summary>
    /// What a run with clicks or keys doesn't show, or null without any (Matt, 2027-01-01: playthroughs press the actual button).
    /// The game's F1 commands hand them over inside the game, so they work even when a player's mouse or keyboard wouldn't.
    /// </summary>
    public static string? Unproven(IReadOnlyList<DriveStep> steps) =>
        steps.OfType<CommandStep>().Any(each => each.Name is DriveScript.ClickCommand or DriveScript.KeyCommand)
            ? "Clicks and keys went through the game's F1 commands, not a real mouse and keyboard. This doesn't prove that the game can be played." : null;

    public static string Filled(string argument, string runFolder) => argument.Replace(RunMark, runFolder.Replace('\\', '/'), StringComparison.Ordinal);
}
