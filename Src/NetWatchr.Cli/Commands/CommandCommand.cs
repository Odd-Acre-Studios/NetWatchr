using System.ComponentModel;
using System.Globalization;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>
/// <c>netwatchr-cli command &lt;process&gt; &lt;name&gt; [--arg name=value]...</c>: runs one command from a running game
/// process's own table (what its F1 panel can do), as the app's Commands tab does, and prints the answer.
/// </summary>
internal sealed class CommandCommand : Command<CommandCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "<PROCESS>")]
        [Description("The process: its id, or its label (client1, server); the newest with that label.")]
        public string Process { get; init; } = "";

        [CommandArgument(1, "[NAME]")]
        [Description("The command (leave it out to list the process's commands).")]
        public string? Name { get; init; }

        [CommandOption("--arg <NAME=VALUE>")]
        [Description("An argument, as name=value (a whole number, or the name of an option); repeat for more.")]
        public string[] Arguments { get; init; } = [];

        [CommandOption("--folder <FOLDER>")]
        [Description("The sessions folder to look in, instead of the machine-wide one.")]
        public string? Folder { get; init; }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        Dictionary<string, string> given = new(StringComparer.Ordinal);
        foreach (string argument in settings.Arguments)
        {
            string[] parts = argument.Split('=', 2);
            if (parts.Length != 2)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape("--arg " + argument + ": expected name=value.") + "[/]");
                return 1;
            }
            given[parts[0]] = parts[1];
        }
        using var monitor = new SessionMonitor(new SessionDirectory(settings.Folder ?? SessionDirectory.Default), new TcpTelemetryConnector(),
            null, TimeProvider.System, Cli.Log());

        return CliLoop.Run(async () =>
        {
            // A moment to find the processes and read their hellos.
            ProcessState? process = null;
            for (int wait = 0; wait < 30 && (process = Find(monitor, settings.Process)) is not { Hello: not null }; wait++)
                await Task.Delay(100, cancellationToken);
            if (process?.Hello is not { } hello)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape("No running game process " + settings.Process + ".") + "[/]");
                return 1;
            }
            if (settings.Name is null)
            {
                foreach (CommandInfo command in hello.Commands)
                {
                    string arguments = string.Join(", ", command.Args.Select(a => a.HasNames
                        ? a.Name + " " + string.Join(" | ", a.OptionNames) : F($"{a.Name} {a.Min}-{a.Max} (default {a.Default})")));
                    AnsiConsole.WriteLine(command.Name + "  [" + (command.RunsHere ? "here" : "server") + "]  " + command.Description
                        + (arguments.Length > 0 ? "  args: " + arguments : ""));
                }
                return 0;
            }
            IReadOnlyDictionary<string, int> values = new Dictionary<string, int>();
            if (hello.Commands.FirstOrDefault(c => c.Name == settings.Name)?.Read(given, out values) is { } wrong)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape(wrong + ".") + "[/]");
                return 1;
            }
            string? requestId = monitor.SendCommand(process.ProcessId, settings.Name, values);
            if (requestId is null)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape(process.Name + " doesn't offer " + settings.Name + " (its F1 table doesn't have it).") + "[/]");
                return 1;
            }
            for (int wait = 0; wait < 50; wait++)
            {
                if (process.Results.FirstOrDefault(r => r.RequestId == requestId) is { } result)
                {
                    AnsiConsole.MarkupLine((result.Ran ? "[green]" : "[red]") + Markup.Escape(result.Name + " on " + process.Name + ": "
                        + (result.Ran ? result.Message : "refused, " + result.Message)) + "[/]");
                    return result.Ran ? 0 : 1;
                }
                await Task.Delay(100, cancellationToken);
            }
            AnsiConsole.MarkupLine("[red]No answer within 5 s.[/]");
            return 1;
        }, monitor.Pump, TimeSpan.FromMilliseconds(100));
    }

    /// <summary>A live process by id, or the newest with that label.</summary>
    private static ProcessState? Find(SessionMonitor monitor, string which)
    {
        IEnumerable<ProcessState> live = monitor.Sessions.SelectMany(s => s.Processes).Where(p => p.Status is ProcessStatus.Live or ProcessStatus.Connecting);
        return int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            ? live.FirstOrDefault(p => p.ProcessId == id)
            : live.Where(p => p.Name == which).OrderByDescending(p => p.ProcessId).FirstOrDefault();
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
