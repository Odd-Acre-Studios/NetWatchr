using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Core.Tests;

/// <summary>An Unreal game read, built, launched and shown, beside the Unity ones (0.19.0).</summary>
public sealed class UnrealGameTests
{
    private const string Settings = "[/Script/Other]\nProjectName=Not this\n[/Script/EngineSettings.GeneralProjectSettings]\r\nProjectName=Example Raid\r\nCompanyName=Odd Acre Studios\nProjectVersion=0.0.1\n";

    private static readonly GameProject Game = new("G", "Example Raid", "Odd Acre Studios", "0.0.1", "5.9", Networked: true)
    {
        Engine = GameEngine.Unreal, EngineFolder = "UE", ProjectName = "ExampleRaid", PlaytestsFolder = "P",
    };

    private static readonly string Project = Path.Combine("G", "ExampleRaid.uproject");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 5, 0, 0, TimeSpan.Zero));

    [Fact]
    public void AProjectIsReadFromItsOwnFiles()
    {
        (GameProject? game, string? problem) = UnrealProjectReader.Read("G", "ExampleRaid", """{"EngineAssociation":"5.9"}""", Settings, hasServer: true, "{}", version => "E" + version);
        problem.Should().BeNull();
        game.Should().BeEquivalentTo(new { Product = "Example Raid", Version = "0.0.1", EngineVersion = "5.9", Networked = true, Engine = GameEngine.Unreal, EngineFolder = "E5.9" });
        game!.Executable.Should().Be(Path.Combine("E5.9", "Engine", "Binaries", "Win64", "UnrealEditor.exe"));
        game.BuildOutput.Should().StartWith(Path.Combine("G", "Binaries", "Win64"), "the engine being there doesn't make the game built");
    }

    [Theory]
    [InlineData("nonsense", "{}", "can't be read")]
    [InlineData("{}", "{}", "names no engine version")]
    [InlineData("""{"EngineAssociation":"5.9"}""", """{"checks":["nonsense"]}""", "unknown check rule")]
    public void AProjectThatCantBeReadSaysWhy(string project, string manifest, string why) =>
        UnrealProjectReader.Read("G", "X", project, null, false, manifest, _ => null).Problem.Should().Contain(why);

    [Fact]
    public void SinglePlayerRunsTheEngineOnTheProjectInItsSessionsFolder()
    {
        string log = Path.Combine("S S", "player.log");
        PlayRules.Arguments(Game, new PlayPlan { Seed = 7 }, null, "S S").Where(argument => !argument.StartsWith("-ini:", StringComparison.Ordinal)).Should().Equal(
            Project, "-game", "-nosplash", "-DisablePython", "-Multiprocess", "-MultiprocessSaveConfig", "-abslog=" + log, "-session=S S", "-telemetryLogs=S S", "-windowed", "-ResX=1600", "-ResY=900", "-seed=7");
        PlayRules.Arguments(Game, new PlayPlan { Headless = true }, "h.log", "S").Should().Contain("-nullrhi").And.Contain("-abslog=h.log").And.NotContain("-session=S");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> the session's Output is empty, or fills with the engine's thousands of lines.
    /// </summary>
    [Theory]
    [InlineData("[2026.12.24-05.00.00:123][ 42]LogSARaid: Display: [play] 12.3 raid.ready map=Roadside", "12.3 raid.ready map=Roadside", false)]
    [InlineData("[2026.12.24-05.00.00:123][  0]LogNet: Error: lost", "LogNet: lost", true)]
    [InlineData("LogInit: Fatal: no memory", "LogInit: no memory", true)]
    [InlineData("[2026.12.24-05.00.00:123][  0]LogNet: Warning: error in name only", null, false)]
    [InlineData("[2026.12.24-05.00.00:123][  0]LogInit: Build: Error reporting on", null, false)]
    [InlineData("", null, false)]
    public void ItsLogShowsItsEventsAndErrors(string line, string? text, bool problem) =>
        PlayRules.Shown(Game, line).Should().Be(text is null ? null : new PlayLine(text, problem));

    [Fact]
    public void TheServerRunsInAContainerAndLatencyIsSplitBothWays()
    {
        ProcessSpec server = UnrealRules.Server(Game, 7990, 9100, "S", "R");
        (server.Label, server.Container, server.Windowed, server.Executable).Should().Be(("server", "netwatchr-example-raid-server-7990", false, "docker"));
        server.Arguments.Should().ContainInOrder("127.0.0.1:7990:7990/udp", "127.0.0.1:9100:9100/tcp", "type=volume,source=netwatchr-example-raid-builds,target=/builds", LaunchRules.ServerImage,
            "ExampleRaid/Binaries/Linux/ExampleRaidServer", "-port=7990", "-telemetryContainer=netwatchr-example-raid-server-7990", "-telemetryPort=9100");
        server.Arguments.Should().Contain(argument => argument.Contains("setpriv --reuid=1000", StringComparison.Ordinal), "Unreal refuses to run as root");

        ProcessSpec client = UnrealRules.Client(Game, 2, 7990, new LaunchPlan { LatencyMs = 75, LossPercent = 3, Bots = true }, "S", new WindowRect(0, 0, 800, 450));
        client.Arguments.Should().StartWith([Project, "127.0.0.1:7990", "-game"]);
        client.Arguments.Should().Contain(["-ResX=800", "-ResY=450", "-bot", "-PktLag=37", "-PktIncomingLagMin=38", "-PktIncomingLagMax=38", "-PktLoss=3", "-PktIncomingLoss=3"]);
    }

    [Fact]
    public async Task ABuildRunsTheEnginesToolAndLeavesItsMark()
    {
        var workspace = new Workspace();
        BuildResult result = await Builder(workspace).BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        result.Succeeded.Should().BeTrue();
        workspace.Ran.Should().ContainSingle();
        workspace.Ran[0].Should().StartWith(["ExampleRaidEditor", "Win64", "Development", "-Project=" + Project]);
        workspace.Written.Should().Equal(Game.BuildOutput);
    }

    [Fact]
    public async Task AFailedBuildSaysWhyAndLeavesNoMark()
    {
        var workspace = new Workspace { ExitCode = 6, Log = "Building...\nG\\Source\\A.cpp(12): error C2065: 'x': undeclared identifier\nResult: Failed\n" };
        BuildResult result = await Builder(workspace).BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        result.Message.Should().Contain("error C2065: 'x': undeclared identifier");
        workspace.Written.Should().BeEmpty();
        (await Builder(new Workspace()).BuildAsync(Game with { EngineFolder = "" }, BuildKind.Development, null, CancellationToken.None))
            .Message.Should().StartWith("Unreal Engine 5.9 isn't installed");
    }

    /// <summary><b>What breaks if this fails:</b> a server runs on Windows (Matt, 2026-12-26: "No server should ever be Windows").</summary>
    [Fact]
    public async Task WithoutDockerNothingStarts()
    {
        var machine = new Machine { Docker = "Docker isn't running." };
        (Launcher launcher, _) = Create(machine);
        await FluentActions.Awaiting(() => launcher.StartAsync(Game, new LaunchPlan(), null, CancellationToken.None))
            .Should().ThrowAsync<LaunchRefusedException>().WithMessage("Start Docker Desktop*");
        machine.Started.Should().BeEmpty();
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> clients look for a server that's still loading its map, and give up; or a server
    /// that died leaves Start waiting.
    /// </summary>
    [Fact]
    public async Task ClientsStartOnceTheServerHasRegistered()
    {
        var machine = new Machine();
        (Launcher launcher, SessionMonitor monitor) = Create(machine);
        Task<string> start = launcher.StartAsync(Game, new LaunchPlan { Clients = 2 }, null, CancellationToken.None);
        Advance(monitor, 100);
        machine.Started.Select(s => s.Label).Should().Equal(["server"], "it hasn't registered");
        machine.Registered.Add(100);
        Advance(monitor, 20);
        machine.Started.Select(s => s.Label).Should().Equal("server", "client1", "client2");
        (await start).Should().Be(Path.Combine("P", "2026-12-24_05-00-00-net"));
    }

    [Fact]
    public async Task AServerThatStopsWhileLoadingIsSaidAndCancelingStopsOne()
    {
        var machine = new Machine();
        (Launcher launcher, SessionMonitor monitor) = Create(machine);
        Task<string> start = launcher.StartAsync(Game, new LaunchPlan(), null, CancellationToken.None);
        machine.Processes[100].HasExited = true;
        Advance(monitor, 5);
        await FluentActions.Awaiting(() => start).Should().ThrowAsync<LaunchRefusedException>().WithMessage("The server stopped before it was ready*server.log");

        using var cancel = new CancellationTokenSource();
        Task<string> second = launcher.StartAsync(Game, new LaunchPlan(), null, cancel.Token);
        await cancel.CancelAsync();
        await FluentActions.Awaiting(() => second).Should().ThrowAsync<OperationCanceledException>();
        machine.Processes[101].Killed.Should().BeTrue();
        machine.KilledContainers.Should().Equal(["netwatchr-example-raid-server-7990"], "it outlives its docker run otherwise");
        launcher.AnyRunning.Should().BeFalse();
    }

    /// <summary><b>What breaks if this fails:</b> Stop all leaves a single-player game running (Matt, 2026-12-24: no more Alt+F4).</summary>
    [Fact]
    public async Task StopAllStopsASinglePlayerGameToo()
    {
        var machine = new Machine();
        (Launcher launcher, SessionMonitor monitor) = Create(machine);
        launcher.Track(machine.Start(UnrealRules.Client(Game, 1, 1, new LaunchPlan(), "S", null)));
        launcher.AnyRunning.Should().BeTrue();
        Task<IReadOnlyList<(string Label, StopOutcome Outcome)>> stop = launcher.StopAllAsync(CancellationToken.None);
        Advance(monitor, 200);
        (await stop).Should().Equal(("player", StopOutcome.Killed));
        machine.Processes[100].Killed.Should().BeTrue("it never answered");
        launcher.AnyRunning.Should().BeFalse();
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> single player leaves its server running after the game, and the next one can't open
    /// the world; or restarting the game from the Sessions page takes the server away.
    /// </summary>
    [Fact]
    public async Task SinglePlayerOnAServerIsTheServerAndOneClientAndEndsWithTheGame()
    {
        var machine = new Machine();
        (Launcher launcher, SessionMonitor monitor) = Create(machine);
        string? session = null;
        Task play = launcher.PlayAsync(Game, new LaunchPlan { Clients = 4 }, folder => session = folder, CancellationToken.None);
        machine.Registered.Add(100);
        Advance(monitor, 20);
        machine.Started.Select(s => s.Label).Should().Equal("server", "client1");
        machine.Started[1].Arguments.Should().Contain(["127.0.0.1:7990", "-ResX=1600", "-ResY=900"]);
        session.Should().Be(Path.Combine("P", "2026-12-24_05-00-00-net"));

        Task<LaunchedProcess?> restart = launcher.RestartAsync(101, CancellationToken.None);
        Advance(monitor, 200);
        (await restart)!.ProcessId.Should().Be(102);
        (machine.Processes[100].HasExited, play.IsCompleted).Should().Be((false, false), "the game is back");

        machine.Processes[102].HasExited = true;
        Advance(monitor, 200);
        await play;
        machine.Processes[100].HasExited.Should().BeTrue("nobody is playing");
        launcher.AnyRunning.Should().BeFalse();
    }

    /// <summary><b>What breaks if this fails:</b> two servers save the same world.</summary>
    [Fact]
    public async Task SinglePlayerIsRefusedWhileAServerOfTheGameRuns()
    {
        var machine = new Machine { Running = ["netwatchr-example-raid-server-7001"] };
        (Launcher launcher, _) = Create(machine);
        await FluentActions.Awaiting(() => launcher.PlayAsync(Game, new LaunchPlan(), null, CancellationToken.None))
            .Should().ThrowAsync<LaunchRefusedException>().WithMessage("*already running*docker stop netwatchr-example-raid-server-7001");
        machine.Started.Should().BeEmpty();
    }

    /// <summary><b>What breaks if this fails:</b> a compiler that broke fails a build that would have worked, or is run forever.</summary>
    [Theory]
    [InlineData(6, false, 1, "G\\Source\\A.cpp(3): fatal error C1001: Internal compiler error.")]
    [InlineData(-1073741819, false, 1, "")]
    [InlineData(6, false, 16, "")]
    [InlineData(1, true, 1, "")]
    public async Task ACompilerThatBrokeGetsOneMoreTry(int exitCode, bool timedOut, int gigabytes, string said)
    {
        var broke = new CompileRun(exitCode, timedOut, gigabytes * 1024L * 1024 * 1024);
        var once = new Workspace { Compiles = new([broke]), Log = said };
        BuildResult worked = await Builder(once).BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        worked.Succeeded.Should().BeTrue(worked.Message);
        worked.Runs.Should().Be(2);

        var always = new Workspace { Compiles = new([broke, broke, broke]), Log = said };
        BuildResult failed = await Builder(always).BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        failed.Succeeded.Should().BeFalse();
        failed.Message.Should().Contain("The compiler").And.Contain("tried twice");
        always.Ran.Should().HaveCount(2);
        always.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AMistakeInTheCodeIsNotTriedAgain()
    {
        var workspace = new Workspace { ExitCode = 6, Log = "G\\Source\\A.cpp(12): error C2065: 'x': undeclared identifier\n" };
        (await Builder(workspace).BuildAsync(Game, BuildKind.Development, null, CancellationToken.None)).Runs.Should().Be(1);
        workspace.Ran.Should().ContainSingle();
    }

    private GameBuilder Builder(Workspace workspace) => new(workspace, _time, Log());

    private static DiagLog Log() => new(new NullSink(), new LogRedactor());

    private (Launcher Launcher, SessionMonitor Monitor) Create(Machine machine)
    {
        var monitor = new SessionMonitor(machine, machine, null, _time, Log());
        return (new Launcher(machine, machine, monitor, _time, Log(), new ContainerRegistry(), "registrations"), monitor);
    }

    private void Advance(SessionMonitor monitor, int tenths)
    {
        for (int i = 0; i < tenths; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            monitor.Pump();
        }
    }

    private sealed class NullSink : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }

    private sealed class Workspace : IBuildWorkspace
    {
        public int ExitCode { get; init; }
        public string Log { get; init; } = "";
        public List<IReadOnlyList<string>> Ran { get; } = [];
        public List<string> Written { get; } = [];
        public string? EditorPath(string unityVersion) => throw new InvalidOperationException("Unity's editor isn't needed.");

        public Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unity's editor isn't needed.");


        /// <summary>How each compile ends, in order; once they're used up, <see cref="ExitCode"/>.</summary>
        public Queue<CompileRun> Compiles { get; init; } = [];

        public Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
        {
            Ran.Add(arguments);
            return Task.FromResult(Compiles.TryDequeue(out CompileRun? run) ? run : new CompileRun(ExitCode, false, 0));
        }

        public Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A build has no program that is read.");

        public bool IsBuildServer => false;

        public string? EnvironmentVariable(string name) => null;

        public IReadOnlyList<string> Files(string folder, string pattern) => [];

        public bool MoveFolder(string from, string to) => false;

        public long? MirrorFolder(string from, string to, IReadOnlyList<string> leave) => null;

        public (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths) => null;

        public bool DeleteFile(string path) => true;

        public bool IsInUse(string path) => false;

        public bool FolderExists(string path) => false;

        public string? ReadText(string path) => Log;
        public byte[]? ReadBytes(string path) => null;
        public void WriteBytes(string path, byte[] bytes) => Written.Add(path);
        public void DeleteFolder(string path) => throw new InvalidOperationException();
        public void CopyFile(string from, string to) => throw new InvalidOperationException();
        public bool FileExists(string path) => true;
    }

    private sealed class Process(int id) : IGameProcess
    {
        public int Id { get; } = id;
        public bool HasExited { get; set; }
        public int? ExitCode => null;
        public bool Killed { get; private set; }
        public void Kill() => HasExited = Killed = true;
        public void Dispose()
        {
        }
    }

    /// <summary>A machine whose start, and register when the test says.</summary>
    private sealed class Machine : IProcessHost, IWindowArranger, ISessionDirectory, ITelemetryConnector
    {
        public List<ProcessSpec> Started { get; } = [];
        public Dictionary<int, Process> Processes { get; } = [];
        public HashSet<int> Registered { get; } = [];
        public string? Docker { get; init; }
        public List<string> KilledContainers { get; } = [];
        public IReadOnlyList<string> Running { get; init; } = [];
        public IReadOnlyList<string> RunningContainers(string prefix) => Running.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        public IGameProcess Start(ProcessSpec spec)
        {
            Started.Add(spec);
            return Processes[99 + Started.Count] = new Process(99 + Started.Count);
        }

        public void WriteText(string path, string text) => throw new InvalidOperationException("Unity's emulation file isn't needed.");
        public int FreeUdpPort() => 7990;
        public int FreeTcpPort() => 9100;
        public string? DockerProblem() => Docker;
        public void KillContainer(string container) => KilledContainers.Add(container);
        public bool FileExists(string path) => true;
        public void EnsureFolder(string path)
        {
        }

        public WindowRect ClientArea(WindowRect outer) => outer;
        public Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken) => Task.FromResult(true);
        public IReadOnlyList<SessionRegistration> Scan() => Registered.Select(id => new SessionRegistration(1, id, 9000 + id, Game.Product, "0.0.1", "server", "server", "l")).ToList();
        public bool IsRegistered(SessionRegistration registered) => Registered.Contains(registered.ProcessId);
        public bool IsAlive(int processId) => !Processes[processId].HasExited;
        public ITelemetryConnection? Connect(int port) => null;
    }
}
