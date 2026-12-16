namespace NetWatchr.App.Services;

/// <summary>
/// Runs <c>pump</c> on the UI thread about every <c>interval</c>, from a thread-pool timer that posts it, at most one
/// post waiting at a time. Not a DispatcherTimer: on 2026-12-15 the app's one stopped firing (the dispatcher's timer
/// list was empty in a dump, nothing logged), and sessions stopped being found until NetWatchr was restarted. A timer
/// outside the dispatcher can't be dropped from its list, and a pump that throws is reported (at most once every
/// <see cref="FailureReportEvery"/>) and doesn't stop the next one or the app (2026-12-16: one did). A gap longer than
/// <c>stallAfter</c> between two runs is reported, so a stall shows in the log with its length.
/// </summary>
public sealed class UiPump : IDisposable
{
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly Action _pump;
    private readonly Action<TimeSpan> _stalled;
    private readonly Action<Exception> _failed;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _stallAfter;
    private ITimer? _timer;
    private int _queued;
    private DateTimeOffset? _lastRun;
    private DateTimeOffset _lastFailureReported = DateTimeOffset.MinValue;

    /// <summary>A pump that keeps failing is reported this often, not every tenth of a second.</summary>
    public static readonly TimeSpan FailureReportEvery = TimeSpan.FromSeconds(10);

    public UiPump(TimeProvider time, Action<Action> post, Action pump, Action<TimeSpan> stalled, Action<Exception> failed, TimeSpan interval,
        TimeSpan stallAfter)
    {
        _time = time;
        _post = post;
        _pump = pump;
        _stalled = stalled;
        _failed = failed;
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
        catch (Exception exception)
        {
            DateTimeOffset now = _time.GetUtcNow();
            if (now - _lastFailureReported >= FailureReportEvery)
            {
                _lastFailureReported = now;
                _failed(exception);
            }
        }
        finally
        {
            Volatile.Write(ref _queued, 0);
        }
    }
}
