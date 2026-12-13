using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetWatchr.Core.Games;
using NetWatchr.Core.Presentation;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.App.ViewModels;

/// <summary>One process in the list; updated in place so the selection and scroll stay put.</summary>
public sealed partial class ProcessRowViewModel(int processId) : ObservableObject
{
    public int ProcessId { get; } = processId;

    /// <summary>The session's heading, on the first process of each session; null on the others.</summary>
    [ObservableProperty]
    public partial string? Heading { get; set; }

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

    public void Show(ProcessLine line, string? heading)
    {
        Heading = heading;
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
    private long _shownEvents = -1;
    private int _shownFlags = -1;
    private int? _shownProcess;
    private string _shownFilter = "";

    public SessionsViewModel(SessionMonitor monitor, TimeProvider time, Launcher? launcher = null)
    {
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
        ActionStatus = "Stopping " + row.Name + "...";
        StopOutcome outcome = await _launcher.StopAsync(row.ProcessId, CancellationToken.None);
        ActionStatus = row.Name + ": " + outcome switch
        {
            StopOutcome.Quit => "quit when asked.",
            StopOutcome.Exited => "had already stopped.",
            _ => "didn't quit in time; killed.",
        };
    }

    private bool CanRestartSelected() => SelectedIsLaunched;

    [RelayCommand(CanExecute = nameof(CanRestartSelected))]
    private async Task RestartSelected()
    {
        if (SelectedProcess is not { } row || _launcher is null)
            return;
        ActionStatus = "Restarting " + row.Name + "...";
        LaunchedProcess? again = await _launcher.RestartAsync(row.ProcessId, CancellationToken.None);
        ActionStatus = again is null ? row.Name + " wasn't launched by NetWatchr." : row.Name + " restarted (process " + again.ProcessId + ").";
    }

    /// <summary>The selected process's Unity log if NetWatchr launched it, else its folder of split telemetry logs.</summary>
    [RelayCommand]
    private void OpenSelectedLog()
    {
        if (SelectedProcess is not { } row)
            return;
        string? target = _launcher?.Find(row.ProcessId)?.Spec.LogPath ?? Find(row.ProcessId)?.Item2.Hello?.LogsFolder;
        if (!string.IsNullOrEmpty(target))
            Open?.Invoke(target);
        else
            ActionStatus = "No log is known for " + row.Name + ".";
    }

    public ObservableCollection<ProcessRowViewModel> Processes { get; } = [];

    public ObservableCollection<string> Gauges { get; } = [];

    public ObservableCollection<ToneLine> Flags { get; } = [];

    public ObservableCollection<string> Events { get; } = [];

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
        var wanted = new List<(ProcessState Process, string? Heading)>();
        foreach (SessionGroup session in _monitor.Sessions)
        {
            for (int i = 0; i < session.Processes.Count; i++)
                wanted.Add((session.Processes[i], i == 0 ? SessionText.Heading(session) : null));
        }

        bool sameRows = wanted.Count == Processes.Count && wanted.Select(w => w.Process.ProcessId).SequenceEqual(Processes.Select(p => p.ProcessId));
        if (!sameRows)
        {
            int? selected = SelectedProcess?.ProcessId;
            Dictionary<int, ProcessRowViewModel> existing = Processes.ToDictionary(p => p.ProcessId);
            Processes.Clear();
            foreach ((ProcessState process, _) in wanted)
                Processes.Add(existing.TryGetValue(process.ProcessId, out ProcessRowViewModel? row) ? row : new ProcessRowViewModel(process.ProcessId));
            SelectedProcess = Processes.FirstOrDefault(p => p.ProcessId == selected) ?? Processes.FirstOrDefault();
        }
        for (int i = 0; i < wanted.Count; i++)
            Processes[i].Show(ProcessLine.From(wanted[i].Process, now), wanted[i].Heading);
        HasSessions = Processes.Count > 0;
        ShowDetails(force: false);
    }

    private void ShowDetails(bool force)
    {
        (SessionGroup Session, ProcessState Process)? found = Find(SelectedProcess?.ProcessId);
        if (found is not (SessionGroup session, ProcessState process))
        {
            DetailTitle = "";
            DetailLine = "";
            SelectedIsLaunched = false;
            SelectedIsRunning = false;
            Gauges.Clear();
            Flags.Clear();
            Events.Clear();
            _shownProcess = null;
            return;
        }

        ProcessLine line = ProcessLine.From(process, _time.GetUtcNow());
        SelectedIsLaunched = _launcher?.Find(process.ProcessId) is not null;
        SelectedIsRunning = process.Status is ProcessStatus.Live or ProcessStatus.Connecting or ProcessStatus.Unreadable;
        DetailTitle = process.Name + "  (" + process.Registration.Role + ", process " + process.ProcessId + ")";
        DetailLine = line.Status + "  |  " + line.RoundTrip + "  |  " + line.FrameRate + "  |  " + session.Product + " " + line.Version
            + (SelectedIsLaunched ? "  |  launched by NetWatchr" : "");

        bool other = force || _shownProcess != process.ProcessId;
        _shownProcess = process.ProcessId;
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

    private (SessionGroup, ProcessState)? Find(int? processId)
    {
        if (processId is null)
            return null;
        foreach (SessionGroup session in _monitor.Sessions)
        {
            foreach (ProcessState process in session.Processes)
            {
                if (process.ProcessId == processId)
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
