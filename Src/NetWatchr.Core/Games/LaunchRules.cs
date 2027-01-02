using System.Globalization;

namespace NetWatchr.Core.Games;

/// <summary>What to start: how many clients, and how they play.</summary>
public sealed record LaunchPlan
{
    public const int MostClients = 8;
    public const int MostLatencyMs = 1000;

    public int Clients { get; init; } = 2;

    /// <summary>Clients with no window (checks, load); never a playtest.</summary>
    public bool Headless { get; init; }

    /// <summary>Clients that play themselves (<c>-bot</c>).</summary>
    public bool Bots { get; init; }

    /// <summary>A round trip added to every client from the start (development builds; F1 changes it live).</summary>
    public int LatencyMs { get; init; }

    public int LossPercent { get; init; }

    /// <summary>
    /// Clients in containers too, running the Linux client build (a check on Linux, CI's Linux runner): headless, on the
    /// server container's network, so they reach it at 127.0.0.1 as a Windows client does.
    /// </summary>
    public bool ContainerClients { get; init; }

    /// <summary>One client, in a window as large as the game's single player has (<see cref="Launcher.PlayAsync"/>).</summary>
    public bool SinglePlayer { get; init; }

    /// <summary>The plan with every number in range.</summary>
    public LaunchPlan Valid() => this with
    {
        Clients = SinglePlayer ? 1 : Math.Clamp(Clients, 1, MostClients),
        LatencyMs = Math.Clamp(LatencyMs, 0, MostLatencyMs),
        LossPercent = Math.Clamp(LossPercent, 0, 100),
    };
}

/// <summary>One process to start: its label, the player and its arguments, and where its Unity log goes.</summary>
public sealed record ProcessSpec(string Label, string Executable, string WorkingFolder, IReadOnlyList<string> Arguments, string LogPath, bool Windowed)
{
    /// <summary>The container it runs in, when it's a <c>docker run</c> (the server); null for a game process.</summary>
    public string? Container { get; init; }

    /// <summary>Whether it ends when NetWatchr does, however that ends: for a game nobody can see, so nobody would find it.</summary>
    public bool EndsWithNetWatchr { get; init; }

    /// <summary>Whether its window opens on a Windows desktop of its own, which is never shown and which no real mouse or keyboard reaches.</summary>
    public bool IsUnseen { get; init; }
}

/// <summary>A window's place, in screen pixels.</summary>
public sealed record WindowRect(int X, int Y, int Width, int Height);

/// <summary>
/// The command lines of a server and its clients, as the Odd Acre template's <c>play-net.ps1</c> builds them: the
/// server headless, each client labeled (<c>client1</c>), every process's Unity log and split telemetry logs in the
/// session's folder, and network emulation switched on (at zero) in clients so F1 can change it live.
/// </summary>
public static class LaunchRules
{
    /// <summary>
    /// Netcode's network simulator at no delay and no loss (SimulatorUtility.Parameters; Mode 2 is both directions):
    /// it can only be switched on at start.
    /// </summary>
    public const string SimulatorProfile = """
        {
          "MaxPacketCount": 200, "MaxPacketSize": 1400, "RandomSeed": 0, "Mode": 2, "PacketDelayMs": 0, "PacketJitterMs": 0,
          "PacketDropInterval": 0, "PacketDropPercentage": 0, "PacketDuplicationPercentage": 0, "FuzzFactor": 0, "FuzzOffset": 0
        }
        """;

    /// <summary>A multiplayer session's folder among the game's playtests (where Claude reads them), named for its UTC start.</summary>
    public static string SessionFolder(GameProject game, DateTimeOffset startedUtc) =>
        Path.Combine(PlayRules.PlaytestsOf(game), startedUtc.UtcDateTime.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + PlayRules.NetSuffix);

    public static string SimulatorProfilePath(GameProject game) => Path.Combine(game.LogsFolder, "network-simulator-off.json");

    /// <summary>The image the server runs in: an Ubuntu Unity 6.7's dedicated server supports (22.04 or 24.04).</summary>
    public const string ServerImage = "ubuntu:24.04";

    /// <summary>The container's name: the game, and the port it serves on (unique while it runs).</summary>
    public static string ServerContainer(GameProject game, int port) => ServerContainers(game) + Text(port);

    /// <summary>What the names of all of a game's server containers start with.</summary>
    public static string ServerContainers(GameProject game) =>
        "netwatchr-" + new string(game.Product.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-') + "-server-";

    /// <summary>
    /// The dedicated server: the game's Linux build in a container (Matt, 2026-12-14: "I don't want to mess with
    /// windows servers"), started attached so the <c>docker run</c> lives as long as it does, removed when it stops. The
    /// build is mounted read-only; the session's folder and NetWatchr's registration folder are mounted, so its logs and
    /// registration land where they would for a Windows process. The game's UDP port and a fixed telemetry port are
    /// published; it registers under the container's name, which NetWatchr matches to this process.
    /// </summary>
    /// <remarks>
    /// <paramref name="clientTelemetryPorts"/>: containerized clients' telemetry ports, published from here too, since
    /// they share this container's network.
    /// </remarks>
    public static ProcessSpec Server(GameProject game, int port, int telemetryPort, string sessionFolder, string sessionsFolder,
        IReadOnlyList<int>? clientTelemetryPorts = null)
    {
        string log = Path.Combine(sessionFolder, "server.log");
        string container = ServerContainer(game, port);
        var published = new List<string>();
        foreach (int clientPort in clientTelemetryPorts ?? [])
            published.AddRange(["-p", Text(clientPort) + ":" + Text(clientPort) + "/tcp"]);
        return new ProcessSpec("server", "docker", game.Folder,
            [
                "run", "--rm", "--name", container,
                "-p", Text(port) + ":" + Text(port) + "/udp", "-p", Text(telemetryPort) + ":" + Text(telemetryPort) + "/tcp", .. published,
                "--mount", "type=bind,source=" + game.ServerBuildFolder + ",target=/server,readonly",
                "--mount", "type=bind,source=" + sessionFolder + ",target=/session",
                "--mount", "type=bind,source=" + sessionsFolder + ",target=/registrations",
                ServerImage,
                "/server/" + game.ServerExecutableName, "-server", Text(port), "-logFile", "/session/server.log", "-label", "server",
                "-telemetryLogs", "/session/server", "-telemetrySessions", "/registrations",
                "-telemetryContainer", container, "-telemetryPort", Text(telemetryPort),
            ],
            log, Windowed: false) { Container = container };
    }

    /// <summary>
    /// A client in a container (a check on Linux): the game's Linux client build, headless, on the server container's
    /// network (so 127.0.0.1 is the server, as on Windows), its telemetry on a fixed port the server container publishes,
    /// registering under its own container's name.
    /// </summary>
    public static ProcessSpec ContainerClient(GameProject game, int number, int port, int telemetryPort, LaunchPlan plan, string sessionFolder,
        string sessionsFolder)
    {
        string label = "client" + Text(number);
        string log = Path.Combine(sessionFolder, label + ".log");
        string container = ServerContainer(game, port).Replace("-server-", "-" + label + "-", StringComparison.Ordinal);
        var arguments = new List<string>
        {
            "run", "--rm", "--name", container, "--network", "container:" + ServerContainer(game, port),
            "--mount", "type=bind,source=" + game.LinuxClientBuildFolder + ",target=/client,readonly",
            "--mount", "type=bind,source=" + sessionFolder + ",target=/session",
            "--mount", "type=bind,source=" + sessionsFolder + ",target=/registrations",
            "--mount", "type=bind,source=" + SimulatorProfilePath(game) + ",target=/netsim.json,readonly",
            ServerImage,
            "/client/" + game.ServerExecutableName, "-client", "127.0.0.1:" + Text(port), "-logFile", "/session/" + label + ".log", "-label", label,
            "-session", "/session", "-batchmode", "-nographics",
        };
        if (plan.Bots)
            arguments.Add("-bot");
        if (plan.LatencyMs > 0)
            arguments.AddRange(["-latency", Text(plan.LatencyMs)]);
        if (plan.LossPercent > 0)
            arguments.AddRange(["-loss", Text(plan.LossPercent)]);
        arguments.AddRange(["--loadNetworkSimulatorJsonFile", "/netsim.json", "-telemetryLogs", "/session/" + label, "-telemetrySessions", "/registrations",
            "-telemetryContainer", container, "-telemetryPort", Text(telemetryPort)]);
        return new ProcessSpec(label, "docker", game.Folder, arguments, log, Windowed: false) { Container = container };
    }

    public static ProcessSpec Client(GameProject game, int number, int port, LaunchPlan plan, string sessionFolder, WindowRect? window)
    {
        string label = "client" + Text(number);
        string log = Path.Combine(sessionFolder, label + ".log");
        var arguments = new List<string> { "-client", "127.0.0.1:" + Text(port), "-logFile", log, "-label", label, "-session", sessionFolder };
        (int width, int height) = ClientSize(game, plan, window);
        if (plan.Headless)
            arguments.AddRange(["-batchmode", "-nographics"]);
        else
            arguments.AddRange(["-screen-fullscreen", "0", "-screen-width", Text(width), "-screen-height", Text(height)]);
        if (plan.Bots)
            arguments.Add("-bot");
        if (plan.LatencyMs > 0)
            arguments.AddRange(["-latency", Text(plan.LatencyMs)]);
        if (plan.LossPercent > 0)
            arguments.AddRange(["-loss", Text(plan.LossPercent)]);
        arguments.AddRange(["--loadNetworkSimulatorJsonFile", SimulatorProfilePath(game), "-telemetryLogs", Path.Combine(sessionFolder, label)]);
        return new ProcessSpec(label, game.Executable, game.BuildFolder, arguments, log, Windowed: !plan.Headless);
    }

    /// <summary>The size of a client's window: its tile's, or without one the game's own for single player, or a small one.</summary>
    public static (int Width, int Height) ClientSize(GameProject game, LaunchPlan plan, WindowRect? window) =>
        window is not null ? (window.Width, window.Height) : plan.SinglePlayer ? (game.Manifest.WindowWidth, game.Manifest.WindowHeight) : (960, 540);

    /// <summary>
    /// Client windows side by side on a monitor's working area: one row for up to three, then a grid, each the same
    /// size and 16:9 at most, so no window covers another (Unity can't place its own windows).
    /// </summary>
    public static IReadOnlyList<WindowRect> Tile(int count, int areaX, int areaY, int areaWidth, int areaHeight)
    {
        if (count <= 0)
            return [];
        int columns = count <= 3 ? count : (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (int)Math.Ceiling(count / (double)columns);
        int cellWidth = areaWidth / columns;
        int cellHeight = areaHeight / rows;
        int width = Math.Min(cellWidth, cellHeight * 16 / 9);
        int height = Math.Min(cellHeight, width * 9 / 16);
        var rects = new List<WindowRect>();
        for (int i = 0; i < count; i++)
        {
            int column = i % columns;
            int row = i / columns;
            rects.Add(new WindowRect(areaX + column * cellWidth + (cellWidth - width) / 2, areaY + row * cellHeight + (cellHeight - height) / 2, width, height));
        }
        return rects;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
