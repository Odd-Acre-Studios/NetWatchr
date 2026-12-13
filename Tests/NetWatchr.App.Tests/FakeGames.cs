using System.Diagnostics.CodeAnalysis;
using NetWatchr.Core.Sessions;

namespace NetWatchr.App.Tests;

/// <summary>Game processes for the window to watch: registrations, and the lines each one sends.</summary>
internal sealed class FakeGames : ISessionDirectory, ITelemetryConnector
{
    private readonly Dictionary<int, SessionRegistration> _registered = [];
    private readonly HashSet<int> _alive = [];
    private readonly Dictionary<int, FakeConnection> _connections = [];

    public void Start(int pid, string role, string? label, string product = "Proto - Netcore")
    {
        _registered[pid] = new SessionRegistration(1, pid, 6000 + pid, product, "0.1.0", role, label, "logs");
        _alive.Add(pid);
        Send(pid, $$"""{"type":"hello","t":0,"protocol":1,"product":"{{product}}","version":"0.1.0","role":"{{role}}","label":"{{label}}","pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":"l","commands":[]}""");
    }

    /// <summary>A line from a process (queued until NetWatchr connects and reads).</summary>
    public void Send(int pid, string line)
    {
        if (!_connections.TryGetValue(6000 + pid, out FakeConnection? connection))
            _connections[6000 + pid] = connection = new FakeConnection();
        connection.Lines.Enqueue(line);
    }

    public void Stop(int pid, bool unregister)
    {
        _alive.Remove(pid);
        if (unregister)
            _registered.Remove(pid);
        if (_connections.TryGetValue(6000 + pid, out FakeConnection? connection))
            connection.Open = false;
    }

    public IReadOnlyList<SessionRegistration> Scan() => _registered.Values.Where(r => _alive.Contains(r.ProcessId)).ToList();

    public bool IsRegistered(int processId) => _registered.ContainsKey(processId);

    public bool IsAlive(int processId) => _alive.Contains(processId);

    public ITelemetryConnection? Connect(int port) => _connections.TryGetValue(port, out FakeConnection? connection) ? connection : null;

    private sealed class FakeConnection : ITelemetryConnection
    {
        public Queue<string> Lines { get; } = new();

        public bool Open { get; set; } = true;

        public bool IsOpen => Open || Lines.Count > 0;

        public bool TryRead([NotNullWhen(true)] out string? line) => Lines.TryDequeue(out line);

        public bool Send(string line) => Open;

        public void Dispose()
        {
        }
    }
}
