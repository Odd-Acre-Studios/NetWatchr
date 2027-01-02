using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a game's tests are called passed when one failed or none ran, or real failures wait behind Unity's own.</summary>
public sealed class GameTesterTests
{
    private const string Licensed = "Successfully resolved entitlement details\n";
    private const string Good = """<test-run result="Passed" total="2" passed="2" failed="0" skipped="0" />""";
    private const string None = """<test-run result="Passed" total="0" passed="0" failed="0" skipped="0" />""";

    private static readonly GameProject Unity = new("G", "Example Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", true);
    private static readonly GameProject Unreal = new("U", "Example", "Odd Acre Studios", "0.1.0", "5.9", true) { Engine = GameEngine.Unreal, EngineFolder = "E", ProjectName = "Example" };

    private readonly Workspace _workspace = new();
    private readonly List<string> _said = [];

    private async Task<TestsEnd> Test(GameProject game, TestPlan? plan = null, params Func<CheckEnd>[] checks)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2027, 1, 2, 5, 0, 0, TimeSpan.Zero));
        Task<TestsEnd> testing = new GameTester(_workspace, time, new DiagLog(new NoLog(), new LogRedactor()))
            .TestAsync(game, plan ?? new TestPlan(), checks, new Said(_said), CancellationToken.None);
        for (int step = 0; step < 2000 && !testing.IsCompleted; step++)
        {
            time.Advance(UnityRunner.LogCheckEvery);
            await Task.Yield();
        }
        testing.IsCompleted.Should().BeTrue();
        return await testing;
    }

    [Fact]
    public async Task BothKindsRunAndOnlyPlayModeDraws()
    {
        _workspace.Editor(0, Licensed, Good);
        _workspace.Editor(0, Licensed, Good);
        TestsEnd end = await Test(Unity);
        end.Should().BeEquivalentTo(new { Succeeded = true, Message = "Tests: OK (4 passed)." });
        _workspace.Ran[0].Should().ContainInConsecutiveOrder("-testPlatform", "EditMode").And.Contain(["-nographics", "-batchmode"]).And.NotContain("-quit");
        _workspace.Ran[1].Should().ContainInConsecutiveOrder("-testPlatform", "PlayMode").And.Contain("-batchmode").And.NotContain("-nographics");
        _workspace.Ran[1].Should().ContainInConsecutiveOrder("-buildTarget", "Win64");
    }

    /// <summary>A build server may have no graphics card.</summary>
    [Fact]
    public async Task OnABuildServerNothingDraws()
    {
        _workspace.IsBuildServer = true;
        _workspace.Editor(0, Licensed, Good);
        await Test(Unity, new TestPlan(UnityTests.PlayMode));
        _workspace.Ran.Single().Should().Contain("-nographics");
    }

    [Fact]
    public async Task AFailedTestIsShownWithWhatItSaidAndPlayModeWaits()
    {
        _workspace.Editor(2, Licensed, """
            <test-run result="Failed(Child)" total="2" passed="1" failed="1" skipped="0"><test-suite result="Failed" fullname="A">
            <failure><message><![CDATA[One or more child tests had errors]]></message></failure>
            <test-case result="Passed" fullname="A.Good" /><test-case result="Failed" fullname="A.Bad"><failure><message><![CDATA[Expected 1]]></message></failure></test-case>
            </test-suite></test-run>
            """);
        TestsEnd end = await Test(Unity);
        end.Succeeded.Should().BeFalse();
        end.Message.Should().StartWith("EditMode: 1 of 2 tests failed");
        string.Join('\n', _said).Should().Contain("A.Bad").And.Contain("Expected 1").And.NotContain("One or more child");
        _workspace.Ran.Should().ContainSingle();
    }

    /// <summary>NUnit counts no failed test when a fixture's own setup fails and its tests never start.</summary>
    [Theory]
    [InlineData(0, """<test-run result="Passed" total="1" passed="1" failed="0" skipped="0"><test-suite result="Failed" fullname="F"><failure><message>no setup</message></failure></test-suite></test-run>""")]
    [InlineData(0, """<test-run result="Skipped" total="3" passed="0" failed="0" skipped="3" />""")]
    [InlineData(0, """<test-run result="Inconclusive" total="3" passed="1" failed="0" skipped="0" />""")]
    [InlineData(3, Good)]
    [InlineData(0, "<test-run result='Passed' total='2'")]
    public async Task WhatIsNotPlainlyPassedFails(int exitCode, string results)
    {
        _workspace.Editor(exitCode, Licensed, results);
        (await Test(Unity)).Succeeded.Should().BeFalse();
    }

    /// <summary>Tests that need a screen skip themselves without one, and Unity then calls the whole run skipped.</summary>
    [Fact]
    public async Task ARunThatUnityCallsSkippedCountsWhenTestsPassed()
    {
        _workspace.Editor(0, Licensed, """<test-run result="Skipped(Ignored)" total="5" passed="2" failed="0" skipped="3" />""");
        (await Test(Unity, new TestPlan(UnityTests.PlayMode))).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task OneKindWithoutTestsIsFineButNoTestAtAllIsNot()
    {
        _workspace.Editor(0, Licensed, None);
        _workspace.Editor(0, Licensed, Good);
        (await Test(Unity)).Succeeded.Should().BeTrue();
        _workspace.Editor(0, Licensed, None);
        _workspace.Editor(0, Licensed, None);
        (await Test(Unity, new TestPlan(Filter: "Nope"))).Should().BeEquivalentTo(new { Succeeded = false, Message = "no test matches \"Nope\"." });
        _workspace.Ran[^1].Should().ContainInConsecutiveOrder("-testFilter", "Nope");
    }

    /// <summary>An old results file would make a run that wrote none look like a good one.</summary>
    [Fact]
    public async Task OldResultsAreNeverReadForNewOnes()
    {
        _workspace.Files[GameTester.ResultsPath(Unity, UnityTests.EditMode)] = Good;
        _workspace.Editor(1, Licensed + "Assets/A.cs(1,2): error CS0103: nope\r\n", null);
        TestsEnd end = await Test(Unity);
        end.Message.Should().Be("Unity wrote no EditMode results (exit 1): the game doesn't compile.");
        _said.Should().Contain("Assets/A.cs(1,2): error CS0103: nope");
    }

    [Theory]
    [InlineData("", "no Unity license was found")]
    [InlineData(Licensed + "It looks like another Unity instance is running with this project open.", "Close it first")]
    public async Task ARunWithoutResultsSaysWhy(string log, string why)
    {
        _workspace.Editor(1, log, null);
        (await Test(Unity)).Message.Should().Contain(why);
    }

    /// <summary>Unity's own log doesn't say so in batch mode: it only exits with 1.</summary>
    [Theory]
    [InlineData("Temp", "UnityLockfile")]
    [InlineData("Logs", "test-EditMode.log")]
    public async Task AProjectThatAnotherUnityHasIsLeftAlone(string folder, string file)
    {
        _workspace.InUse = Path.Combine("G", folder, file);
        _workspace.Files[GameTester.ResultsPath(Unity, UnityTests.EditMode)] = Good;
        (await Test(Unity)).Message.Should().Contain("Close it first");
        _workspace.Ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData(1, "Burst error BC0101: Unexpected error while processing function `x`\n", true)]
    [InlineData(1, "Unhandled exception. Grpc.Core.RpcException: Status(StatusCode=\"Unavailable\", Detail=\"x\")\n", false)]
    [InlineData(1, "Fatal error. Internal CLR error. (0x80131506)\n", false)]
    [InlineData(-1073741819, "", false)]
    public async Task ACrashOfUnitysOwnIsTriedAgainAndItsLogKept(int exitCode, string log, bool clearsBurst)
    {
        _workspace.Editor(exitCode, Licensed + log, null);
        _workspace.Editor(0, Licensed, Good);
        TestsEnd end = await Test(Unity, new TestPlan(UnityTests.EditMode));
        end.Succeeded.Should().BeTrue();
        end.KeptLogs.Single().Should().Be(Path.Combine("G", "Logs", "unity-crashes", "2027-01-02_05-00-00Z-test-EditMode.log"));
        _workspace.DeletedFolders.Should().Equal(clearsBurst ? [Path.Combine("G", "Library", "BurstCache")] : []);
    }

    [Fact]
    public async Task ACompileErrorIsRealWhateverElseCrashed()
    {
        _workspace.Editor(1, Licensed + "Fatal error.\nA.cs(1,2): error CS0103: nope\n", null);
        (await Test(Unity)).Message.Should().Contain("doesn't compile");
        _workspace.Ran.Should().ContainSingle();
    }

    [Fact]
    public async Task UnityIsStoppedWhenItsTestsAreDoneAndTheResultsStand()
    {
        _workspace.Editor(null, Licensed + "Test run completed. Exiting with code 0 (Ok). Run completed.\n", Good);
        (await Test(Unity, new TestPlan(UnityTests.EditMode))).Succeeded.Should().BeTrue();
        _workspace.Editor(null, Licensed + "Test run completed. Exiting with code 2 (Failed). Run completed.\n", Good);
        (await Test(Unity, new TestPlan(UnityTests.EditMode))).Succeeded.Should().BeFalse("Unity was about to say so");
        _workspace.Stopped.Should().Be(2);
    }

    [Fact]
    public async Task OnABuildServerARunThatHangsIsStoppedAndFails()
    {
        _workspace.IsBuildServer = true;
        _workspace.Editor(null, Licensed, null);
        (await Test(Unity, new TestPlan())).Message.Should().Contain("took too long");
        _workspace.Editor(null, "", null);
        (await Test(Unreal, new TestPlan())).Message.Should().Contain("took over 30 minutes");
        _workspace.Stopped.Should().Be(2);
    }

    [Fact]
    public async Task ACheckThatFailsComesBeforeAnyTest()
    {
        TestsEnd end = await Test(Unity, null, () => new CheckEnd(true, ["fine"]), () => new CheckEnd(false, ["FAIL: x"]), () => throw new InvalidOperationException("not reached"));
        end.Succeeded.Should().BeFalse();
        _said.Should().Equal("fine", "FAIL: x");
        _workspace.Ran.Should().BeEmpty();
    }

    [Fact]
    public async Task PlainDotnetTestsComeFirstAndOnlyWithTheWholeRun()
    {
        GameProject game = Unity with { Manifest = GameManifest.Parse("""{ "dotnetTests": ["tools/rules-tests"] }""").Manifest! };
        _workspace.Dotnet = (1, "Failed Rule [1 ms]\nFailed!");
        (await Test(game)).Message.Should().Contain("doesn't exist");
        _workspace.Folders.Add(Path.Combine("G", "tools", "rules-tests"));
        (await Test(game)).Message.Should().Be("the .NET tests in tools/rules-tests failed (exit 1).");
        _said.Should().Contain("Failed Rule [1 ms]");
        _workspace.Ran.Should().BeEmpty();

        _workspace.Editor(0, Licensed, Good);
        (await Test(game, new TestPlan(UnityTests.EditMode))).Succeeded.Should().BeTrue("the .NET tests aren't part of it");
    }

    [Theory]
    [InlineData("""{ "dotnetTests": "tools" }""")]
    [InlineData("""{ "dotnetTests": ["../other"] }""")]
    [InlineData("""{ "dotnetTests": ["C:/x"] }""")]
    [InlineData("""{ "dotnetTests": ["/x"] }""")]
    [InlineData("""{ "dotnetTests": [1] }""")]
    public void DotnetTestsAreFoldersInTheRepository(string json) => GameManifest.Parse(json).Problem.Should().Contain("dotnetTests");

    private const string UnrealGood = "\ufeff{\"tests\":[{\"fullTestPath\":\"Example.A\",\"state\":\"Success\",\"entries\":[]}]}";

    [Fact]
    public async Task UnrealBuildsThenRunsTheGamesOwnTests()
    {
        _workspace.Editor(0, "", UnrealGood);
        (await Test(Unreal)).Should().BeEquivalentTo(new { Succeeded = true, Message = "Tests: OK (1 passed)." });
        _workspace.Compiled.Should().Be(1);
        _workspace.Ran.Single().Should().Contain("-ExecCmds=Automation RunTests Example;Quit").And.Contain(["-nullrhi", "-nosound", "-unattended"]);
        _workspace.DeletedFolders.Should().Equal(Path.Combine("U", "TestResults", "unit"));

        _workspace.Editor(-1, "LogAutomationCommandLine: Error: No automation tests matched 'Nope'", null);
        (await Test(Unreal, new TestPlan(Filter: "Nope"))).Message.Should().Be("no test matches \"Nope\".");
    }

    [Fact]
    public async Task AFailedOrUnfinishedUnrealTestFails()
    {
        _workspace.Editor(0, "", """{"tests":[{"fullTestPath":"Example.A","state":"Fail","entries":[{"event":{"type":"Error","message":"Expected 1"}},{"event":{"type":"Info","message":"hm"}}]},{"fullTestPath":"Example.B","state":"NotRun"}]}""");
        (await Test(Unreal)).Message.Should().Be("2 of 2 tests failed.");
        string.Join('\n', _said).Should().Contain("Example.A (Fail)").And.Contain("Expected 1").And.Contain("Example.B (NotRun)").And.NotContain("hm");
    }

    [Fact]
    public async Task AnUnrealCrashNamesTheTestItWasIn()
    {
        _workspace.Editor(3, "Test Started. Name={A} Path={Example.A}\nTest Started. Name={B} Path={Example.B}\n=== Critical error: ===\nAssertion failed: x\n", null);
        TestsEnd end = await Test(Unreal);
        end.Message.Should().Contain("the last test it began was Example.B");
        _said.Should().Contain("Assertion failed: x");
        _workspace.Ran.Should().ContainSingle("a crash in a test is as likely the game's");
    }

    [Fact]
    public async Task WhatAnEngineCannotDoIsRefusedFirst()
    {
        (await Test(Unreal, new TestPlan(UnityTests.EditMode))).Message.Should().Contain("only Unity has");
        (await Test(Unreal, new TestPlan(Filter: "A;Quit"))).Message.Should().Contain("filter");
        (await Test(Unity, new TestPlan(Filter: "a\"b"))).Message.Should().Contain("filter");
        _workspace.Ran.Should().BeEmpty();
    }

    private sealed class Said(List<string> lines) : IProgress<string>
    {
        public void Report(string value) => lines.Add(value);
    }

    private sealed class NoLog : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }

    /// <summary>A computer whose editors end, and write, what the test says.</summary>
    private sealed class Workspace : IBuildWorkspace
    {
        private readonly Queue<(int? ExitCode, string Log, string? Results)> _next = [];

        public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Folders { get; } = [];
        public List<string> DeletedFolders { get; } = [];
        public List<IReadOnlyList<string>> Ran { get; } = [];
        public (int ExitCode, string Output) Dotnet { get; set; }
        public int Stopped { get; private set; }
        public int Compiled { get; private set; }

        /// <param name="exitCode">Null for one that never exits by itself.</param>
        public void Editor(int? exitCode, string log, string? results) => _next.Enqueue((exitCode, log, results));

        public string? EditorPath(string unityVersion) => "unity.exe";

        public Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
        {
            Ran.Add(arguments);
            (int? exitCode, string log, string? results) = _next.Dequeue();
            bool unity = arguments.Contains("-testResults");
            Files[unity ? arguments[^1] : arguments[^1]["-abslog=".Length..]] = log;
            if (results is not null)
                Files[unity ? arguments[arguments.ToList().IndexOf("-testResults") + 1] : Path.Combine("U", "TestResults", "unit", "index.json")] = results;
            if (exitCode is { } code)
                return Task.FromResult(new CompileRun(code, false, 0));
            TaskCompletionSource<CompileRun> hung = new();
            cancellationToken.Register(() =>
            {
                Stopped++;
                hung.TrySetCanceled(cancellationToken);
            });
            return hung.Task;
        }

        public Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
        {
            Compiled++;
            return Task.FromResult(new CompileRun(0, false, 0));
        }

        public bool IsBuildServer { get; set; }
        public string? EnvironmentVariable(string name) => null;
        IReadOnlyList<string> IBuildWorkspace.Files(string folder, string pattern) => [];
        public bool MoveFolder(string from, string to) => false;
        public long? MirrorFolder(string from, string to, IReadOnlyList<string> leave) => null;
        public (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths) => null;

        public Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken) => Task.FromResult(Dotnet);
        public string? ReadText(string path) => Files.GetValueOrDefault(path);
        public byte[]? ReadBytes(string path) => null;
        public void WriteBytes(string path, byte[] bytes)
        {
        }

        public string? InUse { get; set; }

        public bool IsInUse(string path) => path == InUse;

        public bool DeleteFile(string path)
        {
            Files.Remove(path);
            return path != InUse;
        }

        public void DeleteFolder(string path)
        {
            DeletedFolders.Add(path);
            foreach (string file in Files.Keys.Where(each => each.StartsWith(path, StringComparison.Ordinal)).ToList())
                Files.Remove(file);
        }

        public void CopyFile(string from, string to) => Files[to] = Files[from];
        public bool FileExists(string path) => true;
        public bool FolderExists(string path) => Folders.Contains(path);
    }
}
