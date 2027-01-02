using System.ComponentModel;
using NetWatchr.Core.Checks;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>
/// <c>netwatchr-cli check &lt;folder&gt;</c>: the network check (<see cref="NetworkCheck"/>'s ten rules) on a headless
/// server and bot clients of the game's build, or on a saved session (<c>--session</c>). What CI runs; a game without
/// Unity Netcode passes at once. Exits 1 on any failure, naming the rule and the session folder.
/// </summary>
internal sealed class CheckCommand : Command<CheckCommand.Settings>
{
    public sealed class Settings : GameSettings
    {
        [CommandOption("--clients <COUNT>")]
        [DefaultValue(2)]
        public int Clients { get; init; } = 2;

        [CommandOption("--seconds <SECONDS>")]
        [Description("How long the session runs (default 45).")]
        [DefaultValue(45)]
        public int Seconds { get; init; } = 45;

        [CommandOption("--build <KIND>")]
        [Description("Build first: development (rules 7 and 8 need it) or release.")]
        public string? Build { get; init; }

        [CommandOption("--session <FOLDER>")]
        [Description("Check a saved session folder instead of running one (rule 7's live part is skipped).")]
        public string? Session { get; init; }

        public override ValidationResult Validate() =>
            Clients is < 1 or > 8 ? ValidationResult.Error("--clients must be from 1 to 8.")
            : Seconds is < 10 or > 600 ? ValidationResult.Error("--seconds must be from 10 to 600.")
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
            AnsiConsole.WriteLine("Network check: not a networked game (no Unity Netcode, no Unreal server target), nothing to check.");
            return 0;
        }
        if (settings.Session is { } saved)
        {
            IReadOnlyList<CheckedProcess> processes = SessionReader.Read(saved);
            int clients = processes.Count(p => p.Label.StartsWith("client", StringComparison.Ordinal));
            return Report(new CheckInput(clients, processes, null, null, [], Rules: game.Manifest.Checks), saved);
        }

        Cli.PrunePlaytests();
        DiagLog log = Cli.Log();
        var containers = new ContainerRegistry();
        var directory = new SessionDirectory(SessionDirectory.Default, containers);
        using var monitor = new SessionMonitor(directory, new TcpTelemetryConnector(), null, TimeProvider.System, log);
        var launcher = new Launcher(new ProcessHost(), new WindowArranger(), monitor, TimeProvider.System, log, containers, SessionDirectory.Default);

        return CliLoop.Run(async () =>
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
            AnsiConsole.WriteLine("Network check: a server and " + settings.Clients + " bot clients for " + settings.Seconds + " s.");
            string session;
            try
            {
                session = await launcher.StartAsync(game, new LaunchPlan { Clients = settings.Clients, Headless = true, Bots = true, ContainerClients = !OperatingSystem.IsWindows() }, null, cancellationToken);
            }
            catch (LaunchRefusedException refused)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape(refused.Message) + "[/]");
                return 1;
            }
            List<(int Pid, string Label)> started = launcher.Launched.Select(p => (p.ProcessId, p.Spec.Label)).ToList();

            // The live questions while the session runs, then the session runs its course.
            Task wait = Task.Delay(TimeSpan.FromSeconds(settings.Seconds), cancellationToken);
            var answers = new Dictionary<string, (Core.Telemetry.CommandResult? Outside, Core.Telemetry.CommandResult? Table)>();
            foreach ((int pid, string label) in started)
                answers[label] = await LiveProbe.AskAsync(monitor, pid, TimeProvider.System, cancellationToken);
            await wait;

            // How each process stands before they're stopped: one that already exited, and what it printed.
            Dictionary<string, string> notes = launcher.Launched.ToDictionary(p => p.Spec.Label, p => ProcessNote.Describe(
                p.Process.HasExited, p.Process.ExitCode, File.Exists(p.Spec.LogPath), p.Process.FirstOutput));

            IReadOnlyList<(string Label, StopOutcome Outcome)> stops = await launcher.StopAllAsync(cancellationToken);
            await Task.Delay(SessionMonitor.UnregisterGrace + TimeSpan.FromSeconds(1), cancellationToken);
            List<ProbeFinding> findings = started.Select(s =>
            {
                ProcessState? state = monitor.Find(s.Pid);
                answers.TryGetValue(s.Label, out var asked);
                return new ProbeFinding(s.Label, state?.Registration.Role ?? "", state?.Hello?.ProtocolVersion ?? 0,
                    state?.Hello?.Commands.Count ?? 0, state?.SampleCount ?? 0, asked.Outside, asked.Table);
            }).Where(f => f.Protocol != 0 || f.Role.Length > 0).ToList();
            List<int> left = started.Where(s => monitor.Find(s.Pid) is { } seen && directory.IsRegistered(seen.Registration)).Select(s => s.Pid).ToList();

            var input = new CheckInput(settings.Clients, SessionReader.Read(session), findings,
                stops.Select(s => (s.Label, s.Outcome.ToString().ToLowerInvariant())).ToList(), left, notes, game.Manifest.Checks);
            return Report(input, session);
        }, monitor.Pump, TimeSpan.FromMilliseconds(100));
    }

    private static int Report(CheckInput input, string session)
    {
        IReadOnlyList<string> failures = NetworkCheck.Failures(input);
        string summary = NetworkCheck.Summary(input);
        if (failures.Count == 0)
        {
            AnsiConsole.MarkupLine("[green]" + Markup.Escape("Network check: OK (" + summary + "). Session: " + session) + "[/]");
            return 0;
        }
        foreach (string failure in failures)
            AnsiConsole.MarkupLine("[red]" + Markup.Escape("FAIL: " + failure) + "[/]");
        AnsiConsole.WriteLine("Network check failed (" + summary + "). Session: " + session);
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
        {
            // The runners keep their workspace: this session alone goes to the job's temp folder, which CI uploads.
            if (Environment.GetEnvironmentVariable("RUNNER_TEMP") is { Length: > 0 } temp)
                CopyFolder(session, Path.Combine(temp, "network-check"));
            Console.WriteLine("::error title=Network check failed::" + failures.Count + " problem(s); session in " + session);
        }
        return 1;
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
