using Microsoft.Extensions.Time.Testing;
using NetWatchr.Core.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary><b>What breaks if these fail:</b> a release ships with a door into the game, a build that isn't there is called good, or every build in CI starts from nothing.</summary>
public sealed class UnityBuildTests
{
    private const string Split = """
        { "ours": "X.", "assemblies": [ { "name": "X.S", "role": "composition-server" }, { "name": "X.C", "role": "composition-client" }, { "name": "X.G", "role": "composition" } ] }
        """;

    private static readonly GameProject Game = new("G", "Example", "Odd Acre Studios", "0.1.0", "6000.7.0f1", true, "X.Tooling");
    private readonly MemoryWorkspace _workspace = new();

    private void Program(string folder, string extension, params string[] assemblies)
    {
        string full = Path.Combine("G", "Build", folder);
        _workspace.Disk[Path.Combine(full, "Example" + extension)] = "program";
        foreach (string assembly in assemblies)
            _workspace.Disk[Path.Combine(full, "Example_Data", "Managed", assembly + ".dll")] = "code of " + assembly;
    }

    [Theory]
    [InlineData(BuildKind.Development, "Win64", ".exe", true)]
    [InlineData(BuildKind.LinuxServer, "LinuxServer", ".x86_64", true)]
    [InlineData(BuildKind.LinuxClient, "LinuxClient", ".x86_64", true)]
    [InlineData(BuildKind.Release, "Win64", ".exe", false)]
    [InlineData(BuildKind.LinuxServerRelease, "Win64/LinuxServer", ".x86_64", false)]
    public void TelemetryIsInDevelopmentBuildsAndInNoOther(BuildKind kind, string folder, string extension, bool development)
    {
        folder = folder.Replace('/', Path.DirectorySeparatorChar);
        UnityBuildCheck.Problem(Game, kind, _workspace).Should().Contain("there is no Example" + extension);
        Program(folder, extension);
        string? without = UnityBuildCheck.Problem(Game, kind, _workspace);
        Program(folder, extension, "X.Tooling.Telemetry");
        string? with = UnityBuildCheck.Problem(Game, kind, _workspace);
        (development ? with : without).Should().BeNull();
        (development ? without : with).Should().Contain("NetWatchr's telemetry");
    }

    /// <summary>
    /// A game's own telemetry had a name of its own: a release with it passed, and a good development build was refused for a name that never was (2027-01-02).
    /// </summary>
    [Fact]
    public void TelemetryIsKnownWhateverItIsCalled()
    {
        Program("Win64", ".exe", "X.Own");
        Program("LinuxServer", ".x86_64");
        string own = Path.Combine("G", "Build", "Win64", "Example_Data", "Managed", "X.Own.dll");
        UnityBuildCheck.Problem(Game, BuildKind.Release, _workspace).Should().BeNull();
        UnityBuildCheck.Problem(Game, BuildKind.LinuxServer, _workspace).Should().Contain("kit install").And.NotContain("X.Tooling");
        _workspace.Disk[own] = "reads -telemetrySessions";
        UnityBuildCheck.Problem(Game, BuildKind.Release, _workspace).Should().Contain("telemetry (X.Own.dll); it must not");
        UnityBuildCheck.Problem(Game, BuildKind.Development, _workspace).Should().BeNull();
        UnityBuildCheck.Problem(Game with { HasKit = true }, BuildKind.Development, _workspace).Should().Contain("missing NetWatchr's kit");
    }

    [Fact]
    public void AnIl2CppBuildIsReadFromItsListOfNames()
    {
        Program("Win64-IL2CPP", ".exe");
        string names = Path.Combine("G", "Build", "Win64-IL2CPP", "Example_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
        _workspace.Disk[names] = "X.Game DebugPanel";
        UnityBuildCheck.Problem(Game, BuildKind.Il2Cpp, _workspace).Should().BeNull();
        UnityBuildCheck.Problem(Game with { Manifest = GameManifest.None with { DevelopmentOnly = ["DebugPanel"] } }, BuildKind.Il2Cpp, _workspace).Should().Contain("DebugPanel");
        _workspace.Disk[names] = "X.Tooling.Telemetry";
        UnityBuildCheck.Problem(Game, BuildKind.Il2Cpp, _workspace).Should().Contain("it must not");
    }

    [Theory]
    [InlineData("X.Tooling.Testing")]
    [InlineData("DebugPanel")]
    public void WhatTheGameKeepsToDevelopmentIsInNoReleaseAndIsNoticedWhenRenamed(string name)
    {
        GameProject game = Game with { Manifest = GameManifest.Parse("{ \"developmentOnly\": [\"" + name + "\"] }").Manifest! };
        string managed = Path.Combine("G", "Build", "Win64", "Example_Data", "Managed");
        Program("Win64", ".exe");
        UnityBuildCheck.Problem(game, BuildKind.Release, _workspace).Should().BeNull();
        _workspace.Disk[Path.Combine(managed, name.Contains('.', StringComparison.Ordinal) ? name + ".dll" : "X.Game.dll")] = "class DebugPanel";
        UnityBuildCheck.Problem(game, BuildKind.Release, _workspace).Should().Contain(name);

        Program("Win64", ".exe", "X.Tooling.Telemetry");
        UnityBuildCheck.Problem(game, BuildKind.Development, _workspace).Should().BeNull();
        Program("LinuxServer", ".x86_64", "X.Tooling.Telemetry");
        UnityBuildCheck.Problem(game, BuildKind.LinuxServer, _workspace).Should().BeNull("a server may do without it");
        _workspace.DeleteFolder(managed);
        Program("Win64", ".exe", "X.Tooling.Telemetry");
        UnityBuildCheck.Problem(game, BuildKind.Development, _workspace).Should().Contain("another name");
    }

    [Fact]
    public void AGameWithAServerPartHasEachPartOnlyWhereItBelongs()
    {
        _workspace.Disk[Path.Combine("G", "architecture/modules.json")] = Split;
        Program("Win64", ".exe", "X.C");
        UnityBuildCheck.Problem(Game, BuildKind.Release, _workspace).Should().Contain("there is no Example.exe in").And.Contain("Server");
        Program(Path.Combine("Win64", "Server"), ".exe", "X.S");
        UnityBuildCheck.Problem(Game, BuildKind.Release, _workspace).Should().BeNull();
        Program("Win64", ".exe", "X.S");
        UnityBuildCheck.Problem(Game, BuildKind.Release, _workspace).Should().Contain("contains X.S");
        Program("LinuxServer", ".x86_64", "X.Tooling.Telemetry");
        UnityBuildCheck.Problem(Game, BuildKind.LinuxServer, _workspace).Should().Contain("is missing X.S");
    }

    [Theory]
    [InlineData("""{ "developmentOnly": "A" }""")]
    [InlineData("""{ "developmentOnly": [1] }""")]
    [InlineData("""{ "developmentOnly": [" "] }""")]
    public void DevelopmentOnlyIsAListOfNames(string json) => GameManifest.Parse(json).Problem.Should().Contain("developmentOnly");

    [Theory]
    [InlineData(BuildKind.LinuxServerRelease, "PerformReleaseLinuxServerBuild", "Linux64", true)]
    [InlineData(BuildKind.LinuxClient, "PerformLinuxClientBuild", "Linux64", false)]
    [InlineData(BuildKind.Il2Cpp, "PerformIl2CppBuild", "Win64", false)]
    public void TheEditorOpensOnWhatItBuilds(BuildKind kind, string method, string target, bool server)
    {
        IReadOnlyList<string> arguments = GameBuilder.Arguments(Game, kind, "l", burst: true);
        arguments.Should().ContainInConsecutiveOrder("-buildTarget", target).And.Contain("X.Tooling.Editor.BuildScript." + method);
        arguments.Contains("-standaloneBuildSubtarget").Should().Be(server);
    }

    private Task<BuildResult> Build(BuildKind kind, string log, int exitCode = 0)
    {
        _workspace.Run = (_, arguments) =>
        {
            _workspace.Disk[arguments[^1]] = log;
            return exitCode;
        };
        return new GameBuilder(_workspace, new FakeTimeProvider(), new DiagLog(new NoLog(), new LogRedactor())).BuildAsync(Game, kind, null, CancellationToken.None);
    }

    [Fact]
    public async Task ABuildThatCannotBeMadeSaysWhy()
    {
        (await Build(BuildKind.LinuxServerRelease, "")).Message.Should().Contain("Make the release first");
        (await Build(BuildKind.Packaged, "")).Message.Should().Contain("Only Unreal");
        _workspace.Ran.Should().BeEmpty();
        (await Build(BuildKind.LinuxClient, "Successfully resolved entitlement details\nexecuteMethod method 'PerformLinuxClientBuild' in class 'X.Tooling.Editor.BuildScript' could not be found.\n", 1))
            .Message.Should().Contain("has no method PerformLinuxClientBuild");
        Program("Win64", ".exe");
        (await Build(BuildKind.Release, "Successfully resolved entitlement details\n")).Message.Should().Contain("has no line");
    }

    private const string Library = "G/Library/netwatchr-target.txt";

    private static string P(string path) => path.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>Which Library each folder is, by the file that a real one would have been imported into.</summary>
    [Fact]
    public async Task OnABuildServerEachTargetKeepsItsLibrary()
    {
        _workspace.Disk[P("G/Library/imported")] = "windows";
        await Build(BuildKind.LinuxServer, "");
        _workspace.Disk.Should().NotContainKey(P(Library), "only a build server does this");

        _workspace.IsBuildServer = true;
        await Build(BuildKind.LinuxServer, "");
        _workspace.Disk[P("G/Library-Win64/imported")].Should().Be("windows");
        _workspace.Disk[P("G/Library-Win64/.gitignore")].Should().Be("*\n");
        _workspace.Disk[P("G/Library/imported")].Should().Be("windows", "the first one starts from a copy");
        _workspace.Disk[P(Library)].Should().Be("Linux64");

        _workspace.Disk[P("G/Library/imported")] = "linux";
        await Build(BuildKind.Release, "");
        (_workspace.Disk[P("G/Library/imported")], _workspace.Disk[P("G/Library-Linux64/imported")], _workspace.Disk[P(Library)]).Should().Be(("windows", "linux", "Win64"));
        await Build(BuildKind.LinuxClient, "");
        (_workspace.Disk[P("G/Library/imported")], _workspace.Disk[P("G/Library-Win64/imported")], _workspace.Disk[P(Library)]).Should().Be(("linux", "windows", "Linux64"));
    }

    [Fact]
    public async Task ALibraryThatCannotBeMovedIsUsedAsItIs()
    {
        _workspace.IsBuildServer = true;
        _workspace.Disk[P("G/Library/imported")] = "windows";
        _workspace.Held.Add(P("G/Library"));
        await Build(BuildKind.LinuxServer, "");
        _workspace.Ran.Should().ContainSingle("the build goes on");
        _workspace.Disk[P("G/Library/imported")].Should().Be("windows");
    }

    /// <summary>A run that was stopped between the two renames, and one from a script that used another mark.</summary>
    [Fact]
    public async Task AHalfDoneSwapIsPutRight()
    {
        _workspace.IsBuildServer = true;
        _workspace.Disk[P("G/Library-Win64/imported")] = "windows";
        await Build(BuildKind.Release, "");
        _workspace.Disk[P("G/Library/imported")].Should().Be("windows");

        _workspace.DeleteFolder(P("G/Library"));
        _workspace.Disk[P("G/Library/imported")] = "linux";
        _workspace.Disk[P("G/Library-Win64/imported")] = "windows";
        await Build(BuildKind.Release, "");
        (_workspace.Disk[P("G/Library/imported")], _workspace.Disk[P("G/Library-Linux64/imported")]).Should().Be(("windows", "linux"));
    }

    private sealed class NoLog : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }
}
