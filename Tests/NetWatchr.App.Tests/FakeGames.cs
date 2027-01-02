using System.Diagnostics.CodeAnalysis;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.App.Tests;

/// <summary>
/// Game processes for the window to watch and launch: registrations, the lines each one sends, and processes the
/// launcher starts (they register, say hello, and quit when sent app.quit, as the real game does).
/// </summary>
internal sealed class FakeGames : ISessionDirectory, ITelemetryConnector, IProcessHost, IWindowArranger
{
    private readonly Dictionary<int, SessionRegistration> _registered = [];
    private readonly HashSet<int> _alive = [];
    private readonly Dictionary<int, FakeConnection> _connections = [];
    private int _nextPid = 1000;

    /// <summary>Processes the launcher started, by id.</summary>
    public Dictionary<int, (ProcessSpec Spec, FakeProcess Process)> Launched { get; } = [];

    /// <summary>Whether a launched process quits when asked (false: it has to be killed).</summary>
    public bool QuitWhenAsked { get; set; } = true;

    public List<(int ProcessId, WindowRect Rect)> Placed { get; } = [];

    /// <summary>The command table every process describes in its hello (as the game sends it).</summary>
    public string Commands { get; set; } = """[{"name":"net.emulate","description":"Latency.","runsOn":"here","args":[{"name":"latencyMs","label":"Added round trip (ms)","min":0,"max":1000,"default":0,"step":5,"presets":[0,50,100,150],"options":[]}]},{"name":"diag.smoothness","description":"Smoothness logs.","runsOn":"here","args":[{"name":"on","label":"Smoothness logs","min":0,"max":1,"default":1,"step":1,"presets":[],"options":["Off","On"]}]},{"name":"stats.clear","description":"Forget the stats.","runsOn":"server","args":[]}]""";

    /// <summary>Every command line a process was sent.</summary>
    public List<(int ProcessId, string Line)> Received { get; } = [];

    /// <param name="logs">The folder the game says it logs to (its hello's "logs").</param>
    public void Start(int pid, string role, string? label, string product = "Example Game", string logs = "l")
    {
        _registered[pid] = new SessionRegistration(1, pid, 6000 + pid, product, "0.1.0", role, label, "logs");
        _alive.Add(pid);
        string logsJson = System.Text.Json.JsonSerializer.Serialize(logs);
        Send(pid, $$"""{"type":"hello","t":0,"protocol":1,"product":"{{product}}","version":"0.1.0","role":"{{role}}","label":"{{label}}","pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":{{logsJson}},"commands":{{Commands}}}""");
    }

    /// <summary>A line from a process (queued until NetWatchr connects and reads).</summary>
    public void Send(int pid, string line) => Connection(pid).Lines.Enqueue(line);

    public void Stop(int pid, bool unregister)
    {
        _alive.Remove(pid);
        if (unregister)
            _registered.Remove(pid);
        if (_connections.TryGetValue(6000 + pid, out FakeConnection? connection))
            connection.Open = false;
        if (Launched.TryGetValue(pid, out var launched))
            launched.Process.HasExited = true;
    }

    public IReadOnlyList<SessionRegistration> Scan() => _registered.Values.Where(r => _alive.Contains(r.ProcessId)).ToList();

    public bool IsRegistered(SessionRegistration registered) => _registered.ContainsKey(registered.ProcessId);

    public bool IsAlive(int processId) => _alive.Contains(processId);

    public ITelemetryConnection? Connect(int port) => _connections.TryGetValue(port, out FakeConnection? connection) ? connection : null;

    // IProcessHost: a launched process is a game that registers at once.
    public IGameProcess Start(ProcessSpec spec)
    {
        int pid = ++_nextPid;
        var process = new FakeProcess(pid, this);
        Launched[pid] = (spec, process);
        Start(pid, spec.Label == "server" ? "server" : "client", spec.Label, "Test Game");
        return process;
    }

    public void WriteText(string path, string text)
    {
    }

    public int FreeUdpPort() => 7990;

    public int FreeTcpPort() => 47000;

    /// <summary>Why Docker can't run (a launch is refused), or null when it can.</summary>
    public string? DockerDown { get; set; }

    public string? DockerProblem() => DockerDown;

    public List<string> KilledContainers { get; } = [];

    public void KillContainer(string container) => KilledContainers.Add(container);

    public bool FileExists(string path) => true;

    public void EnsureFolder(string path)
    {
    }

    // IWindowArranger
    public WindowRect ClientArea(WindowRect outer) => outer;

    public Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken)
    {
        Placed.Add((processId, outer));
        return Task.FromResult(true);
    }

    private FakeConnection Connection(int pid)
    {
        if (!_connections.TryGetValue(6000 + pid, out FakeConnection? connection))
            _connections[6000 + pid] = connection = new FakeConnection(this, pid);
        return connection;
    }

    internal sealed class FakeProcess(int id, FakeGames games) : IGameProcess
    {
        public int Id { get; } = id;

        public bool HasExited { get; set; }

        public int? ExitCode => HasExited ? 0 : null;

        public bool Killed { get; private set; }

        public void Kill()
        {
            Killed = true;
            games.Stop(Id, unregister: false);
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeConnection(FakeGames games, int pid) : ITelemetryConnection
    {
        public Queue<string> Lines { get; } = new();

        public bool Open { get; set; } = true;

        public bool IsOpen => Open || Lines.Count > 0;

        public bool TryRead([NotNullWhen(true)] out string? line) => Lines.TryDequeue(out line);

        public bool Send(string line)
        {
            games.Received.Add((pid, line));
            if (Open && line.Contains("\"app.quit\"", StringComparison.Ordinal) && games.QuitWhenAsked)
                games.Stop(pid, unregister: true);
            else if (Open && System.Text.Json.JsonDocument.Parse(line).RootElement is var request)
            {
                // Answered as the game answers: ran, with the request's id.
                string id = request.GetProperty("requestId").GetString()!;
                string name = request.GetProperty("name").GetString()!;
                Lines.Enqueue("{\"type\":\"result\",\"t\":9,\"requestId\":\"" + id + "\",\"name\":\"" + name + "\",\"ran\":true,\"message\":\"ran\"}");
            }
            return Open;
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>A build workspace that runs no editor: each build ends as the test says.</summary>
internal sealed class FakeBuilds : IBuildWorkspace
{
    public bool Installed { get; set; } = true;

    public int ExitCode { get; set; }

    public string Log { get; set; } = "Successfully resolved entitlement details\nBuild succeeded: Build/Win64 (fake)\n";

    public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Builds { get; private set; }

    public string? EditorPath(string unityVersion) => Installed ? "unity.exe" : null;

    public Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken) =>
        CompileAsync(editor, arguments, CompileLimits.Ours, environment, cancellationToken);


    public Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        Builds++;
        return Task.FromResult(new CompileRun(ExitCode, false, 0));
    }

    public bool IsBuildServer { get; set; }
    public string? EnvironmentVariable(string name) => null;
    IReadOnlyList<string> IBuildWorkspace.Files(string folder, string pattern) => [];
    public bool MoveFolder(string from, string to) => false;
    public long? MirrorFolder(string from, string to, IReadOnlyList<string> leave) => null;
    public (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths) => null;

    public Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("A build has no program that is read.");

    public bool DeleteFile(string path) => true;

    public bool IsInUse(string path) => false;

    public bool FolderExists(string path) => false;

    public string? ReadText(string path) => Log;

    public byte[]? ReadBytes(string path) => null;

    public void WriteBytes(string path, byte[] bytes)
    {
    }

    public void DeleteFolder(string path)
    {
    }

    public void CopyFile(string from, string to)
    {
    }

    public bool FileExists(string path) => Files.Contains(path);
}
