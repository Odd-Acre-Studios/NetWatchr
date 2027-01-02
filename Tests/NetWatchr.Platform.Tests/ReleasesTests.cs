using System.Diagnostics;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform.Tests;

/// <summary>
/// With a pretend butler and gh, and a git repository of its own as the remote: nothing leaves this computer.
/// <b>What breaks if these fail:</b> a build goes to players that shouldn't, one goes twice, or a key is shown.
/// </summary>
public sealed class ReleasesTests : IDisposable
{
    private const string Key = "not-a-real-key";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _variables;
    private readonly GameProject _game;
    private readonly string _build;
    private readonly string _commit;
    private readonly List<string> _said = [];
    private int _fetched;

    public ReleasesTests()
    {
        _game = new GameProject(Path.Combine(_folder, "game"), "Example", "", "0.2.0", "6000.7.0f1", false, "X.Tooling");
        _build = Path.Combine(_folder, "taken");
        Write("game/ProjectSettings/ProjectSettings.asset", "  bundleVersion: 0.2.0\n");
        Write("taken/Example.exe", "program");
        Write("taken/Example_Data/a.txt", "a");
        // Each writes down what it was asked, and what it read.
        Write("butler.cmd", "@echo off\r\necho %* >> \"%~dp0butler.txt\"\r\ndir /s /b \"%~2\" >> \"%~dp0butler.txt\"\r\nif exist \"%~dp0refuse\" exit /b 1\r\nexit /b 0\r\n");
        Write("gh.cmd", "@echo off\r\necho %* >> \"%~dp0gh.txt\"\r\nif \"%1\"==\"repo\" echo Odd/Game\r\nif \"%1\"==\"secret\" findstr \"^\" > \"%~dp0secret.txt\"\r\nexit /b 0\r\n");
        Directory.CreateDirectory(Path.Combine(_folder, "remote"));
        Git("remote", "init", "-q", "--bare");
        Git("game", "init", "-q");
        Git("game", "remote", "add", "origin", Path.Combine(_folder, "remote"));
        Git("game", "add", "-A");
        _commit = Git("game", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit-tree", Git("game", "write-tree"), "-m", "t");
        _variables = new()
        {
            ["GITHUB_ACTIONS"] = "true",
            ["GITHUB_REF"] = "refs/heads/main",
            ["GITHUB_EVENT_NAME"] = "push",
            ["GITHUB_SHA"] = _commit,
            [ReleaseRules.TargetName] = "studio/example",
            [ReleaseRules.KeyName] = Key,
        };
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    private Releases Ours => new(name => _variables.GetValueOrDefault(name), _ =>
    {
        _fetched++;
        return Path.Combine(_folder, "butler.cmd");
    }, Path.Combine(_folder, "gh.cmd"));

    private CheckEnd Publish(bool dryRun = false)
    {
        CheckEnd end = Ours.Publish(_game, _build, dryRun, _said.Add);
        string.Join(' ', [.. end.Said, .. _said]).Should().NotContain(Key);
        return end;
    }

    private string Asked(string program) => File.Exists(Path.Combine(_folder, program + ".txt")) ? File.ReadAllText(Path.Combine(_folder, program + ".txt")) : "";

    [Fact]
    public void ATestedBuildIsUploadedOnceAndThenTagged()
    {
        Ours.Check(_game).Release.Should().BeTrue();
        CheckEnd end = Publish();
        end.Ok.Should().BeTrue(string.Join(' ', end.Said));
        Asked("butler").Should().Contain("studio/example:windows --userversion 0.2.0").And.NotContain(Key);
        Git("remote", "rev-parse", "refs/tags/v0.2.0").Should().Be(_commit);

        Ours.Check(_game).Release.Should().BeFalse();
        Publish().Said[0].Should().Contain("released already");
        _fetched.Should().Be(1);
    }

    [Fact]
    public void WhatItsMakersKeepIsLeftOut()
    {
        Write("taken/Example_BurstDebugInformation_DoNotShip/secret.txt", "ours");
        Publish().Ok.Should().BeTrue();
        Asked("butler").Should().Contain("Example.exe").And.NotContain("secret.txt");
        File.Exists(Path.Combine(_build, "Example_BurstDebugInformation_DoNotShip", "secret.txt")).Should().BeTrue();
    }

    [Theory]
    [InlineData("GITHUB_ACTIONS", "", "only CI releases")]
    [InlineData("GITHUB_EVENT_NAME", "pull_request", "only a push to main")]
    [InlineData("ITCH_TARGET", "", "no itch.io page")]
    [InlineData("BUTLER_API_KEY", "", "BUTLER_API_KEY isn't set")]
    [InlineData("GITHUB_SHA", "", "GITHUB_SHA isn't set")]
    public void NothingIsSentWhenSomethingIsMissing(string name, string value, string why)
    {
        _variables[name] = value;
        Publish().Said[^1].Should().StartWith("FAIL: ").And.Contain(why);
        _fetched.Should().Be(0);
        Git("remote", "tag").Should().BeEmpty();
    }

    [Fact]
    public void ADevelopmentBuildIsNotSent()
    {
        Write("taken/Example_Data/Managed/X.Tooling.Telemetry.dll", "telemetry");
        Publish().Said[0].Should().Contain("development build");
        _fetched.Should().Be(0);
    }

    [Fact]
    public void AGamesOwnTelemetryOfAnotherNameIsNotSentEither()
    {
        File.WriteAllText(Write("taken/Example_Data/Managed/X.Own.dll", ""), "x-telemetrySessions", System.Text.Encoding.Unicode);
        Publish().Said[0].Should().Contain("X.Own.dll").And.Contain("development build");
        _fetched.Should().Be(0);
    }

    [Fact]
    public void AFailedUploadLeavesNoTagSoTheNextRunTriesAgain()
    {
        string refuse = Write("refuse", "");
        Publish().Said[0].Should().Contain("couldn't upload").And.Contain("tries again");
        Git("remote", "tag").Should().BeEmpty();
        File.Delete(refuse);
        Publish().Ok.Should().BeTrue();
    }

    [Fact]
    public void ADryRunSendsNothingFromAnyComputer()
    {
        _variables.Clear();
        Write("taken/Example_BurstDebugInformation_DoNotShip/a.txt", "ours");
        CheckEnd end = Publish(dryRun: true);
        end.Ok.Should().BeTrue();
        end.Said.Should().Contain("Stays behind: Example_BurstDebugInformation_DoNotShip").And.Contain(each => each.Contains("2 files", StringComparison.Ordinal) && each.Contains("Nothing was sent", StringComparison.Ordinal));
        _fetched.Should().Be(0);
        Git("remote", "tag").Should().BeEmpty();
    }

    [Fact]
    public void WhenTheTagsCannotBeReadNothingIsDecided()
    {
        Git("game", "remote", "set-url", "origin", Path.Combine(_folder, "gone"));
        Ours.Check(_game).Release.Should().BeNull();
        Publish().Ok.Should().BeFalse();
        _fetched.Should().Be(0);
    }

    [Fact]
    public void SetupGivesTheKeyOnlyToGitHub()
    {
        CheckEnd end = Ours.Setup(_game.Folder, "studio/example", () => Key);
        end.Ok.Should().BeTrue(string.Join(' ', end.Said));
        File.ReadAllText(Path.Combine(_folder, "secret.txt")).Trim().Should().Be(Key);
        Asked("gh").Should().Contain("secret set BUTLER_API_KEY --repo Odd/Game").And.Contain("variable set ITCH_TARGET --body studio/example --repo Odd/Game").And.NotContain(Key);
        string.Join(' ', end.Said).Should().NotContain(Key).And.Contain("gh secret delete");
    }

    [Fact]
    public void SetupAsksForNoKeyItCannotUseAndChangesNothingWithoutOne()
    {
        Ours.Setup(_game.Folder, "studio", () => throw new InvalidOperationException("asked")).Ok.Should().BeFalse();
        Ours.Setup(_game.Folder, "studio/example", () => " ").Said[0].Should().Contain("Nothing was changed");
        Asked("gh").Should().NotContain("secret").And.NotContain("variable");
    }

    private string Write(string path, string text)
    {
        string file = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private string Git(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("git") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "-C", Path.Combine(_folder, folder) }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using Process git = Process.Start(start)!;
        string said = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        git.ExitCode.Should().Be(0);
        return said;
    }
}
