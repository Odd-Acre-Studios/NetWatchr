using NetWatchr.Core.Recording;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Tests;

/// <summary>Reading protocol 1, as the Odd Acre template's telemetry writes it (lines copied from a real session).</summary>
public sealed class TelemetryParserTests
{
    [Fact]
    public void AHelloCarriesWhoTheProcessIsAndItsCommands()
    {
        Hello hello = (Hello)TelemetryParser.Parse("""{"type":"hello","t":0.0,"utc":"2026-12-13T03:18:25.001Z","protocol":1,"product":"Example Game","version":"0.1.0","role":"client","label":"client1","pid":4242,"startedUtc":"2026-12-13T03:18:24.500Z","logs":"logs/client1","commands":[{"name":"gather.mode","description":"Every node passive or hotspot."}]}""")!;
        hello.Should().BeEquivalentTo(new
        {
            ProtocolVersion = 1, Product = "Example Game", Version = "0.1.0", Role = "client", Label = "client1", ProcessId = 4242,
            LogsFolder = "logs/client1",
        });
        hello.StartedUtc.Should().Be(new DateTimeOffset(2026, 12, 13, 3, 18, 24, 500, TimeSpan.Zero));
        hello.Commands.Single().Should().BeEquivalentTo(new { Name = "gather.mode", Description = "Every node passive or hotspot.", RunsHere = false, Args = Array.Empty<ArgumentInfo>() });
    }

    /// <summary><b>What breaks if this fails:</b> a game changes under somebody who watches it, and nothing says that another watcher did it.</summary>
    [Fact]
    public void WhatAnotherWatcherAskedIsAnEvent()
    {
        GameEvent asked = (GameEvent)TelemetryParser.Parse("""{"type":"request","t":4.5,"utc":"x","requestId":"n1","name":"money.give","args":{"amount":5},"ran":false,"message":"no player"}""")!;
        asked.Name.Should().Be("command.asked");
        asked.Seconds.Should().Be(4.5);
        asked.Fields.Should().Equal(new("name", "money.give"), new("amount", "5"), new("ran", "no"), new("message", "no player"));
    }

    [Fact]
    public void AnEventKeepsItsFieldsInOrderAsText()
    {
        GameEvent gameEvent = (GameEvent)TelemetryParser.Parse("""{"type":"event","t":2.013,"utc":"x","name":"command.run","fields":{"player":2,"name":"stats.clear","full":false,"to":null}}""")!;
        gameEvent.Seconds.Should().Be(2.013);
        gameEvent.Name.Should().Be("command.run");
        gameEvent.Fields.Should().Equal(new("player", "2"), new("name", "stats.clear"), new("full", "no"), new("to", "none"));
        gameEvent.Field("player").Should().Be("2");
    }

    [Fact]
    public void ASampleCarriesRatesGaugesAndConnections()
    {
        Sample sample = (Sample)TelemetryParser.Parse("""{"type":"sample","t":1.599,"utc":"x","fps":55.4,"worstFrameMs":135.8,"watchers":1,"gauges":{"players":2.0,"nodes":4.0},"connections":[{"id":1,"rttMs":56.3},{"id":2,"rttMs":61.0}]}""")!;
        sample.Fps.Should().Be(55.4);
        sample.WorstFrameMs.Should().Be(135.8);
        sample.Gauge("players").Should().Be(2);
        sample.Gauge("missing").Should().BeNull();
        sample.Connections.Should().Equal(new ConnectionSample(1, 56.3), new ConnectionSample(2, 61.0));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"type":"something-newer","t":1}""")]
    public void WhatItCantReadIsSkipped(string line) => TelemetryParser.Parse(line).Should().BeNull();

    [Fact]
    public void ASessionFileIsARegistration()
    {
        SessionRegistration registration = SessionRegistration.Parse("""{"protocol":1,"product":"Example Game","version":"0.1.0","role":"server","label":null,"pid":77,"startedUtc":"x","logs":"l","port":53000}""")!;
        registration.Should().Be(new SessionRegistration(1, 77, 53000, "Example Game", "0.1.0", "server", null, "l"));
        registration.Name.Should().Be("server");
        SessionRegistration.Parse("""{"pid":0,"port":5}""").Should().BeNull();
        SessionRegistration.Parse("{").Should().BeNull();
    }

    [Theory]
    [InlineData("node.gathered", "play.jsonl")]
    [InlineData("net.connection", "connections.jsonl")]
    [InlineData("command.run", "commands.jsonl")]
    [InlineData("frame.slow", "metrics.jsonl")]
    public void EventsAreRecordedByKindLikeTheGameDoes(string name, string file) => LogKinds.FileFor(name).Should().Be(file);
}

public sealed class ProcessStateTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 3, 0, 0, TimeSpan.Zero);

    private static ProcessState Client(string role = "client") =>
        new(new SessionRegistration(1, 10, 5000, "Example Game", "0.1.0", role, role == "server" ? "server" : "client1", "logs"));

    private static Sample SampleAt(double seconds, double fps = 144, double worst = 10, double rtt = 55) =>
        new(seconds, fps, worst, new Dictionary<string, double>(), [new ConnectionSample(1, rtt)]);

    [Fact]
    public void AHelloInTheProtocolMakesItLiveAndAnotherMakesItUnreadable()
    {
        ProcessState process = Client();
        process.Status.Should().Be(ProcessStatus.Connecting);
        process.Apply(new Hello(1, "P", "1", "client", "client1", 10, Start, "", []), Start).Should().BeEmpty();
        process.Status.Should().Be(ProcessStatus.Live);

        ProcessState newer = Client();
        newer.Apply(new Hello(2, "P", "1", "client", "client1", 10, Start, "", []), Start).Single().Kind.Should().Be("protocol");
        newer.Status.Should().Be(ProcessStatus.Unreadable);
    }

    [Fact]
    public void ARoundTripWellAboveUsualIsASpikeAndRepeatsAreQuiet()
    {
        ProcessState process = Client();
        for (int i = 0; i < 20; i++)
            process.Apply(SampleAt(10 + i * 0.25), Start.AddSeconds(i * 0.25)).Should().BeEmpty();

        Flag spike = process.Apply(SampleAt(15, rtt: 320), Start.AddSeconds(5)).Single();
        spike.Should().BeEquivalentTo(new { Severity = FlagSeverity.Warn, Kind = "spike", Process = "client1" });
        spike.Text.Should().Be("round trip spike on connection 1: 320 ms (usually 55)");
        process.Apply(SampleAt(15.25, rtt: 330), Start.AddSeconds(6)).Should().BeEmpty("the same spike within 10 s is one flag");
        process.Apply(SampleAt(30, rtt: 330), Start.AddSeconds(20)).Should().ContainSingle();
    }

    [Fact]
    public void AHighButSteadyRoundTripIsNotASpike()
    {
        ProcessState process = Client();
        for (int i = 0; i < 30; i++)
            process.Apply(SampleAt(10 + i * 0.25, rtt: 250), Start.AddSeconds(i)).Should().BeEmpty();
    }

    [Fact]
    public void AServerBelowItsTickRateAndAHitchAreFlaggedButNotWhileLoading()
    {
        ProcessState server = Client("server");
        server.Apply(SampleAt(1, fps: 5, worst: 1700), Start).Should().BeEmpty("the first seconds are loading");
        server.Apply(SampleAt(10, fps: 48), Start.AddSeconds(10)).Single().Text.Should().Be("below its tick rate: 48 fps");
        server.Apply(SampleAt(30, worst: 420), Start.AddSeconds(30)).Single().Text.Should().Be("a 420 ms frame");
        Client().Apply(SampleAt(10, fps: 48), Start).Should().BeEmpty("48 fps is fine for a client");
    }

    [Fact]
    public void AServerReadingJustUnderItsTickRateIsNotFlagged()
    {
        ProcessState server = Client("server");
        server.Apply(SampleAt(10, fps: 59.8), Start.AddSeconds(10)).Should().BeEmpty("a quarter second's reading wobbles around 60");
        server.Apply(SampleAt(11, fps: 57.5), Start.AddSeconds(11)).Should().BeEmpty("within 5% of the tick rate");
        server.Apply(SampleAt(12, fps: 56), Start.AddSeconds(12)).Single().Text.Should().Be("below its tick rate: 56 fps");
    }

    [Fact]
    public void ProblemsAndDisconnectsAreFlagged()
    {
        ProcessState process = Client();
        process.Apply(new Problem(3, "warning", "Server Tick Batching has occurred\nmore"), Start).Single()
            .Should().BeEquivalentTo(new { Severity = FlagSeverity.Warn, Kind = "warning", Text = "Server Tick Batching has occurred" });
        process.Apply(new Problem(3, "exception", "NullReferenceException"), Start).Single().Severity.Should().Be(FlagSeverity.Error);
        process.Apply(new GameEvent(4, "net.disconnected", [new("id", "2"), new("reason", "Timeout")]), Start).Single().Text
            .Should().Be("connection 2 disconnected (Timeout)");
        process.Apply(new GameEvent(5, "net.disconnected", [new("id", "1"), new("reason", "ClosedByRemote")]), Start).Single()
            .Should().BeEquivalentTo(new { Severity = FlagSeverity.Info, Text = "connection 1 closed by the other end" }, "a player leaving isn't a warning");
    }

    [Fact]
    public void StoppingWithoutUnregisteringIsLost()
    {
        ProcessState ended = Client();
        ended.Stop(unregistered: true, Start).Single().Severity.Should().Be(FlagSeverity.Info);
        ended.Status.Should().Be(ProcessStatus.Ended);

        ProcessState lost = Client();
        lost.Stop(unregistered: false, Start).Single().Should().BeEquivalentTo(new { Severity = FlagSeverity.Error, Kind = "lost" });
        lost.Status.Should().Be(ProcessStatus.Lost);
    }

    [Fact]
    public void OnlyTheMostRecentEventsAreKeptButAllAreCounted()
    {
        ProcessState process = Client();
        for (int i = 0; i < ProcessState.EventsKept + 5; i++)
            process.Apply(new GameEvent(i, "node.gathered", []), Start);
        process.Events.Should().HaveCount(ProcessState.EventsKept);
        process.Events.First().Seconds.Should().Be(5);
        process.EventCount.Should().Be(ProcessState.EventsKept + 5);
    }
}

public sealed class RecordingRetentionTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);

    private static RecordingEntry At(int hour, long bytes = 1, bool pinned = false) => new("r" + hour, Day.AddHours(hour), bytes, pinned);

    [Fact]
    public void TheNewestAreKeptUpToTheCount()
    {
        var all = Enumerable.Range(0, 6).Select(h => At(h)).ToList();
        RecordingRetention.ToDelete(all, mostKept: 4).Select(r => r.Folder).Should().BeEquivalentTo("r0", "r1");
    }

    [Fact]
    public void TheSizeLimitDeletesEverythingOlderOnceReached()
    {
        var all = new[] { At(5, 600), At(4, 600), At(3, 600), At(2, 10) };
        RecordingRetention.ToDelete(all, mostBytes: 1300).Select(r => r.Folder).Should().BeEquivalentTo("r3", "r2");
    }

    [Fact]
    public void PinnedAndTheLiveOneAreNeverDeletedNorCounted()
    {
        var all = new[] { At(5), At(4, pinned: true), At(3), At(2) };
        RecordingRetention.ToDelete(all, keep: "r5", mostKept: 1).Select(r => r.Folder).Should().BeEquivalentTo("r2");
    }
}

public sealed class SessionTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 3, 18, 26, TimeSpan.Zero);

    private static ProcessState Live(string role, params ConnectionSample[] connections)
    {
        var process = new ProcessState(new SessionRegistration(1, 9, 5000, "Example Game", "0.1.0", role, role == "server" ? "server" : "client1", "l"));
        process.Apply(new Hello(1, "Example Game", "0.1.0", role, null, 9, Now, "", []), Now);
        process.Apply(new Sample(12, 143.6, 9, new Dictionary<string, double> { ["players"] = 2 }, connections), Now);
        return process;
    }

    [Fact]
    public void AClientShowsItsOwnRoundTripAndAServerItsRange()
    {
        Presentation.ProcessLine.From(Live("client", new ConnectionSample(1, 56.3)), Now).Should().BeEquivalentTo(new
        {
            Name = "client1", Role = "client", Status = "live", Tone = Presentation.Tone.Good, RoundTrip = "56 ms", FrameRate = "144 fps", Players = "2",
        });
        Presentation.ProcessLine.From(Live("server", new ConnectionSample(1, 55), new ConnectionSample(2, 61.4)), Now).RoundTrip.Should().Be("55-61 ms");
        Presentation.ProcessLine.From(Live("server"), Now).RoundTrip.Should().Be("-");
    }

    [Fact]
    public void ARecentWarningTurnsALiveProcessAmberAndALostOneIsRed()
    {
        ProcessState process = Live("client", new ConnectionSample(1, 56));
        process.Apply(new Problem(13, "warning", "something"), Now);
        Presentation.ProcessLine.From(process, Now.AddSeconds(5)).Tone.Should().Be(Presentation.Tone.Warn);
        Presentation.ProcessLine.From(process, Now.AddMinutes(1)).Tone.Should().Be(Presentation.Tone.Good);
        process.Stop(unregistered: false, Now);
        Presentation.ProcessLine.From(process, Now).Should().BeEquivalentTo(new { Status = "lost", Tone = Presentation.Tone.Bad, FrameRate = "-" });
    }

    [Fact]
    public void EventsAndFlagsReadLikeTheGamesLines()
    {
        Presentation.SessionText.Event(new GameEvent(12.34, "node.gathered", [new("node", "3"), new("item", "a log")]))
            .Should().Be("   12.3  node.gathered  node=3 item=\"a log\"");
        Presentation.SessionText.Flag(new Flag(Now, "client1", FlagSeverity.Warn, "spike", "round trip spike"))
            .Should().Be("03:18:26  client1  warn  round trip spike");
    }
}

public sealed class CommandTests
{
    private const string Hello = """{"type":"hello","t":0,"protocol":1,"product":"P","version":"1","role":"client","label":"client1","pid":7,"startedUtc":"2026-12-13T05:00:00Z","logs":"l","commands":[{"name":"net.emulate","description":"Latency.","runsOn":"here","args":[{"name":"latencyMs","label":"Added round trip (ms)","min":0,"max":400,"default":0},{"name":"lossPercent","label":"Loss (%)","min":0,"max":20,"default":0}]},{"name":"stats.clear","description":"Forget.","runsOn":"server","args":[]}]}""";

    [Fact]
    public void AHelloDescribesWhereEachCommandRunsAndItsArguments()
    {
        Hello hello = (Hello)TelemetryParser.Parse(Hello)!;
        CommandInfo emulate = hello.Commands[0];
        (emulate.Name, emulate.RunsHere).Should().Be(("net.emulate", true));
        emulate.Args.Select(a => (a.Name, a.Label, a.Min, a.Max, a.Default)).Should().Equal(
            ("latencyMs", "Added round trip (ms)", 0, 400, 0), ("lossPercent", "Loss (%)", 0, 20, 0));
        hello.Commands[1].Should().BeEquivalentTo(new { Name = "stats.clear", RunsHere = false, Args = Array.Empty<ArgumentInfo>() });
    }

    [Fact]
    public void ARequestCarriesEveryArgumentInRangeWithDefaultsForTheRest()
    {
        CommandInfo emulate = ((Hello)TelemetryParser.Parse(Hello)!).Commands[0];
        emulate.Request("nw-1", new Dictionary<string, int> { ["latencyMs"] = 900 })
            .Should().Be("""{"type":"command","requestId":"nw-1","name":"net.emulate","args":{"latencyMs":400,"lossPercent":0}}""");
    }

    [Fact]
    public void ValuesOutOfRangeOrUnknownAreNamedNotSent()
    {
        CommandInfo emulate = ((Hello)TelemetryParser.Parse(Hello)!).Commands[0];
        emulate.Check(new Dictionary<string, int> { ["latencyMs"] = 900 }).Should().Be("latencyMs must be from 0 to 400");
        emulate.Check(new Dictionary<string, int> { ["speed"] = 1 }).Should().Be("net.emulate has no argument speed");
        emulate.Check(new Dictionary<string, int> { ["latencyMs"] = 150 }).Should().BeNull();
    }

    [Fact]
    public void TheMonitorSendsOnlyWhatTheProcessOffersAndKeepsTheAnswers()
    {
        var connection = new RecordingConnection([Hello]);
        var directory = new OneProcess(new SessionRegistration(1, 7, 5007, "P", "1", "client", "client1", "l"));
        using var monitor = new SessionMonitor(directory, new OneConnector(connection), null,
            new Microsoft.Extensions.Time.Testing.FakeTimeProvider(), new NetWatchr.Core.Diagnostics.DiagLog(new NullSink(), new NetWatchr.Core.Diagnostics.LogRedactor()));
        monitor.Pump();

        monitor.SendCommand(7, "net.emulate", new Dictionary<string, int> { ["latencyMs"] = 150 }).Should().Be("nw-1");
        connection.Sent.Single().Should().Contain("\"latencyMs\":150");
        monitor.SendCommand(7, "world.delete", new Dictionary<string, int>()).Should().BeNull("it isn't in the process's table");
        monitor.SendCommand(8, "net.emulate", new Dictionary<string, int>()).Should().BeNull("no such process");

        connection.Incoming.Enqueue("""{"type":"result","t":3,"requestId":"nw-1","name":"net.emulate","ran":true,"message":"ran"}""");
        monitor.Pump();
        monitor.Sessions.Single().Processes.Single().Results.Single().Should().Be(new CommandResult(3, "nw-1", "net.emulate", true, "ran"));
    }

    private sealed class NullSink : NetWatchr.Core.Diagnostics.IDiagSink
    {
        public void Write(NetWatchr.Core.Diagnostics.DiagLevel level, string scope, string message)
        {
        }
    }

    private sealed class OneProcess(SessionRegistration registration) : ISessionDirectory
    {
        public IReadOnlyList<SessionRegistration> Scan() => [registration];

        public bool IsRegistered(SessionRegistration registered) => registered.ProcessId == registration.ProcessId;

        public bool IsAlive(int processId) => processId == registration.ProcessId;
    }

    private sealed class OneConnector(ITelemetryConnection connection) : ITelemetryConnector
    {
        public ITelemetryConnection? Connect(int port) => connection;
    }

    private sealed class RecordingConnection(IEnumerable<string> lines) : ITelemetryConnection
    {
        public Queue<string> Incoming { get; } = new(lines);

        public List<string> Sent { get; } = [];

        public bool IsOpen => true;

        public bool TryRead([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? line) => Incoming.TryDequeue(out line);

        public bool Send(string line)
        {
            Sent.Add(line);
            return true;
        }

        public void Dispose()
        {
        }
    }
}

public sealed class ControlDescriptionTests
{
    [Fact]
    public void StepsPresetsOptionsAndSettingsAreRead()
    {
        Hello hello = (Hello)TelemetryParser.Parse("""{"type":"hello","t":0,"protocol":1,"product":"P","version":"1","role":"client","label":"c","pid":1,"startedUtc":"x","logs":"l","commands":[{"name":"net.emulate","description":"d","runsOn":"here","args":[{"name":"latencyMs","label":"L","min":0,"max":1000,"default":0,"step":5,"presets":[0,100],"options":[]}]},{"name":"gather.mode","description":"d","runsOn":"server","args":[{"name":"choice","label":"Mode","min":0,"max":2,"default":0,"step":1,"presets":[],"options":["Data","Passive","Hotspot"]}]},{"name":"node.restore","description":"d","runsOn":"server","args":[{"name":"node","label":"Node id","min":1,"max":10000,"default":1}]}]}""")!;
        ArgumentInfo latency = hello.Commands[0].Args[0];
        (latency.Step, latency.IsSlider, latency.IsChoice).Should().Be((5, true, false));
        latency.PresetValues.Should().Equal(0, 100);
        ArgumentInfo mode = hello.Commands[1].Args[0];
        (mode.IsChoice, mode.IsSlider).Should().Be((true, false));
        mode.OptionNames.Should().Equal("Data", "Passive", "Hotspot");
        ArgumentInfo node = hello.Commands[2].Args[0];
        (node.IsChoice, node.IsSlider).Should().Be((false, false), "an id is a number box");

        Sample sample = (Sample)TelemetryParser.Parse("""{"type":"sample","t":1,"fps":60,"worstFrameMs":9,"gauges":{},"connections":[],"settings":{"net.emulate.latencyMs":150}}""")!;
        sample.Setting("net.emulate", "latencyMs").Should().Be(150);
        sample.Setting("net.emulate", "lossPercent").Should().BeNull();
    }
}
