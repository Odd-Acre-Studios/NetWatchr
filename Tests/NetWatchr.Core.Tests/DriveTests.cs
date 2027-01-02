using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Core.Tests;

/// <summary>The list of steps a game is driven by.</summary>
public sealed class DriveScriptTests
{
    [Fact]
    public void WithoutTheKitClicksAndKeysBecomeTheGamesOwnCommands()
    {
        IReadOnlyList<DriveStep> steps = DriveScript.Parse("click 500 300 right; point 10 20; key i\n# a note; with a semicolon\nkey escape 200;;type ab");
        steps.Cast<HandsStep>().SelectMany(each => FirstUnrealHands.For(each)!).Select(each => each.Name + " " + string.Join(' ', each.Values.Select(value => value.Key + "=" + value.Value))).Should().Equal(
            "screen.click x=500 y=300 button=2", "screen.click x=10 y=20 button=0", "screen.press code=105 hold=0", "screen.press code=27 hold=200",
            "screen.press code=97 hold=0", "screen.press code=98 hold=0");
    }

    [Theory]
    [InlineData("click \"Settings\"", "click words=Settings button=left")]
    [InlineData("click \"Save; then quit\" right", "click words=Save; then quit button=right")]
    [InlineData("click \"a \"b\" c\"", "click words=a \"b\" c button=left")]
    [InlineData("click 5 10 middle", "click x=5 y=10 button=middle")]
    [InlineData("key shift+w 500", "key key=shift+w ms=500")]
    [InlineData("type two  words", "type text=two  words")]
    [InlineData("pad a", "pad button=a")]
    [InlineData("stick left -50 100 800", "stick stick=left x=-50 y=100 ms=800")]
    [InlineData("see \"New game\"", "see words=New game ms=20000")]
    [InlineData("gone \"Loading\" 1.5", "gone words=Loading ms=1500")]
    public void WhatAPlayerDoesIsReadForTheKit(string text, string read)
    {
        HandsStep step = DriveScript.Parse(text).Should().ContainSingle().Which.Should().BeOfType<HandsStep>().Which;
        (step.Name + string.Concat(step.Values.Select(each => " " + each.Key + "=" + each.Value))).Should().Be(read);
    }

    [Fact]
    public void WaitsPicturesAndCommandsAreRead()
    {
        IReadOnlyList<DriveStep> steps = DriveScript.Parse("wait 1.5; wait net.player players=2 90; shot the bag; server place.go room=2; wait net.localPlayer");
        steps[0].Should().Be(new WaitStep("wait 1.5", false, TimeSpan.FromSeconds(1.5)));
        steps[1].Should().BeEquivalentTo(new { Name = "net.player", Fields = new[] { KeyValuePair.Create("players", "2") }, Most = TimeSpan.FromSeconds(90) });
        steps[2].Should().Be(new PictureStep("shot the bag", "the bag"));
        steps[3].Should().BeEquivalentTo(new { Name = "place.go", OnServer = true, Values = new Dictionary<string, int> { ["room"] = 2 } });
        steps[4].Should().BeEquivalentTo(new { Name = "net.localPlayer", Most = DriveScript.EventWait });
    }

    [Theory]
    [InlineData("", "no steps")]
    [InlineData("click 500", "expected click")]
    [InlineData("click 1920 300", "thousandths")]
    [InlineData("click 5 5 north", "expected click")]
    [InlineData("click \"Settings\" north", "expected click")]
    [InlineData("click Settings", "expected click")]
    [InlineData("see Settings", "expected see")]
    [InlineData("key", "expected key")]
    [InlineData("stick up 1 1 1", "expected stick")]
    [InlineData("stick left 1 101 1", "expected stick")]
    [InlineData("type", "expected type")]
    [InlineData("server see \"Play\"", "a server has no screen")]
    [InlineData("wait", "expected wait")]
    [InlineData("wait 1 2", "expected wait")]
    [InlineData("place.go room=two", "whole number")]
    [InlineData("place.go 2", "expected name=value")]
    [InlineData("server click 5 5", "a server has no screen")]
    [InlineData("server", "what the server should do")]
    public void AStepThatCantBeReadSaysWhy(string text, string why)
    {
        Action reading = () => DriveScript.Parse(text);
        reading.Should().Throw<DriveScriptException>().WithMessage("*" + why + "*");
    }
}

/// <summary>A driven game from its start to its end, with the game played by this test.</summary>
public sealed class DriveSessionTests
{
    private static readonly GameProject Game = new("G", "Example Raid", "Odd Acre Studios", "0.0.1", "5.9", Networked: true)
    {
        Engine = GameEngine.Unreal, EngineFolder = "UE", ProjectName = "ExampleRaid", PlaytestsFolder = "P",
    };

    private static readonly string Run = Path.Combine("P", "2027-01-01_05-00-00-drive");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 5, 0, 0, TimeSpan.Zero));
    private readonly DrivenGame _game = new();
    private readonly List<string> _said = [];
    private GameProject _project = Game;

    /// <summary>
    /// Without xUnit's own context each step goes on inside the tick that lets it. With it, a step waits for a free thread.
    /// </summary>
    private DriveResult Drive(string steps, Action<int>? eachTick = null, TimeSpan? most = null, CancellationTokenSource? stop = null)
    {
        SynchronizationContext? context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return DriveHere(steps, eachTick, most, stop);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private DriveResult DriveHere(string steps, Action<int>? eachTick, TimeSpan? most, CancellationTokenSource? stop)
    {
        DiagLog log = new(new NullSink(), new LogRedactor());
        using SessionMonitor monitor = new(_game, _game, null, _time, log);
        Launcher launcher = new(_game, _game, monitor, _time, log, new ContainerRegistry(), "R");
        DriveSession session = new(_game, monitor, launcher, _game, new NoLogs(), _time);
        Task<DriveResult> running = session.RunAsync(_project, new DrivePlan(DriveScript.Parse(steps)) { Most = most ?? TimeSpan.FromMinutes(5) }, Run, new Listed(_said), stop?.Token ?? TestContext.Current.CancellationToken);
        Stopwatch real = Stopwatch.StartNew();
        for (int tick = 0; !running.IsCompleted && real.Elapsed < TimeSpan.FromSeconds(30); tick++)
        {
            // .NET goes on after a canceled wait on another thread, which a busy computer may not have at once.
            if (tick > 5000 || stop?.IsCancellationRequested == true)
                Thread.Sleep(1);
            eachTick?.Invoke(tick);
            _time.Advance(TimeSpan.FromMilliseconds(50));
            monitor.Pump();
        }
        running.IsCompleted.Should().BeTrue("a run always ends");
        return running.GetAwaiter().GetResult();
    }

    /// <summary><b>What breaks if this fails:</b> a game shows a window, makes a sound, or plays in the world somebody plays in.</summary>
    [Fact]
    public void TheGameIsStartedUnseenAndUnheardWithEverythingInTheRunsFolder()
    {
        DrivePlan plan = new(DriveScript.Parse("wait 1")) { Width = 1280, Height = 720, Extra = ["-WorldData={run}/world"] };
        ProcessSpec spec = UnrealRules.Driven(Game, plan, Run);
        spec.Windowed.Should().BeFalse();
        spec.EndsWithNetWatchr.Should().BeTrue("nobody would find it");
        spec.Arguments.Should().StartWith([Path.Combine("G", "ExampleRaid.uproject"), "-game"]).And.Contain(["-RenderOffscreen", "-nosound", "-unattended", "-ForceRes", "-ResX=1280", "-ResY=720",
            "-UserDir=" + Path.Combine(Run, "user"), "-session=" + Run, "-telemetrySessions=" + Path.Combine(Run, "sessions"), "-WorldData=P/2027-01-01_05-00-00-drive/world"]);
        spec.Arguments.Should().NotContain("-nullrhi", "there would be nothing in the pictures");
        DriveRules.RunFolder(Game, _time.GetUtcNow()).Should().Be(Run);
    }

    [Fact]
    public void StepsAreDoneInOrderAndThePicturesPutOnOneSheet()
    {
        DriveResult result = Drive("shot first; click 500 300; key i; shot the bag");
        result.Problem.Should().BeNull();
        _game.Asked.Should().Equal("screen.shot", "screen.click x=500 y=300 button=1", "screen.press code=105 hold=0", "screen.shot", "app.quit");
        result.Pictures.Select(each => each.Path).Should().Equal("shot-1.png", "shot-2.png");
        result.Pictures[1].Label.Should().StartWith("2  the bag  (");
        _game.Sheet.Should().Be(Path.Combine(Run, "sheet.png"));
        result.Sheet.Should().Be(_game.Sheet);
        _game.Killed.Should().BeFalse();
    }

    [Fact]
    public void AWaitForAnEventOnlyCountsWhatCameSinceTheLastAction()
    {
        _game.OnCommand = name => name == "screen.click" ? "bag.opened" : null;
        _game.Event("bag.opened");
        Drive("click 1 1; wait bag.opened 5").Problem.Should().BeNull();

        DrivenGame quiet = new();
        quiet.Event("bag.opened");
        DriveSessionTests again = new(quiet);
        again.Drive("wait bag.opened; click 1 1; wait bag.opened 5").Problem.Should().Contain("wait bag.opened 5").And.Contain("didn't happen in 5.0 s, only before the last click");
    }

    public DriveSessionTests()
    {
    }

    private DriveSessionTests(DrivenGame game) => _game = game;

    [Fact]
    public void WhatTheGameCantDoIsSaidBeforeTheFirstStep()
    {
        DriveResult result = Drive("click 1 1; clik 5; shot".Replace("clik 5", "clik x=5", StringComparison.Ordinal));
        result.Problem.Should().Contain("player1 has no command clik");
        Drive("click 1 1; place.go room=900").Problem.Should().Contain("room must be from 0 to 399");
        _game.Asked.Should().Equal(["app.quit", "app.quit"], "nothing was done, and the game was still asked to quit");
    }

    [Fact]
    public void ARefusalIsTriedAgainOnlyWhileTheGameIsStillLoading()
    {
        _game.Refusals = 3;
        Drive("click 1 1; shot").Problem.Should().BeNull();
        _game.Asked.Count(each => each.StartsWith("screen.click", StringComparison.Ordinal)).Should().Be(4);

        _game.Asked.Clear();
        _game.OnCommand = name =>
        {
            _game.Refusals = name == "screen.shot" ? 1 : 0;
            return null;
        };
        DriveResult result = Drive("shot; click 1 1; shot after");
        result.Problem.Should().Be("\"click 1 1\": refused, not now.");
        result.Pictures.Should().ContainSingle("the sheet still shows how far it got");
        result.Sheet.Should().NotBeNull();
        _game.Asked.Should().EndWith(["screen.click x=1 y=1 button=1", "app.quit"]);
    }

    [Fact]
    public void AGameThatCrashesEndsTheRun()
    {
        DriveResult result = Drive("shot; wait 100; shot", tick =>
        {
            if (tick == 200)
                _game.Crash();
        });
        result.Problem.Should().StartWith("The game closed by itself");
        result.Pictures.Should().ContainSingle();
    }

    [Fact]
    public void ARunThatTakesTooLongOrIsInterruptedStillAsksTheGameToQuit()
    {
        Drive("wait 100", most: TimeSpan.FromSeconds(10)).Problem.Should().Be("Out of time after 10.0 s, at step 1 of 1: wait 100");
        using CancellationTokenSource stop = new();
        Drive("wait 100", tick =>
        {
            if (tick == 100)
                stop.Cancel();
        }, stop: stop).Problem.Should().Be("It was stopped before its last step.");
        _game.Asked.Should().Equal("app.quit", "app.quit");
    }

    /// <summary><b>What breaks if this fails:</b> a hidden server is left behind, which nobody would ever see.</summary>
    [Fact]
    public void AServerTheGameStartedCanBeAskedThingsAndIsWaitedFor()
    {
        _game.StartServer();
        DriveResult result = Drive("server place.go room=2");
        result.Problem.Should().BeNull();
        _game.Asked.Should().Equal("server: place.go room=2", "app.quit", "server: app.quit");

        _game.StartServer();
        _game.ServerQuits = false;
        Drive("wait 1").Problem.Should().Be("Still running: server (process 500).");
    }

    [Fact]
    public void ARunWithClicksOrKeysSaysThatItDoesntProveTheGameCanBePlayed()
    {
        DriveRules.Unproven(Game, DriveScript.Parse("wait 1; click 1 1")).Should().Contain("doesn't prove");
        DriveRules.Unproven(Game, DriveScript.Parse("key i")).Should().NotBeNull();
        DriveRules.Unproven(Game, DriveScript.Parse("shot; server place.go room=2")).Should().BeNull();
    }

    private static readonly GameProject UnityGame = new("G", "Example Farm", "Odd Acre Studios", "0.0.1", "6000.0.0f1", Networked: false) { PlaytestsFolder = "P", HasKit = true };

    private DriveResult DriveUnity(string steps, string can = "click,see,key,shot", string? savesTo = null)
    {
        _project = UnityGame;
        _game.Kit = (savesTo ?? Path.Combine(Run, "saves"), can);
        return Drive(steps);
    }

    /// <summary><b>What breaks if this fails:</b> a Unity game shows a window, or saves over somebody's own game.</summary>
    [Fact]
    public void AUnityGameIsStartedOnAHiddenDesktopWithItsOwnSaves()
    {
        ProcessSpec spec = UnityRules.Driven(UnityGame, new DrivePlan(DriveScript.Parse("wait 1")) { Width = 1280, Height = 720, Extra = ["-world={run}/w"] }, Run);
        spec.IsUnseen.Should().BeTrue();
        spec.EndsWithNetWatchr.Should().BeTrue();
        spec.Arguments.Should().ContainInConsecutiveOrder("-netwatchrRun", Run, "-saveFolder", Path.Combine(Run, "saves"));
        spec.Arguments.Should().ContainInConsecutiveOrder("-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720");
        spec.Arguments.Should().EndWith("-world=" + Run.Replace('\\', '/') + "/w").And.NotContain(["-batchmode", "-nographics"]);
    }

    [Fact]
    public void TheKitIsAskedForWhatAPlayerDoes()
    {
        DriveResult result = DriveUnity("see \"Play\"; click \"Play\"; key w 500; shot in the field; place.go room=2");
        result.Problem.Should().BeNull();
        _game.Asked.Should().Equal("hands see words=Play ms=20000", "hands click words=Play button=left", "hands key key=w ms=500", "hands shot", "place.go room=2", "app.quit");
        result.Pictures.Should().ContainSingle();
    }

    /// <summary><b>What breaks if this fails:</b> a run plays in the saves of whoever uses this computer.</summary>
    [Fact]
    public void AGameThatSavesAnywhereElseIsntPlayed()
    {
        DriveUnity("click \"New game\"", savesTo: Path.Combine("C", "own saves")).Problem.Should().Contain("own saves").And.Contain("Nothing was done in it");
        _game.Asked.Should().Equal("app.quit");
    }

    [Fact]
    public void WhatTheKitRefusesEndsTheRunAtOnceAndWhatItLacksIsSaidFirst()
    {
        _game.Refusals = 1;
        DriveUnity("click \"Play\"").Problem.Should().Be("\"click \"Play\"\": not now.", "the kit has waited by itself already");
        _game.Asked.Clear();
        DriveUnity("click \"Play\"; stick left 0 100 500").Problem.Should().Contain("the kit in this game (0.1.0) can't do that");
        _game.Asked.Should().Equal("app.quit");
    }

    [Fact]
    public void AGameWithoutTheKitIsRefusedOrOnlyAskedForWhatItsCommandsCan()
    {
        DriveRules.Problem(UnityGame with { HasKit = false }).Should().Contain("kit install");
        DriveRules.Problem(UnityGame).Should().BeNull();
        DriveRules.Unproven(UnityGame, DriveScript.Parse("click 1 1")).Should().BeNull("these are a player's hands");
        Drive("see \"Play\"").Problem.Should().Contain("which Unreal games don't have yet");
        _game.Asked.Should().Equal("app.quit");
    }

    [Fact]
    public void DrivenRunsNeverCountAsPlaytests()
    {
        PlayRules.StartedAt("2027-01-01_05-00-00-drive").Should().Be(_time.GetUtcNow());
        PlayRules.IsSinglePlayer("2027-01-01_05-00-00").Should().BeTrue();
        PlayRules.IsSinglePlayer("2027-01-01_05-00-00-drive").Should().BeFalse();
        PlayRules.IsSinglePlayer("2027-01-01_05-00-00-net").Should().BeFalse();
        PlayRules.IsSinglePlayer("check-drive").Should().BeFalse();
    }

    private sealed class Listed(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    private sealed class NullSink : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }

    private sealed class NoLogs : IPlayRecords, ILogFollower
    {
        public DateTimeOffset? LastWriteUtc => null;
        public IReadOnlyList<string> ReadNew() => [];
        public IReadOnlyList<string> ReadRest() => [];
        public string PlayerLog(GameProject game) => throw new InvalidOperationException();
        public ILogFollower Follow(string path) => this;
        public IPlayRecord Begin(GameProject game, string stamp, string header) => throw new InvalidOperationException("A driven game isn't a playtest.");
        public (string Name, string Commit, bool Dirty) Repository(GameProject game) => throw new InvalidOperationException();
    }

    /// <summary>A game that registers, answers its commands, saves pictures and quits when asked, as the real ones do.</summary>
    private sealed class DrivenGame : IProcessHost, IWindowArranger, ISessionDirectory, ITelemetryConnector, IDrivePictures
    {
        private const int Server = 500;

        private const string Commands = """[{"name":"app.quit","args":[]},{"name":"screen.shot","args":[]},{"name":"screen.click","args":[{"name":"x","min":0,"max":1000},{"name":"y","min":0,"max":1000},{"name":"button","min":0,"max":3}]},{"name":"screen.press","args":[{"name":"code","min":8,"max":1014},{"name":"hold","min":0,"max":5000}]},{"name":"place.go","args":[{"name":"room","min":0,"max":399}]}]""";

        private readonly Dictionary<int, Connection> _running = [];
        private readonly Queue<string> _early = [];
        private readonly List<string> _pictures = [];
        private Player? _player;
        private int _last = 100;

        public List<string> Asked { get; } = [];
        public string? Sheet { get; private set; }
        public bool Killed => _player!.Killed;
        public int Refusals { get; set; }

        /// <summary>Where a game with the kit says it saves, and the steps its kit knows.</summary>
        public (string SavesTo, string Can)? Kit { get; set; }
        public bool ServerQuits { get; set; } = true;

        /// <summary>Called with each command that isn't a quit; what it returns is logged as an event.</summary>
        public Func<string, string?> OnCommand { get; set; } = _ => null;

        public void Event(string name) => _early.Enqueue("""{"type":"event","t":1,"name":"NAME","fields":{}}""".Replace("NAME", name, StringComparison.Ordinal));

        public void StartServer() => Register(Server, "server", "server");

        public void Crash()
        {
            _player!.HasExited = true;
            _running[_player.Id].IsOpen = false;
            _running.Remove(_player.Id);
        }

        private void Register(int id, string role, string label)
        {
            Connection connection = new(line => Answer(id, line));
            connection.Lines.Enqueue("""{"type":"hello","t":0,"protocol":1,"product":"Example Raid","version":"0.0.1","role":"ROLE","label":"LABEL","pid":1,"startedUtc":"2027-01-01T05:00:00Z","logs":"l","commands":"""
                .Replace("ROLE", role, StringComparison.Ordinal).Replace("LABEL", label, StringComparison.Ordinal) + Commands
                + (Kit is { } kit ? ",\"kit\":" + JsonSerializer.Serialize(new { version = "0.1.0", savesTo = kit.SavesTo, can = kit.Can.Split(',') }) : "") + "}");
            while (_early.TryDequeue(out string? line))
                connection.Lines.Enqueue(line);
            _running[id] = connection;
        }

        private void Answer(int id, string line)
        {
            using JsonDocument document = JsonDocument.Parse(line);
            string name = document.RootElement.GetProperty("name").GetString()!;
            string values = string.Concat(document.RootElement.GetProperty("args").EnumerateObject().Select(each => " " + each.Name + "=" + each.Value));
            bool isHands = document.RootElement.GetProperty("type").GetString() == "hands";
            Asked.Add((id == Server ? "server: " : "") + (isHands ? "hands " : "") + name + values);
            if (name == "app.quit")
            {
                if (id == Server && !ServerQuits)
                    return;
                _running[id].IsOpen = false;
                _running.Remove(id);
                if (id != Server)
                    _player!.HasExited = true;
                return;
            }
            bool ran = Refusals == 0;
            if (!ran)
                Refusals--;
            else if (name is "screen.shot" or "shot")
                _pictures.Add("shot-" + (_pictures.Count + 1) + ".png");
            _running[id].Lines.Enqueue("""{"type":"result","t":1,"requestId":"ID","name":"n","ran":RAN,"message":"MESSAGE"}""".Replace("ID", document.RootElement.GetProperty("requestId").GetString(), StringComparison.Ordinal)
                .Replace("RAN", ran ? "true" : "false", StringComparison.Ordinal).Replace("MESSAGE", ran ? "ran" : "not now", StringComparison.Ordinal));
            if (OnCommand(name) is { } logged)
            {
                Event(logged);
                _running[id].Lines.Enqueue(_early.Dequeue());
            }
        }

        public IGameProcess Start(ProcessSpec spec)
        {
            _player = new Player(++_last);
            Register(_last, "client", DriveRules.Player);
            return _player;
        }

        public void WriteText(string path, string text) => throw new InvalidOperationException();
        public int FreeUdpPort() => throw new InvalidOperationException();
        public int FreeTcpPort() => throw new InvalidOperationException();
        public string? DockerProblem() => throw new InvalidOperationException();
        public void KillContainer(string container) => throw new InvalidOperationException();
        public bool FileExists(string path) => true;
        public void EnsureFolder(string path)
        {
        }

        public WindowRect ClientArea(WindowRect outer) => throw new InvalidOperationException();
        public Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken) => throw new InvalidOperationException("There's no window.");

        public IReadOnlyList<SessionRegistration> Scan() => _running.Keys.Select(id => new SessionRegistration(1, id, 9000 + id, "Example Raid", "0.0.1",
            id == Server ? "server" : "client", id == Server ? "server" : DriveRules.Player, "l")).ToList();
        public bool IsRegistered(int processId) => _running.ContainsKey(processId);
        public bool IsAlive(int processId) => _running.ContainsKey(processId);
        public ITelemetryConnection? Connect(int port) => _running.GetValueOrDefault(port - 9000);

        public IReadOnlyList<string> Finished(string folder)
        {
            folder.Should().Be(Path.Combine(Run, "shots"));
            return _pictures.ToList();
        }

        public void WriteSheet(IReadOnlyList<DrivePicture> pictures, string path) => Sheet = path;

        private sealed class Player(int id) : IGameProcess
        {
            public int Id { get; } = id;
            public bool HasExited { get; set; }
            public int? ExitCode => HasExited ? 3 : null;
            public bool Killed { get; private set; }
            public void Kill() => HasExited = Killed = true;
            public void Dispose()
            {
            }
        }

        private sealed class Connection(Action<string> answer) : ITelemetryConnection
        {
            public Queue<string> Lines { get; } = [];
            public bool IsOpen { get; set; } = true;
            public bool TryRead([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? line) => Lines.TryDequeue(out line);

            public bool Send(string line)
            {
                answer(line);
                return true;
            }

            public void Dispose()
            {
            }
        }
    }
}

public sealed class ContactSheetTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(7, 3)]
    [InlineData(20, 4)]
    public void PicturesStandInRowsInsideTheSheetWithoutTouching(int count, int columns)
    {
        ContactSheet sheet = ContactSheet.Arrange(Enumerable.Repeat((1920, 1080), count).ToList());
        sheet.Width.Should().BeLessThanOrEqualTo(ContactSheet.MostWidth);
        sheet.Places.Select(each => each.X).Distinct().Should().HaveCount(columns);
        sheet.Places.Should().OnlyContain(each => each.X + each.Width < sheet.Width && each.Y + each.Height + ContactSheet.LabelHeight < sheet.Height);
        sheet.Places.Should().OnlyContain(each => Math.Abs(each.Width * 9.0 / 16 - each.Height) <= 1, "no picture is stretched");
        foreach (SheetPlace[] row in sheet.Places.Chunk(columns))
            row.Zip(row.Skip(1)).Should().OnlyContain(pair => pair.First.X + pair.First.Width < pair.Second.X);
    }

    [Fact]
    public void ASmallPictureStaysAsItIs() => ContactSheet.Arrange([(320, 180)]).Places.Should().Equal(new SheetPlace(ContactSheet.Gap, ContactSheet.Gap, 320, 180));
}
