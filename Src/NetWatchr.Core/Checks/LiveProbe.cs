using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Checks;

/// <summary>
/// The check's questions to each running process, through the monitor (as the app sends): a command outside its table
/// (it must be refused) and stats.clear from its table (it must run: on a client through its player, once it has one,
/// so a client is asked again for a while; on a server, itself).
/// </summary>
public static class LiveProbe
{
    public const string OutsideRequest = """{"type":"command","requestId":"probe-outside","name":"world.delete","args":{}}""";

    public static async Task<(CommandResult? Outside, CommandResult? Table)> AskAsync(SessionMonitor monitor, int processId, TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!await Until(() => monitor.Find(processId)?.Hello is not null, TimeSpan.FromSeconds(60), time, cancellationToken))
            return (null, null);
        ProcessState process = monitor.Find(processId)!;
        CommandResult? outside = null;
        if (monitor.Send(processId, OutsideRequest))
        {
            await Until(() => Result(process, "probe-outside") is not null, TimeSpan.FromSeconds(10), time, cancellationToken);
            outside = Result(process, "probe-outside");
        }
        CommandResult? table = null;
        int tries = process.Registration.Role == "client" ? 40 : 1;
        for (int attempt = 0; attempt < tries && table is not { Ran: true }; attempt++)
        {
            if (attempt > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(500), time, cancellationToken);
            if (monitor.SendCommand(processId, "stats.clear", new Dictionary<string, int>()) is not { } requestId)
                break;
            await Until(() => Result(process, requestId) is not null, TimeSpan.FromSeconds(10), time, cancellationToken);
            table = Result(process, requestId);
        }
        return (outside, table);
    }

    private static CommandResult? Result(ProcessState process, string requestId) => process.Results.FirstOrDefault(r => r.RequestId == requestId);

    private static async Task<bool> Until(Func<bool> done, TimeSpan within, TimeProvider time, CancellationToken cancellationToken)
    {
        DateTimeOffset until = time.GetUtcNow() + within;
        while (!done())
        {
            if (time.GetUtcNow() >= until)
                return false;
            await Task.Delay(TimeSpan.FromMilliseconds(100), time, cancellationToken).ConfigureAwait(true);
        }
        return true;
    }
}
