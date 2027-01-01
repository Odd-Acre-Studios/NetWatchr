using System.ComponentModel;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>
/// <c>netwatchr-cli play &lt;folder&gt;</c>: a single-player playtest (the template's play.ps1, in C#): builds, starts the
/// game in a window, shows its gameplay lines and errors live, and saves the session in its own folder among the game's
/// playtests (NetWatchr's data folder) when it closes. <c>--headless</c> is Claude's check that the game starts (no window; never a playtest).
/// </summary>
internal sealed class PlayCommand : Command<PlayCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--skip-build")]
        [Description("Start the last build without building first.")]
        public bool SkipBuild { get; init; }

        [CommandOption("--il2cpp")]
        [Description("The IL2CPP check build (Build/Win64-IL2CPP) instead of the normal one.")]
        public bool Il2Cpp { get; init; }

        [CommandOption("--fullscreen")]
        public bool Fullscreen { get; init; }

        [CommandOption("--seed <SEED>")]
        [Description("Replay a session's random rolls (the seed its session.started line logged).")]
        public int? Seed { get; init; }

        [CommandOption("--headless")]
        [Description("No window and no graphics, logging to player-headless.log among the game's playtests: a start check, never a playtest. Prints the process id.")]
        public bool Headless { get; init; }

        [CommandOption("--no-wait")]
        [Description("Start the game and return at once, without watching or saving the session.")]
        public bool NoWait { get; init; }

        [CommandOption("--player-arg <ARGUMENT>")]
        [Description("An extra argument for the player; repeat for more.")]
        public string[] PlayerArguments { get; init; } = [];
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Load(out string? problem) is not { } game)
        {
            AnsiConsole.MarkupLine("[red]" + Markup.Escape(settings.Folder + ": " + problem) + "[/]");
            return 1;
        }
        bool onServer = game.Manifest.SinglePlayerOnServer;
        if (onServer && (settings.Il2Cpp || settings.Fullscreen || settings.Seed is not null || settings.NoWait || settings.PlayerArguments.Length > 0))
        {
            AnsiConsole.MarkupLine("[red]" + Markup.Escape(game.Product + " is played on a server: only --skip-build and --headless apply.") + "[/]");
            return 1;
        }
        Backend backend = settings.Il2Cpp ? Backend.Il2Cpp : Backend.Mono;
        var plan = new PlayPlan { Backend = backend, Fullscreen = settings.Fullscreen, Seed = settings.Seed, Headless = settings.Headless, Extra = settings.PlayerArguments };
        var session = new PlaySession(new ProcessHost(), new PlayRecords(), TimeProvider.System);

        Cli.PrunePlaytests();
        DiagLog log = Cli.Log();
        var containers = new ContainerRegistry();
        using var monitor = new SessionMonitor(new SessionDirectory(SessionDirectory.Default, containers), new TcpTelemetryConnector(), null, TimeProvider.System, log);
        var launcher = new Launcher(new ProcessHost(), new WindowArranger(), monitor, TimeProvider.System, log, containers, SessionDirectory.Default);

        return CliLoop.Run(async () =>
        {
            if (!settings.SkipBuild)
            {
                var builder = new GameBuilder(new UnityWorkspace(), TimeProvider.System, log);
                BuildResult built = onServer ? await builder.BuildForSessionsAsync(game, BuildKind.Development, new Progress(), cancellationToken)
                    : await builder.BuildAsync(game, PlayRules.BuildFor(game, backend), new Progress(), cancellationToken);
                if (!built.Succeeded)
                {
                    AnsiConsole.MarkupLine("[red]" + Markup.Escape("Not starting the game: " + built.Message) + "[/]");
                    return 1;
                }
            }
            string executable = PlayRules.Executable(game, backend);
            string output = PlayRules.BuildOutput(game, backend);
            if (!File.Exists(output))
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape("No build at " + output + " (leave out --skip-build).") + "[/]");
                return 1;
            }
            if (onServer)
            {
                try
                {
                    await launcher.PlayAsync(game, new LaunchPlan { Headless = settings.Headless }, folder => AnsiConsole.WriteLine("Playing. Session: " + folder), cancellationToken);
                }
                catch (LaunchRefusedException refused)
                {
                    AnsiConsole.MarkupLine("[red]" + Markup.Escape(refused.Message) + "[/]");
                    return 1;
                }
                AnsiConsole.WriteLine("The game closed, and its server with it.");
                return 0;
            }
            AnsiConsole.WriteLine("Starting " + executable);
            var shown = new Shown();
            PlayResult result = await session.RunAsync(game, plan, wait: !settings.NoWait, shown, cancellationToken);
            AnsiConsole.WriteLine("Player log: " + result.PlayerLog + " (process id " + result.ProcessId + ")");
            if (result.SessionPath is { } saved)
                AnsiConsole.WriteLine("The game closed (exit " + (result.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?") + "). Session saved: " + saved);
            return 0;
        }, monitor.Pump, TimeSpan.FromMilliseconds(100));
    }

    /// <summary>Gameplay lines as they happen; problems in red.</summary>
    private sealed class Shown : IProgress<PlayLine>
    {
        public void Report(PlayLine value) => AnsiConsole.MarkupLine(value.Problem ? "[red]" + Markup.Escape(value.Text) + "[/]" : Markup.Escape(value.Text));
    }
}
