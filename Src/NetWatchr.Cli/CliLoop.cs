using System.Collections.Concurrent;

namespace NetWatchr.Cli;

/// <summary>
/// One thread for everything, as in the app (its UI thread): the session monitor, the launcher and the builder all run
/// their continuations here, and the monitor is pumped between them, so nothing touches the model from two threads.
/// </summary>
internal sealed class CliLoop : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _work = [];

    public override void Post(SendOrPostCallback d, object? state) => _work.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException("The CLI loop runs work in order; it never blocks on it.");

    /// <summary>Runs <paramref name="body"/> to its end on this thread, calling <paramref name="tick"/> every <paramref name="interval"/>.</summary>
    public static T Run<T>(Func<Task<T>> body, Action tick, TimeSpan interval)
    {
        SynchronizationContext? before = Current;
        var loop = new CliLoop();
        SetSynchronizationContext(loop);
        try
        {
            Task<T> task = body();
            task.ContinueWith(_ => loop._work.CompleteAdding(), TaskScheduler.Default);
            DateTime next = DateTime.UtcNow;
            while (!loop._work.IsCompleted)
            {
                int wait = Math.Max(0, (int)(next - DateTime.UtcNow).TotalMilliseconds);
                if (loop._work.TryTake(out (SendOrPostCallback Callback, object? State) item, wait))
                    item.Callback(item.State);
                if (DateTime.UtcNow >= next)
                {
                    tick();
                    next = DateTime.UtcNow + interval;
                }
            }
            return task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }
}
