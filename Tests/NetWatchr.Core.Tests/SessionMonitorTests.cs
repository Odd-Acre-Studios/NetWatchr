using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Core.Tests;

/// <summary>The monitor both the app and the CLI run: finding processes, reading them, grouping, ending and recording.</summary>
public sealed class SessionMonitorTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 13, 3, 0, 0, TimeSpan.Zero));
    private readonly FakeDirectory _directory = new();
    private readonly FakeConnector _connector = new();
    private readonly FakeRecordings _recordings = new();
    private readonly List<string> _log = [];

    private SessionMonitor Create() =>
        new(_directory, _connector, _recordings, _time, new DiagLog(new ListSink(_log), new LogRedactor()));

    private static SessionRegistration Registration(int pid, string role, string? label, string product = "Example Game") =>
        new(1, pid, 5000 + pid, product, "0.1.0", role, label, "logs");

    private static string Hello(int pid, string role, string? label) =>
        $$"""{"type":"hello","t":0,"protocol":1,"product":"Example Game","version":"0.1.0","role":"{{role}}","label":{{(label is null ? "null" : "\"" + label + "\"")}},"pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":"l","commands":[]}""";

    private void Tick(TimeSpan by)
    {
        _time.Advance(by);
    }

    [Fact]
    public void ProcessesOfOneGameAreOneSessionReadLiveAndRecordedByKind()
    {
        using SessionMonitor monitor = Create();
        int changes = 0;
        monitor.Changed += () => changes++;
        _directory.Add(Registration(1, "server", "server"));
        _directory.Add(Registration(2, "client", "client1"));
        _connector.Lines[5001] = [Hello(1, "server", "server"), """{"type":"sample","t":1,"fps":120,"worstFrameMs":9,"gauges":{"players":1},"connections":[{"id":1,"rttMs":55}]}"""];
        _connector.Lines[5002] = [Hello(2, "client", "client1"), """{"type":"event","t":2,"name":"node.gathered","fields":{"node":3}}""", """{"type":"event","t":2.5,"name":"net.connection","fields":{"id":1}}"""];

        monitor.Pump();

        SessionGroup session = monitor.Sessions.Should().ContainSingle().Subject;
        session.Product.Should().Be("Example Game");
        session.IsLive.Should().BeTrue();
        session.Processes.Select(p => (p.Name, p.Status)).Should().Equal(("server", ProcessStatus.Live), ("client1", ProcessStatus.Live));
        session.Processes[0].LatestSample!.Gauge("players").Should().Be(1);
        session.Processes[1].Events.Select(e => e.Name).Should().Equal("node.gathered", "net.connection");
        changes.Should().BeGreaterThan(0);

        FakeRecording recording = _recordings.Begun.Single();
        recording.Product.Should().Be("Example Game");
        recording.Lines.Select(l => l.Process + "/" + l.File).Should().Equal(
            "server/hello.jsonl", "server/metrics.jsonl", "client1/hello.jsonl", "client1/play.jsonl", "client1/connections.jsonl");
        _log.Should().Contain(l => l.Contains("found Example Game client1 (client, process 2)"));
    }

    [Fact]
    public void AProcessThatUnregistersEndsAndTheLastOneEndsTheSession()
    {
        using SessionMonitor monitor = Create();
        _directory.Add(Registration(1, "server", "server"));
        _connector.Lines[5001] = [Hello(1, "server", "server")];
        monitor.Pump();

        _connector.Connections[5001].Open = false;
        _directory.Remove(1);
        monitor.Pump();
        monitor.Sessions.Single().IsLive.Should().BeTrue("it waits a moment for the process to unregister");

        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();
        SessionGroup session = monitor.Sessions.Single();
        session.Processes.Single().Status.Should().Be(ProcessStatus.Ended);
        session.IsLive.Should().BeFalse();
        FakeRecording recording = _recordings.Begun.Single();
        recording.Summary.Should().Contain("\"status\": \"ended\"");
        recording.Disposed.Should().BeTrue();
    }

    [Fact]
    public void AProcessThatDiesWithoutUnregisteringIsLostAndFlagged()
    {
        using SessionMonitor monitor = Create();
        var flags = new List<Flag>();
        monitor.Flagged += (_, flag) => flags.Add(flag);
        _directory.Add(Registration(2, "client", "client1"));
        _connector.Lines[5002] = [Hello(2, "client", "client1")];
        monitor.Pump();

        _connector.Connections[5002].Open = false;
        _directory.Kill(2);
        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();
        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();

        monitor.Sessions.Single().Processes.Single().Status.Should().Be(ProcessStatus.Lost);
        flags.Should().ContainSingle(f => f.Kind == "lost" && f.Severity == FlagSeverity.Error);
    }

    [Fact]
    public void ADroppedSocketOfARunningProcessReconnects()
    {
        using SessionMonitor monitor = Create();
        _directory.Add(Registration(1, "server", "server"));
        _connector.Lines[5001] = [Hello(1, "server", "server")];
        monitor.Pump();
        _connector.Connections[5001].Open = false;
        monitor.Pump();
        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();
        Tick(SessionMonitor.ScanInterval);
        monitor.Pump();

        _connector.Connects.Should().Be(2);
        monitor.Sessions.Single().Processes.Single().Status.Should().Be(ProcessStatus.Live);
    }

    [Fact]
    public void AnotherGameIsAnotherSessionAndANewRunIsANewSession()
    {
        using SessionMonitor monitor = Create();
        _directory.Add(Registration(1, "server", "server"));
        _directory.Add(Registration(3, "local", null, product: "Other Game"));
        monitor.Pump();
        monitor.Sessions.Select(s => s.Product).Should().BeEquivalentTo("Example Game", "Other Game");

        _connector.Connections[5001].Open = false;
        _directory.Remove(1);
        monitor.Pump();
        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();
        _directory.Add(Registration(4, "server", "server"));
        Tick(SessionMonitor.ScanInterval);
        monitor.Pump();

        monitor.Sessions.Should().HaveCount(3);
        monitor.Sessions.Where(s => s.IsLive).Select(s => s.Product).Should().BeEquivalentTo("Example Game", "Other Game");
        monitor.Sessions.Last().IsLive.Should().BeFalse("ended sessions come after the live ones");
        _recordings.Begun.Should().HaveCount(3);
    }

    /// <summary>Windows hands ids out again: an id another game now has mustn't keep a finished session open.</summary>
    [Fact]
    public void ASessionEndsEvenIfAnotherGameNowHasOneOfItsProcessIds()
    {
        using SessionMonitor monitor = Create();
        _directory.Add(Registration(1, "server", "server"));
        _directory.Add(Registration(7, "client", "client1"));
        monitor.Pump();
        Stop(monitor, 7);
        _directory.Add(Registration(7, "local", null, product: "Other Game"));
        Tick(SessionMonitor.ScanInterval);
        monitor.Pump();
        Stop(monitor, 1);

        monitor.Sessions.Select(s => (s.Product, s.IsLive)).Should().Equal(("Other Game", true), ("Example Game", false));
    }

    [Fact]
    public void AProcessIdReusedWithinOneSessionFindsTheLatestProcess()
    {
        using SessionMonitor monitor = Create();
        _directory.Add(Registration(1, "server", "server"));
        _directory.Add(Registration(7, "client", "client1"));
        monitor.Pump();
        Stop(monitor, 7);
        _directory.Add(Registration(7, "client", "client2"));
        Tick(SessionMonitor.ScanInterval);
        monitor.Pump();
        Stop(monitor, 7);

        monitor.Sessions.Single().Processes.Select(p => p.Name).Should().Equal("server", "client1", "client2");
        monitor.Find(7)!.Name.Should().Be("client2");
    }

    private void Stop(SessionMonitor monitor, int pid)
    {
        _connector.Connections[5000 + pid].Open = false;
        _directory.Remove(pid);
        monitor.Pump();
        Tick(SessionMonitor.UnregisterGrace);
        monitor.Pump();
    }

    private sealed class ListSink(List<string> lines) : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message) => lines.Add(scope + ": " + message);
    }

    private sealed class FakeDirectory : ISessionDirectory
    {
        private readonly Dictionary<int, SessionRegistration> _registered = [];
        private readonly HashSet<int> _alive = [];

        public void Add(SessionRegistration registration)
        {
            _registered[registration.ProcessId] = registration;
            _alive.Add(registration.ProcessId);
        }

        /// <summary>Stopped normally: gone and unregistered.</summary>
        public void Remove(int pid)
        {
            _registered.Remove(pid);
            _alive.Remove(pid);
        }

        /// <summary>Crashed: gone, its file left behind.</summary>
        public void Kill(int pid) => _alive.Remove(pid);

        public IReadOnlyList<SessionRegistration> Scan() => _registered.Values.Where(r => _alive.Contains(r.ProcessId)).ToList();

        public bool IsRegistered(SessionRegistration registered) => _registered.ContainsKey(registered.ProcessId);

        public bool IsAlive(int processId) => _alive.Contains(processId);
    }

    private sealed class FakeConnector : ITelemetryConnector
    {
        public Dictionary<int, List<string>> Lines { get; } = [];

        public Dictionary<int, FakeConnection> Connections { get; } = [];

        public int Connects { get; private set; }

        public ITelemetryConnection? Connect(int port)
        {
            Connects++;
            var connection = new FakeConnection(Lines.TryGetValue(port, out List<string>? lines) ? lines : []);
            Lines.Remove(port);
            Connections[port] = connection;
            return connection;
        }
    }

    private sealed class FakeConnection(List<string> lines) : ITelemetryConnection
    {
        private readonly Queue<string> _lines = new(lines);

        public bool Open { get; set; } = true;

        public bool IsOpen => Open || _lines.Count > 0;

        public bool TryRead([NotNullWhen(true)] out string? line) => _lines.TryDequeue(out line);

        public bool Send(string line) => Open;

        public void Dispose() => Open = false;
    }

    private sealed class FakeRecordings : IRecordingStore
    {
        public List<FakeRecording> Begun { get; } = [];

        public IRecording Begin(string product, DateTimeOffset startedUtc)
        {
            var recording = new FakeRecording(product, "rec" + Begun.Count);
            Begun.Add(recording);
            return recording;
        }

        public int Prune(string? keep) => 0;
    }

    private sealed class FakeRecording(string product, string folder) : IRecording
    {
        public string Product { get; } = product;

        public string Folder { get; } = folder;

        public List<(string Process, string File, string Line)> Lines { get; } = [];

        public string? Summary { get; private set; }

        public bool Disposed { get; private set; }

        public void Write(string process, string file, string line) => Lines.Add((process, file, line));

        public void Finish(string summaryJson) => Summary = summaryJson;

        public void Dispose() => Disposed = true;
    }
}
