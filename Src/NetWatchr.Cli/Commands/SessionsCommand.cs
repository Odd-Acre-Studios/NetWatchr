using System.ComponentModel;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Sessions;
using NetWatchr.Platform;
using Spectre.Console;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary>
/// <c>netwatchr-cli sessions</c>: every game process on this machine and what it reports, read for a moment by the
/// same <see cref="SessionMonitor"/> the app runs, shown as a table. Records only when asked (<c>--record</c>).
/// </summary>
internal sealed class SessionsCommand : Command<SessionsCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [CommandOption("--seconds <SECONDS>")]
        [Description("How long to read the processes before showing them (default 2).")]
        [DefaultValue(2.0)]
        public double Seconds { get; init; } = 2.0;

        [CommandOption("--record <FOLDER>")]
        [Description("Record what's read into this folder, as the app records (a folder per session, a file per kind).")]
        public string? Record { get; init; }

        [CommandOption("--folder <FOLDER>")]
        [Description("The sessions folder to watch, instead of the machine-wide one.")]
        public string? Folder { get; init; }

        public override ValidationResult Validate() =>
            Seconds is < 0.1 or > 600 ? ValidationResult.Error("--seconds must be from 0.1 to 600.") : ValidationResult.Success();
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var directory = new SessionDirectory(settings.Folder ?? SessionDirectory.Default);
        RecordingStore? recordings = settings.Record is { } record ? new RecordingStore(record) : null;
        using var monitor = new SessionMonitor(directory, new TcpTelemetryConnector(), recordings, TimeProvider.System,
            Cli.Log());
        DateTime until = DateTime.UtcNow.AddSeconds(settings.Seconds);
        while (DateTime.UtcNow < until && !cancellationToken.IsCancellationRequested)
        {
            monitor.Pump();
            Thread.Sleep(100);
        }
        monitor.Pump();

        if (monitor.Sessions.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]No game sessions are running (watching " + Markup.Escape(directory.Folder) + ").[/]");
            return 0;
        }
        Show(monitor);
        return 0;
    }

    /// <summary>Every session the monitor knows, as tables, with their flags: the same lines the app shows.</summary>
    public static void Show(SessionMonitor monitor)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (SessionGroup session in monitor.Sessions)
        {
            var table = new Table().Title(Markup.Escape(SessionText.Heading(session))).Border(TableBorder.Rounded)
                .AddColumns("Process", "Role", "Status", "Round trip", "Frame rate", "Players", "Version");
            foreach (ProcessState process in session.Processes)
            {
                ProcessLine line = ProcessLine.From(process, now);
                table.AddRow(Markup.Escape(line.Name), line.Role, "[" + Color(line.Tone) + "]" + Markup.Escape(line.Status) + "[/]",
                    line.RoundTrip, line.FrameRate, line.Players, Markup.Escape(line.Version));
            }
            AnsiConsole.Write(table);
            foreach (Flag flag in session.Processes.SelectMany(p => p.Flags).OrderBy(f => f.AtUtc))
                AnsiConsole.MarkupLine("[" + Color(SessionText.ToneOf(flag.Severity)) + "]" + Markup.Escape(SessionText.Flag(flag)) + "[/]");
        }
    }

    /// <summary>The same tones the app colors, in the console's palette.</summary>
    private static string Color(Tone tone) => tone switch
    {
        Tone.Good => "green",
        Tone.Warn => "yellow",
        Tone.Bad => "red",
        _ => "grey",
    };
}
