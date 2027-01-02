using System.Globalization;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Driving;

/// <summary>How a game is driven.</summary>
public sealed record DrivePlan(IReadOnlyList<DriveStep> Steps)
{
    public int Width { get; init; } = 1920;

    public int Height { get; init; } = 1080;

    /// <summary>More arguments for the game; <see cref="DriveRules.RunMark"/> in one stands for the run's folder.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];

    /// <summary>The folder of a release's copy with the kit beside it (<see cref="ReleasePlay"/>); null plays the last development build.</summary>
    public string? ReleaseFolder { get; init; }

    /// <summary>Unreal: the program of the packaged development game to play instead of the project with the engine.</summary>
    public string? Packaged { get; init; }

    /// <summary>Asked before every step: why nothing more may be done in the game, or null.</summary>
    public Func<string?>? Trouble { get; init; }

    /// <summary>Keeps the game up after the steps and takes more of them from here; null asks it to quit at once.</summary>
    public IDriveOrders? Orders { get; init; }

    /// <summary>A game that stays up quits by itself when nobody asked it anything for so long.</summary>
    public TimeSpan Idle { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>How long the steps may take, from the moment the game can be asked things.</summary>
    public TimeSpan Most { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>Where a driven game's files go, and which games can be driven.</summary>
public static class DriveRules
{
    public const string RunMark = "{run}";
    public const string Player = "player1";
    public const string SheetName = "sheet.png";

    /// <summary>A run's own folder among the game's playtests: everything of it is in there, its saves and settings too.</summary>
    public static string RunFolder(GameProject game, DateTimeOffset startedUtc) =>
        Path.Combine(PlayRules.PlaytestsOf(game), PlayRules.Stamp(startedUtc) + PlayRules.DriveSuffix);

    /// <summary>Where the run's own processes register, so that no other game is ever taken for one of them.</summary>
    public static string SessionsFolder(string runFolder) => Path.Combine(runFolder, "sessions");

    /// <summary>Where a game with the kit has to save, and says it does, before anything is done in it.</summary>
    public static string SavesFolder(string runFolder) => Path.Combine(runFolder, "saves");

    /// <summary>The sheet of the pictures one order took from a game that stays up.</summary>
    public static string SheetOf(int order) => "sheet-" + order.ToString(CultureInfo.InvariantCulture) + ".png";

    public static string PicturesFolder(string runFolder) => Path.Combine(runFolder, "shots");

    /// <summary>Why this game can't be driven, or null when it can.</summary>
    /// <param name="isRelease">A release gets the kit from NetWatchr, so the game needn't have it.</param>
    public static string? Problem(GameProject game, bool isRelease = false) =>
        game.Engine == GameEngine.Godot ? "NetWatchr can't drive Godot games yet: its kit, which has the hands, is only for Unity and Unreal so far."
            : isRelease && game.Engine == GameEngine.Unreal ? "An Unreal release can't be driven: it is one program, with no place for the kit beside it. Leave --release out."
            : game.Manifest.SinglePlayerOnServer ? "NetWatchr can't drive a game that is only played on a server yet."
            : !game.HasKit && !isRelease ? "This game doesn't have NetWatchr's kit, which has the hands. Put it in with netwatchr-cli kit install, then build the game."
            : null;

    public static string Filled(string argument, string runFolder) => argument.Replace(RunMark, runFolder.Replace('\\', '/'), StringComparison.Ordinal);
}
