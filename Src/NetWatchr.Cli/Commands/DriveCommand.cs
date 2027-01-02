using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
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
    private const string NoSaves = "none";

    public sealed class Settings : GameSettings
    {
        [CommandArgument(1, "[STEPS]")]
        [Description("What to do, separated by semicolons: click \"<words>\" or click <across> <down> (in thousandths of the picture), then left, right or middle; "
            + "point <across> <down>, key <name> [[ms held]] (shift+w holds both), type <text>, pad <button> [[ms held]], stick <left|right> <across> <up> <ms> (from -100 to 100), "
            + "see \"<words>\" [[most seconds]], gone \"<words>\" [[most seconds]], wait <seconds>, wait <event> [[name=value]]... [[most seconds]], shot [[label]], "
            + "or a command from the game's F1 table with its name=value. Put server before one for the game's own server.")]
        public string? Steps { get; init; }

        [CommandOption("--file <PATH>")]
        [Description("Read the steps from a file instead, one or more to a line; a line that starts with # is a note.")]
        public string? File { get; init; }

        [CommandOption("--saves <ARGUMENT>")]
        [Description("Unreal only, until it has the kit: the game's own argument for where it saves, such as -WorldData={run}/world ({run} is this run's folder), or none if it saves nothing outside Unreal's own folder.")]
        public string? Saves { get; init; }

        [CommandOption("--size <WIDTHxHEIGHT>")]
        [Description("How large the picture is (default 1920x1080).")]
        [DefaultValue("1920x1080")]
        public string Size { get; init; } = "1920x1080";

        [CommandOption("--most <SECONDS>")]
        [Description("How long the steps may take before the game is stopped (default 300).")]
        [DefaultValue(300)]
        public int Most { get; init; } = 300;

        [CommandOption("--player-arg <ARGUMENT>")]
        [Description("An extra argument for the game; repeat for more. {run} in one is this run's folder.")]
        public string[] PlayerArguments { get; init; } = [];

        public override ValidationResult Validate() =>
            Steps is null == File is null ? ValidationResult.Error("Give the steps, or --file with them.")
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
        if (DriveRules.Problem(game) is { } cannot)
            return Fail(cannot);
        if (game.HasKit != settings.Saves is null)
            return Fail(game.HasKit ? "--saves is only for games without the kit: this one is told where to save, and says where it does."
                : "--saves is missing. Say where this run may save, so it never touches the world somebody plays in: --saves=-WorldData={run}/world, or --saves=none.");
        IReadOnlyList<DriveStep> steps;
        try
        {
            steps = DriveScript.Parse(settings.Steps ?? File.ReadAllText(settings.File!));
        }
        catch (Exception exception) when (exception is DriveScriptException or IOException or UnauthorizedAccessException)
        {
            return Fail(exception.Message);
        }
        if (!File.Exists(game.Executable) || !File.Exists(game.BuildOutput))
            return Fail("No build at " + game.BuildOutput + ": run build first.");
        if (game.HasKit && !File.Exists(Path.Combine(game.BuildFolder, game.Product + "_Data", "Managed", game.TelemetryAssembly + ".dll")))
            return Fail("The last build has no kit in it, as a release hasn't: make a development build first.");
        if (BuildFreshness.Problem(game) is { } stale)
            Console.Error.WriteLine("Warning: " + stale);

        Cli.PrunePlaytests();
        PlaytestCleanup.PruneDrives(PlayRules.PlaytestsOf(game));
        string run = NewFolder(game);
        string sessions = DriveRules.SessionsFolder(run);
        (int width, int height) = ReadSize(settings.Size)!.Value;
        DrivePlan plan = new(steps)
        {
            Width = width, Height = height, Most = TimeSpan.FromSeconds(settings.Most),
            Extra = settings.Saves is null or NoSaves ? settings.PlayerArguments : [settings.Saves, .. settings.PlayerArguments],
        };

        DiagLog log = Cli.Log();
        ProcessHost host = new();
        using SessionMonitor monitor = new(new SessionDirectory(sessions), new TcpTelemetryConnector(), null, TimeProvider.System, log);
        Launcher launcher = new(host, new WindowArranger(), monitor, TimeProvider.System, log, new ContainerRegistry(), sessions);
        DriveSession session = new(host, monitor, launcher, new DrivePictures(), new PlayRecords(), TimeProvider.System);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Nobody can see this game, so nobody would find one that was left behind.
        using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using PosixSignalRegistration broken = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, Stop);
        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = true;
            stop.Cancel();
        }

        DriveResult result = CliLoop.Run(() => session.RunAsync(game, plan, run, new Said(), stop.Token), monitor.Pump, TimeSpan.FromMilliseconds(30));
        foreach (DrivePicture picture in result.Pictures)
            Console.Out.WriteLine(picture.Path);
        if (result.Sheet is { } sheet)
            Console.Out.WriteLine("Sheet: " + sheet);
        Console.Error.WriteLine("Everything of this run: " + run);
        if (result.Errors.Count > 0)
            Console.Error.WriteLine(result.Errors.Count.ToString(CultureInfo.InvariantCulture) + " different error(s) in the game's logs, such as: " + result.Errors[0]);
        if (DriveRules.Unproven(game, steps) is { } unproven)
            Console.Error.WriteLine("Note: " + unproven);
        return result.Problem is { } wrong ? Fail(wrong) : 0;
    }

    /// <summary>A folder nobody has yet: two runs may start in the same second.</summary>
    private static string NewFolder(GameProject game)
    {
        DateTimeOffset at = TimeProvider.System.GetUtcNow();
        while (Directory.Exists(DriveRules.RunFolder(game, at)))
            at = at.AddSeconds(1);
        string folder = DriveRules.RunFolder(game, at);
        Directory.CreateDirectory(folder);
        return folder;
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
