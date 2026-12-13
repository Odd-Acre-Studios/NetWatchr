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
            $$"""{"protocol":1,"product":"Proto - Netcore","version":"0.1.0","role":"client","label":"client1","pid":{{pid}},"logs":"l","port":{{port}}}""");
        CancellationToken cancel = TestContext.Current.CancellationToken;
        Task serve = Task.Run(async () =>
        {
            using TcpClient watcher = await game.AcceptTcpClientAsync(cancel);
            byte[] lines = Encoding.UTF8.GetBytes(
                $$"""{"type":"hello","t":0,"protocol":1,"product":"Proto - Netcore","version":"0.1.0","role":"client","label":"client1","pid":{{pid}},"startedUtc":"2026-12-13T03:00:00Z","logs":"l","commands":[]}""" + "\n"
                + """{"type":"sample","t":12,"fps":143.6,"worstFrameMs":9,"gauges":{"players":2},"connections":[{"id":1,"rttMs":56.3}]}""" + "\n");
            await watcher.GetStream().WriteAsync(lines, cancel);
            await Task.Delay(3000, cancel);
        }, cancel);

        (int exitCode, string output) = Run("sessions", "--seconds", "1.5", "--folder", folder);
        exitCode.Should().Be(0);
        output.Should().Contain("Proto - Netcore").And.Contain("client1").And.Contain("live").And.Contain("56 ms").And.Contain("144 fps");
        await serve;
        Directory.Delete(folder, recursive: true);
    }
}
