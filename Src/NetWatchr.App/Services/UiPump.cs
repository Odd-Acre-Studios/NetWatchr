namespace NetWatchr.App.Services;

/// <summary>
/// Runs <c>pump</c> on the UI thread about every <c>interval</c>, from a thread-pool timer that posts it, at most one
/// post waiting at a time. Not a DispatcherTimer: on 2026-12-15 the app's one stopped firing (the dispatcher's timer
/// list was empty in a dump, nothing logged), and sessions stopped being found until NetWatchr was restarted. A timer
/// outside the dispatcher can't be dropped from its list, and a pump that throws doesn't stop the next one. A gap
/// longer than <c>stallAfter</c> between two runs is reported, so a stall shows in the log with its length.
/// </summary>
public sealed class UiPump : IDisposable
{
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _pump;
    private readonly Action<TimeSpan> _stalled;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _stallAfter;
    private ITimer? _timer;
    private int _queued;
    private DateTimeOffset? _lastRun;

    public UiPump(TimeProvider time, Action<Action> post, Action pump, Action<TimeSpan> stalled, TimeSpan interval, TimeSpan stallAfter)
    {
        _time = time;
        _post = post;
        _pump = pump;
        _stalled = stalled;
        _interval = interval;
        _stallAfter = stallAfter;
    }

    public void Start() => _timer ??= _time.CreateTimer(_ => Queue(), null, _interval, _interval);

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0)
            _post(Run);
    }

    private void Run()
    {
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            if (_lastRun is { } last && now - last > _stallAfter)
                _stalled(now - last);
            _lastRun = now;
            _pump();
        }
        finally
        {
            Volatile.Write(ref _queued, 0);
        }
    }
}
