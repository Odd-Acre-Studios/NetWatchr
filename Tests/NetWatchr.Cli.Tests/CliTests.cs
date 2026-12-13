using System.Diagnostics;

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
}
