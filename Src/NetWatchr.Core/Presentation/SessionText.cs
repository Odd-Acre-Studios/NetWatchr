using System.Globalization;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Presentation;

/// <summary>How a line looks: the app colors it, the CLI too; both read the same tone.</summary>
public enum Tone
{
    Good,
    Muted,
    Warn,
    Bad,
}

/// <summary>One process as a line: the same words in the app's list and the CLI's table.</summary>
public sealed record ProcessLine(int ProcessId, string Name, string Role, string Status, Tone Tone, string RoundTrip, string FrameRate,
    string Players, string Version)
{
    /// <summary>A warning within this long keeps a live process amber.</summary>
    public static readonly TimeSpan RecentFlag = TimeSpan.FromSeconds(30);

    public static ProcessLine From(ProcessState process, DateTimeOffset now)
    {
        Sample? sample = process.Status == ProcessStatus.Live ? process.LatestSample : null;
        (string status, Tone tone) = process.Status switch
        {
            ProcessStatus.Connecting => ("connecting", Tone.Muted),
            ProcessStatus.Unreadable => ("other protocol", Tone.Warn),
            ProcessStatus.Ended => ("ended", Tone.Muted),
            ProcessStatus.Lost => ("lost", Tone.Bad),
            _ => ("live", Recent(process, now, FlagSeverity.Error) ? Tone.Bad : Recent(process, now, FlagSeverity.Warn) ? Tone.Warn : Tone.Good),
        };
        return new ProcessLine(process.ProcessId, process.Name, process.Registration.Role, status, tone, RoundTripOf(sample),
            sample is null ? "-" : F($"{sample.Fps:0} fps"),
            sample?.Gauge("players") is double players ? F($"{players:0}") : "-",
            process.Registration.Version);
    }

    /// <summary>A client's own round trip, or a server's range over its connections.</summary>
    public static string RoundTripOf(Sample? sample)
    {
        if (sample is null || sample.Connections.Count == 0)
            return "-";
        double low = sample.Connections.Min(c => c.RoundTripMs);
        double high = sample.Connections.Max(c => c.RoundTripMs);
        return Math.Round(low) == Math.Round(high) ? F($"{low:0} ms") : F($"{low:0}-{high:0} ms");
    }

    private static bool Recent(ProcessState process, DateTimeOffset now, FlagSeverity severity) =>
        process.Flags.Any(f => f.Severity == severity && now - f.AtUtc < RecentFlag);

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Events and flags as text, the same in the app and the CLI.</summary>
public static class SessionText
{
    /// <summary>Like the game's own [play] lines: seconds, name, then key=value fields.</summary>
    public static string Event(GameEvent gameEvent)
    {
        string fields = string.Join(" ", gameEvent.Fields.Select(f => f.Key + "=" + (f.Value.Contains(' ', StringComparison.Ordinal) ? "\"" + f.Value + "\"" : f.Value)));
        string line = gameEvent.Seconds.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(7) + "  " + gameEvent.Name;
        return fields.Length == 0 ? line : line + "  " + fields;
    }

    /// <summary>A flag with its UTC time: <c>03:18:26  client1  warn  round trip spike...</c>.</summary>
    public static string Flag(Flag flag) =>
        flag.AtUtc.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + flag.Process + "  "
        + flag.Severity.ToString().ToLowerInvariant() + "  " + flag.Text;

    public static Tone ToneOf(FlagSeverity severity) => severity switch
    {
        FlagSeverity.Error => Tone.Bad,
        FlagSeverity.Warn => Tone.Warn,
        _ => Tone.Muted,
    };

    /// <summary>A session's heading: the game, when it started (UTC), and whether it's still running.</summary>
    public static string Heading(SessionGroup session) =>
        session.Product + "  " + session.StartedUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"
        + (session.IsLive ? "" : "  (ended)");

    /// <summary>The gauges of a sample as lines (<c>players 2</c>), in a stable order.</summary>
    public static IReadOnlyList<string> Gauges(Sample? sample) =>
        sample is null
            ? []
            : sample.Gauges.OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => g.Key + "  " + g.Value.ToString("0.##", CultureInfo.InvariantCulture)).ToList();
}
