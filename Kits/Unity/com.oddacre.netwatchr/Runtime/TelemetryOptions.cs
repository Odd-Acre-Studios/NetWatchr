using System;
using System.Collections.Generic;
using System.IO;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// Whether this process reports to NetWatchr, and where its files go, from its command line:
    /// <c>-telemetry on|off</c>, <c>-telemetrySessions FOLDER</c> (where it registers), <c>-telemetryLogs FOLDER</c>
    /// (its own split logs), and for a server in a container, <c>-telemetryContainer NAME</c> (it registers under the
    /// container's name, which NetWatchr matches to the <c>docker run</c> it started) and <c>-telemetryPort PORT</c> (a fixed
    /// port, listened on from every interface so Docker can publish it; Matt: the server runs on Linux,
    /// in a container).
    /// </summary>
    public sealed record TelemetryOptions(bool Enabled, string SessionsFolder, string? LogsFolder, string LogsRoot)
    {
        /// <summary>The container this process runs in, as NetWatchr named it; null when it's an ordinary process.</summary>
        public string? Container { get; init; }

        /// <summary>A fixed port to listen on (0: any free one, on loopback).</summary>
        public int Port { get; init; }

        /// <summary>
        /// Where every game process on this machine registers, so NetWatchr finds it without being told:
        /// <c>%LOCALAPPDATA%\OddAcre\Telemetry\Sessions</c>.
        /// </summary>
        public static string DefaultSessionsFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OddAcre", "Telemetry", "Sessions");

        /// <summary>
        /// The options from a command line. <paramref name="onByDefault"/> is what applies without <c>-telemetry</c>;
        /// <paramref name="logsRoot"/> is where a process's log folder goes when <c>-telemetryLogs</c> doesn't say.
        /// </summary>
        /// <exception cref="ArgumentException">An argument is missing its value, or <c>-telemetry</c> isn't on or off.</exception>
        public static TelemetryOptions Parse(IReadOnlyList<string> arguments, bool onByDefault, string logsRoot)
        {
            bool enabled = onByDefault;
            string sessions = DefaultSessionsFolder;
            string? logs = null;
            string? container = null;
            int port = 0;
            for (int i = 0; i < arguments.Count; i++)
            {
                string? next = i + 1 < arguments.Count && !arguments[i + 1].StartsWith("-", StringComparison.Ordinal) ? arguments[i + 1] : null;
                switch (arguments[i].ToLowerInvariant())
                {
                    case "-telemetry":
                        enabled = (next?.ToLowerInvariant()) switch
                        {
                            "on" => true,
                            "off" => false,
                            _ => throw new ArgumentException("-telemetry needs on or off after it."),
                        };
                        i++;
                        break;
                    case "-telemetrysessions":
                        sessions = next ?? throw new ArgumentException("-telemetrySessions needs a folder after it.");
                        i++;
                        break;
                    case "-telemetrylogs":
                        logs = next ?? throw new ArgumentException("-telemetryLogs needs a folder after it.");
                        i++;
                        break;
                    case "-telemetrycontainer":
                        container = next ?? throw new ArgumentException("-telemetryContainer needs the container's name after it.");
                        i++;
                        break;
                    case "-telemetryport":
                        port = next != null && int.TryParse(next, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
                            && value > 0 && value < 65536
                            ? value
                            : throw new ArgumentException("-telemetryPort needs a port (1-65535) after it.");
                        i++;
                        break;
                }
            }
            return new TelemetryOptions(enabled, sessions, logs, logsRoot) { Container = container, Port = port };
        }
    }
}
