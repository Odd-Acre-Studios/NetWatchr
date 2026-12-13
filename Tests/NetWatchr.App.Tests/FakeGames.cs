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

    public void Start(int pid, string role, string? label, string product = "Proto - Netcore")
    {
        _registered[pid] = new SessionRegistration(1, pid, 6000 + pid, product, "0.1.0", role, label, "logs");
        _alive.Add(pid);
        Send(pid, $$"""{"type":"hello","t":0,"protocol":1,"product":"{{product}}","version":"0.1.0","role":"{{role}}","label":"{{label}}","pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":"l","commands":[]}""");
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

    public bool IsRegistered(int processId) => _registered.ContainsKey(processId);

    public bool IsAlive(int processId) => _alive.Contains(processId);

    public ITelemetryConnection? Connect(int port) => _connections.TryGetValue(port, out FakeConnection? connection) ? connection : null;

    // IProcessHost: a launched process is a game that registers at once.
    public IGameProcess Start(ProcessSpec spec)
    {
        int pid = ++_nextPid;
        var process = new FakeProcess(pid, this);
        Launched[pid] = (spec, process);
        Start(pid, spec.Label == "server" ? "server" : "client", spec.Label, "Proto - Test");
        return process;
    }

    public void WriteText(string path, string text)
    {
    }

    public int FreeUdpPort() => 7990;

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
            if (Open && line.Contains("\"app.quit\"", StringComparison.Ordinal) && games.QuitWhenAsked)
                games.Stop(pid, unregister: true);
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

    public Task<int> RunEditorAsync(string editor, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        Builds++;
        return Task.FromResult(ExitCode);
    }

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
