using System.Globalization;
using System.Text.RegularExpressions;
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

    /// <summary>How many play on a server of their own; 0 is one player without one.</summary>
    public int Players { get; init; }

    /// <summary>More arguments for that server.</summary>
    public IReadOnlyList<string> ServerExtra { get; init; } = [];

    /// <summary>How long the steps may take, from the moment the game can be asked things.</summary>
    public TimeSpan Most { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>Where a driven game's files go, and which games can be driven.</summary>
public static partial class DriveRules
{
    public const string RunMark = "{run}";
    public const string PlayerPrefix = "player";
    public const string Player = PlayerPrefix + "1";
    public const string Server = "server";
    public const string SavesName = "saves";

    /// <summary>In a player's folder: Unreal's settings of that player.</summary>
    public const string UserName = "user";
    public const string SheetName = "sheet.png";

    /// <summary>A run's own folder among the game's playtests: everything of it is in there, its saves and settings too.</summary>
    public static string RunFolder(GameProject game, DateTimeOffset startedUtc) =>
        Path.Combine(PlayRules.PlaytestsOf(game), PlayRules.Stamp(startedUtc) + PlayRules.DriveSuffix);

    /// <summary>Where the run's own processes register, so that no other game is ever taken for one of them.</summary>
    public static string SessionsFolder(string runFolder) => Path.Combine(runFolder, "sessions");

    public static string PlayerName(int number) => PlayerPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>What belongs to one player: the run's own folder, or one in it when they play on a server.</summary>
    public static string HomeOf(string runFolder, int players, int number) => players == 0 ? runFolder : Path.Combine(runFolder, PlayerName(number));

    public static string ServerHome(string runFolder) => Path.Combine(runFolder, Server);

    /// <summary>Where a game with the kit has to save, and says it does, before anything is done in it.</summary>
    /// <param name="home">The player's own folder (<see cref="HomeOf"/>).</param>
    public static string SavesFolder(string home) => Path.Combine(home, SavesName);

    /// <summary>The sheet of the pictures one order took from a game that stays up.</summary>
    public static string SheetOf(int order) => "sheet-" + order.ToString(CultureInfo.InvariantCulture) + ".png";

    public static string PicturesFolder(string home) => Path.Combine(home, "shots");

    /// <summary>Why this game can't be driven, or null when it can.</summary>
    /// <param name="isRelease">A release gets the kit from NetWatchr, so the game needn't have it.</param>
    /// <param name="players">How many play on a server; 0 is one without.</param>
    public static string? Problem(GameProject game, bool isRelease = false, int players = 0) =>
        game.Engine == GameEngine.Godot ? "NetWatchr can't drive Godot games yet: its kit, which has the hands, is only for Unity and Unreal so far."
            : isRelease && game.Engine == GameEngine.Unreal ? "An Unreal release can't be driven: it is one program, with no place for the kit beside it. Leave --release out."
            : players > 0 && isRelease ? "Players on a server need a development build. Leave --release out."
            : players > 0 && !game.Networked ? game.Product + " has no server to play on."
            : players > 0 && game.Engine != GameEngine.Unreal ? "NetWatchr can drive players on a server only in Unreal games so far."
            : players == 0 && game.Manifest.SinglePlayerOnServer ? game.Product + " is only played on a server, and NetWatchr can't drive that here."
            : !game.HasKit && !isRelease ? "This game doesn't have NetWatchr's kit, which has the hands. Put it in with netwatchr-cli kit install, then build the game."
            : null;

    /// <summary>Why these steps don't fit the players there are, or null.</summary>
    public static string? StepsProblem(IEnumerable<DriveStep> steps, int players)
    {
        int there = Math.Max(1, players);
        foreach (DriveStep step in steps)
        {
            if (step.Player > there)
                return "\"" + step.Text + "\": there " + (there == 1 ? "is one player" : "are " + there.ToString(CultureInfo.InvariantCulture) + " players") + " in this run.";
            if (step is { Player: 0, OnServer: false } and not WaitStep && there > 1)
                return "\"" + step.Text + "\": say who does it. Begin it with player1, player2 or all.";
        }
        return null;
    }

    /// <summary>The extra arguments of one player: one that begins with <c>player2:</c> is only for that one.</summary>
    public static IEnumerable<string> ExtraFor(DrivePlan plan, int number, string runFolder) =>
        plan.Extra.Select(each => (Given: each, Only: OnlyFor().Match(each))).Where(each => !each.Only.Success || each.Only.Groups[1].Value == PlayerName(number))
            .Select(each => Filled(each.Given[each.Only.Length..], runFolder));

    [GeneratedRegex("^(player[1-9][0-9]*):")]
    private static partial Regex OnlyFor();

    public static string Filled(string argument, string runFolder) => argument.Replace(RunMark, runFolder.Replace('\\', '/'), StringComparison.Ordinal);
}
