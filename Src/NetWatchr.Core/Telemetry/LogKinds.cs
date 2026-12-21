namespace NetWatchr.Core.Telemetry;

/// <summary>
/// Which file a kind of line goes in, the same split the game keeps (the game's Telemetry assembly's TelemetryHub.FileFor):
/// a recording reads like the game's own logs, one small file per kind of thing.
/// </summary>
public static class LogKinds
{
    public static string FileFor(string eventName)
    {
        if (eventName.StartsWith("net.", StringComparison.Ordinal))
            return "connections.jsonl";
        if (eventName.StartsWith("command.", StringComparison.Ordinal))
            return "commands.jsonl";
        if (eventName.StartsWith("frame.", StringComparison.Ordinal))
            return "metrics.jsonl";
        return "play.jsonl";
    }
}
