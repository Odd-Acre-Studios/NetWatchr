using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> an Unreal game's server or release can't be made, is made from the wrong engine, or replaces one that worked with a broken one.</summary>
public sealed class UnrealPackagerTests
{
    private static readonly string Engine = Path.Combine("U", "UE_5.9");
    private static readonly GameProject Game = new("G", "Example Raid", "Odd Acre Studios", "0.1.0", "5.9", true) { Engine = GameEngine.Unreal, EngineFolder = Engine, ProjectName = "Raid" };
    private readonly MemoryWorkspace _workspace = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 2, 5, 0, 0, TimeSpan.Zero));
    private readonly List<string> _said = [];
    private string _program = "program";

    public UnrealPackagerTests()
    {
        foreach (string engine in new[] { Engine, Engine + "_Source" })
            _workspace.Disk[Path.Combine(engine, "Engine", "Build", "BatchFiles", "Build.bat")] = "";
        _workspace.Disk[Path.Combine(Engine + "_Source", "Engine", "Config", "Linux", "Linux_SDK.json")] = """{ "MainVersion": "v26" }""";
        _workspace.Disk[Path.Combine("U", "LinuxToolchain", "v26", "x86_64-unknown-linux-gnu", "clang")] = "";
        _workspace.Disk[Path.Combine("G", "Source", "RaidServer.Target.cs")] = "Type = TargetType.Server;";
        _workspace.Disk[Path.Combine("G", "Content", "World", "Maps", "Town.umap")] = "";
        _workspace.Run = (tool, arguments) =>
        {
            if (tool == "RunUAT.bat")
                Stage(arguments);
            return 0;
        };
    }

    private void Stage(IReadOnlyList<string> arguments)
    {
        bool server = arguments.Contains("-server"), windows = arguments.Contains("-serverplatform=Win64");
        // Unreal says in a program's name how it was compiled, unless that is Development.
        string target = server ? "RaidServer" + (arguments.Contains("-serverconfig=Shipping") ? (windows ? "-Win64-Shipping" : "-Linux-Shipping") : "") : arguments.Single(each => each.StartsWith("-target=", StringComparison.Ordinal))["-target=".Length..];
        string folder = Path.Combine("G", "Saved", "StagedBuilds", server ? windows ? "WindowsServer" : "LinuxServer" : arguments.Contains("-client") ? "WindowsClient" : "Windows");
        // Unreal empties it first.
        _workspace.DeleteFolder(folder);
        _workspace.Disk[Path.Combine(folder, "Raid", "Binaries", server && !windows ? "Linux" : "Win64", target + (server ? windows ? ".exe" : "" : arguments.Contains("-clientconfig=Shipping") ? "-Win64-Shipping.exe" : ".exe"))] = _program;
        _workspace.Disk[Path.Combine(folder, "Manifest_UFSFiles_X.txt")] = "Raid/Content/World/Maps/Town.umap\t2027";
    }

    private Task<BuildResult> Build(BuildKind kind, GameProject? game = null) =>
        new GameBuilder(_workspace, _time, new DiagLog(new NoLog(), new LogRedactor())).BuildAsync(game ?? Game, kind, new Said(_said), CancellationToken.None);

    [Fact]
    public async Task TheServerIsCompiledByTheEngineMadeFromSourceAndItsContentPreparedByTheInstalledOne()
    {
        BuildResult result = await Build(BuildKind.LinuxServer);
        result.Succeeded.Should().BeTrue(result.Message);
        result.Message.Should().Be("Build succeeded: The Linux server (Development, 5 MB, " + Path.Combine("G", "Build", "LinuxServer") + ").");
        _workspace.Ran.Select(each => each.Tool).Should().Equal("UnrealEditor-Cmd.exe", "Build.bat", "RunUAT.bat");
        _workspace.Ran[0].Arguments.Should().Contain(["-run=cook", "-targetplatform=LinuxServer", "-nullrhi"]);
        _workspace.Ran[1].Arguments.Should().StartWith(["RaidServer", "Linux", "Development"]);
        _workspace.Ran[2].Arguments.Should().Contain(["-server", "-noclient", "-serverconfig=Development"]);
        _workspace.Ran.Should().OnlyContain(each => each.Environment!["LINUX_MULTIARCH_ROOT"] == Path.Combine("U", "LinuxToolchain", "v26") + Path.DirectorySeparatorChar);
        string start = _workspace.Disk[Path.Combine("G", "Build", "LinuxServer", "run.sh")];
        start.Should().StartWith("#!/bin/sh\n").And.Contain("Raid/Binaries/Linux/RaidServer Raid").And.NotContain("\r");
    }

    /// <summary><b>What breaks if this fails:</b> the server that ships can't start: run.sh looks for the development one (2027-01-02).</summary>
    [Fact]
    public async Task TheReleasedServersStartScriptNamesTheProgramThatIsThere()
    {
        (await Build(BuildKind.LinuxServerRelease)).Message.Should().Contain("(Shipping,");
        _workspace.Disk[Path.Combine("G", "Build", "LinuxServer-Release", "run.sh")].Should().Contain("set -- Raid/Binaries/Linux/RaidServer-Linux-Shipping Raid ");
        _workspace.Disk.Should().ContainKey(Path.Combine("G", "Build", "LinuxServer-Release", "Raid", "Binaries", "Linux", "RaidServer-Linux-Shipping"));
    }

    /// <summary>Both at once take more memory than the build server has. Here they save minutes.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task OnABuildServerTheCodeWaitsForTheContent(bool buildServer, int started)
    {
        TaskCompletionSource ends = new();
        _workspace.IsBuildServer = buildServer;
        _workspace.EditorEnds = ends.Task;
        Task<BuildResult> building = Build(BuildKind.LinuxServer);
        _workspace.Ran.Should().HaveCount(started);
        ends.SetResult();
        (await building).Succeeded.Should().BeTrue();
        _workspace.Ran.Should().HaveCount(3);
    }

    [Fact]
    public async Task AnUnchangedServerIsNotBuiltAgain()
    {
        await Build(BuildKind.LinuxServer);
        _workspace.Ran.Clear();
        (await Build(BuildKind.LinuxServer)).Message.Should().Contain("nothing changed");
        _workspace.Ran.Should().BeEmpty();

        // Changed while it was being built counts as well: what is kept is when the build began.
        _workspace.Changed = _time.GetUtcNow().AddSeconds(1);
        (await Build(BuildKind.LinuxServer)).Succeeded.Should().BeTrue();
        _workspace.Ran.Should().HaveCount(3);
        _said.Should().Contain("Changed since the last server: changed.cpp");
        _workspace.Disk[Path.Combine("G", "Build", "LinuxServer", "built.txt")] = "Development";
        _workspace.Changed = default;
        await Build(BuildKind.LinuxServer);
        _workspace.Ran.Should().HaveCount(6, "a mark of another kind says nothing");
    }

    /// <summary>A target of type Game runs its own server, so the installed engine can compile it. One of type Client can't be.</summary>
    [Theory]
    [InlineData("Game", false, "Windows")]
    [InlineData("Client", true, "WindowsClient")]
    public async Task TheGamesOwnTargetSaysWhichEngineCompilesIt(string type, bool fromSource, string content)
    {
        _workspace.Disk[Path.Combine("G", "Source", "RaidClient.Target.cs")] = "// Not TargetType.Other\n        Type = TargetType." + type + ";\n";
        (await Build(BuildKind.Packaged)).Succeeded.Should().BeTrue();
        _workspace.Ran[0].Arguments.Should().Contain("-targetplatform=" + content);
        _workspace.Ran[2].Arguments.Should().Contain("-target=RaidClient");
        _workspace.Ran[2].Arguments.Contains("-client").Should().Be(fromSource);
        _workspace.Disk.Should().ContainKey(Path.Combine("G", "Build", "WindowsClient", "Raid", "Binaries", "Win64", "RaidClient.exe"));
        (await Build(BuildKind.Release)).Succeeded.Should().BeTrue();
        _workspace.Ran[4].Arguments.Should().StartWith(["RaidClient", "Win64", "Shipping"]);

        _workspace.DeleteFolder(Engine + "_Source");
        BuildResult without = await Build(BuildKind.Release);
        without.Succeeded.Should().Be(!fromSource);
        if (fromSource)
            without.Message.Should().Contain("made from source").And.Contain("UE_SOURCE");
    }

    [Fact]
    public async Task WhatIsWrongIsSaidAndTheLastOneThatWorkedStays()
    {
        string program = Path.Combine("G", "Build", "LinuxServer", "Raid", "Binaries", "Linux", "RaidServer");
        _workspace.Disk[program] = "the last one";
        string maps = Path.Combine("G", "Content", "World", "Maps", "Cave.umap");
        _workspace.Disk[maps] = "";
        (await Build(BuildKind.LinuxServer)).Message.Should().StartWith("Cave.umap isn't in it.").And.Contain("MapsToCook");
        _workspace.Disk.Remove(maps);

        _workspace.Run = Failing("RunUAT.bat", 1, "ERROR: Stage failed: no file\n");
        (await Build(BuildKind.LinuxServer)).Message.Should().Contain("couldn't be put together").And.Contain("Stage failed");
        _workspace.Run = Failing("Build.bat", 6, "A.cpp(3): error C2065: 'x'\n");
        BuildResult code = await Build(BuildKind.LinuxServer);
        code.Message.Should().Contain("code didn't build").And.Contain("error C2065");
        code.LogPath.Should().EndWith("code.log");
        _workspace.Run = Failing("UnrealEditor-Cmd.exe", 1, "[2027][ 1]LogCook: Error: Town is broken\r\n");
        (await Build(BuildKind.LinuxServer)).Message.Should().Contain("content couldn't be prepared").And.Contain("LogCook: Error: Town is broken");
        _workspace.Disk[program].Should().Be("the last one");
    }

    [Fact]
    public async Task AnEditorThatCrashedPreparesTheContentOnceMore()
    {
        int cooks = 0;
        Func<string, IReadOnlyList<string>, int> works = _workspace.Run, crashes = Failing("UnrealEditor-Cmd.exe", 3, "LogWindows: Error: Fatal error!\n");
        _workspace.Run = (tool, arguments) => tool == "UnrealEditor-Cmd.exe" && cooks++ == 0 ? crashes(tool, arguments) : works(tool, arguments);
        (await Build(BuildKind.LinuxServer)).Succeeded.Should().BeTrue();
        cooks.Should().Be(2);
        _said.Should().Contain(each => each.Contains("Trying once more", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWindowsServerIsNeverInIt()
    {
        _workspace.Run = (tool, arguments) =>
        {
            if (tool == "RunUAT.bat")
            {
                Stage(arguments);
                _workspace.Disk[Path.Combine("G", "Saved", "StagedBuilds", "Windows", "Raid", "Binaries", "Win64", "RaidServer.exe")] = "";
            }
            return 0;
        };
        (await Build(BuildKind.Release)).Message.Should().Contain("builtInServer");
    }

    /// <summary><b>What breaks if this fails:</b> nobody can play alone: the game starts a server that isn't there, or one from an older build.</summary>
    [Theory]
    [InlineData(BuildKind.Packaged, "WindowsClient", "Development", "RaidServer.exe")]
    [InlineData(BuildKind.Release, "Release", "Shipping", "RaidServer-Win64-Shipping.exe")]
    public async Task AGameThatStartsItsOwnServerHasItInItsFolder(BuildKind kind, string folder, string configuration, string program)
    {
        GameProject alone = Game with { Manifest = GameManifest.Parse("""{ "builtInServer": true }""").Manifest! };
        BuildResult result = await Build(kind, alone);
        result.Message.Should().Contain("The Windows game with its own server (" + configuration);
        result.Logs.Should().HaveCount(6);
        _workspace.Ran.Should().HaveCount(6);
        _workspace.Ran[0].Arguments.Should().Contain("-targetplatform=WindowsServer");
        _workspace.Ran[1].Arguments.Should().StartWith(["RaidServer", "Win64", configuration]);
        _workspace.Ran[2].Arguments.Should().Contain(["-server", "-noclient", "-serverplatform=Win64", "-serverconfig=" + configuration]);
        string server = Path.Combine("G", "Build", folder, "Server", "Raid", "Binaries", "Win64", program);
        _workspace.Disk.Should().ContainKey(server);

        // Once more: the staged game still has the last one in it, which is no server of somebody else's.
        (await Build(kind, alone)).Succeeded.Should().BeTrue();
        _workspace.Disk.Should().ContainKey(server);
        (await Build(kind)).Succeeded.Should().BeTrue();
        _workspace.Disk.Should().NotContainKey(server);
        (await Build(BuildKind.LinuxServer, alone)).Succeeded.Should().BeTrue("a networked server stays a Linux one");

        _workspace.Disk.Remove(Path.Combine("G", "Source", "RaidServer.Target.cs"));
        (await Build(kind, alone)).Message.Should().Contain("has no server");
    }

    /// <summary><b>What breaks if this fails:</b> players get a game that anybody can steer from outside, or a development game can't be driven and nobody knows why.</summary>
    [Theory]
    [InlineData(BuildKind.Release)]
    [InlineData(BuildKind.LinuxServerRelease)]
    public async Task TheKitIsInADevelopmentGameAndInNoRelease(BuildKind release)
    {
        GameProject withKit = Game with { HasKit = true };
        _program = "x" + System.Text.Encoding.UTF8.GetString(System.Text.Encoding.Unicode.GetBytes(GameProject.UnrealKit));
        (await Build(release, withKit)).Message.Should().Contain("contains NetWatchr's kit; it must not");
        (await Build(BuildKind.Packaged, withKit)).Succeeded.Should().BeTrue();
        _program = "a OddAcreNetWatchr, as the compiler writes it";
        (await Build(release, Game)).Message.Should().Contain("it must not", "a kit somebody took out of the project may still be in the program");
        _program = "a game's own, which reads -telemetrySessions=";
        (await Build(release, Game)).Message.Should().Contain("contains NetWatchr's telemetry");
        _program = "nothing";
        (await Build(release, withKit)).Succeeded.Should().BeTrue();
        (await Build(BuildKind.LinuxServer, withKit)).Message.Should().Contain("has no kit in it, though the game does");
        (await Build(BuildKind.LinuxServer, Game)).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task WhatAGameHasNotGotIsSaidFirst()
    {
        _workspace.Disk.Remove(Path.Combine("G", "Source", "RaidServer.Target.cs"));
        (await Build(BuildKind.LinuxServer)).Message.Should().Contain("has no server");
        (await Build(BuildKind.Il2Cpp)).Message.Should().Contain("Only Unity");
        (await Build(BuildKind.Release, Game with { EngineFolder = "" })).Message.Should().Contain("isn't installed");
        _workspace.Ran.Should().BeEmpty();
    }

    /// <summary>A session runs the development build, so a release made for one would only look as if it were played.</summary>
    [Fact]
    public async Task ASessionNeverStartsWithARelease()
    {
        BuildResult result = await new GameBuilder(_workspace, _time, new DiagLog(new NoLog(), new LogRedactor())).BuildForSessionsAsync(Game, BuildKind.Release, null, CancellationToken.None);
        result.Succeeded.Should().BeFalse();
        _workspace.Ran.Should().BeEmpty();
        PlayRules.BuildFor(Game with { Networked = false }, Backend.Mono).Should().Be(BuildKind.Development);
    }

    private Func<string, IReadOnlyList<string>, int> Failing(string which, int exitCode, string said) => (tool, arguments) =>
    {
        if (tool != which)
            return 0;
        string log = tool switch
        {
            "Build.bat" => arguments[^1]["-Log=".Length..],
            "RunUAT.bat" => Path.Combine(_workspace.Ran[^1].Environment!["uebp_LogFolder"], "Log.txt"),
            _ => arguments[^1]["-abslog=".Length..],
        };
        _workspace.Disk[log] = said;
        return exitCode;
    };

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
}
