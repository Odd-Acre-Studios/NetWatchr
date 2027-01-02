using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetWatchr.Cli.Tests;

/// <summary>The real netwatchr-cli, run as CI and headless runs will run it: a process, its output and exit code.</summary>
public sealed class CliTests
{
    private static (int ExitCode, string Output) Run(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "netwatchr-cli.dll"));
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    [Fact]
    public void VersionPrintsTheBuildsVersion()
    {
        (int exitCode, string output) = Run("version");
        exitCode.Should().Be(0);
        output.Trim().Should().Be("NetWatchr " + Commands.VersionCommand.Version);
        Commands.VersionCommand.Version.Should().MatchRegex(@"^\d+\.\d+\.\d+$");
    }

    [Fact]
    public void AnUnknownCommandFails()
    {
        (int exitCode, _) = Run("no-such-command");
        exitCode.Should().NotBe(0);
    }

    /// <summary><b>What breaks if this fails:</b> a project's CI passes with a check that found something, or never ran.</summary>
    [Fact]
    public void AProjectCheckThatFindsSomethingOrCannotRunFails()
    {
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using (Process git = Process.Start(new ProcessStartInfo("git", ["init", "-q", folder]) { UseShellExecute = false })!)
                git.WaitForExit();
            File.WriteAllText(Path.Combine(folder, "a.md"), "fine");
            Run("spelling", folder).Should().Be((0, "US English: OK (1 files, " + NetWatchr.Core.Projects.SpellingCheck.Ours.Words + " words)." + Environment.NewLine));
            File.WriteAllText(Path.Combine(folder, "a.md"), "col" + "our");
            (int exitCode, string output) = Run("spelling", folder);
            exitCode.Should().Be(1);
            output.Should().Contain("a.md:1  col" + "our -> color").And.Contain("FAIL: 1 British spelling(s)");
            (exitCode, output) = Run("architecture", folder);
            exitCode.Should().Be(1);
            output.Should().Contain("isn't a Unity or Unreal project");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary><b>What breaks if this fails:</b> the CLI finds games differently from the app's Games page (0.18.0).</summary>
    [Fact]
    public void GamesListsTheProjectsWithAManifest()
    {
        string root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "example");
        Directory.CreateDirectory(Path.Combine(game, "ProjectSettings"));
        File.WriteAllText(Path.Combine(game, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.7.0f1\n");
        File.WriteAllText(Path.Combine(game, "ProjectSettings", "ProjectSettings.asset"), "PlayerSettings:\n  productName: Example Game\n  bundleVersion: 0.2.0\n");
        File.WriteAllText(Path.Combine(game, "netwatchr.json"), """{"checks": ["confirmed"]}""");
        try
        {
            (int exitCode, string output) = Run("games", root);
            exitCode.Should().Be(0);
            output.Should().Contain("Example Game 0.2.0").And.Contain("checks: confirmed");
            Run("games", Path.Combine(root, "example")).Output.Should().Contain("No games found");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary><b>What breaks if this fails:</b> a Godot game is handed to Unity's builder, which fails with nonsense.</summary>
    [Fact]
    public void AGodotGameIsListedAndBuildingItIsRefusedWithTheReason()
    {
        string root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "garden");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "project.godot"), "config/name=\"Garden\"\nconfig/features=PackedStringArray(\"4.7\")\n");
        File.WriteAllText(Path.Combine(game, "netwatchr.json"), "{}");
        try
        {
            Run("games", root).Output.Should().Contain("Garden ? (Godot 4.7");
            (int exitCode, string output) = Run("build", game);
            exitCode.Should().Be(1);
            output.ReplaceLineEndings(" ").Should().Contain("can't build or start Godot games yet");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary><b>What breaks if this fails:</b> a game is started for steps it can't do, or in the world somebody plays in.</summary>
    [Fact]
    public void AnUnrealGameGetsItsOwnKitAndItsReleaseIsntDriven()
    {
        string game = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, "Config"));
        File.WriteAllText(Path.Combine(game, "Raid.uproject"), """{"EngineAssociation":"5.9"}""");
        File.WriteAllText(Path.Combine(game, "Config", "DefaultGame.ini"), "[/Script/EngineSettings.GeneralProjectSettings]\nProjectName=Driven Test Raid\nProjectVersion=0.0.1\n");
        File.WriteAllText(Path.Combine(game, "netwatchr.json"), "{}");
        try
        {
            Run("drive", game, "shot").Output.ReplaceLineEndings(" ").Should().Contain("doesn't have NetWatchr's kit");
            Run("kit", "install", game).ExitCode.Should().Be(0);
            Run("kit", "check", game).ExitCode.Should().Be(0);
            File.Exists(Path.Combine(game, "Plugins", "OddAcreNetWatchr", "OddAcreNetWatchr.uplugin")).Should().BeTrue();
            Run("drive", game, "shot", "--package").Output.ReplaceLineEndings(" ").Should().Contain("build --only package first");
            (int exitCode, string output) = Run("drive", game, "shot", "--release");
            exitCode.Should().Be(1);
            output.ReplaceLineEndings(" ").Should().Contain("An Unreal release can't be driven");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public void DriveRefusesBeforeAnythingStarts()
    {
        string game = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, "ProjectSettings"));
        File.WriteAllText(Path.Combine(game, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.0.0f1\n");
        File.WriteAllText(Path.Combine(game, "ProjectSettings", "ProjectSettings.asset"), "PlayerSettings:\n  companyName: Odd Acre Studios\n  productName: Driven Test Farm\n  bundleVersion: 0.0.1\n");
        File.WriteAllText(Path.Combine(game, "netwatchr.json"), "{}");
        try
        {
            Run("drive", game, "shot").Output.ReplaceLineEndings(" ").Should().Contain("doesn't have NetWatchr's kit");
            Run("kit", "check", game).Output.Should().Contain("isn't in this game");
            Run("kit", "install", game).ExitCode.Should().Be(0);
            Run("kit", "check", game).ExitCode.Should().Be(0);
            Run("drive", game).Output.Should().Contain("Give the steps");
            Run("drive", game, "shot", "--size", "big").Output.Should().Contain("--size is");
            Run("drive", game, "shot", "--player-arg=-saveFolder=elsewhere").Output.ReplaceLineEndings(" ").Should().Contain("run's own folder");
            (int exitCode, string output) = Run("drive", game, "click 5");
            exitCode.Should().Be(1);
            output.Should().Contain("FAIL: \"click 5\": expected click");
            Run("drive", game, "shot").Output.Should().Contain("FAIL: No build at");
            Run("drive", "--help").Output.Should().Contain("name=value").And.Contain("{run}").And.NotContain("--saves");
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public void WithNoGameRunningSessionsSaysSo()
    {
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        (int exitCode, string output) = Run("sessions", "--seconds", "0.3", "--folder", folder);
        exitCode.Should().Be(0);
        output.Should().Contain("No game sessions are running");
    }

    /// <summary>A game process faked by this test (its own process id, a real socket): the CLI finds it and reads it.</summary>
    [Fact]
    public async Task SessionsShowsAGameProcessAsTheAppDoes()
    {
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var game = new TcpListener(IPAddress.Loopback, 0);
        game.Start();
        int port = ((IPEndPoint)game.LocalEndpoint).Port;
        int pid = Environment.ProcessId;
        File.WriteAllText(Path.Combine(folder, pid + ".json"),
            $$"""{"protocol":1,"product":"Example Game","version":"0.1.0","role":"client","label":"client1","pid":{{pid}},"logs":"l","port":{{port}}}""");
        CancellationToken cancel = TestContext.Current.CancellationToken;
        Task serve = Task.Run(async () =>
        {
            using TcpClient watcher = await game.AcceptTcpClientAsync(cancel);
            byte[] lines = Encoding.UTF8.GetBytes(
                $$"""{"type":"hello","t":0,"protocol":1,"product":"Example Game","version":"0.1.0","role":"client","label":"client1","pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":"l","commands":[]}""" + "\n"
                + """{"type":"sample","t":12,"fps":143.6,"worstFrameMs":9,"gauges":{"players":2},"connections":[{"id":1,"rttMs":56.3}]}""" + "\n");
            await watcher.GetStream().WriteAsync(lines, cancel);
            await Task.Delay(3000, cancel);
        }, cancel);

        (int exitCode, string output) = Run("sessions", "--seconds", "1.5", "--folder", folder);
        exitCode.Should().Be(0);
        output.Should().Contain("Example Game").And.Contain("client1").And.Contain("live").And.Contain("56 ms").And.Contain("144 fps");
        await serve;
        Directory.Delete(folder, recursive: true);
    }
}
