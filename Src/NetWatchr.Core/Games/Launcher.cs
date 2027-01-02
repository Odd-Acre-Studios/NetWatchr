using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Core.Games;

/// <summary>A game process NetWatchr started (Platform's wrapper of the OS process; a fake in tests).</summary>
public interface IGameProcess : IDisposable
{
    int Id { get; }

    bool HasExited { get; }

    /// <summary>Its exit code once it has exited; null before, or if it can't be read.</summary>
    int? ExitCode { get; }

    /// <summary>
    /// The first lines it printed to its console (<see cref="ProcessNote.OutputKept"/> at most): where <c>docker run</c>
    /// says why a container didn't start, which no Unity log will.
    /// </summary>
    IReadOnlyList<string> FirstOutput => [];

    void Kill();
}

/// <summary>Starts processes, writes the small files a launch needs, and finds a free port.</summary>
public interface IProcessHost
{
    IGameProcess Start(ProcessSpec spec);

    void WriteText(string path, string text);

    int FreeUdpPort();

    /// <summary>A free TCP port on this machine (a containerized server's telemetry).</summary>
    int FreeTcpPort();

    /// <summary>Why Docker can't run a container now (not installed, not started), or null when it can.</summary>
    string? DockerProblem();

    /// <summary>Stops a container now (<c>docker kill</c>): killing its attached <c>docker run</c> wouldn't.</summary>
    void KillContainer(string container);

    /// <summary>The running containers whose names start like this.</summary>
    IReadOnlyList<string> RunningContainers(string prefix) => [];

    bool FileExists(string path);

    /// <summary>Makes a folder if it isn't there (a container's mounts must exist before it starts).</summary>
    void EnsureFolder(string path);
}

/// <summary>Why a launch didn't start: the reason, for the user (no Docker, no server build).</summary>
public sealed class LaunchRefusedException(string message) : Exception(message);

/// <summary>Places game windows (Win32 in the app; nothing headless).</summary>
public interface IWindowArranger
{
    /// <summary>The client area a window of these outer bounds has (what Unity's -screen-width/-height set).</summary>
    WindowRect ClientArea(WindowRect outer);

    /// <summary>Moves the process's main window to these outer bounds once it has one; false if it never appeared.</summary>
    Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken);
}

/// <summary>A process NetWatchr launched: what it was started with (to restart it), and the OS process.</summary>
public sealed class LaunchedProcess(GameProject game, ProcessSpec spec, IGameProcess process, WindowRect? window)
{
    public GameProject Game { get; } = game;

    public ProcessSpec Spec { get; } = spec;

    public IGameProcess Process { get; internal set; } = process;

    public WindowRect? Window { get; } = window;

    public int ProcessId => Process.Id;
}

/// <summary>How a stop went: it quit when asked (cleanly, unregistered), had already exited, or had to be killed.</summary>
public enum StopOutcome
{
    Quit,
    Exited,
    Killed,
}

/// <summary>
/// Starts a game's server and clients, places the client windows, and stops or restarts any of them: the same logic
/// for the app and the CLI. Stopping asks first (the game's <c>app.quit</c>, through the monitor's telemetry
/// connection, as F1's Quit button would) and kills only a process that doesn't quit in time.
/// </summary>
/// <remarks>
/// A game's server runs in a Linux container (Matt, 2026-12-14), never as a Windows process: a launch without Docker, or
/// without the server's build, is refused with the reason (<see cref="LaunchRefusedException"/>).
/// </remarks>
public sealed class Launcher(IProcessHost host, IWindowArranger windows, SessionMonitor monitor, TimeProvider time, DiagLog log,
    ContainerRegistry containers, string registrationsFolder)
{
    public const string QuitCommand = "app.quit";
    public static readonly TimeSpan ServerHeadStart = TimeSpan.FromSeconds(2);
    /// <summary>A packaged Unreal game took 9 seconds to quit the first time it ran, beside a build; 10 seconds closed two like it by force.</summary>
    public static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(30);

    private readonly List<LaunchedProcess> _launched = [];
    private readonly List<IGameProcess> _playing = [];
    private readonly List<ProcessSpec> _restarting = [];

    /// <summary>Every process launched and not yet stopped.</summary>
    public IReadOnlyList<LaunchedProcess> Launched => _launched;

    /// <summary>Whether anything NetWatchr started is still running, a single-player game included.</summary>
    public bool AnyRunning => _launched.Count > 0 || Playing().Count > 0;

    /// <summary>A single-player game that started (<see cref="PlaySession"/>), so it's stopped like any other process.</summary>
    public void Track(IGameProcess player) => _playing.Add(player);

    private List<IGameProcess> Playing()
    {
        _playing.RemoveAll(player => player.HasExited);
        return _playing;
    }

    public LaunchedProcess? Find(int processId) => _launched.FirstOrDefault(p => p.ProcessId == processId);

    /// <summary>
    /// Starts a server, then (after a moment, so it's listening) the clients, each window placed in
    /// <paramref name="tileArea"/> when given. Returns the session's folder among the game's playtests.
    /// </summary>
    public async Task<string> StartAsync(GameProject game, LaunchPlan plan, WindowRect? tileArea, CancellationToken cancellationToken)
    {
        plan = plan.Valid();
        if (game.Engine == GameEngine.Unreal)
            return await StartUnrealAsync(game, plan, tileArea, cancellationToken).ConfigureAwait(true);
        CheckServer(game);
        string linuxClient = Path.Combine(game.LinuxClientBuildFolder, game.ServerExecutableName);
        if (plan.ContainerClients && !host.FileExists(linuxClient))
            throw new LaunchRefusedException("There's no Linux client build (" + linuxClient + "): build first.");
        string session = LaunchRules.SessionFolder(game, time.GetUtcNow());
        host.WriteText(LaunchRules.SimulatorProfilePath(game), LaunchRules.SimulatorProfile);
        int port = host.FreeUdpPort();
        log.LaunchStarted(game.Product, plan.Clients, plan.Headless, port);

        host.EnsureFolder(session);
        host.EnsureFolder(registrationsFolder);
        // Containerized clients share the server container's network: their telemetry ports are published from it.
        List<int> clientTelemetry = plan.ContainerClients ? Enumerable.Range(0, plan.Clients).Select(_ => host.FreeTcpPort()).ToList() : [];
        Start(game, LaunchRules.Server(game, port, host.FreeTcpPort(), session, registrationsFolder, clientTelemetry), null);
        await Task.Delay(ServerHeadStart, time, cancellationToken).ConfigureAwait(true);

        await StartClientsAsync(game, plan, tileArea, (n, window) => plan.ContainerClients
            ? LaunchRules.ContainerClient(game, n, port, clientTelemetry[n - 1], plan, session, registrationsFolder)
            : LaunchRules.Client(game, n, port, plan, session, window), cancellationToken).ConfigureAwait(true);
        return session;
    }

    /// <summary>
    /// Single player of a game that is only played on a server (<see cref="GameManifest.SinglePlayerOnServer"/>): its
    /// dedicated server and one client, as multiplayer starts them. The server is stopped once the game has been
    /// closed, and only then does this return.
    /// </summary>
    /// <param name="started">Called with the session's folder once both are up.</param>
    /// <param name="cancellationToken">Cancels the start; a game that is up is closed or stopped instead.</param>
    public async Task PlayAsync(GameProject game, LaunchPlan plan, Action<string>? started, CancellationToken cancellationToken)
    {
        // One left behind by a NetWatchr that was closed counts too: both would save the same world.
        if (host.RunningContainers(LaunchRules.ServerContainers(game)) is [var running, ..])
            throw new LaunchRefusedException("A server of " + game.Product + " is already running, and two can't share its world. Stop all, or: docker stop " + running);
        int before = _launched.Count;
        string session = await StartAsync(game, plan with { SinglePlayer = true }, null, cancellationToken).ConfigureAwait(true);
        List<ProcessSpec> ours = _launched.Skip(before).Select(p => p.Spec).ToList();
        started?.Invoke(session);
        while (ours.Any(spec => spec.Label != "server" && IsUp(spec)))
            await Task.Delay(TimeSpan.FromMilliseconds(250), time, CancellationToken.None).ConfigureAwait(true);
        foreach (int id in _launched.Where(p => ours.Any(spec => ReferenceEquals(spec, p.Spec))).OrderBy(p => p.Spec.Label == "server" ? 1 : 0).Select(p => p.ProcessId).ToList())
            await StopAsync(id, CancellationToken.None).ConfigureAwait(true);
    }

    private bool IsUp(ProcessSpec spec) =>
        _restarting.Contains(spec) || _launched.Any(p => ReferenceEquals(p.Spec, spec) && !p.Process.HasExited);

    /// <summary>Refuses a launch whose server couldn't run: no Docker, or no Linux build of it.</summary>
    public void CheckServer(GameProject game)
    {
        if (host.DockerProblem() is { } docker)
            throw new LaunchRefusedException("Start Docker Desktop: the server runs in a Linux container. (" + docker + ")");
        string server = Path.Combine(game.ServerBuildFolder, game.ServerExecutableName);
        if (!host.FileExists(server))
            throw new LaunchRefusedException("There's no Linux server build (" + server + "): build first.");
    }

    /// <summary>
    /// An Unreal game's server, then its clients once the server has registered: it does that when it's listening, which
    /// takes as long as its map takes to load. Canceling while it loads stops it.
    /// </summary>
    private async Task<string> StartUnrealAsync(GameProject game, LaunchPlan plan, WindowRect? tileArea, CancellationToken cancellationToken)
    {
        if (plan.ContainerClients)
            throw new LaunchRefusedException("An Unreal game's clients run on Windows only.");
        if (!host.FileExists(game.Executable))
            throw new LaunchRefusedException("Unreal Engine " + game.EngineVersion + " isn't installed.");
        if (!host.FileExists(game.BuildOutput))
            throw new LaunchRefusedException("There's no build yet: build first.");
        CheckServer(game);
        string session = LaunchRules.SessionFolder(game, time.GetUtcNow());
        int port = host.FreeUdpPort();
        log.LaunchStarted(game.Product, plan.Clients, plan.Headless, port);
        // Docker would make a missing folder itself, as somebody else.
        host.EnsureFolder(session);
        host.EnsureFolder(registrationsFolder);
        host.EnsureFolder(UnrealRules.SavedFolder(game));
        await StartServerAsync(game, UnrealRules.Server(game, port, host.FreeTcpPort(), session, registrationsFolder), cancellationToken).ConfigureAwait(true);
        await StartClientsAsync(game, plan, tileArea, (n, window) => UnrealRules.Client(game, n, port, plan, session, window), cancellationToken)
            .ConfigureAwait(true);
        return session;
    }

    /// <summary>Starts a server and waits until it has registered, which it does once it can be joined. Canceling while it loads stops it.</summary>
    public async Task<LaunchedProcess> StartServerAsync(GameProject game, ProcessSpec spec, CancellationToken cancellationToken)
    {
        LaunchedProcess server = Start(game, spec, null);
        try
        {
            DateTimeOffset until = time.GetUtcNow() + UnrealRules.ServerWait;
            while (monitor.Find(server.ProcessId) is null && time.GetUtcNow() < until)
            {
                if (server.Process.HasExited)
                {
                    Forget(server);
                    throw new LaunchRefusedException("The server stopped before it was ready. Its log: " + server.Spec.LogPath);
                }
                await Task.Delay(TimeSpan.FromMilliseconds(100), time, cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            host.KillContainer(server.Spec.Container!);
            server.Process.Kill();
            Forget(server);
            throw;
        }
        return server;
    }

    /// <summary>Starts the plan's clients, each window placed in its tile when there's an area to tile.</summary>
    private async Task StartClientsAsync(GameProject game, LaunchPlan plan, WindowRect? tileArea, Func<int, WindowRect?, ProcessSpec> spec,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<WindowRect> tiles = tileArea is { } area && !plan.Headless
            ? LaunchRules.Tile(plan.Clients, area.X, area.Y, area.Width, area.Height)
            : [];
        var placing = new List<Task>();
        for (int n = 1; n <= plan.Clients; n++)
        {
            WindowRect? tile = tiles.Count >= n ? tiles[n - 1] : null;
            LaunchedProcess started = Start(game, spec(n, tile is null ? null : windows.ClientArea(tile)), tile);
            if (tile is not null)
                placing.Add(windows.PlaceAsync(started.ProcessId, tile, cancellationToken));
        }
        await Task.WhenAll(placing).ConfigureAwait(true);
    }

    /// <summary>Asks a process to quit (app.quit), waits, and kills it only if it's still running.</summary>
    public async Task<StopOutcome> StopAsync(int processId, CancellationToken cancellationToken)
    {
        LaunchedProcess? launched = Find(processId);
        IGameProcess? process = launched?.Process ?? Playing().FirstOrDefault(player => player.Id == processId);
        if (launched is not null && launched.Process.HasExited)
        {
            Forget(launched);
            return StopOutcome.Exited;
        }
        bool asked = monitor.Send(processId, QuitRequest());
        // Just launched, the monitor may not have connected yet (it scans each second): give it a moment.
        for (int wait = 0; !asked && process is { HasExited: false } && wait < 30; wait++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), time, cancellationToken).ConfigureAwait(true);
            asked = monitor.Send(processId, QuitRequest());
        }
        if (asked && process is not null)
        {
            DateTimeOffset until = time.GetUtcNow() + QuitWait;
            while (!process.HasExited && time.GetUtcNow() < until)
                await Task.Delay(TimeSpan.FromMilliseconds(100), time, cancellationToken).ConfigureAwait(true);
        }
        if (process is null)
        {
            // Not one of ours: asking is all NetWatchr may do (it has no handle to kill with).
            log.ProcessStopped(processId, asked ? "asked to quit" : "not connected");
            return asked ? StopOutcome.Quit : StopOutcome.Exited;
        }
        StopOutcome outcome = process.HasExited ? StopOutcome.Quit : StopOutcome.Killed;
        if (outcome == StopOutcome.Killed)
        {
            if (launched?.Spec.Container is { } container)
                host.KillContainer(container);
            process.Kill();
        }
        log.ProcessStopped(processId, outcome.ToString().ToLowerInvariant());
        if (launched is not null)
            Forget(launched);
        return outcome;
    }

    /// <summary>Stops every launched process and any single-player game, clients first, then servers (as play-net.ps1 does).</summary>
    public Task<IReadOnlyList<(string Label, StopOutcome Outcome)>> StopAllAsync(CancellationToken cancellationToken) =>
        StopEachAsync([.. Playing().Select(p => (p.Id, "player")), .. _launched.Select(p => (p.ProcessId, p.Spec.Label))], cancellationToken);

    /// <summary>
    /// Stops these processes (a session's, from its heading; Matt, 2026-12-14: "quickly cleanly quit the whole
    /// session"), clients first, then servers, so no client sees its server go: each asked to quit, one NetWatchr
    /// launched killed if it won't.
    /// </summary>
    public async Task<IReadOnlyList<(string Label, StopOutcome Outcome)>> StopEachAsync(IReadOnlyList<(int ProcessId, string Label)> processes,
        CancellationToken cancellationToken)
    {
        var outcomes = new List<(string, StopOutcome)>();
        foreach ((int processId, string label) in processes.OrderBy(p => p.Label == "server" ? 1 : 0).ToList())
            outcomes.Add((label, await StopAsync(processId, cancellationToken).ConfigureAwait(true)));
        return outcomes;
    }

    /// <summary>Stops a launched process and starts it again with the same command line, in the same place.</summary>
    public async Task<LaunchedProcess?> RestartAsync(int processId, CancellationToken cancellationToken)
    {
        if (Find(processId) is not { } launched)
            return null;
        LaunchedProcess again;
        _restarting.Add(launched.Spec);
        try
        {
            await StopAsync(processId, cancellationToken).ConfigureAwait(true);
            again = Start(launched.Game, launched.Spec, launched.Window);
        }
        finally
        {
            _restarting.Remove(launched.Spec);
        }
        if (launched.Window is { } tile)
            await windows.PlaceAsync(again.ProcessId, tile, cancellationToken).ConfigureAwait(true);
        return again;
    }

    /// <summary>Places the launched client windows of a game side by side in an area (again, after they were moved).</summary>
    public async Task TileAsync(WindowRect area, CancellationToken cancellationToken)
    {
        List<LaunchedProcess> clients = _launched.Where(p => p.Spec.Windowed && !p.Process.HasExited).ToList();
        IReadOnlyList<WindowRect> tiles = LaunchRules.Tile(clients.Count, area.X, area.Y, area.Width, area.Height);
        await Task.WhenAll(clients.Select((c, i) => windows.PlaceAsync(c.ProcessId, tiles[i], cancellationToken))).ConfigureAwait(true);
    }

    private LaunchedProcess Start(GameProject game, ProcessSpec spec, WindowRect? window)
    {
        IGameProcess process = host.Start(spec);
        if (spec.Container is { } container)
            containers.Register(container, process.Id);
        var launched = new LaunchedProcess(game, spec, process, window);
        _launched.Add(launched);
        log.ProcessLaunched(game.Product, spec.Label, process.Id);
        return launched;
    }

    private void Forget(LaunchedProcess launched)
    {
        _launched.Remove(launched);
        if (launched.Spec.Container is { } container)
            containers.Forget(container);
        launched.Process.Dispose();
    }

    private static string QuitRequest() =>
        "{\"type\":\"command\",\"requestId\":\"netwatchr-quit\",\"name\":\"" + QuitCommand + "\",\"args\":{}}";
}
