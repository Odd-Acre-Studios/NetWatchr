using System.ComponentModel;
using System.Globalization;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>
/// <c>netwatchr-cli drive &lt;folder&gt; "&lt;steps&gt;"</c>: plays a game's last build by a list of steps, where nobody sees it and without
/// sound, and puts its pictures on one sheet (<see cref="DriveSession"/>). Pictures and the sheet are printed on stdout, the rest on stderr.
/// </summary>
internal sealed class DriveCommand : Command<DriveCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandArgument(1, "[STEPS]")]
        [Description("What to do, separated by semicolons: click \"<words>\" or click <across> <down> (in thousandths of the picture), then left, right or middle; "
            + "point <across> <down>, key <name> [[ms held]] (shift+w holds both), type <text>, pad <button or lt, rt> [[ms held]], stick <left|right> <across> <up> <ms> (from -100 to 100), "
            + "turn <across> <down> <ms> (the mouse, in pixels a second), press <the game's own name for an action> [[pad]] [[ms held]], hold key|pad|stick|mouse|turn|action ... until let go [[what]], "
            + "see \"<words>\" [[most seconds]], gone \"<words>\" [[most seconds]], wait <seconds>, wait <event> [[name=value]]... [[most seconds]], shot [[label]], "
            + "or a command from the game's F1 table with its name=value, a number or an option's name (place=\"The Old Mill\"). Put server before one for the game's server. "
            + "With several players a step begins with who does it: player1, player2, or all for everybody at once.")]
        public string? Steps { get; init; }

        [CommandOption("--file <PATH>")]
        [Description("Read the steps from a file instead, one or more to a line; a line that starts with # is a note.")]
        public string? File { get; init; }

        [CommandOption("--release")]
        [Description("Play the last release instead of a development build: a copy of it, with the kit beside the game's own files. It has no F1 commands and no events to wait for.")]
        public bool Release { get; init; }

        [CommandOption("--package")]
        [Description("Unreal: play the packaged development game that build --only package makes, instead of the project with the engine.")]
        public bool Package { get; init; }

        [CommandOption("--players <COUNT>")]
        [Description("Unreal: so many players, from 1 to 8, on the game's Linux server in a container, with a world of this run's own.")]
        public int? Players { get; init; }

        [CommandOption("--from <RUN>")]
        [Description("Go on where an earlier run ended, with a copy of its saves (and Unreal settings): its folder, or last for this game's last one.")]
        public string? From { get; init; }

        [CommandOption("--stay")]
        [Description("Keep the game up after the steps, until --quit or --idle. This command keeps running too: start it in the background, then use --more.")]
        public bool Stay { get; init; }

        [CommandOption("--more")]
        [Description("Do these steps in the game that --stay keeps up. A step that fails leaves it up.")]
        public bool More { get; init; }

        [CommandOption("--quit")]
        [Description("Ask the game that --stay keeps up to quit.")]
        public bool Quit { get; init; }

        [CommandOption("--name <NAME>")]
        [Description("Which one, when several of the same game stay up at once.")]
        [DefaultValue("")]
        public string Name { get; init; } = "";

        [CommandOption("--idle <MINUTES>")]
        [Description("With --stay: quit when nothing was asked of the game for so long (default 30).")]
        [DefaultValue(30)]
        public int Idle { get; init; } = 30;

        [CommandOption("--size <WIDTHxHEIGHT>")]
        [Description("How large the picture is (default 1920x1080).")]
        [DefaultValue("1920x1080")]
        public string Size { get; init; } = "1920x1080";

        [CommandOption("--most <SECONDS>")]
        [Description("How long the steps may take before the game is stopped (default 300).")]
        [DefaultValue(300)]
        public int Most { get; init; } = 300;

        [CommandOption("--player-arg <ARGUMENT>")]
        [Description("An extra argument for the game; repeat for more. {run} in one is this run's folder, and one that begins with player2: is only for that player.")]
        public string[] PlayerArguments { get; init; } = [];

        [CommandOption("--server-arg <ARGUMENT>")]
        [Description("An extra argument for the server that --players starts; repeat for more.")]
        public string[] ServerArguments { get; init; } = [];

        public override ValidationResult Validate() =>
            (Stay ? 1 : 0) + (More ? 1 : 0) + (Quit ? 1 : 0) > 1 ? ValidationResult.Error("--stay, --more and --quit don't go together.")
            : PlayerArguments.Concat(ServerArguments).Any(each => each[(each.StartsWith(DriveRules.PlayerPrefix, StringComparison.Ordinal) ? each.IndexOf(':') + 1 : 0)..].TrimStart('-').StartsWith("saveFolder", StringComparison.OrdinalIgnoreCase))
                ? ValidationResult.Error("Where a driven game saves is the run's own folder; -saveFolder can't be given. To start on an earlier run's saves, use --from.")
            : Quit && (Steps is not null || File is not null) ? ValidationResult.Error("--quit takes no steps: do them with --more first.")
            : Steps is not null && File is not null || (Steps is null && File is null && !Quit && !Stay) ? ValidationResult.Error("Give the steps, or --file with them.")
            : (More || Quit) && (Release || Package || PlayerArguments.Length + ServerArguments.Length > 0 || Players is not null || From is not null) ? ValidationResult.Error("How the game is started is for --stay to say.")
            : Players is < 1 or > LaunchPlan.MostClients ? ValidationResult.Error("--players is from 1 to 8.")
            : Idle < 1 ? ValidationResult.Error("--idle must be 1 or more.")
            : ReadSize(Size) is null ? ValidationResult.Error("--size is width x height, from 320x180 to 7680x4320, such as 1920x1080.")
            : Most < 1 ? ValidationResult.Error("--most must be 1 or more.")
            : ValidationResult.Success();
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
            return Fail(settings.Folder + ": " + problem);
        if (!OperatingSystem.IsWindows())
            return Fail("drive only works on Windows so far.");
        if (settings.Quit)
            return Ask(game, settings, null, cancellationToken);
        int players = settings.Players ?? (game.Manifest.SinglePlayerOnServer && !settings.Release ? 1 : 0);
        if (!settings.More && DriveRules.Problem(game, settings.Release, players) is { } cannot)
            return Fail(cannot);
        string? text;
        IReadOnlyList<DriveStep> steps;
        try
        {
            text = settings.Steps ?? (settings.File is { } file ? File.ReadAllText(file) : null);
            steps = text is null ? [] : DriveScript.Parse(text);
        }
        catch (Exception exception) when (exception is DriveScriptException or IOException or UnauthorizedAccessException)
        {
            return Fail(exception.Message);
        }
        if (settings.More)
            return Ask(game, settings, text, cancellationToken);
        if (settings.Release && ReleasePlay.Problem(steps) is { } notThere)
            return Fail(notThere);
        if (!settings.More && DriveRules.StepsProblem(steps, players) is { } nobody)
            return Fail(nobody);
        if (settings.ServerArguments.Length > 0 && players == 0)
            return Fail("--server-arg needs --players: without it there is no server.");
        string? earlier = settings.From is { } meant ? EarlierRun.Find(game, meant, players) : null;
        if (settings.From is not null && earlier is null)
            return Fail(settings.From == EarlierRun.Last ? "No earlier run of this game left saves" + (players > 0 ? " of a server." : ".") : "There is no folder " + settings.From + ".");
        bool unity = game.Engine == GameEngine.Unity;
        if (settings.Package && unity)
            return Fail("--package is for Unreal: the development build of a Unity game is a game of its own already.");
        string? packaged = settings.Package ? UnrealRules.PackagedPrograms(game).FirstOrDefault(File.Exists) : null;
        if (settings.Package && packaged is null)
            return Fail("No packaged game in " + game.PackageFolder(release: false) + ": run build --only package first.");
        if (!settings.Package && (!File.Exists(game.Executable) || !File.Exists(game.BuildOutput)))
            return Fail("No build at " + game.BuildOutput + ": run build first.");
        if (unity && !settings.Release && !File.Exists(Path.Combine(ReleasePlay.AssembliesFolder(game.BuildFolder, game), game.TelemetryAssembly + ".dll")))
            return Fail("The last build has no kit in it, as a release hasn't. Make a development build first, or play the release itself with --release.");
        if (!settings.Package && BuildFreshness.Problem(game) is { } stale)
            Console.Error.WriteLine("Warning: " + stale);

        using DriveDesk? desk = settings.Stay ? DriveDesk.Open(game.Folder, settings.Name) : null;
        if (settings.Stay && desk is null)
            return Fail("This game is already up. Ask it with --more, end it with --quit, or give this one a --name of its own.");

        string run = RunFolders.New(game, TimeProvider.System.GetUtcNow());
        // Before the oldest runs go: it may be one of them.
        if (earlier is not null && EarlierRun.CopyTo(earlier, run, players) is { } noSaves)
        {
            Directory.Delete(run, recursive: true);
            return Fail(noSaves);
        }
        if (earlier is not null)
            Console.Error.WriteLine("Goes on from " + earlier);
        Cli.PrunePlaytests();
        PlaytestCleanup.PruneDrives(PlayRules.PlaytestsOf(game));
        string sessions = DriveRules.SessionsFolder(run);
        string? release = null;
        if (settings.Release)
        {
            (release, string? noCopy) = ReleaseCopy.Make(game, run);
            if (release is null)
            {
                ReleaseCopy.Remove(run);
                return Fail(noCopy!);
            }
        }
        using PlayersSaves? saves = release is null ? null : new PlayersSaves(PlayersSaves.FolderOf(game.Company, game.Product), Path.Combine(run, "saves-before"));
        (int width, int height) = ReadSize(settings.Size)!.Value;
        DrivePlan plan = new(steps)
        {
            Width = width, Height = height, Most = TimeSpan.FromSeconds(settings.Most),
            Extra = settings.PlayerArguments, Players = players, ServerExtra = settings.ServerArguments, ReleaseFolder = release, Packaged = packaged, Trouble = saves is null ? null : saves.Problem,
            Orders = desk, Idle = TimeSpan.FromMinutes(settings.Idle),
        };

        DiagLog log = Cli.Log();
        ProcessHost host = new();
        ContainerRegistry containers = new();
        using SessionMonitor monitor = new(new SessionDirectory(sessions, containers), new TcpTelemetryConnector(), null, TimeProvider.System, log);
        Launcher launcher = new(host, new WindowArranger(), monitor, TimeProvider.System, log, containers, sessions);
        DriveSession session = new(host, monitor, launcher, new DrivePictures(), new PlayRecords(), TimeProvider.System);
        // Nobody can see this game, so nobody would find one that was left behind.
        using StopSignal stop = new(cancellationToken);
        using WindowMemory? memory = unity ? WindowMemory.Keep(game.Company, game.Product) : null;
        DriveResult result = CliLoop.Run(() => session.RunAsync(game, plan, run, new Said(), stop.Token), monitor.Pump, TimeSpan.FromMilliseconds(30));
        if (release is not null)
            ReleaseCopy.Remove(run);
        int exit = Show(result);
        Console.Error.WriteLine("Everything of this run: " + run);
        return exit;
    }

    /// <summary>Hands the steps to the command that keeps the game up.</summary>
    private static int Ask(GameProject game, Settings settings, string? steps, CancellationToken cancellationToken)
    {
        using StopSignal stop = new(cancellationToken);
        try
        {
            return DriveDesk.AskAsync(game.Folder, settings.Name, steps, TimeSpan.FromSeconds(settings.Most), new Said(), stop.Token).GetAwaiter().GetResult() is { } result
                ? Show(result) : Fail("No game is up. Start one with drive --stay first" + (settings.Name.Length > 0 ? ", with the same --name." : "."));
        }
        catch (OperationCanceledException)
        {
            return Fail("It was stopped before its last step.");
        }
    }

    private static int Show(DriveResult result)
    {
        foreach (DrivePicture picture in result.Pictures)
            Console.Out.WriteLine(picture.Path);
        if (result.Sheet is { } sheet)
            Console.Out.WriteLine("Sheet: " + sheet);
        if (result.Errors.Count > 0)
            Console.Error.WriteLine(result.Errors.Count.ToString(CultureInfo.InvariantCulture) + " different error(s) in the game's logs, such as: " + result.Errors[0]);
        return result.Problem is { } wrong ? Fail(wrong) : 0;
    }

    private static (int Width, int Height)? ReadSize(string size)
    {
        string[] parts = size.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height)
            && width is >= 320 and <= 7680 && height is >= 180 and <= 4320 ? (width, height) : null;
    }

    private static int Fail(string problem)
    {
        Console.Error.WriteLine("FAIL: " + problem);
        return 1;
    }

    private sealed class Said : IProgress<string>
    {
        public void Report(string value) => Console.Error.WriteLine(value);
    }
}
