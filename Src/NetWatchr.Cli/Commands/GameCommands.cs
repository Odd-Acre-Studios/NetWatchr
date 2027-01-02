using System.ComponentModel;
using System.Globalization;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Sessions;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>The game folder every game command takes, read the way the app reads it.</summary>
internal class GameSettings : CommandSettings
{
    [CommandArgument(0, "<FOLDER>")]
    [Description("The game's Unity or Unreal project folder.")]
    public string Folder { get; init; } = "";

    public GameProject? Load(out string? problem)
    {
        (GameProject? game, string? why) = GameProjectLoader.Load(Folder);
        problem = why ?? game?.Unsupported;
        return problem is null ? game : null;
    }
}

/// <summary>A game command that runs the engine for long.</summary>
internal class EngineSettings : GameSettings
{
    [CommandOption("--cores <COUNT>")]
    [Description("Use at most so much of the processor, in cores as Windows counts them, to leave the rest to other work. Without it, all.")]
    public int? Cores { get; init; }

    public override ValidationResult Validate() =>
        Cores is not { } most || (most >= 1 && most <= Environment.ProcessorCount) ? ValidationResult.Success()
            : ValidationResult.Error("--cores is from 1 to " + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) + " here.");

    public UnityWorkspace Workspace() => new() { Cores = Cores };
}

/// <summary><c>netwatchr-cli build &lt;folder&gt; [--release]</c>: the game's Windows player, as the app builds it.</summary>
internal sealed class BuildCommand : Command<BuildCommand.Settings>
{
    public sealed class Settings : EngineSettings
    {
        [CommandOption("--release")]
        [Description("A release build (no network emulation, no telemetry) instead of a development one.")]
        public bool Release { get; init; }

        [CommandOption("--only <WHAT>")]
        [Description("One program: game (Windows), server (Linux), linux-client (Unity) or package (Unreal: the game as players get it). Without it, all that a session runs.")]
        public string? Only { get; init; }

        [CommandOption("--il2cpp")]
        [Description("Unity: whether the game also builds with IL2CPP, as a release, into its own folder.")]
        public bool Il2Cpp { get; init; }

        public override ValidationResult Validate() =>
            Only is not (null or "game" or "server" or "linux-client" or "package") ? ValidationResult.Error("--only is game, server, linux-client or package.")
            : Il2Cpp && (Release || Only is not null) ? ValidationResult.Error("--il2cpp goes alone: it is a release of the Windows game.")
            : Release && Only is ("linux-client" or "package") ? ValidationResult.Error("--only " + Only + " is always a development build.")
            : base.Validate();

        /// <summary>The one kind asked for, or null for all that a session runs.</summary>
        public BuildKind? Kind => Il2Cpp ? BuildKind.Il2Cpp : Only switch
        {
            "server" => Release ? BuildKind.LinuxServerRelease : BuildKind.LinuxServer,
            "linux-client" => BuildKind.LinuxClient,
            "package" => BuildKind.Packaged,
            "game" => Release ? BuildKind.Release : BuildKind.Development,
            _ => Release ? BuildKind.Release : null,
        };
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
        {
            AnsiConsole.MarkupLine("[red]" + Markup.Escape(settings.Folder + ": " + problem) + "[/]");
            return 1;
        }
        GameBuilder builder = new(settings.Workspace(), TimeProvider.System, Cli.Log());
        using StopSignal stop = new(cancellationToken);
        BuildResult result;
        try
        {
            result = CliLoop.Run(
                () => settings.Kind is { } kind ? builder.BuildAsync(game, kind, new Progress(), stop.Token) : builder.BuildForSessionsAsync(game, BuildKind.Development, new Progress(), stop.Token),
                () => { }, TimeSpan.FromSeconds(1));
        }
        catch (OperationCanceledException)
        {
            return ProjectCheckText.Fail("stopped before it was built.");
        }
        if (BuildServer.IsHere)
            BuildServer.Show(result.Logs, result.CrashLogs, BuildServer.Temporary, Console.Out);
        AnsiConsole.MarkupLine((result.Succeeded ? "[green]" : "[red]") + Markup.Escape(result.Message) + "[/]  [grey]" + Markup.Escape(result.LogPath) + "[/]");
        return result.Succeeded ? 0 : 1;
    }
}

/// <summary>
/// <c>netwatchr-cli run &lt;folder&gt;</c>: a server and clients of the game's last build, watched for a while, then
/// stopped as the app stops them (asked to quit; killed only if they don't). Fails if a process was lost or killed.
/// </summary>
internal sealed class RunCommand : Command<RunCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--clients <COUNT>")]
        [DefaultValue(2)]
        public int Clients { get; init; } = 2;

        [CommandOption("--headless")]
        [Description("Clients with no window (checks; never a playtest).")]
        public bool Headless { get; init; }

        [CommandOption("--bot")]
        [Description("Clients that play themselves.")]
        public bool Bots { get; init; }

        [CommandOption("--latency <MS>")]
        public int LatencyMs { get; init; }

        [CommandOption("--loss <PERCENT>")]
        public int LossPercent { get; init; }

        [CommandOption("--seconds <SECONDS>")]
        [Description("How long the session runs before it's stopped (default 45).")]
        [DefaultValue(45)]
        public int Seconds { get; init; } = 45;

        [CommandOption("--build <KIND>")]
        [Description("Build first: development or release (default: use the last build).")]
        public string? Build { get; init; }

        [CommandOption("--record <FOLDER>")]
        [Description("Record the session into this folder, as the app does.")]
        public string? Record { get; init; }

        public override ValidationResult Validate() =>
            // No upper limit: a soak runs for hours (Matt, 2026-12-16: "I don't see a reason for the cap").
            Seconds < 5 ? ValidationResult.Error("--seconds must be 5 or more.")
            : Build is not (null or "development" or "release") ? ValidationResult.Error("--build is development or release.")
            : ValidationResult.Success();
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
        {
            AnsiConsole.MarkupLine("[red]" + Markup.Escape(settings.Folder + ": " + problem) + "[/]");
            return 1;
        }
        if (!game.Networked)
        {
            AnsiConsole.MarkupLine("[red]" + Markup.Escape(game.Product + " isn't networked: there's no server and clients to run.") + "[/]");
            return 1;
        }
        Cli.PrunePlaytests();
        DiagLog log = Cli.Log();
        var containers = new ContainerRegistry();
        using var monitor = new SessionMonitor(new SessionDirectory(SessionDirectory.Default, containers), new TcpTelemetryConnector(),
            settings.Record is { } record ? new RecordingStore(record) : null, TimeProvider.System, log);
        var launcher = new Launcher(new ProcessHost(), new WindowArranger(), monitor, TimeProvider.System, log, containers, SessionDirectory.Default);
        var plan = new LaunchPlan { Clients = settings.Clients, Bots = settings.Bots, LatencyMs = settings.LatencyMs, LossPercent = settings.LossPercent,
            // On Linux the clients are containers too (headless only: there's no window to place).
            ContainerClients = !OperatingSystem.IsWindows(), Headless = settings.Headless || !OperatingSystem.IsWindows() };

        int exit = CliLoop.Run(async () =>
        {
            if (settings.Build is { } kind)
            {
                BuildResult built = await new GameBuilder(new UnityWorkspace(), TimeProvider.System, log)
                    .BuildForSessionsAsync(game, kind == "release" ? BuildKind.Release : BuildKind.Development, new Progress(), cancellationToken);
                if (!built.Succeeded)
                {
                    AnsiConsole.MarkupLine("[red]" + Markup.Escape(built.Message) + "[/]");
                    return 1;
                }
            }
            // On Linux (CI's Linux runner) the clients are containers too, running the Linux client build.
            if (!OperatingSystem.IsWindows() ? !File.Exists(Path.Combine(game.LinuxClientBuildFolder, game.ServerExecutableName)) : !File.Exists(game.BuildOutput))
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape("No build at " + game.BuildOutput + " (use --build development).") + "[/]");
                return 1;
            }
            string session;
            try
            {
                session = await launcher.StartAsync(game, plan, null, cancellationToken);
            }
            catch (LaunchRefusedException refused)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape(refused.Message) + "[/]");
                return 1;
            }
            AnsiConsole.MarkupLine("[grey]" + Markup.Escape("Session: " + session) + "[/]");
            await Task.Delay(TimeSpan.FromSeconds(settings.Seconds), cancellationToken);
            SessionsCommand.Show(monitor);
            IReadOnlyList<(string Label, StopOutcome Outcome)> stops = await launcher.StopAllAsync(cancellationToken);
            AnsiConsole.MarkupLine(Markup.Escape("Stopped: " + string.Join(", ", stops.Select(s => s.Label + " " + s.Outcome.ToString().ToLowerInvariant())) + "."));
            // Let the monitor see every process end before judging.
            await Task.Delay(SessionMonitor.UnregisterGrace + SessionMonitor.ScanInterval + TimeSpan.FromSeconds(1), cancellationToken);
            bool killed = stops.Any(s => s.Outcome == StopOutcome.Killed);
            bool lost = monitor.Sessions.SelectMany(s => s.Processes).Any(p => p.Status == ProcessStatus.Lost);
            if (killed || lost)
                AnsiConsole.MarkupLine("[red]A process had to be killed, or stopped without unregistering.[/]");
            return killed || lost ? 1 : 0;
        }, monitor.Pump, TimeSpan.FromMilliseconds(100));
        return exit;
    }
}

internal sealed class Progress : IProgress<string>
{
    public void Report(string value) => AnsiConsole.MarkupLine("[grey]" + Markup.Escape(value) + "[/]");
}

internal static class Cli
{
    /// <summary>The CLI's log: none of its own (what it does is on the console); the app keeps the log file.</summary>
    public static DiagLog Log() => new(new NullSink(), new LogRedactor());

    /// <summary>Keeps the playtests within their limit before a command adds a session, as the app does while it runs.</summary>
    public static void PrunePlaytests() => PlaytestCleanup.Prune(AppPaths.Playtests);

    private sealed class NullSink : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }
}

/// <summary>
/// <c>netwatchr-cli games [ROOT...]</c>: the games found in the folders given (or the current one's), each a Unity,
/// Unreal or Godot project with a <c>netwatchr.json</c>, as the app's Games page finds them (<see cref="GameDiscovery"/>).
/// </summary>
internal sealed class GamesCommand : Command<GamesCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[ROOT]")]
        [Description("Folders to look in (default: the current folder).")]
        public string[] Roots { get; init; } = [];
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> roots = settings.Roots.Length > 0 ? settings.Roots : [Directory.GetCurrentDirectory()];
        IReadOnlyList<string> found = GameDiscovery.Find(roots);
        if (found.Count == 0)
        {
            AnsiConsole.WriteLine("No games found (a game is a Unity, Unreal or Godot project with a " + GameManifest.FileName + ").");
            return 0;
        }
        foreach (string folder in found)
        {
            (GameProject? game, string? problem) = GameProjectLoader.Load(folder);
            string checks = game is null ? "" : game.Manifest.Checks.Count == 0 ? "generic checks" : "checks: " + string.Join(", ", game.Manifest.Checks.Order(StringComparer.Ordinal));
            AnsiConsole.WriteLine(game is null
                ? folder + ": not usable: " + problem
                : game.Product + " " + game.Version + " (" + game.Engine + " " + game.EngineVersion + ", " + (game.Networked ? "networked" : "not networked") + "; " + checks + ")  " + folder);
        }
        return 0;
    }
}
