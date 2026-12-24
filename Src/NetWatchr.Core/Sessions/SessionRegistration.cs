using System.Text.Json;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Sessions;

/// <summary>
/// A game process's session file (<c>%LOCALAPPDATA%\OddAcre\Telemetry\Sessions\&lt;pid&gt;.json</c>): who it is and
/// the loopback port its telemetry listens on.
/// </summary>
public sealed record SessionRegistration(int ProtocolVersion, int ProcessId, int Port, string Product, string Version, string Role,
    string? Label, string LogsFolder, string? Container = null, DateTimeOffset StartedUtc = default)
{
    /// <summary>The registration in a session file's text, or null if it isn't one.</summary>
    public static SessionRegistration? Parse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            int pid = (int)(TelemetryParser.Number(root, "pid") ?? 0);
            int port = (int)(TelemetryParser.Number(root, "port") ?? 0);
            if (pid <= 0 || port is <= 0 or > 65535)
                return null;
            return new SessionRegistration((int)(TelemetryParser.Number(root, "protocol") ?? 0), pid, port,
                TelemetryParser.Text(root, "product") ?? "", TelemetryParser.Text(root, "version") ?? "",
                TelemetryParser.Text(root, "role") ?? "", TelemetryParser.Text(root, "label"), TelemetryParser.Text(root, "logs") ?? "",
                TelemetryParser.Text(root, "container"), TelemetryParser.Time(root, "startedUtc"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What NetWatchr calls the process: its label (client1), else its role.</summary>
    public string Name => string.IsNullOrEmpty(Label) ? Role : Label!;
}
