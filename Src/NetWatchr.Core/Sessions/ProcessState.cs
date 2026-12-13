using System.Globalization;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Sessions;

public enum ProcessStatus
{
    /// <summary>Registered; NetWatchr is connecting or waiting for its hello.</summary>
    Connecting,

    /// <summary>Reporting.</summary>
    Live,

    /// <summary>Speaks another protocol version than this NetWatchr reads: shown, not read.</summary>
    Unreadable,

    /// <summary>Stopped and unregistered: it ended normally.</summary>
    Ended,

    /// <summary>Its connection closed but its registration stayed: it crashed or was killed.</summary>
    Lost,
}

/// <summary>
/// Everything NetWatchr knows about one game process: what it registered as, what it said, its recent samples and
/// events, and the flags its messages raised. Fed on one thread (<see cref="SessionMonitor"/>'s).
/// </summary>
public sealed class ProcessState(SessionRegistration registration)
{
    public const int SamplesKept = 240;
    public const int EventsKept = 1000;
    public const int FlagsKept = 500;

    private readonly Queue<Sample> _samples = new();
    private readonly LinkedList<GameEvent> _events = new();
    private readonly List<Flag> _flags = [];
    private readonly Dictionary<string, DateTimeOffset> _lastRaised = new(StringComparer.Ordinal);

    public SessionRegistration Registration { get; } = registration;

    public int ProcessId => Registration.ProcessId;

    public string Name => Registration.Name;

    public ProcessStatus Status { get; internal set; } = ProcessStatus.Connecting;

    public Hello? Hello { get; private set; }

    public Sample? LatestSample { get; private set; }

    /// <summary>The last minute of samples, oldest first.</summary>
    public IReadOnlyCollection<Sample> Samples => _samples;

    /// <summary>The most recent events, oldest first.</summary>
    public IReadOnlyCollection<GameEvent> Events => _events;

    public IReadOnlyList<Flag> Flags => _flags;

    /// <summary>The answers to the commands NetWatchr sent, newest last (the last 50).</summary>
    public IReadOnlyList<CommandResult> Results => _results;

    private readonly List<CommandResult> _results = [];

    public long EventCount { get; private set; }

    public long SampleCount { get; private set; }

    /// <summary>Takes in one message; returns the flags it raised (also kept in <see cref="Flags"/>).</summary>
    public IReadOnlyList<Flag> Apply(TelemetryMessage message, DateTimeOffset now)
    {
        var raised = new List<Flag>();
        switch (message)
        {
            case Hello hello:
                Hello = hello;
                Status = hello.ProtocolVersion == TelemetryMessage.Protocol ? ProcessStatus.Live : ProcessStatus.Unreadable;
                if (Status == ProcessStatus.Unreadable)
                    Raise(raised, now, FlagSeverity.Warn, "protocol", F($"speaks protocol {hello.ProtocolVersion}; this NetWatchr reads {TelemetryMessage.Protocol}"));
                break;
            case GameEvent gameEvent:
                EventCount++;
                _events.AddLast(gameEvent);
                if (_events.Count > EventsKept)
                    _events.RemoveFirst();
                FlagEvent(raised, gameEvent, now);
                break;
            case Sample sample:
                SampleCount++;
                FlagSample(raised, sample, now);
                _samples.Enqueue(sample);
                if (_samples.Count > SamplesKept)
                    _samples.Dequeue();
                LatestSample = sample;
                break;
            case CommandResult result:
                _results.Add(result);
                if (_results.Count > 50)
                    _results.RemoveAt(0);
                break;
            case Problem problem:
                FlagSeverity severity = problem.Kind == "warning" ? FlagSeverity.Warn : FlagSeverity.Error;
                Raise(raised, now, severity, problem.Kind, FirstLine(problem.Text));
                break;
        }
        return raised;
    }

    /// <summary>The process stopped: normally if it unregistered, otherwise lost.</summary>
    public IReadOnlyList<Flag> Stop(bool unregistered, DateTimeOffset now)
    {
        var raised = new List<Flag>();
        if (Status is ProcessStatus.Ended or ProcessStatus.Lost)
            return raised;
        Status = unregistered ? ProcessStatus.Ended : ProcessStatus.Lost;
        if (unregistered)
            Raise(raised, now, FlagSeverity.Info, "ended", "stopped");
        else
            Raise(raised, now, FlagSeverity.Error, "lost", "stopped without unregistering (crashed or killed)");
        return raised;
    }

    /// <summary>The usual round trip of a connection: the median of the samples kept, or null with none.</summary>
    public double? MedianRoundTrip(int connectionId)
    {
        List<double> trips = _samples.SelectMany(s => s.Connections).Where(c => c.Id == connectionId && c.RoundTripMs > 0)
            .Select(c => c.RoundTripMs).Order().ToList();
        return trips.Count == 0 ? null : trips[trips.Count / 2];
    }

    private void FlagEvent(List<Flag> raised, GameEvent gameEvent, DateTimeOffset now)
    {
        switch (gameEvent.Name)
        {
            case "net.disconnected" when gameEvent.Field("reason") == "ClosedByRemote":
                // The other end closed it: a player leaving, or the server stopping. Worth a line, not a warning.
                Raise(raised, now, FlagSeverity.Info, "disconnect", F($"connection {gameEvent.Field("id") ?? "?"} closed by the other end"));
                break;
            case "net.disconnected":
                Raise(raised, now, FlagSeverity.Warn, "disconnect",
                    F($"connection {gameEvent.Field("id") ?? "?"} disconnected ({gameEvent.Field("reason") ?? "no reason"})"));
                break;
            case "net.failed":
                Raise(raised, now, FlagSeverity.Error, "network", "network failed: " + (gameEvent.Field("reason") ?? "no reason"));
                break;
        }
    }

    private void FlagSample(List<Flag> raised, Sample sample, DateTimeOffset now)
    {
        foreach (ConnectionSample connection in sample.Connections)
        {
            double? usual = MedianRoundTrip(connection.Id);
            if (usual is double median && _samples.Count >= 8 && connection.RoundTripMs >= HealthRules.SpikeFloorMs
                && connection.RoundTripMs >= median * HealthRules.SpikeFactor)
            {
                Raise(raised, now, FlagSeverity.Warn, "spike",
                    F($"round trip spike on connection {connection.Id}: {connection.RoundTripMs:0} ms (usually {median:0})"), connection.Id.ToString(CultureInfo.InvariantCulture));
            }
        }
        if (sample.Seconds < HealthRules.WarmUpSeconds)
            return;
        bool server = Registration.Role is "server";
        double minimum = server ? HealthRules.ServerMinimumFps : HealthRules.ClientMinimumFps;
        if (sample.Fps > 0 && sample.Fps < minimum)
        {
            string what = server ? "below its tick rate" : "a low frame rate";
            Raise(raised, now, FlagSeverity.Warn, "fps", F($"{what}: {sample.Fps:0} fps"));
        }
        if (sample.WorstFrameMs >= HealthRules.HitchMs)
            Raise(raised, now, FlagSeverity.Warn, "hitch", F($"a {sample.WorstFrameMs:0} ms frame"));
    }

    /// <summary>Raises a flag unless the same kind (and key) was raised within <see cref="HealthRules.Quiet"/>.</summary>
    private void Raise(List<Flag> raised, DateTimeOffset now, FlagSeverity severity, string kind, string text, string? key = null)
    {
        string quietKey = kind + "|" + (key ?? text);
        if (kind is "spike" or "fps" or "hitch")
            quietKey = kind + "|" + key;
        if (severity != FlagSeverity.Info && _lastRaised.TryGetValue(quietKey, out DateTimeOffset last) && now - last < HealthRules.Quiet)
            return;
        _lastRaised[quietKey] = now;
        var flag = new Flag(now, Name, severity, kind, text);
        _flags.Add(flag);
        if (_flags.Count > FlagsKept)
            _flags.RemoveAt(0);
        raised.Add(flag);
    }

    private static string FirstLine(string text)
    {
        int end = text.IndexOf('\n');
        return end < 0 ? text : text[..end];
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
