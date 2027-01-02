using System.Globalization;
using System.Text;
using System.Text.Json;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Sessions;

/// <summary>
/// One game's processes running together (a server and its clients, or a single player and its background server),
/// grouped by product: they start, are watched and are recorded as one session.
/// </summary>
public sealed class SessionGroup(string product, DateTimeOffset startedUtc)
{
    private readonly List<ProcessState> _processes = [];

    public string Product { get; } = product;

    public DateTimeOffset StartedUtc { get; } = startedUtc;

    public DateTimeOffset? EndedUtc { get; internal set; }

    public bool IsLive => EndedUtc is null;

    public IReadOnlyList<ProcessState> Processes => _processes;

    /// <summary>Where this session is recorded, or null if recording is off.</summary>
    public string? RecordingFolder => Recording?.Folder;

    internal IRecording? Recording { get; set; }

    internal void Add(ProcessState process) => _processes.Add(process);
}

/// <summary>
/// Finds every game process that registers on this machine, reads its telemetry, keeps the model of each, raises
/// flags, and records each session: the one piece of logic both the app and the CLI run (they differ only in how they
/// show it). Call <see cref="Pump"/> often, always from the same thread; everything here happens in it.
/// </summary>
public sealed class SessionMonitor : IDisposable
{
    public static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(1);

    /// <summary>After a connection closes, how long to wait for the process to unregister before calling it lost.</summary>
    public static readonly TimeSpan UnregisterGrace = TimeSpan.FromSeconds(2);

    public const int EndedSessionsKept = 20;

    private readonly ISessionDirectory _directory;
    private readonly ITelemetryConnector _connector;
    private readonly IRecordingStore? _recordings;
    private readonly TimeProvider _time;
    private readonly DiagLog _log;
    private readonly List<SessionGroup> _sessions = [];
    private readonly Dictionary<int, Watched> _watched = [];
    private DateTimeOffset _nextScan = DateTimeOffset.MinValue;

    public SessionMonitor(ISessionDirectory directory, ITelemetryConnector connector, IRecordingStore? recordings, TimeProvider time, DiagLog log)
    {
        _directory = directory;
        _connector = connector;
        _recordings = recordings;
        _time = time;
        _log = log;
    }

    /// <summary>Live sessions first (newest first), then the ones that ended.</summary>
    public IReadOnlyList<SessionGroup> Sessions => _sessions;

    /// <summary>Raised from <see cref="Pump"/> when anything changed.</summary>
    public event Action? Changed;

    /// <summary>Raised from <see cref="Pump"/> for every new flag.</summary>
    public event Action<SessionGroup, Flag>? Flagged;

    /// <summary>Scans for new processes (each second), reads every connection, and settles stopped ones.</summary>
    public void Pump()
    {
        DateTimeOffset now = _time.GetUtcNow();
        bool changed = false;
        if (now >= _nextScan)
        {
            _nextScan = now + ScanInterval;
            changed |= Scan(now);
        }
        foreach (Watched watched in _watched.Values.ToList())
            changed |= Read(watched, now);
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>
    /// The latest process with this id that the monitor knows (watched now, or in a session it remembers), or null.
    /// Windows hands ids out again, so one id can be several processes, even in one session.
    /// </summary>
    public ProcessState? Find(int processId) =>
        _watched.TryGetValue(processId, out Watched? watched) ? watched.Process
            : _sessions.SelectMany(s => s.Processes.Reverse()).FirstOrDefault(p => p.ProcessId == processId);

    private int _requests;

    /// <summary>
    /// Asks a process to run a command from its own table (the hello's; NetWatchr sends nothing else), with these
    /// argument values. Returns the request's id, whose answer arrives in the process's <see cref="ProcessState.Results"/>;
    /// null if the process isn't connected or doesn't offer that command.
    /// </summary>
    public string? SendCommand(int processId, string name, IReadOnlyDictionary<string, int> values)
    {
        if (!_watched.TryGetValue(processId, out Watched? watched) || watched.Process.Hello?.Commands.FirstOrDefault(c => c.Name == name) is not { } command)
            return null;
        string requestId = "nw-" + (++_requests).ToString(CultureInfo.InvariantCulture);
        if (!Send(processId, command.Request(requestId, values)))
            return null;
        _log.CommandSent(watched.Process.Name, processId, name);
        return requestId;
    }

    /// <summary>Asks the kit in a game for a step with a player's hands; the request's id, or null if it isn't connected.</summary>
    public string? SendHands(int processId, string step, IReadOnlyDictionary<string, string> values)
    {
        string requestId = "nw-" + (++_requests).ToString(CultureInfo.InvariantCulture);
        return Send(processId, KitInfo.Request(requestId, step, values)) ? requestId : null;
    }

    /// <summary>Sends a line to a process; false if it isn't connected.</summary>
    public bool Send(int processId, string line) =>
        _watched.TryGetValue(processId, out Watched? watched) && watched.Connection is { IsOpen: true } connection && connection.Send(line);

    private bool Scan(DateTimeOffset now)
    {
        bool changed = false;
        foreach (SessionRegistration registration in _directory.Scan())
        {
            if (_watched.ContainsKey(registration.ProcessId))
                continue;
            SessionGroup session = LiveSession(registration.Product, now);
            var process = new ProcessState(registration);
            session.Add(process);
            _watched[registration.ProcessId] = new Watched(process, session);
            _log.ProcessFound(registration.Product, registration.Name, registration.Role, registration.ProcessId);
            changed = true;
        }
        foreach (Watched watched in _watched.Values.Where(w => w.Connection is null && w.ClosedAt is null))
        {
            watched.Connection = _connector.Connect(watched.Process.Registration.Port);
            if (watched.Connection is null && !_directory.IsAlive(watched.Process.ProcessId))
                watched.ClosedAt = now;
        }
        return changed;
    }

    private SessionGroup LiveSession(string product, DateTimeOffset now)
    {
        SessionGroup? live = _sessions.FirstOrDefault(s => s.IsLive && s.Product == product);
        if (live is not null)
            return live;
        live = new SessionGroup(product, now);
        if (_recordings is not null)
        {
            try
            {
                live.Recording = _recordings.Begin(product, now);
                _log.RecordingStarted(product);
                int pruned = _recordings.Prune(live.Recording.Folder);
                if (pruned > 0)
                    _log.RecordingsPruned(pruned);
            }
            catch (IOException exception)
            {
                _log.RecordingFailed(exception.Message);
            }
        }
        _sessions.Insert(0, live);
        return live;
    }

    private bool Read(Watched watched, DateTimeOffset now)
    {
        bool changed = false;
        ProcessState process = watched.Process;
        if (watched.Connection is { } connection)
        {
            while (connection.TryRead(out string? line))
            {
                changed = true;
                TelemetryMessage? message = TelemetryParser.Parse(line);
                Record(watched, message, line);
                if (message is null)
                    continue;
                foreach (Flag flag in process.Apply(message, now))
                    Raise(watched.Session, flag);
            }
            if (!connection.IsOpen && watched.ClosedAt is null)
            {
                watched.ClosedAt = now;
                changed = true;
            }
        }
        if (watched.ClosedAt is DateTimeOffset closed && now - closed >= UnregisterGrace)
        {
            if (_directory.IsAlive(process.ProcessId) && _directory.IsRegistered(process.Registration))
            {
                // Still running: the socket dropped, not the game. Connect again on the next scan.
                watched.Connection?.Dispose();
                watched.Connection = null;
                watched.ClosedAt = null;
                return changed;
            }
            bool unregistered = !_directory.IsRegistered(process.Registration);
            foreach (Flag flag in process.Stop(unregistered, now))
                Raise(watched.Session, flag);
            _log.ProcessEnded(process.Registration.Product, process.Name, process.ProcessId, unregistered);
            watched.Connection?.Dispose();
            _watched.Remove(process.ProcessId);
            EndSessionIfDone(watched.Session, now);
            changed = true;
        }
        return changed;
    }

    private void Raise(SessionGroup session, Flag flag)
    {
        if (flag.Severity != FlagSeverity.Info)
            _log.Flagged(flag.Process, flag.Severity.ToString(), flag.Kind);
        Flagged?.Invoke(session, flag);
    }

    private void Record(Watched watched, TelemetryMessage? message, string line)
    {
        if (watched.Session.Recording is not { } recording)
            return;
        string file = message switch
        {
            Hello => "hello.jsonl",
            GameEvent gameEvent => LogKinds.FileFor(gameEvent.Name),
            Sample => "metrics.jsonl",
            Problem => "problems.jsonl",
            CommandResult => "commands.jsonl",
            _ => "other.jsonl",
        };
        try
        {
            recording.Write(RecordedName(watched), file, line);
        }
        catch (IOException exception)
        {
            _log.RecordingFailed(exception.Message);
            watched.Session.Recording = null;
            recording.Dispose();
        }
    }

    /// <summary>The process's folder in the recording: its name, with its id when another process has that name.</summary>
    private static string RecordedName(Watched watched)
    {
        string name = watched.Process.Name;
        bool shared = watched.Session.Processes.Any(p => p != watched.Process && p.Name == name);
        return shared ? name + "-" + watched.Process.ProcessId.ToString(CultureInfo.InvariantCulture) : name;
    }

    private void EndSessionIfDone(SessionGroup session, DateTimeOffset now)
    {
        if (_watched.Values.Any(w => w.Session == session))
            return;
        session.EndedUtc = now;
        if (session.Recording is { } recording)
        {
            try
            {
                recording.Finish(Summary(session));
            }
            catch (IOException exception)
            {
                _log.RecordingFailed(exception.Message);
            }
            recording.Dispose();
            session.Recording = null;
        }
        // Ended sessions move behind the live ones; the oldest are forgotten (their recordings stay).
        _sessions.Remove(session);
        int firstEnded = _sessions.FindIndex(s => !s.IsLive);
        _sessions.Insert(firstEnded < 0 ? _sessions.Count : firstEnded, session);
        while (_sessions.Count(s => !s.IsLive) > EndedSessionsKept)
            _sessions.RemoveAt(_sessions.FindLastIndex(s => !s.IsLive));
    }

    /// <summary>The session's summary: who took part, how long, and every flag.</summary>
    public static string Summary(SessionGroup session)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("product", session.Product);
            json.WriteString("startedUtc", session.StartedUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            if (session.EndedUtc is DateTimeOffset ended)
                json.WriteString("endedUtc", ended.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            json.WriteStartArray("processes");
            foreach (ProcessState process in session.Processes)
            {
                json.WriteStartObject();
                json.WriteString("name", process.Name);
                json.WriteString("role", process.Registration.Role);
                json.WriteNumber("pid", process.ProcessId);
                json.WriteString("version", process.Registration.Version);
                json.WriteString("status", process.Status.ToString().ToLowerInvariant());
                json.WriteNumber("events", process.EventCount);
                json.WriteNumber("samples", process.SampleCount);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("flags");
            foreach (Flag flag in session.Processes.SelectMany(p => p.Flags).OrderBy(f => f.AtUtc))
            {
                json.WriteStartObject();
                json.WriteString("utc", flag.AtUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
                json.WriteString("process", flag.Process);
                json.WriteString("severity", flag.Severity.ToString().ToLowerInvariant());
                json.WriteString("kind", flag.Kind);
                json.WriteString("text", flag.Text);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public void Dispose()
    {
        foreach (Watched watched in _watched.Values)
            watched.Connection?.Dispose();
        _watched.Clear();
        foreach (SessionGroup session in _sessions.Where(s => s.Recording is not null))
        {
            try
            {
                session.Recording!.Finish(Summary(session));
            }
            catch (IOException)
            {
                // Closing anyway.
            }
            session.Recording!.Dispose();
            session.Recording = null;
        }
    }

    private sealed class Watched(ProcessState process, SessionGroup session)
    {
        public ProcessState Process { get; } = process;

        public SessionGroup Session { get; } = session;

        public ITelemetryConnection? Connection { get; set; }

        public DateTimeOffset? ClosedAt { get; set; }
    }
}
