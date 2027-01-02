using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Core.Tests;

public sealed class GameProjectReaderTests
{
    private const string Settings = "PlayerSettings:\n  companyName: Odd Acre Studios\r\n  productName: Example Game\n  bundleVersion: 0.1.0\n";

    [Fact]
    public void AProjectIsReadFromItsOwnFiles()
    {
        (GameProject? game, string? problem) = GameProjectReader.Read("E:/games/netcore", "m_EditorVersion: 6000.7.0f1\nm_EditorVersionWithRevision: x",
            Settings, """{"dependencies":{"com.unity.netcode":"7.2.0"}}""");
        problem.Should().BeNull();
        game.Should().Be(new GameProject("E:/games/netcore", "Example Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", Networked: true));
        game!.Executable.Should().Be(Path.Combine("E:/games/netcore", "Build", "Win64", "Example Game.exe"));
    }

    [Fact]
    public void AGameWithoutNetcodeIsNotNetworked() =>
        GameProjectReader.Read("f", "m_EditorVersion: 6000.7.0f1", Settings, """{"dependencies":{}}""").Game!.Networked.Should().BeFalse();

    [Fact]
    public void AGamesOwnToolingNamespaceIsReadFromItsAssemblies()
    {
        GameProject game = GameProjectReader.Read("f", "m_EditorVersion: 6000.7.0f1", Settings, """{"dependencies":{}}""",
            ["OddAcre.FireflyRow.Contracts", "OddAcre.FireflyRow.Tooling.Telemetry", "OddAcre.FireflyRow.Tooling.Telemetry.Tests"]).Game!;
        game.Tooling.Should().Be("OddAcre.FireflyRow.Tooling");
        game.BuildScript.Should().Be("OddAcre.FireflyRow.Tooling.Editor.BuildScript");
        game.TelemetryAssembly.Should().Be("OddAcre.FireflyRow.Tooling.Telemetry");
    }

    [Fact]
    public void WithoutOneTelemetryAssemblyTheTemplatesNamesAreUsed()
    {
        GameProjectReader.ToolingOf([]).Should().Be("OddAcre.Template.Tooling");
        GameProjectReader.ToolingOf(["A.Telemetry", "B.Telemetry"]).Should().Be("OddAcre.Template.Tooling");
        GameProjectReader.ToolingOf(["OddAcre.Template.Tooling.Telemetry"]).Should().Be("OddAcre.Template.Tooling");
    }

    [Fact]
    public void TheBuildRunsTheGamesOwnBuildScript() =>
        GameBuilder.Arguments(new GameProject("G", "Firefly Row", "Odd Acre Studios", "0.0.1", "6000.7.0f1", true, "OddAcre.FireflyRow.Tooling"),
            BuildKind.Development, "b.log", burst: true).Should().Contain("OddAcre.FireflyRow.Tooling.Editor.BuildScript.PerformDevelopmentBuild");

    [Fact]
    public void AFolderThatIsntAUnityProjectSaysSo() =>
        GameProjectReader.Read("f", null, null, null).Problem.Should().StartWith("not a Unity project");
}

public sealed class GameBuilderTests
{
    private static readonly GameProject Game = new("G", "Example Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", true) { PlaytestsFolder = "P" };
    private readonly FakeWorkspace _workspace = new();
    private readonly List<string> _log = [];

    private GameBuilder Builder() => new(_workspace, new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 5, 0, 0, TimeSpan.Zero)),
        new DiagLog(new ListSink(_log), new LogRedactor()));

    private string Telemetry => Path.Combine(Game.BuildFolder, "Example Game_Data", "Managed", "OddAcre.Template.Tooling.Telemetry.dll");

    [Fact]
    public async Task ADevelopmentBuildRunsTheBuildScriptAndChecksTelemetryIsIn()
    {
        _workspace.Runs.Enqueue((0, "Successfully resolved entitlement details\nBuild succeeded: Build/Win64\\Example Game.exe (176 MB)\n"));
        _workspace.Files.Add(Telemetry);
        BuildResult result = await Builder().BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);

        result.Should().BeEquivalentTo(new { Succeeded = true, Runs = 1, Message = "Build succeeded: Build/Win64\\Example Game.exe (176 MB)" });
        _workspace.Arguments.Single().Should().ContainInOrder("-projectPath", "G", "-executeMethod", "OddAcre.Template.Tooling.Editor.BuildScript.PerformDevelopmentBuild");
        _workspace.Editors.Single().Should().Be("6000.7.0f1");
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> an editor that builds and then never exits holds Start for as long as it hangs
    /// (2026-12-16: ten minutes, until Matt canceled), instead of a minute and a word about it.
    /// </summary>
    [Fact]
    public async Task AnEditorThatBuiltButWontExitIsStoppedAfterTheGraceAndTheBuildStands()
    {
        string settings = Path.Combine("G", "ProjectSettings", "ProjectSettings.asset");
        _workspace.Bytes[settings] = [1, 2, 3];
        _workspace.Runs.Enqueue((0, "Successfully resolved entitlement details\nBuild succeeded: Build/LinuxServer (196 MB)\n"));
        _workspace.Hangs = true;
        _workspace.OnRun = () => _workspace.Bytes[settings] = [9];
        _workspace.Files.Add(Telemetry);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 5, 0, 0, TimeSpan.Zero));
        var said = new List<string>();
        var builder = new GameBuilder(_workspace, time, new DiagLog(new ListSink(_log), new LogRedactor()));

        Task<BuildResult> building = builder.BuildAsync(Game, BuildKind.Development, new SyncProgress(said), CancellationToken.None);
        for (int step = 0; step < 40 && !building.IsCompleted; step++)
        {
            time.Advance(UnityRunner.LogCheckEvery);
            await Task.Yield();
        }

        building.IsCompleted.Should().BeTrue("past the grace the editor is stopped");
        BuildResult result = await building;
        result.Succeeded.Should().BeTrue("it had built");
        _workspace.Stopped.Should().BeTrue("the editor was stopped, not left running");
        said.Should().Contain(line => line.Contains("didn't exit within 60 s", StringComparison.Ordinal));
        _workspace.Bytes[settings].Should().Equal(1, 2, 3);
        _log.Should().Contain(line => line.Contains("didn't exit within 60 s", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReleaseBuildWithTelemetryInItFails()
    {
        _workspace.Runs.Enqueue((0, "Build succeeded: x\n"));
        _workspace.Files.Add(Telemetry);
        BuildResult result = await Builder().BuildAsync(Game, BuildKind.Release, null, CancellationToken.None);
        result.Succeeded.Should().BeFalse();
        result.Message.Should().Contain("release build contains NetWatchr's telemetry");
    }

    [Fact]
    public async Task ABurstCrashRunsAgainAfterClearingItsCacheAndPuttingSettingsBack()
    {
        string settings = Path.Combine("G", "ProjectSettings", "ProjectSettings.asset");
        _workspace.Bytes[settings] = [1, 2, 3];
        _workspace.Runs.Enqueue((1, "Burst compiler failed running\n"));
        _workspace.Runs.Enqueue((0, "Build succeeded: x\n"));
        _workspace.Files.Add(Telemetry);
        _workspace.OnRun = () => _workspace.Bytes[settings] = [9];

        BuildResult result = await Builder().BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);

        result.Should().BeEquivalentTo(new { Succeeded = true, Runs = 2 });
        result.CrashLogs.Single().Should().Be(Path.Combine("G", "Logs", "unity-crashes", "2026-12-13_05-00-00Z-build-Win64-Mono.log"));
        _workspace.Deleted.Should().Equal(Path.Combine("G", "Library", "BurstCache"));
        _workspace.Bytes[settings].Should().Equal([1, 2, 3], "nobody changed it but Unity, in the crashed run and in the one that worked");
        _workspace.Restored.Should().Be(2);
    }

    [Fact]
    public async Task AThirdCrashInARowFailsAndAnotherFailureIsntRetried()
    {
        for (int i = 0; i < 3; i++)
            _workspace.Runs.Enqueue((1, "Unexpected error in Burst compilation\n"));
        (await Builder().BuildAsync(Game, BuildKind.Development, null, CancellationToken.None)).Should().BeEquivalentTo(new { Succeeded = false, Runs = 3 });

        _workspace.Runs.Enqueue((1, "error CS0103: nope\n"));
        BuildResult other = await Builder().BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        other.Runs.Should().Be(1);
        other.Message.Should().Contain("No Unity license was found");
    }

    /// <summary><b>What breaks if this fails:</b> an editor that eats all the memory it may have is started again to do it twice, with nothing kept to say why.</summary>
    [Fact]
    public async Task AnEditorThatReachesItsMemoryLimitIsNotRunAgainAndItsLogIsKept()
    {
        _workspace.Runs.Enqueue((1, "Successfully resolved entitlement details\nBurst compiler failed running\n"));
        _workspace.Largest = EditorLimits.ProcessMemory;
        BuildResult result = await Builder().BuildAsync(Game, BuildKind.Development, null, CancellationToken.None);
        result.Should().BeEquivalentTo(new { Succeeded = false, Runs = 1 });
        result.Message.Should().Contain("the 40 GB of memory it may have");
        _workspace.Copied.Select(each => each.To).Should().Contain(Path.Combine("G", "Logs", "memory-stops", "2026-12-13_05-00-00Z-build-Win64-Mono.log"));
        _log.Should().Contain(line => line.Contains("limit of 40 GB", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ABuildSaysTheMostMemoryUnityTook()
    {
        _workspace.Runs.Enqueue((0, "Build succeeded: x\n"));
        _workspace.Files.Add(Telemetry);
        _workspace.Largest = 5L * 512 * 1024 * 1024;
        var said = new List<string>();
        (await Builder().BuildAsync(Game, BuildKind.Development, new Said(said), CancellationToken.None)).Succeeded.Should().BeTrue();
        said.Should().Contain("Unity took 2.5 GB of memory at most.");
    }

    /// <summary><b>What breaks if this fails:</b> a game that ships with Burst is built without it, or one that doesn't keeps crashing on it.</summary>
    [Theory]
    [InlineData(BuildKind.Development, "BurstAotSettings_StandaloneWindows.json", "false", true)]
    [InlineData(BuildKind.LinuxServer, "BurstAotSettings_StandaloneLinux64.json", "false", true)]
    [InlineData(BuildKind.LinuxServer, "BurstAotSettings_StandaloneWindows.json", "false", false)]
    [InlineData(BuildKind.Release, "BurstAotSettings_StandaloneWindows.json", "true", false)]
    [InlineData(BuildKind.Development, null, "false", false)]
    public async Task TheEditorRunsWithoutBurstOnlyWhenThePlayerHasNone(BuildKind kind, string? file, string enabled, bool without)
    {
        if (file is not null)
            _workspace.Bytes[Path.Combine("G", "ProjectSettings", file)] = Encoding.UTF8.GetBytes("{ \"MonoBehaviour\": { \"EnableBurstCompilation\": " + enabled + " } }");
        _workspace.Runs.Enqueue((0, "Build succeeded: x\n"));
        await Builder().BuildAsync(Game, kind, null, CancellationToken.None);
        _workspace.Arguments.Single().Contains("--burst-disable-compilation").Should().Be(without);
    }

    [Fact]
    public async Task AMissingEditorSaysWhich()
    {
        _workspace.Installed = false;
        var said = new List<string>();
        (await Builder().BuildAsync(Game, BuildKind.Development, new Said(said), CancellationToken.None)).Message.Should().Be("Unity 6000.7.0f1 isn't installed (the Unity Hub's editors folder).");
        said.Should().Equal("Unity 6000.7.0f1 isn't installed (the Unity Hub's editors folder).");
    }

    /// <summary>What a build reported as it went (synchronous, unlike Progress&lt;T&gt;).</summary>
    private sealed class Said(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    /// <summary>Progress said at once, in order (Progress posts it later).</summary>
    private sealed class SyncProgress(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    private sealed class ListSink(List<string> lines) : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message) => lines.Add(message);
    }

    private sealed class FakeWorkspace : IBuildWorkspace
    {
        public bool Installed { get; set; } = true;
        public Queue<(int Exit, string Log)> Runs { get; } = new();
        public List<IReadOnlyList<string>> Arguments { get; } = [];
        public List<string> Editors { get; } = [];
        public HashSet<string> Files { get; } = [Game.Executable];
        public Dictionary<string, byte[]> Bytes { get; } = [];
        public List<string> Deleted { get; } = [];
        public Action? OnRun { get; set; }
        public int Restored { get; private set; }
        private string _log = "";

        public string? EditorPath(string unityVersion)
        {
            Editors.Add(unityVersion);
            return Installed ? "unity.exe" : null;
        }

        /// <summary>The editor builds, then never exits until it's stopped.</summary>
        public bool Hangs { get; set; }

        public bool Stopped { get; private set; }


        /// <summary>The most memory the editor took.</summary>
        public long Largest { get; set; }

        public List<(string From, string To)> Copied { get; } = [];

        public Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments);
            OnRun?.Invoke();
            (int exit, string log) = Runs.Dequeue();
            _log = log;
            if (!Hangs)
                return Task.FromResult(new CompileRun(exit, false, Largest));
            var hung = new TaskCompletionSource<CompileRun>();
            cancellationToken.Register(() =>
            {
                Stopped = true;
                hung.TrySetCanceled(cancellationToken);
            });
            return hung.Task;
        }

        public Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unity compiles in its editor.");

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

        public string? ReadText(string path) => _log;

        public byte[]? ReadBytes(string path) => Bytes.TryGetValue(path, out byte[]? bytes) ? bytes : null;

        public void WriteBytes(string path, byte[] bytes)
        {
            Restored++;
            Bytes[path] = bytes;
            OnRun = () => Bytes[path] = [9];
        }

        public void DeleteFolder(string path) => Deleted.Add(path);

        public void CopyFile(string from, string to) => Copied.Add((from, to));

        public bool FileExists(string path) => Files.Contains(path);
    }
}

public sealed class LaunchRulesTests
{
    private static readonly GameProject Game = new("G", "Example Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", true) { PlaytestsFolder = "P" };

    /// <summary>The server is the Linux build in a container (Matt, 2026-12-14), logging into the session through its mount.</summary>
    [Fact]
    public void TheServerRunsTheLinuxBuildInAContainerAndLogsIntoTheSession()
    {
        ProcessSpec server = LaunchRules.Server(Game, 7990, 47000, "S", "R");
        string container = LaunchRules.ServerContainer(Game, 7990);
        server.Arguments.Should().Equal("run", "--rm", "--name", container, "-p", "7990:7990/udp", "-p", "47000:47000/tcp",
            "--mount", "type=bind,source=" + Path.Combine("G", "Build", "LinuxServer") + ",target=/server,readonly",
            "--mount", "type=bind,source=S,target=/session", "--mount", "type=bind,source=R,target=/registrations",
            "ubuntu:24.04", "/server/Example Game.x86_64", "-server", "7990", "-logFile", "/session/server.log", "-label", "server",
            "-telemetryLogs", "/session/server", "-telemetrySessions", "/registrations", "-telemetryContainer", container, "-telemetryPort", "47000");
        (server.Label, server.Windowed, server.Executable, server.LogPath).Should().Be(("server", false, "docker", Path.Combine("S", "server.log")));
    }

    /// <summary>
    /// On Linux (CI's Linux runner) a client is a container too: the Linux client build, headless, on the server
    /// container's network (127.0.0.1 is the server), its telemetry port published from the server container.
    /// </summary>
    [Fact]
    public void OnLinuxAClientRunsInAContainerOnTheServersNetwork()
    {
        var plan = new LaunchPlan { Bots = true, ContainerClients = true };
        ProcessSpec client = LaunchRules.ContainerClient(Game, 2, 7990, 47002, plan, "S", "R");
        string server = LaunchRules.ServerContainer(Game, 7990);
        (client.Executable, client.Container, client.Windowed).Should().Be(("docker", "netwatchr-example-game-client2-7990", false));
        client.Arguments.Should().ContainInConsecutiveOrder("--network", "container:" + server);
        client.Arguments.Should().Contain("type=bind,source=" + Path.Combine("G", "Build", "LinuxClient") + ",target=/client,readonly");
        client.Arguments.Should().ContainInConsecutiveOrder("ubuntu:24.04", "/client/Example Game.x86_64", "-client", "127.0.0.1:7990");
        client.Arguments.Should().ContainInConsecutiveOrder("-batchmode", "-nographics", "-bot");
        client.Arguments.Should().ContainInConsecutiveOrder("-telemetryContainer", "netwatchr-example-game-client2-7990", "-telemetryPort", "47002");
        LaunchRules.Server(Game, 7990, 47000, "S", "R", [47001, 47002]).Arguments
            .Should().ContainInConsecutiveOrder("-p", "47001:47001/tcp", "-p", "47002:47002/tcp");
    }

    [Fact]
    public void AClientGetsItsWindowBotLatencyEmulationAndLogs()
    {
        ProcessSpec client = LaunchRules.Client(Game, 2, 7990, new LaunchPlan { Bots = true, LatencyMs = 150 }, "S", new WindowRect(0, 0, 1264, 711));
        client.Arguments.Should().Equal("-client", "127.0.0.1:7990", "-logFile", Path.Combine("S", "client2.log"), "-label", "client2", "-session", "S",
            "-screen-fullscreen", "0", "-screen-width", "1264", "-screen-height", "711", "-bot", "-latency", "150",
            "--loadNetworkSimulatorJsonFile", Path.Combine("G", "Logs", "network-simulator-off.json"), "-telemetryLogs", Path.Combine("S", "client2"));
        client.Windowed.Should().BeTrue();
        LaunchRules.Client(Game, 1, 7990, new LaunchPlan { Headless = true }, "S", null).Arguments.Should().Contain("-nographics");
    }

    [Fact]
    public void ClientsTileSideBySideThenInAGridWithoutOverlapping()
    {
        LaunchRules.Tile(2, 0, 0, 2560, 1400).Should().Equal(new WindowRect(0, 340, 1280, 720), new WindowRect(1280, 340, 1280, 720));
        IReadOnlyList<WindowRect> four = LaunchRules.Tile(4, -1920, 0, 1920, 1040);
        four.Should().HaveCount(4);
        four.Should().OnlyContain(r => r.X >= -1920 && r.X + r.Width <= 0 && r.Y >= 0 && r.Y + r.Height <= 1040);
        four.Select(r => (r.X, r.Y)).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void APlanIsKeptInRange() =>
        new LaunchPlan { Clients = 40, LatencyMs = -5, LossPercent = 300 }.Valid().Should().BeEquivalentTo(new { Clients = 8, LatencyMs = 0, LossPercent = 100 });
}

public sealed class LauncherTests
{
    private static readonly GameProject Game = new("G", "Example Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", true) { PlaytestsFolder = "P" };
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 13, 5, 0, 0, TimeSpan.Zero));
    private readonly FakeHost _host = new();
    private readonly FakeArranger _windows = new();
    private readonly FakeGames _games = new();
    private readonly ContainerRegistry _containers = new();

    private (Launcher Launcher, SessionMonitor Monitor) Create()
    {
        var log = new DiagLog(new NullSink(), new LogRedactor());
        var monitor = new SessionMonitor(_games, _games, null, _time, log);
        return (new Launcher(_host, _windows, monitor, _time, log, _containers, "registrations"), monitor);
    }

    /// <summary>Runs a launcher call to the end, moving the fake clock and pumping the monitor as the app's timer does.</summary>
    private T Drive<T>(SessionMonitor monitor, Func<Task<T>> call)
    {
        Task<T> task = call();
        for (int i = 0; i < 600 && !task.IsCompleted; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            monitor.Pump();
        }
        task.IsCompleted.Should().BeTrue();
        return task.Result;
    }

    [Fact]
    public void ItStartsTheServerThenTheClientsAndPlacesTheirWindows()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        string session = Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 2 }, new WindowRect(0, 0, 2560, 1400), CancellationToken.None));

        session.Should().Be(Path.Combine("P", "2026-12-13_05-00-00-net"), "among the game's playtests, never in its project folder");
        _host.Started.Select(s => s.Label).Should().Equal("server", "client1", "client2");
        _host.Written.Should().ContainKey(Path.Combine("G", "Logs", "network-simulator-off.json"));
        _windows.Placed.Should().Equal((101, new WindowRect(0, 340, 1280, 720)), (102, new WindowRect(1280, 340, 1280, 720)));
        _host.Started[1].Arguments.Should().ContainInConsecutiveOrder("-screen-width", "1264");
        launcher.Launched.Should().HaveCount(3);
    }

    /// <summary>
    /// Matt (2026-12-14): the server runs on Linux, in a container, never as a Windows process. Its docker run mounts the
    /// Linux build, the session's folder and the registrations; publishes the game's and the telemetry's ports; and the
    /// server registers under the container's name, which the launcher records against the docker run.
    /// </summary>
    [Fact]
    public void TheServerRunsInALinuxContainerItsNameRecordedAgainstTheDockerRun()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 1 }, null, CancellationToken.None));

        ProcessSpec server = _host.Started[0];
        string container = "netwatchr-example-game-server-7990";
        (server.Executable, server.Container).Should().Be(("docker", container));
        server.Arguments.Should().ContainInConsecutiveOrder("run", "--rm", "--name", container);
        server.Arguments.Should().ContainInConsecutiveOrder("-p", "7990:7990/udp", "-p", "47000:47000/tcp");
        server.Arguments.Should().Contain("--mount", "type=bind,source=" + Path.Combine("G", "Build", "LinuxServer") + ",target=/server,readonly");
        server.Arguments.Should().ContainInConsecutiveOrder(LaunchRules.ServerImage, "/server/Example Game.x86_64", "-server", "7990");
        server.Arguments.Should().ContainInConsecutiveOrder("-telemetryContainer", container, "-telemetryPort", "47000");
        _containers.TryGetProcess(container, out int runner).Should().BeTrue();
        runner.Should().Be(100, "the docker run stands for the server");
        _host.Started[1].Arguments.Should().ContainInConsecutiveOrder("-client", "127.0.0.1:7990");
    }

    [Fact]
    public async Task WithoutDockerOrAServerBuildALaunchIsRefusedAndNothingStarts()
    {
        (Launcher launcher, _) = Create();
        _host.DockerDown = true;
        Func<Task> noDocker = () => launcher.StartAsync(Game, new LaunchPlan(), null, TestContext.Current.CancellationToken);
        await noDocker.Should().ThrowAsync<LaunchRefusedException>().WithMessage("Start Docker Desktop*");
        _host.DockerDown = false;
        _host.NoServerBuild = true;
        Func<Task> noBuild = () => launcher.StartAsync(Game, new LaunchPlan(), null, TestContext.Current.CancellationToken);
        await noBuild.Should().ThrowAsync<LaunchRefusedException>().WithMessage("There's no Linux server build*");
        _host.Started.Should().BeEmpty();
    }

    [Fact]
    public void OnLinuxEveryClientIsAContainerToo()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 2, Headless = true, Bots = true, ContainerClients = true }, null,
            CancellationToken.None));

        _host.Started.Select(s => (s.Label, s.Executable, s.Container is not null)).Should().Equal(
            ("server", "docker", true), ("client1", "docker", true), ("client2", "docker", true));
        _host.Started[1].Arguments.Should().Contain("container:netwatchr-example-game-server-7990");
        _containers.TryGetProcess("netwatchr-example-game-client2-7990", out _).Should().BeTrue();
    }

    [Fact]
    public void AServerThatDoesntQuitHasItsContainerKilled()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 1 }, null, CancellationToken.None));
        _games.Register(100, "server", _host.Processes[100], quits: false);

        Drive(monitor, () => launcher.StopAsync(100, CancellationToken.None)).Should().Be(StopOutcome.Killed);
        _host.KilledContainers.Should().Equal("netwatchr-example-game-server-7990");
        _containers.TryGetProcess("netwatchr-example-game-server-7990", out _).Should().BeFalse("forgotten once stopped");
    }

    [Fact]
    public void StoppingAsksTheGameToQuitThroughItsTelemetry()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 1 }, null, CancellationToken.None));
        _games.Register(101, "client1", _host.Processes[101]);

        StopOutcome outcome = Drive(monitor, () => launcher.StopAsync(101, CancellationToken.None));
        outcome.Should().Be(StopOutcome.Quit);
        _games.Sent[101].Should().ContainSingle(l => l.Contains("\"name\":\"app.quit\""));
        _host.Processes[101].Killed.Should().BeFalse();
        launcher.Launched.Select(p => p.Spec.Label).Should().Equal("server");
    }

    [Fact]
    public void AProcessThatDoesntQuitIsKilledAfterTheWait()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 1 }, null, CancellationToken.None));
        _games.Register(100, "server", _host.Processes[100], quits: false);

        Drive(monitor, () => launcher.StopAsync(100, CancellationToken.None)).Should().Be(StopOutcome.Killed);
        _host.Processes[100].Killed.Should().BeTrue();
    }

    [Fact]
    public void StopAllStopsClientsBeforeTheServer()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 2 }, null, CancellationToken.None));
        foreach ((int pid, string label) in new[] { (100, "server"), (101, "client1"), (102, "client2") })
            _games.Register(pid, label, _host.Processes[pid]);

        Drive(monitor, () => launcher.StopAllAsync(CancellationToken.None)).Select(s => s.Label).Should().Equal("client1", "client2", "server");
        launcher.Launched.Should().BeEmpty();
    }

    [Fact]
    public void StoppingASessionStopsItsClientsBeforeItsServerAndLeavesOthersRunning()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 2 }, null, CancellationToken.None));
        foreach ((int pid, string label) in new[] { (100, "server"), (101, "client1"), (102, "client2") })
            _games.Register(pid, label, _host.Processes[pid]);

        Drive(monitor, () => launcher.StopEachAsync([(100, "server"), (101, "client1")], CancellationToken.None))
            .Select(s => s.Label).Should().Equal("client1", "server");
        launcher.Launched.Select(p => p.Spec.Label).Should().Equal("client2");
    }

    [Fact]
    public void RestartStartsTheSameCommandLineAgain()
    {
        (Launcher launcher, SessionMonitor monitor) = Create();
        Drive(monitor, () => launcher.StartAsync(Game, new LaunchPlan { Clients = 1 }, null, CancellationToken.None));
        _games.Register(101, "client1", _host.Processes[101]);

        LaunchedProcess again = Drive(monitor, () => launcher.RestartAsync(101, CancellationToken.None))!;
        again.ProcessId.Should().Be(102);
        _host.Started[^1].Should().Be(_host.Started[1]);
    }

    private sealed class NullSink : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }

    private sealed class FakeProcess(int id) : IGameProcess
    {
        public int Id { get; } = id;
        public bool HasExited { get; set; }

        public int? ExitCode => HasExited ? 0 : null;
        public bool Killed { get; private set; }

        public void Kill()
        {
            Killed = true;
            HasExited = true;
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeHost : IProcessHost
    {
        public List<ProcessSpec> Started { get; } = [];
        public Dictionary<int, FakeProcess> Processes { get; } = [];
        public Dictionary<string, string> Written { get; } = [];

        public IGameProcess Start(ProcessSpec spec)
        {
            Started.Add(spec);
            var process = new FakeProcess(100 + Processes.Count);
            Processes[process.Id] = process;
            return process;
        }

        public void WriteText(string path, string text) => Written[path] = text;

        public int FreeUdpPort() => 7990;
        public int FreeTcpPort() => 47000;

        public string? DockerProblem() => DockerDown ? "Docker isn't running." : null;

        public bool DockerDown { get; set; }

        public List<string> KilledContainers { get; } = [];

        public void KillContainer(string container) => KilledContainers.Add(container);

        public bool NoServerBuild { get; set; }

        public bool FileExists(string path) => !NoServerBuild;

        public void EnsureFolder(string path)
        {
        }
    }

    private sealed class FakeArranger : IWindowArranger
    {
        public List<(int, WindowRect)> Placed { get; } = [];

        public WindowRect ClientArea(WindowRect outer) => outer with { Width = outer.Width - 16, Height = outer.Height - 9 };

        public Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken)
        {
            Placed.Add((processId, outer));
            return Task.FromResult(true);
        }
    }

    /// <summary>Launched processes as the monitor sees them: registered, connected, and quitting when told to.</summary>
    private sealed class FakeGames : ISessionDirectory, ITelemetryConnector
    {
        private readonly Dictionary<int, (SessionRegistration Registration, FakeProcess Process, bool Quits)> _games = [];
        public Dictionary<int, List<string>> Sent { get; } = [];

        public void Register(int pid, string label, FakeProcess process, bool quits = true) =>
            _games[pid] = (new SessionRegistration(1, pid, 9000 + pid, Game.Product, "0.1.0", label == "server" ? "server" : "client", label, "l"), process, quits);

        public IReadOnlyList<SessionRegistration> Scan() => _games.Values.Where(g => !g.Process.HasExited).Select(g => g.Registration).ToList();

        public bool IsRegistered(SessionRegistration registered) => _games.TryGetValue(registered.ProcessId, out var game) && !game.Process.HasExited;

        public bool IsAlive(int processId) => _games.TryGetValue(processId, out var game) && !game.Process.HasExited;

        public ITelemetryConnection? Connect(int port)
        {
            int pid = port - 9000;
            Sent[pid] = [];
            return new Connection(this, pid);
        }

        private sealed class Connection(FakeGames games, int pid) : ITelemetryConnection
        {
            public bool IsOpen => !games._games[pid].Process.HasExited;

            public bool TryRead([NotNullWhen(true)] out string? line)
            {
                line = null;
                return false;
            }

            public bool Send(string line)
            {
                games.Sent[pid].Add(line);
                if (line.Contains("app.quit", StringComparison.Ordinal) && games._games[pid].Quits)
                    games._games[pid].Process.HasExited = true;
                return true;
            }

            public void Dispose()
            {
            }
        }
    }
}
