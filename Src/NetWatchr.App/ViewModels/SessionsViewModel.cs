using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.App.ViewModels;

/// <summary>A row of the process list: a session's heading, or one of its processes.</summary>
public abstract class SessionListRow : ObservableObject
{
}

/// <summary>
/// A session's heading row: the game, when it started, how many processes, and whether it's expanded. Clicking it
/// collapses or expands the session; a session whose processes have all stopped collapses by itself, unless Matt
/// opened it (Matt, 2026-12-13: "compact the finished runs").
/// </summary>
/// <remarks>
/// The heading toggles through its own button (<see cref="ToggleCommand"/>), never through the list's selection: the
/// list rebuilt its rows while the ListBox was still handling the click that selected the heading, and Avalonia then
/// read its selection at positions that no longer existed ("Index was out of range"; NetWatchr froze and closed, M4
/// playtest).
/// </remarks>
public sealed partial class SessionHeaderRow(string key, Action<SessionHeaderRow> toggle, Func<SessionHeaderRow, Task> stop, Action<SessionHeaderRow>? openFolder = null)
    : SessionListRow
{
    public string Key { get; } = key;

    /// <summary>
    /// Opens the session's folder: its logs, its screenshots, everything it saved (Matt, 2026-12-20: "a button to
    /// NetWatchr that opens the session's folder").
    /// </summary>
    [RelayCommand]
    private void OpenFolder() => openFolder?.Invoke(this);

    /// <summary>The session's folder on disk, if known (its Folder button shows only then).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolder))]
    public partial string? Folder { get; set; }

    public bool HasFolder => !string.IsNullOrEmpty(Folder);

    [RelayCommand]
    private void Toggle() => toggle(this);

    /// <summary>Stops every process of the session still running, clients first (Matt, 2026-12-14).</summary>
    [RelayCommand]
    private Task Stop() => stop(this);

    /// <summary>Whether any of the session's processes is still running: its Stop all button shows only then.</summary>
    [ObservableProperty]
    public partial bool CanStop { get; set; }

    /// <summary>The running processes: their ids and names (server, client1...), for <see cref="StopCommand"/>.</summary>
    public IReadOnlyList<(int ProcessId, string Name)> Running { get; set; } = [];

    [ObservableProperty]
    public partial string Heading { get; set; } = "";

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    public partial bool Expanded { get; set; } = true;

    /// <summary>Gray once ended; red if a process was lost; else as its liveliest process.</summary>
    [ObservableProperty]
    public partial Tone Tone { get; set; }
}

/// <summary>One process in the list; updated in place so the selection and scroll stay put.</summary>
/// <remarks>
/// A row is its session's process: Windows hands a process id out again, so an ended session and a new one can each
/// hold a process with the same id (2026-12-14: the 18:47 session's client2 and the 20:40 session's server were both
/// process 62116, and keying rows by the id alone crashed the page).
/// </remarks>
public sealed partial class ProcessRowViewModel(int processId, string session) : SessionListRow
{
    public int ProcessId { get; } = processId;

    /// <summary>The key of the session it's in.</summary>
    public string Session { get; } = session;

    /// <summary>Unique on the page: the session and the process id.</summary>
    public string Key => Session + "/" + ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Role { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    public partial Tone Tone { get; set; }

    [ObservableProperty]
    public partial string RoundTrip { get; set; } = "";

    [ObservableProperty]
    public partial string FrameRate { get; set; } = "";

    public void Show(ProcessLine line)
    {
        Name = line.Name;
        Role = line.Role;
        Status = line.Status;
        Tone = line.Tone;
        RoundTrip = line.RoundTrip;
        FrameRate = line.FrameRate;
    }
}

/// <summary>A line of text with its tone (a flag, an event).</summary>
public sealed record ToneLine(string Text, Tone Tone);

/// <summary>
/// The sessions page: every process the monitor knows, and the selected one's details. Presentation only: what it
/// shows comes from Core (<see cref="SessionMonitor"/>, <see cref="ProcessLine"/>, <see cref="SessionText"/>), the same
/// as the CLI's.
/// </summary>
public sealed partial class SessionsViewModel : ObservableObject
{
    public const int EventsShown = 500;

    private readonly SessionMonitor _monitor;
    private readonly TimeProvider _time;
    private readonly Launcher? _launcher;
    private readonly Core.Diagnostics.DiagLog? _log;
    private readonly Dictionary<string, SessionHeaderRow> _headers = [];
    private readonly Dictionary<string, bool> _chosen = [];
    private int? _selectWhenLive;
    private bool _syncing;
    private long _shownEvents = -1;
    private int _shownFlags = -1;
    private string? _shownProcess;
    private string _shownFilter = "";

    public SessionsViewModel(SessionMonitor monitor, TimeProvider time, Launcher? launcher = null, Core.Diagnostics.DiagLog? log = null)
    {
        _log = log;
        _monitor = monitor;
        _time = time;
        _launcher = launcher;
    }

    /// <summary>Opens a file or folder in Windows (the app sets it; tests leave it alone).</summary>
    public Action<string>? Open { get; set; }

    /// <summary>Whether NetWatchr launched the selected process (it can restart only those).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartSelectedCommand))]
    public partial bool SelectedIsLaunched { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopSelectedCommand))]
    public partial bool SelectedIsRunning { get; private set; }

    [ObservableProperty]
    public partial string ActionStatus { get; private set; } = "";

    private bool CanStopSelected() => SelectedIsRunning && _launcher is not null;

    /// <summary>Asks the selected process to quit (app.quit, as its F1 button does); one NetWatchr launched is killed if it won't.</summary>
    [RelayCommand(CanExecute = nameof(CanStopSelected))]
    private async Task StopSelected()
    {
        if (SelectedProcess is not { } row || _launcher is null)
            return;
        _log?.UserAction("stop " + row.Name + " (process " + row.ProcessId + ")");
        ActionStatus = "Stopping " + row.Name + "...";
        StopOutcome outcome = await _launcher.StopAsync(row.ProcessId, CancellationToken.None);
        ActionStatus = row.Name + ": " + outcome switch
        {
            StopOutcome.Quit => "quit when asked.",
            StopOutcome.Exited => "had already stopped.",
            _ => "didn't quit in time; killed.",
        };
    }

    private static bool IsRunning(ProcessState process) => process.Status is ProcessStatus.Live or ProcessStatus.Connecting or ProcessStatus.Unreadable;

    /// <summary>Stops a whole session from its heading: clients first, then the server (Core's <see cref="Launcher.StopEachAsync"/>).</summary>
    private async Task StopSession(SessionHeaderRow header)
    {
        if (_launcher is null || header.Running.Count == 0)
            return;
        _log?.UserAction("stop session " + header.Heading + " (" + string.Join(", ", header.Running.Select(p => p.Name)) + ")");
        ActionStatus = "Stopping " + header.Heading + "...";
        IReadOnlyList<(string Label, StopOutcome Outcome)> stops = await _launcher.StopEachAsync(header.Running, CancellationToken.None);
        ActionStatus = header.Heading + ": " + string.Join(", ", stops.Select(s => s.Label + " " + s.Outcome switch
        {
            StopOutcome.Quit => "quit",
            StopOutcome.Exited => "had stopped",
            _ => "killed",
        })) + ".";
    }

    private bool CanRestartSelected() => SelectedIsLaunched;

    [RelayCommand(CanExecute = nameof(CanRestartSelected))]
    private async Task RestartSelected()
    {
        if (SelectedProcess is not { } row || _launcher is null)
            return;
        _log?.UserAction("restart " + row.Name + " (process " + row.ProcessId + ")");
        ActionStatus = "Restarting " + row.Name + "...";
        LaunchedProcess? again = await _launcher.RestartAsync(row.ProcessId, CancellationToken.None);
        _selectWhenLive = again?.ProcessId;
        ActionStatus = again is null ? row.Name + " wasn't launched by NetWatchr." : row.Name + " restarted (process " + again.ProcessId + ").";
    }

    /// <summary>
    /// A session's folder: where a process NetWatchr launched writes its log, or the folder a game says it logs to (its
    /// telemetry hello; a container's own paths don't count), if that folder is there.
    /// </summary>
    private string? FolderOf(SessionGroup session)
    {
        foreach (ProcessState process in session.Processes)
        {
            string? log = _launcher?.Find(process.ProcessId)?.Spec.LogPath;
            string? folder = log is not null ? Path.GetDirectoryName(log) : process.Hello?.LogsFolder;
            if (!string.IsNullOrEmpty(folder) && Path.IsPathRooted(folder) && FolderExists(folder))
                return folder;
        }
        return null;
    }

    /// <summary>Whether a folder is there (tests set their own).</summary>
    public Func<string, bool> FolderExists { get; set; } = Directory.Exists;

    private void OpenSessionFolder(SessionHeaderRow header)
    {
        _log?.UserAction("open session folder " + header.Heading);
        if (header.Folder is { Length: > 0 } folder)
            Open?.Invoke(folder);
    }

    /// <summary>The selected process's Unity log if NetWatchr launched it, else its folder of split telemetry logs.</summary>
    [RelayCommand]
    private void OpenSelectedLog()
    {
        if (SelectedProcess is not { } row)
            return;
        _log?.UserAction("open log " + row.Name + " (process " + row.ProcessId + ")");
        string? target = _launcher?.Find(row.ProcessId)?.Spec.LogPath ?? Find(row)?.Item2.Hello?.LogsFolder;
        if (!string.IsNullOrEmpty(target))
            Open?.Invoke(target);
        else
            ActionStatus = "No log is known for " + row.Name + ".";
    }

    /// <summary>Every process the monitor knows, in session order (collapsed ones included).</summary>
    public ObservableCollection<ProcessRowViewModel> Processes { get; } = [];

    /// <summary>What the list shows: each session's heading, and the processes of the expanded ones.</summary>
    public ObservableCollection<SessionListRow> Rows { get; } = [];

    /// <summary>The list's selection: a process (shown in the details), or a heading (which toggles its session).</summary>
    [ObservableProperty]
    public partial SessionListRow? SelectedRow { get; set; }

    partial void OnSelectedRowChanged(SessionListRow? value)
    {
        if (_syncing)
            return;
        switch (value)
        {
            case ProcessRowViewModel process:
                SelectedProcess = process;
                break;
            case SessionHeaderRow:
                // A heading toggles through its own button; selecting it (the keyboard) changes nothing here, and the
                // list isn't rebuilt while the ListBox is still handling the selection.
                break;
        }
    }

    public ObservableCollection<string> Gauges { get; } = [];

    public ObservableCollection<ToneLine> Flags { get; } = [];

    public ObservableCollection<string> Events { get; } = [];

    /// <summary>The selected process's command table, as controls (its F1 panel's commands, and no others).</summary>
    public ObservableCollection<CommandControl> Commands { get; } = [];

    private readonly Dictionary<string, string> _pending = [];
    private Hello? _shownHello;
    private int _shownResults;

    /// <summary>Sends a command to the selected process; its answer shows in <see cref="ActionStatus"/>.</summary>
    private void RunCommand(CommandControl control)
    {
        if (SelectedProcess is not { } row)
            return;
        IReadOnlyDictionary<string, int> values = control.Values;
        string arguments = string.Join(", ", values.Select(v => v.Key + " " + v.Value));
        _log?.UserAction("run " + control.Name + (arguments.Length > 0 ? " (" + arguments + ")" : "") + " on " + row.Name + " (process " + row.ProcessId + ")");
        string? requestId = _monitor.SendCommand(row.ProcessId, control.Name, values);
        if (requestId is null)
        {
            ActionStatus = control.Name + ": " + row.Name + " isn't connected.";
            return;
        }
        _pending[requestId] = row.Name;
        ActionStatus = control.Name + ": sent to " + row.Name + "...";
    }

    [ObservableProperty]
    public partial ProcessRowViewModel? SelectedProcess { get; set; }

    [ObservableProperty]
    public partial string EventFilter { get; set; } = "";

    [ObservableProperty]
    public partial bool HasSessions { get; private set; }

    [ObservableProperty]
    public partial string DetailTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string DetailLine { get; private set; } = "";

    partial void OnSelectedProcessChanged(ProcessRowViewModel? value) => ShowDetails(force: true);

    partial void OnEventFilterChanged(string value) => ShowDetails(force: false);

    /// <summary>Brings the page up to the monitor's state; call after <see cref="SessionMonitor.Pump"/>.</summary>
    public void Refresh()
    {
        DateTimeOffset now = _time.GetUtcNow();
        var processes = new List<(ProcessState Process, string Key)>();
        var rows = new List<SessionListRow>();
        Dictionary<string, ProcessRowViewModel> existing = Processes.ToDictionary(p => p.Key);
        var headers = new Dictionary<string, SessionHeaderRow>();
        foreach (SessionGroup session in _monitor.Sessions)
        {
            string key = KeyOf(session);
            SessionHeaderRow header = _headers.TryGetValue(key, out SessionHeaderRow? known) ? known : new SessionHeaderRow(key, Toggle, StopSession, OpenSessionFolder);
            headers[key] = header;
            // Ended sessions fold away by themselves; a choice Matt made (a click) stands.
            header.Expanded = _chosen.TryGetValue(key, out bool chosen) ? chosen : session.IsLive;
            List<ProcessLine> lines = session.Processes.Select(p => ProcessLine.From(p, now)).ToList();
            header.Heading = SessionText.Heading(session);
            header.Summary = lines.Count + (lines.Count == 1 ? " process" : " processes") + (session.IsLive ? "" : ", ended");
            header.Running = session.Processes.Where(IsRunning).Select(p => (p.ProcessId, p.Name)).ToList();
            header.Folder = FolderOf(session) ?? header.Folder;
            header.CanStop = header.Running.Count > 0 && _launcher is not null;
            header.Tone = lines.Any(l => l.Tone == Tone.Bad) ? Tone.Bad : !session.IsLive ? Tone.Muted
                : lines.Any(l => l.Tone == Tone.Warn) ? Tone.Warn : lines.Any(l => l.Tone == Tone.Good) ? Tone.Good : Tone.Muted;
            rows.Add(header);
            foreach (ProcessState process in session.Processes)
            {
                ProcessRowViewModel row = existing.TryGetValue(key + "/" + process.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    out ProcessRowViewModel? had) ? had : new ProcessRowViewModel(process.ProcessId, key);
                processes.Add((process, row.Key));
                existing[row.Key] = row;
                if (header.Expanded)
                    rows.Add(row);
            }
        }
        _headers.Clear();
        foreach ((string key, SessionHeaderRow header) in headers)
            _headers[key] = header;

        if (!processes.Select(p => p.Key).SequenceEqual(Processes.Select(p => p.Key)))
        {
            Replace(Processes, processes.Select(p => existing[p.Key]).ToList());
            if (SelectedProcess is null || !Processes.Contains(SelectedProcess))
                SelectedProcess = Processes.FirstOrDefault();
        }
        foreach ((ProcessState process, string rowKey) in processes)
            existing[rowKey].Show(ProcessLine.From(process, now));
        if (!rows.SequenceEqual(Rows))
        {
            _syncing = true;
            Replace(Rows, rows);
            _syncing = false;
        }
        SelectedRow = SelectedProcess is { } shown && Rows.Contains(shown) ? shown : null;

        // A restarted process is selected once it's up (Matt, 2026-12-13).
        if (_selectWhenLive is int pending
            && processes.FirstOrDefault(p => p.Process.ProcessId == pending && p.Process.Status == ProcessStatus.Live) is { Key: not null } live)
        {
            _selectWhenLive = null;
            SelectedProcess = existing[live.Key];
        }
        HasSessions = Processes.Count > 0;
        ShowDetails(force: false);
    }

    /// <summary>Collapses or expands a session (its heading row was clicked); remembered while NetWatchr runs.</summary>
    public void Toggle(SessionHeaderRow header)
    {
        _chosen[header.Key] = !header.Expanded;
        _log?.UserAction((header.Expanded ? "collapse " : "expand ") + header.Heading);
        Refresh();
    }

    private static string KeyOf(SessionGroup session) =>
        session.Product + "|" + session.StartedUtc.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void ShowDetails(bool force)
    {
        (SessionGroup Session, ProcessState Process)? found = Find(SelectedProcess);
        if (found is not (SessionGroup session, ProcessState process))
        {
            DetailTitle = "";
            DetailLine = "";
            SelectedIsLaunched = false;
            SelectedIsRunning = false;
            Gauges.Clear();
            Flags.Clear();
            Events.Clear();
            Commands.Clear();
            _shownHello = null;
            _shownProcess = null;
            return;
        }

        ProcessLine line = ProcessLine.From(process, _time.GetUtcNow());
        SelectedIsLaunched = _launcher?.Find(process.ProcessId) is not null;
        SelectedIsRunning = IsRunning(process);
        DetailTitle = process.Name + "  (" + process.Registration.Role + ", process " + process.ProcessId + ")";
        DetailLine = line.Status + "  |  " + line.RoundTrip + "  |  " + line.FrameRate + "  |  " + session.Product + " " + line.Version
            + (SelectedIsLaunched ? "  |  launched by NetWatchr" : "");

        bool other = force || _shownProcess != SelectedProcess?.Key;
        _shownProcess = SelectedProcess?.Key;
        if (other || !ReferenceEquals(_shownHello, process.Hello))
        {
            _shownHello = process.Hello;
            Commands.Clear();
            foreach (CommandInfo command in process.Hello?.Commands ?? [])
                Commands.Add(new CommandControl(command, RunCommand));
        }
        // The game's current values (F1's changes included) shown in the controls, unless Matt is changing them.
        if (process.LatestSample is { } sample)
        {
            foreach (CommandControl command in Commands)
                command.Follow(sample.Setting);
        }
        // Answers to what was sent: shown as they arrive.
        if (process.Results.Count != _shownResults || other)
        {
            _shownResults = process.Results.Count;
            foreach (CommandResult result in process.Results.Where(r => _pending.ContainsKey(r.RequestId)).ToList())
            {
                string name = _pending[result.RequestId];
                _pending.Remove(result.RequestId);
                ActionStatus = result.Name + " on " + name + ": " + (result.Ran ? result.Message : "refused, " + result.Message) + ".";
            }
        }
        Replace(Gauges, SessionText.Gauges(process.LatestSample));

        int flagCount = session.Processes.Sum(p => p.Flags.Count);
        if (other || flagCount != _shownFlags)
        {
            _shownFlags = flagCount;
            List<ToneLine> flags = session.Processes.SelectMany(p => p.Flags).OrderBy(f => f.AtUtc)
                .Select(f => new ToneLine(SessionText.Flag(f), SessionText.ToneOf(f.Severity))).ToList();
            Extend(Flags, flags, other);
        }

        if (other || EventFilter != _shownFilter)
        {
            // Another process or filter: the newest lines that match, oldest first.
            _shownEvents = process.EventCount;
            _shownFilter = EventFilter;
            Replace(Events, process.Events.Where(Matches).TakeLast(EventsShown).Select(SessionText.Event).ToList());
        }
        else if (process.EventCount != _shownEvents)
        {
            // New events: appended at the bottom, the oldest dropped past the limit, so a reader's place holds.
            long arrived = process.EventCount - _shownEvents;
            _shownEvents = process.EventCount;
            foreach (GameEvent gameEvent in process.Events.TakeLast((int)Math.Min(arrived, process.Events.Count)).Where(Matches))
                Events.Add(SessionText.Event(gameEvent));
            while (Events.Count > EventsShown)
                Events.RemoveAt(0);
        }
    }

    private bool Matches(GameEvent gameEvent) =>
        string.IsNullOrWhiteSpace(EventFilter) || SessionText.Event(gameEvent).Contains(EventFilter.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Appends what's new when the shown lines are the start of <paramref name="items"/>; otherwise replaces them.</summary>
    private static void Extend<T>(ObservableCollection<T> target, IReadOnlyList<T> items, bool replace)
    {
        if (!replace && target.Count <= items.Count && target.SequenceEqual(items.Take(target.Count)))
        {
            for (int i = target.Count; i < items.Count; i++)
                target.Add(items[i]);
            return;
        }
        Replace(target, items);
    }

    /// <summary>A row's process, in its own session (another session may have a process with the same id).</summary>
    private (SessionGroup, ProcessState)? Find(ProcessRowViewModel? row)
    {
        if (row is null)
            return null;
        foreach (SessionGroup session in _monitor.Sessions)
        {
            if (KeyOf(session) != row.Session)
                continue;
            foreach (ProcessState process in session.Processes)
            {
                if (process.ProcessId == row.ProcessId)
                    return (session, process);
            }
        }
        return null;
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        if (target.SequenceEqual(items))
            return;
        target.Clear();
        foreach (T item in items)
            target.Add(item);
    }
}
