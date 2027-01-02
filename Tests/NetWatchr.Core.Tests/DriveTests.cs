using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Tests;

/// <summary>The list of steps a game is driven by.</summary>
public sealed class DriveScriptTests
{
    [Fact]
    public void StepsAreSplitAtSemicolonsAndLinesAndNotesAreSkipped() =>
        DriveScript.Parse("point 10 20; key i\n# a note; with a semicolon\nkey escape 200;;type ab").Select(each => each.Text)
            .Should().Equal("point 10 20", "key i", "key escape 200", "type ab");

    [Theory]
    [InlineData("click \"Settings\"", "click words=Settings button=left")]
    [InlineData("click \"Save; then quit\" right", "click words=Save; then quit button=right")]
    [InlineData("click \"a \"b\" c\"", "click words=a \"b\" c button=left")]
    [InlineData("click 5 10 middle", "click x=5 y=10 button=middle")]
    [InlineData("key shift+w 500", "key key=shift+w ms=500")]
    [InlineData("type two  words", "type text=two  words")]
    [InlineData("pad a", "pad button=a")]
    [InlineData("stick left -50 100 800", "stick stick=left x=-50 y=100 ms=800")]
    [InlineData("turn -300 50 800", "turn x=-300 y=50 ms=800")]
    [InlineData("press confirm", "press action=confirm on=keys ms=50")]
    [InlineData("press move:up pad 400", "press action=move:up on=pad ms=400")]
    [InlineData("hold key shift+w", "hold what=key key=shift+w")]
    [InlineData("hold pad rt", "hold what=pad button=rt")]
    [InlineData("hold stick left 0 100", "hold what=stick stick=left x=0 y=100")]
    [InlineData("hold mouse right", "hold what=mouse button=right")]
    [InlineData("hold turn 200 0", "hold what=turn x=200 y=0")]
    [InlineData("hold action run pad", "hold what=action action=run on=pad")]
    [InlineData("let go", "let-go")]
    [InlineData("let go stick left", "let-go what=stick left")]
    [InlineData("see \"New game\"", "see words=New game ms=20000")]
    [InlineData("gone \"Loading\" 1.5", "gone words=Loading ms=1500")]
    public void WhatAPlayerDoesIsReadForTheKit(string text, string read)
    {
        HandsStep step = DriveScript.Parse(text).Should().ContainSingle().Which.Should().BeOfType<HandsStep>().Which;
        (step.Name + string.Concat(step.Values.Select(each => " " + each.Key + "=" + each.Value))).Should().Be(read);
    }

    [Fact]
    public void AStepSaysWhichPlayerDoesIt()
    {
        DriveStep[] steps = [.. DriveScript.Parse("player2 type Ann 7; all shot here; player1 wait ui.opened screen=bag 5; key w")];
        steps.Select(each => each.Player).Should().Equal(2, DriveStep.All, 1, 0);
        steps[0].Text.Should().Be("player2 type Ann 7");
        ((HandsStep)steps[0]).Values["text"].Should().Be("Ann 7");
        ((PictureStep)steps[1]).Label.Should().Be("here");
        foreach (string wrong in new[] { "player1", "all", "player1 server place.go", "all player1 key w" })
            FluentActions.Invoking(() => DriveScript.Parse(wrong)).Should().Throw<DriveScriptException>();
    }

    [Fact]
    public void WaitsPicturesAndCommandsAreRead()
    {
        IReadOnlyList<DriveStep> steps = DriveScript.Parse("wait 1.5; wait net.player players=2 90; shot the bag; server place.go room=2; wait net.localPlayer");
        steps[0].Should().Be(new WaitStep("wait 1.5", false, TimeSpan.FromSeconds(1.5)));
        steps[1].Should().BeEquivalentTo(new { Name = "net.player", Fields = new[] { KeyValuePair.Create("players", "2") }, Most = TimeSpan.FromSeconds(90) });
        steps[2].Should().Be(new PictureStep("shot the bag", "the bag"));
        steps[3].Should().BeEquivalentTo(new { Name = "place.go", OnServer = true, Values = new Dictionary<string, string> { ["room"] = "2" } });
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
    [InlineData("turn 5 5", "expected turn")]
    [InlineData("turn fast 5 5", "pixels a second")]
    [InlineData("press", "expected press")]
    [InlineData("press a b c", "expected press")]
    [InlineData("hold w", "expected hold")]
    [InlineData("hold stick left 0 200", "from -100 to 100")]
    [InlineData("let w", "expected let go")]
    [InlineData("server hold key w", "a server has no screen")]
    [InlineData("type", "expected type")]
    [InlineData("server see \"Play\"", "a server has no screen")]
    [InlineData("wait", "expected wait")]
    [InlineData("wait 1 2", "expected wait")]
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
    private static readonly GameProject Game = new("G", "Example Farm", "Odd Acre Studios", "0.0.1", "6000.0.0f1", Networked: false) { PlaytestsFolder = "P", HasKit = true };

    private static readonly string Run = Path.Combine("P", "2027-01-01_05-00-00-drive");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 5, 0, 0, TimeSpan.Zero));
    private readonly DrivenGame _game = new();
    private readonly List<string> _said = [];
    private GameProject _project = Game;

    /// <summary>
    /// Without xUnit's own context each step goes on inside the tick that lets it. With it, a step waits for a free thread.
    /// </summary>
    /// <summary>Everything happens on one thread, as in the CLI: the session monitor is made for that.</summary>
    private sealed class OneThread : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _work = new();

        public override void Post(SendOrPostCallback d, object? state) => _work.Enqueue((d, state));

        public void Work()
        {
            while (_work.TryDequeue(out (SendOrPostCallback Callback, object? State) item))
                item.Callback(item.State);
        }
    }

    private IDriveOrders? _orders;
    private int _players;

    private DriveResult Drive(string steps, Action<int>? eachTick = null, TimeSpan? most = null, CancellationTokenSource? stop = null)
    {
        SynchronizationContext? context = SynchronizationContext.Current;
        OneThread thread = new();
        SynchronizationContext.SetSynchronizationContext(thread);
        try
        {
            return DriveHere(thread, steps, eachTick, most, stop);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private DriveResult DriveHere(OneThread thread, string steps, Action<int>? eachTick, TimeSpan? most, CancellationTokenSource? stop)
    {
        DiagLog log = new(new NullSink(), new LogRedactor());
        using SessionMonitor monitor = new(_game, _game, null, _time, log);
        Launcher launcher = new(_game, _game, monitor, _time, log, new ContainerRegistry(), "R");
        DriveSession session = new(_game, monitor, launcher, _game, new NoLogs(), _time);
        Task<DriveResult> running = session.RunAsync(_project, new DrivePlan(steps.Length == 0 ? [] : DriveScript.Parse(steps)) { Players = _players, Most = most ?? TimeSpan.FromMinutes(5), Orders = _orders, Idle = TimeSpan.FromMinutes(2) }, Run, new Listed(_said), stop?.Token ?? TestContext.Current.CancellationToken);
        Stopwatch real = Stopwatch.StartNew();
        for (int tick = 0; !running.IsCompleted && real.Elapsed < TimeSpan.FromSeconds(30); tick++)
        {
            // .NET goes on after a canceled wait on another thread, which a busy computer may not have at once.
            if (tick > 5000 || stop?.IsCancellationRequested == true)
                Thread.Sleep(1);
            eachTick?.Invoke(tick);
            _time.Advance(TimeSpan.FromMilliseconds(50));
            thread.Work();
            monitor.Pump();
        }
        running.IsCompleted.Should().BeTrue("a run always ends");
        return running.GetAwaiter().GetResult();
    }

    [Fact]
    public void StepsAreDoneInOrderAndThePicturesPutOnOneSheet()
    {
        DriveResult result = Drive("shot first; click 500 300; key i; shot the bag");
        result.Problem.Should().BeNull();
        _game.Asked.Should().Equal("hands shot", "hands click x=500 y=300 button=left", "hands key key=i", "hands shot", "app.quit");
        result.Pictures.Select(each => each.Path).Should().Equal("shot-1.png", "shot-2.png");
        result.Pictures[1].Label.Should().StartWith("2  the bag  (");
        _game.Sheet.Should().Be(Path.Combine(Run, "sheet.png"));
        result.Sheet.Should().Be(_game.Sheet);
        _game.Killed.Should().BeFalse();
    }

    [Fact]
    public void AWaitForAnEventOnlyCountsWhatCameSinceTheLastAction()
    {
        _game.OnCommand = name => name == "click" ? "bag.opened" : null;
        _game.Event("bag.opened");
        Drive("click 1 1; wait bag.opened 5").Problem.Should().BeNull();

        DrivenGame quiet = new();
        quiet.Event("bag.opened");
        DriveSessionTests again = new(quiet);
        again.Drive("wait bag.opened; click 1 1; wait bag.opened 5").Problem.Should().Contain("wait bag.opened 5").And.Contain("didn't happen in 5.0 s, only before the last click");
    }

    private sealed class Orders(CancellationToken left, params string[] asked) : IDriveOrders
    {
        private int _at;
        private bool _isBusy;

        public List<DriveResult> Done { get; } = [];
        public List<string> Said { get; } = [];
        public Action<int> Before { get; init; } = _ => { };

        public DriveOrder? Next()
        {
            _isBusy.Should().BeFalse("one order is done before the next");
            if (_at == asked.Length)
                return null;
            Before(_at);
            _isBusy = true;
            string steps = asked[_at++];
            return new DriveOrder(steps.Length == 0 ? [] : DriveScript.Parse(steps), TimeSpan.FromSeconds(20), new Listed(Said), left, result =>
            {
                Done.Add(result);
                _isBusy = false;
            });
        }
    }

    /// <summary><b>What breaks if this fails:</b> nobody can look at a game, think, and go on in it.</summary>
    [Fact]
    public void AGameThatStaysUpTakesMoreStepsUntilItShouldQuit()
    {
        _game.OnCommand = name => name == "click" ? "bag.opened" : null;
        Orders orders = new(TestContext.Current.CancellationToken, "wait bag.opened 5; shot the bag", "place.go room=900", "wait 60", "key i; shot; shot", "");
        _orders = orders;
        DriveResult result = Drive("click 1 1");
        result.Problem.Should().BeNull();
        orders.Done.Select(each => each.Problem).Should().HaveCount(5).And.SatisfyRespectively(
            first => first.Should().BeNull("what happened before this order still counts"),
            second => second.Should().Contain("room must be from 0 to 399"),
            third => third.Should().Contain("Out of time after 20.0 s"),
            fourth => fourth.Should().BeNull(),
            fifth => fifth.Should().BeNull());
        orders.Done.Select(each => each.Pictures.Count).Should().Equal(1, 0, 0, 2, 0);
        orders.Done[0].Sheet.Should().Be(Path.Combine(Run, "sheet-1.png"));
        orders.Done[3].Sheet.Should().Be(Path.Combine(Run, "sheet-4.png"));
        result.Pictures.Should().HaveCount(3);
        _game.Asked.Should().Equal("hands click x=1 y=1 button=left", "hands shot", "hands key key=i", "hands shot", "hands shot", "app.quit");
    }

    [Fact]
    public void AGameNobodyAsksAnythingQuitsByItself()
    {
        Orders orders = new(TestContext.Current.CancellationToken, "key i");
        _orders = orders;
        Drive("").Problem.Should().BeNull();
        orders.Done.Should().ContainSingle();
        _said.Should().Contain(each => each.Contains("for 2 minutes", StringComparison.Ordinal));
        _game.Asked.Should().Equal("hands key key=i", "app.quit");
    }

    [Fact]
    public void AGameThatClosesWhileItIsUpIsAProblem()
    {
        _orders = new Orders(TestContext.Current.CancellationToken, "key i", "key j") { Before = at => { if (at == 1) _game.Crash(); } };
        Drive("").Problem.Should().Contain("closed by itself (exit 3)");
    }

    /// <summary><b>What breaks if this fails:</b> no run can prove the game's own Quit button.</summary>
    [Fact]
    public void AGameMayQuitByItsLastStep()
    {
        _game.OnCommand = _ => { _game.Crash(exit: 0); return null; };
        Drive("click \"Quit\"").Problem.Should().BeNull();
        _said.Should().Contain(each => each.EndsWith("click \"Quit\": the game quit", StringComparison.Ordinal));
        Drive("click \"Quit\"; key i").Problem.Should().Contain("closed by itself (exit 0)");
        _game.OnCommand = _ => { _game.Crash(); return null; };
        Drive("click \"Quit\"").Problem.Should().Contain("closed by itself (exit 3)");
    }

    [Fact]
    public void AGameDoesntStayUpWhenItsFirstStepsFail()
    {
        Orders orders = new(TestContext.Current.CancellationToken, "key i");
        _orders = orders;
        Drive("wait never.comes 2").Problem.Should().Contain("didn't happen");
        orders.Done.Should().BeEmpty();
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
        Drive("click 1 1; place.go room=two").Problem.Should().Contain("room must be a whole number");
        _game.Asked.Clear();
        _game.Asked.Add("app.quit");
        Drive("click 1 1; place.go room=900").Problem.Should().Contain("room must be from 0 to 399");
        _game.Asked.Should().Equal(["app.quit", "app.quit"], "nothing was done, and the game was still asked to quit");
    }

    [Fact]
    public void AFailureStillLeavesTheSheetOfHowFarItGot()
    {
        _game.OnCommand = name =>
        {
            _game.Refusals = name == "shot" ? 1 : 0;
            return null;
        };
        DriveResult result = Drive("shot; click 1 1; shot after");
        result.Problem.Should().Be("\"click 1 1\": not now.");
        result.Pictures.Should().ContainSingle();
        result.Sheet.Should().NotBeNull();
        _game.Asked.Should().EndWith(["hands click x=1 y=1 button=left", "app.quit"]);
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

    /// <summary><b>What breaks if this fails:</b> a Unity game shows a window, or saves over somebody's own game.</summary>
    [Fact]
    public void AGameIsStartedOnAHiddenDesktopWithItsOwnSaves()
    {
        ProcessSpec spec = UnityRules.Driven(Game, new DrivePlan(DriveScript.Parse("wait 1")) { Width = 1280, Height = 720, Extra = ["-world={run}/w"] }, Run);
        spec.IsUnseen.Should().BeTrue();
        spec.EndsWithNetWatchr.Should().BeTrue();
        spec.Arguments.Should().ContainInConsecutiveOrder("-netwatchrRun", Run, "-saveFolder", Path.Combine(Run, "saves"));
        spec.Arguments.Should().ContainInConsecutiveOrder("-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720");
        spec.Arguments.Should().EndWith("-world=" + Run.Replace('\\', '/') + "/w").And.NotContain(["-batchmode", "-nographics"]);
    }

    /// <summary><b>What breaks if this fails:</b> an Unreal game shows a window, is heard, or uses the mouse of whoever works at this computer.</summary>
    [Fact]
    public void AnUnrealGameIsStartedWithoutAWindowWithItsOwnSaves()
    {
        GameProject raid = Game with { Engine = GameEngine.Unreal, ProjectName = "Raid", EngineFolder = "U" };
        DrivePlan plan = new(DriveScript.Parse("wait 1")) { Width = 1280, Height = 720, Extra = ["-world={run}/w"] };
        ProcessSpec spec = UnrealRules.Driven(raid, plan, Run);
        spec.IsUnseen.Should().BeTrue();
        spec.EndsWithNetWatchr.Should().BeTrue();
        spec.Arguments.Should().StartWith([raid.ProjectFile, "-game"]).And.EndWith("-world=" + Run.Replace('\\', '/') + "/w");
        spec.Arguments.Should().Contain(["-RenderOffScreen", "-nosound", "-ResX=1280", "-ResY=720", "-netwatchrRun=" + Run, "-saveFolder=" + Path.Combine(Run, "saves"), "-UserDir=" + Path.Combine(Run, "user")]);
        spec.Arguments.Should().NotContain("-nullrhi", "then there would be no pictures");

        string program = UnrealRules.PackagedPrograms(raid)[0];
        program.Should().EndWith(Path.Combine("WindowsClient", "Raid", "Binaries", "Win64", "RaidClient.exe"));
        ProcessSpec packaged = UnrealRules.Driven(raid, plan with { Packaged = program }, Run);
        packaged.Executable.Should().Be(program);
        packaged.Arguments.Should().Contain("-RenderOffScreen").And.NotContain([raid.ProjectFile, "-game"]);
    }

    [Fact]
    public void TheKitIsAskedForWhatAPlayerDoes()
    {
        DriveResult result = Drive("see \"Play\"; click \"Play\"; key w 500; shot in the field; place.go room=2");
        result.Problem.Should().BeNull();
        _game.Asked.Should().Equal("hands see words=Play ms=20000", "hands click words=Play button=left", "hands key key=w ms=500", "hands shot", "place.go room=2", "app.quit");
        result.Pictures.Should().ContainSingle();
    }

    /// <summary><b>What breaks if this fails:</b> a run plays in the saves of whoever uses this computer.</summary>
    [Fact]
    public void AGameThatSavesAnywhereElseIsntPlayed()
    {
        _game.Kit = (Path.Combine("C", "own saves"), "click");
        Drive("click \"New game\"").Problem.Should().Contain("own saves").And.Contain("Nothing was done in it");
        _game.Asked.Should().Equal("app.quit");
    }

    [Fact]
    public void WhatTheKitRefusesEndsTheRunAtOnceAndWhatItLacksIsSaidFirst()
    {
        _game.Refusals = 1;
        Drive("click \"Play\"").Problem.Should().Be("\"click \"Play\"\": not now.", "the kit has waited by itself already");
        _game.Asked.Clear();
        Drive("click \"Play\"; stick left 0 100 500").Problem.Should().Contain("the kit in this game (0.1.0) can't do that");
        _game.Asked.Should().Equal("app.quit");
    }

    [Fact]
    public void AGameThatNeverStartsItsKitIsntPlayed()
    {
        _game.Kit = null;
        Drive("place.go room=2").Problem.Should().Contain("doesn't start it");
        _game.Asked.Should().Equal("app.quit");
    }

    /// <summary><b>What breaks if this fails:</b> a game is played by clicks that no mouse made, or the refusal leaves somebody guessing.</summary>
    [Fact]
    public void OnlyAGameWithTheKitCanBeDriven()
    {
        DriveRules.Problem(Game).Should().BeNull();
        DriveRules.Problem(Game with { HasKit = false }).Should().Contain("kit install");
        DriveRules.Problem(Game with { Engine = GameEngine.Unreal }).Should().BeNull();
        DriveRules.Problem(Game with { Engine = GameEngine.Unreal, HasKit = false }).Should().Contain("kit install");
        DriveRules.Problem(Game with { Engine = GameEngine.Unreal }, isRelease: true).Should().StartWith("An Unreal release can't be driven");
        DriveRules.Problem(Game with { Engine = GameEngine.Godot, HasKit = false }).Should()
            .Be("NetWatchr can't drive Godot games yet: its kit, which has the hands, is only for Unity and Unreal so far.");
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

    private static readonly GameProject Raid = Game with { Engine = GameEngine.Unreal, ProjectName = "Raid", EngineFolder = "U", Networked = true };

    private DriveResult DriveTwo(string steps, Action<int>? eachTick = null)
    {
        _project = Raid;
        _players = 2;
        return Drive(steps, eachTick);
    }

    /// <summary><b>What breaks if this fails:</b> the second player never plays, or both clicks land in one game.</summary>
    [Fact]
    public void TwoPlayersPlayOnAServerEachWithTheirOwnSteps()
    {
        DriveResult result = DriveTwo("player1 click \"Play\"; player2 key w 500; all shot both; server place.go room=2; wait 1");
        result.Problem.Should().BeNull();
        _game.Started.Select(each => each.Label).Should().Equal("server", "player1", "player2");
        _game.Asked.Take(5).Should().Equal("player1: hands click words=Play button=left", "player2: hands key key=w ms=500", "player1: hands shot", "player2: hands shot", "server: place.go room=2");
        _game.Asked[^1].Should().Be("server: app.quit", "no player sees the server go");
        _game.Asked.Count(each => each.EndsWith("app.quit", StringComparison.Ordinal)).Should().Be(3);
        result.Pictures.Select(each => each.Label.Split("  (")[0]).Should().Equal("1  player1  both", "2  player2  both");
    }

    /// <summary><b>What breaks if this fails:</b> a run with a server plays in the project's own world.</summary>
    [Fact]
    public void PlayersAndTheirServerKeepWhatTheySaveInTheRunsFolder()
    {
        DriveTwo("wait 1").Problem.Should().BeNull();
        _game.Folders.Should().Contain([Path.Combine(Run, "server", "saves"), Path.Combine(Run, "server", "user")]);
        ProcessSpec server = _game.Started[0];
        server.Arguments.Should().Contain(["-i", "-saveFolder=/session/server/saves", "type=bind,source=" + Run + ",target=/session"]);
        server.Arguments.Should().NotContain(each => each.Contains(UnrealRules.SavedFolder(Raid) + ",", StringComparison.Ordinal));
        server.EndsWithNetWatchr.Should().BeTrue();
        server.Container.Should().NotStartWith(LaunchRules.ServerContainers(Raid), "a game somebody wants to play would be refused because of it");
        _game.Started[2].Arguments.Should().StartWith([Raid.ProjectFile, "127.0.0.1:7001", "-game"]).And.Contain(["-saveFolder=" + Path.Combine(Run, "player2", "saves"), "-netwatchrRun=" + Path.Combine(Run, "player2")]);

        _game.Started.Clear();
        _game.Asked.Clear();
        _game.KeepsServerSaves = false;
        DriveTwo("wait 1").Problem.Should().Contain("/user/Saved").And.Contain("Nothing was done in it");
        _game.Started.Should().ContainSingle("no player joins such a server");
    }

    [Theory]
    [InlineData("click \"Play\"", "say who does it")]
    [InlineData("player3 click \"Play\"", "there are 2 players in this run")]
    public void AStepThatFitsNoPlayerIsSaidBeforeAnythingStarts(string steps, string why)
    {
        DriveTwo(steps).Problem.Should().Contain(why);
        _game.Started.Should().BeEmpty();
    }

    [Fact]
    public void WhicheverProcessClosesIsNamed()
    {
        DriveTwo("wait 20", tick => { if (tick == 100) _game.End("player2", 3); }).Problem.Should().Be("player2 closed by itself (exit 3).");
        DriveTwo("wait 20", tick => { if (tick == 100) _game.End("server", 9); }).Problem.Should().Be("The server closed by itself (exit 9).");
    }

    [Fact]
    public void BothPlayersMayQuitByTheLastStep()
    {
        _game.OnCommand = name => { if (name == "click") { foreach (string each in new[] { "player1", "player2" }) { if (_game.Runs(each)) _game.End(each, 0); } } return null; };
        DriveTwo("all click \"Quit\"").Problem.Should().BeNull();
        _said.Should().Contain(each => each.EndsWith("player1 and player2 quit", StringComparison.Ordinal));
    }

    [Fact]
    public void AnArgumentCanBeForOnePlayer()
    {
        DrivePlan plan = new([]) { Extra = ["-calm", "player2:-class=mage"] };
        DriveRules.ExtraFor(plan, 1, Run).Should().Equal("-calm");
        DriveRules.ExtraFor(plan, 2, Run).Should().Equal("-calm", "-class=mage");
    }

    [Fact]
    public void OnlyAnUnrealGameWithAServerCanHavePlayersOnOne()
    {
        DriveRules.Problem(Raid, players: 2).Should().BeNull();
        DriveRules.Problem(Raid with { Networked = false }, players: 2).Should().Contain("has no server");
        DriveRules.Problem(Game with { Networked = true }, players: 2).Should().Contain("only in Unreal games so far");
        DriveRules.Problem(Game with { Networked = true }, isRelease: true, players: 2).Should().Contain("development build");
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

        private const string Commands = """[{"name":"app.quit","args":[]},{"name":"place.go","args":[{"name":"room","min":0,"max":399}]}]""";

        private readonly Dictionary<int, Connection> _running = [];
        private readonly Queue<string> _early = [];
        private readonly List<string> _pictures = [];
        private readonly Dictionary<int, Player> _processes = [];
        private Player? _player;
        private int _last = 100;

        /// <summary>What was started, in order, and the folders made for it.</summary>
        public List<ProcessSpec> Started { get; } = [];
        public List<string> Folders { get; } = [];
        public bool KeepsServerSaves { get; set; } = true;
        public List<string> Asked { get; } = [];
        public string? Sheet { get; private set; }
        public bool Killed => _player!.Killed;
        public int Refusals { get; set; }

        /// <summary>Where a game with the kit says it saves, and the steps its kit knows.</summary>
        public (string SavesTo, string Can)? Kit { get; set; } = (Path.Combine(Run, "saves"), "click,see,key,shot");
        public bool ServerQuits { get; set; } = true;

        /// <summary>Called with each command that isn't a quit; what it returns is logged as an event.</summary>
        public Func<string, string?> OnCommand { get; set; } = _ => null;

        public void Event(string name) => _early.Enqueue("""{"type":"event","t":1,"name":"NAME","fields":{}}""".Replace("NAME", name, StringComparison.Ordinal));

        public void StartServer() => Register(Server, "server", "server");

        public void Crash(int exit = 3) => End(_player!.Id, exit);

        public bool Runs(string label) => _processes.Values.Any(each => each.Label == label && !each.HasExited);

        /// <summary>Ends one of the processes that were started, by its label.</summary>
        public void End(string label, int exit) => End(_processes.First(each => each.Value.Label == label).Key, exit);

        private void End(int id, int exit)
        {
            _processes[id].Exit = exit;
            _processes[id].HasExited = true;
            _running[id].IsOpen = false;
            _running.Remove(id);
        }

        private void Register(int id, string role, string label, string? savesTo = null)
        {
            Connection connection = new(line => Answer(id, line));
            connection.Lines.Enqueue("""{"type":"hello","t":0,"protocol":1,"product":"Example Farm","version":"0.0.1","role":"ROLE","label":"LABEL","pid":1,"startedUtc":"2027-01-01T05:00:00Z","logs":"l","commands":"""
                .Replace("ROLE", role, StringComparison.Ordinal).Replace("LABEL", label, StringComparison.Ordinal) + Commands
                + (Kit is { } kit ? ",\"kit\":" + JsonSerializer.Serialize(new { version = "0.1.0", savesTo = savesTo ?? kit.SavesTo, can = kit.Can.Split(',') }) : "") + "}");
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
            Asked.Add((id == Server ? "server: " : _processes.ContainsKey(Server) ? _processes[id].Label + ": " : "") + (isHands ? "hands " : "") + name + values);
            if (name == "app.quit")
            {
                if (id == Server && !ServerQuits)
                    return;
                _running[id].IsOpen = false;
                _running.Remove(id);
                if (_processes.TryGetValue(id, out Player? ended))
                    ended.HasExited = true;
                return;
            }
            bool ran = Refusals == 0;
            if (!ran)
                Refusals--;
            else if (name == "shot")
                _pictures.Add("shot-" + (_pictures.Count + 1) + ".png");
            if (OnCommand(name) is { } logged)
                Event(logged);
            if (!_running.TryGetValue(id, out Connection? open))
                return;
            open.Lines.Enqueue("""{"type":"result","t":1,"requestId":"ID","name":"n","ran":RAN,"message":"MESSAGE"}""".Replace("ID", document.RootElement.GetProperty("requestId").GetString(), StringComparison.Ordinal)
                .Replace("RAN", ran ? "true" : "false", StringComparison.Ordinal).Replace("MESSAGE", ran ? "ran" : "not now", StringComparison.Ordinal));
            while (_early.TryDequeue(out string? early))
                open.Lines.Enqueue(early);
        }

        public IGameProcess Start(ProcessSpec spec)
        {
            Started.Add(spec);
            bool isServer = spec.Container is not null;
            int id = isServer ? Server : ++_last;
            Player started = new(id, spec.Label);
            _processes[id] = started;
            if (!isServer)
                _player = started;
            bool isOnServer = _processes.ContainsKey(Server);
            Register(id, isServer ? "server" : "client", spec.Label, isServer ? KeepsServerSaves ? UnrealRules.DrivenServerSaves : "/user/Saved" : isOnServer ? Path.Combine(Run, spec.Label, "saves") : null);
            return started;
        }

        public void WriteText(string path, string text) => throw new InvalidOperationException();
        public int FreeUdpPort() => 7001;
        public int FreeTcpPort() => 7002;
        public string? DockerProblem() => null;
        public void KillContainer(string container) => throw new InvalidOperationException();
        public bool FileExists(string path) => true;
        public void EnsureFolder(string path) => Folders.Add(path);

        public WindowRect ClientArea(WindowRect outer) => throw new InvalidOperationException();
        public Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken) => throw new InvalidOperationException("There's no window.");

        public IReadOnlyList<SessionRegistration> Scan() => _running.Keys.Select(id => new SessionRegistration(1, id, 9000 + id, "Example Farm", "0.0.1",
            id == Server ? "server" : "client", id == Server ? "server" : _processes[id].Label, "l")).ToList();
        public bool IsRegistered(SessionRegistration registered) => _running.ContainsKey(registered.ProcessId);
        public bool IsAlive(int processId) => _running.ContainsKey(processId);
        public ITelemetryConnection? Connect(int port) => _running.GetValueOrDefault(port - 9000);

        public IReadOnlyList<string> Finished(string folder)
        {
            folder.Should().BeOneOf([Path.Combine(Run, "shots"), .. _processes.Values.Select(each => Path.Combine(Run, each.Label, "shots"))]);
            return _pictures.ToList();
        }

        public void WriteSheet(IReadOnlyList<DrivePicture> pictures, string path) => Sheet = path;

        private sealed class Player(int id, string label) : IGameProcess
        {
            public string Label { get; } = label;
            public int Id { get; } = id;
            public bool HasExited { get; set; }
            public int Exit { get; set; } = 3;
            public int? ExitCode => HasExited ? Exit : null;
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

/// <summary><b>What breaks if these fail:</b> a place asked for by its name is another place, or a typo says nothing that helps.</summary>
public sealed class OptionNameTests
{
    private static readonly CommandInfo Go = new("go", "Goes", Arguments: [new ArgumentInfo("place", "Place", 5, 8, 5, Options: ["weald", "The Old Mill", "mill", "Mill"]), new ArgumentInfo("speed", "Speed", 0, 9, 1)]);

    [Theory]
    [InlineData("weald", 5)]
    [InlineData("the old mill", 6)]
    [InlineData("Mill", 8)]
    [InlineData("7", 7)]
    public void AnOptionsNameStandsForItsNumber(string text, int number)
    {
        Go.Read(new Dictionary<string, string> { ["place"] = text, ["speed"] = "3" }, out IReadOnlyDictionary<string, int> values).Should().BeNull();
        values.Should().Equal(new Dictionary<string, int> { ["place"] = number, ["speed"] = 3 });
    }

    [Theory]
    [InlineData("place", "ill", "there is no place \"ill\"; there are The Old Mill, mill, Mill")]
    [InlineData("place", "xyz", "there is no place \"xyz\"; there are weald, The Old Mill, mill, Mill")]
    [InlineData("place", "9", "place must be from 5 to 8")]
    [InlineData("speed", "fast", "speed must be a whole number")]
    [InlineData("where", "1", "go has no argument where")]
    public void WhatCantBeSentSaysWhatCan(string name, string text, string why) =>
        Go.Read(new Dictionary<string, string> { [name] = text }, out _).Should().Be(why);

    [Fact]
    public void ANameOfSeveralWordsStandsInQuotes() =>
        DriveScript.Parse("go place=\"The Old Mill\" speed=2")[0].Should().BeEquivalentTo(new { Values = new Dictionary<string, string> { ["place"] = "The Old Mill", ["speed"] = "2" } });
}
