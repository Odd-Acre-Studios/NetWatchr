using System.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> something other than the tested build is released, or a version is asked for that never ships.</summary>
public sealed class HandoversTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly GameProject _game;

    public HandoversTests()
    {
        _game = new GameProject(Path.Combine(_folder, "game"), "Example", "", "0.1.0", "6000.7.0f1", true, "X.Tooling");
        Write("game/Build/Win64/Example.exe", "program");
        Write("game/Build/Win64/Example_Data/Managed/X.Game.dll", "code");
        Write("game/Build/Win64/Example_BurstDebugInformation_DoNotShip/a.txt", "ours");
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    private string Write(string path, string text)
    {
        string file = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private Handovers Ours(string run = "12") => new(Path.Combine(_folder, "shared"), "Odd/Game", run, TimeProvider.System);

    private string Shared(string path) => Path.Combine(_folder, "shared", "Odd_Game", path);

    private string Given()
    {
        (string? hash, IReadOnlyList<string> said) = Ours().Give(_game, HandoverFor.Release);
        hash.Should().NotBeNull(string.Join(' ', said));
        return hash!;
    }

    [Fact]
    public void TheReleaseArrivesAsItWasTested()
    {
        string to = Path.Combine(_folder, "taken");
        (bool ok, IReadOnlyList<string> said) = Ours().Take(to, HandoverFor.Release, Given());
        ok.Should().BeTrue(string.Join(' ', said));
        said.Should().ContainSingle().Which.Should().Contain("2 files");
        Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(to, each).Replace('\\', '/')).Should()
            .BeEquivalentTo("Example.exe", "Example_Data/Managed/X.Game.dll");
    }

    [Theory]
    [InlineData("build/Example.exe", "changed", "isn't the one that was tested")]
    [InlineData("build/more.dll", "added", "isn't the one that was tested")]
    [InlineData("sha256.txt", "another list", "isn't the one that was given")]
    public void AChangedBuildIsNotTakenAndNothingOfItStays(string path, string text, string why)
    {
        string hash = Given(), to = Path.Combine(_folder, "taken");
        Write("shared/Odd_Game/12-release/" + path, text);
        (bool ok, IReadOnlyList<string> said) = Ours().Take(to, HandoverFor.Release, hash);
        ok.Should().BeFalse();
        said[^1].Should().StartWith("FAIL: ").And.Contain(why).And.Contain("Re-run all jobs");
        Directory.Exists(to).Should().BeFalse();
    }

    [Fact]
    public void AFileThatIsGoneIsNoticedToo()
    {
        string hash = Given();
        File.Delete(Shared("12-release/build/Example.exe"));
        Ours().Take(Path.Combine(_folder, "taken"), HandoverFor.Release, hash).Said[0].Should().StartWith("tested: ").And.EndWith("Example.exe");
    }

    [Fact]
    public void AnotherRunsBuildOrAFolderInUseIsNotTaken()
    {
        string hash = Given();
        Ours("13").Take(Path.Combine(_folder, "taken"), HandoverFor.Release, hash).Said.Should().ContainSingle().Which.Should().Contain("there is no build");
        string kept = Write("mine/save.txt", "mine");
        Ours().Take(Path.GetDirectoryName(kept)!, HandoverFor.Release, hash).Said[0].Should().Contain("isn't empty");
        File.ReadAllText(kept).Should().Be("mine");
    }

    /// <summary>A game's development build is in the same folder as its release.</summary>
    [Fact]
    public void ADevelopmentBuildIsNeverHandedOverAsARelease()
    {
        Write("game/Build/Win64/Example_Data/Managed/X.Tooling.Telemetry.dll", "telemetry");
        Ours().Give(_game, HandoverFor.Release).Said.Should().ContainSingle().Which.Should().Contain("contains NetWatchr's telemetry");
        Directory.Exists(Shared("")).Should().BeFalse();
    }

    [Fact]
    public void AnUnrealReleaseWithTelemetryIsNeverHandedOver()
    {
        GameProject raid = _game with { Engine = GameEngine.Unreal, ProjectName = "Raid" };
        Write("game/Build/Release/RaidClient.exe", "starts the other");
        string program = Write("game/Build/Release/Raid/Binaries/Win64/RaidClient-Win64-Shipping.exe", "x");
        File.WriteAllText(program, "x-telemetrySessions=", System.Text.Encoding.Unicode);
        Ours().Give(raid, HandoverFor.Release).Said.Should().ContainSingle().Which.Should().Contain("contains NetWatchr's telemetry");
        File.WriteAllText(program, "x");
        Ours().Give(raid, HandoverFor.Release).Hash.Should().NotBeNull();
    }

    [Fact]
    public void ACheckKeepsEachThingInItsPlace()
    {
        foreach (string build in new[] { "LinuxServer", "LinuxClient" })
        {
            Write("game/Build/" + build + "/Example.x86_64", "program");
            Write("game/Build/" + build + "/Example_Data/Managed/X.Tooling.Telemetry.dll", "telemetry");
        }
        Write("game/netwatchr.json", "{}");
        string? hash = Ours().Give(_game, HandoverFor.Check).Hash;
        string to = Path.Combine(_folder, "taken");
        Ours().Take(to, HandoverFor.Check, hash!).Ok.Should().BeTrue();
        File.Exists(Path.Combine(to, "Build", "LinuxServer", "Example.x86_64")).Should().BeTrue();
        File.Exists(Path.Combine(to, "netwatchr.json")).Should().BeTrue();
    }

    [Fact]
    public void HandoversOfYesterdayAreRemovedAndNothingElseIs()
    {
        foreach (string name in new[] { "9", "10-win64", "11-release", "notes" })
        {
            Write("shared/Odd_Game/" + name + "/a.txt", "");
            Directory.SetLastWriteTimeUtc(Shared(name), DateTime.UtcNow.AddHours(name == "11-release" ? -23 : -25));
        }
        Given();
        Directory.GetDirectories(Shared("")).Select(Path.GetFileName).Should().BeEquivalentTo("11-release", "12-release", "notes");
    }

    [Fact]
    public void AVersionIsRaisedOnceAndNeverToOneThatWasReleased()
    {
        string remote = Path.Combine(_folder, "remote");
        Directory.CreateDirectory(remote);
        Git(remote, "init", "-q");
        string tree = Git(remote, "hash-object", "-t", "tree", "-w", "--stdin");
        string commit = Git(remote, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit-tree", tree, "-m", "t");
        Git(remote, "update-ref", "refs/tags/v0.1.0", commit);
        string settings = Write("game/ProjectSettings/ProjectSettings.asset", "  bundleVersion: 0.1.0\r\n  other: \u00e9\r\n");
        Git(_game.Folder, "init", "-q");

        ProjectVersions.Raise(_game, VersionPart.Patch, null).Said.Should().ContainSingle().Which.Should().Contain("can't tell which versions are released");
        Git(_game.Folder, "remote", "add", "origin", remote);
        CheckEnd raised = ProjectVersions.Raise(_game, VersionPart.Minor, null);
        raised.Ok.Should().BeTrue(string.Join(' ', raised.Said));
        raised.Said[0].Should().StartWith("Version 0.1.0 -> 0.2.0.");
        File.ReadAllText(settings).Should().Be("  bundleVersion: 0.2.0\r\n  other: \u00e9\r\n");

        Git(remote, "update-ref", "refs/tags/v0.2.1", commit);
        ProjectVersions.Raise(_game, VersionPart.Patch, null).Said[0].Should().Contain("0.2.1 was released already");
        File.ReadAllText(settings).Should().Contain("0.2.0");
    }

    private static string Git(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(folder);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process git = Process.Start(start)!;
        git.StandardInput.Close();
        string said = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        git.ExitCode.Should().Be(0);
        return said;
    }
}
