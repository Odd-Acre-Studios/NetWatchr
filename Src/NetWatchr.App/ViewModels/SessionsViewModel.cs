using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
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
    public const int EventsShown = 300;

    private readonly SessionMonitor _monitor;
    private readonly TimeProvider _time;
    private long _shownEvents = -1;
    private int _shownFlags = -1;
    private int? _shownProcess;
    private string _shownFilter = "";

    public SessionsViewModel(SessionMonitor monitor, TimeProvider time)
    {
        _monitor = monitor;
        _time = time;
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
            Gauges.Clear();
            Flags.Clear();
            Events.Clear();
            _shownProcess = null;
            return;
        }

        ProcessLine line = ProcessLine.From(process, _time.GetUtcNow());
        DetailTitle = process.Name + "  (" + process.Registration.Role + ", process " + process.ProcessId + ")";
        DetailLine = line.Status + "  |  " + line.RoundTrip + "  |  " + line.FrameRate + "  |  " + session.Product + " " + line.Version;

        bool other = force || _shownProcess != process.ProcessId;
        _shownProcess = process.ProcessId;
        Replace(Gauges, SessionText.Gauges(process.LatestSample));

        int flagCount = session.Processes.Sum(p => p.Flags.Count);
        if (other || flagCount != _shownFlags)
        {
            _shownFlags = flagCount;
            Replace(Flags, session.Processes.SelectMany(p => p.Flags).OrderByDescending(f => f.AtUtc)
                .Select(f => new ToneLine(SessionText.Flag(f), SessionText.ToneOf(f.Severity))).ToList());
        }

        if (other || process.EventCount != _shownEvents || EventFilter != _shownFilter)
        {
            _shownEvents = process.EventCount;
            _shownFilter = EventFilter;
            IEnumerable<GameEvent> events = process.Events.Reverse();
            if (!string.IsNullOrWhiteSpace(EventFilter))
                events = events.Where(e => SessionText.Event(e).Contains(EventFilter.Trim(), StringComparison.OrdinalIgnoreCase));
            Replace(Events, events.Take(EventsShown).Select(SessionText.Event).ToList());
        }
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
