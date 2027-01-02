using System.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> two builds start at once and one waits for the other without a word, or a build waits for nobody.</summary>
public sealed class BuildLocksTests : IDisposable
{
    private const string Tool = @"Q:\Engines\UE_5.9\Engine\Build\BatchFiles\Build.bat";
    private readonly string _folder = Directory.CreateTempSubdirectory("netwatchr-locks-").FullName;
    private readonly DateTimeOffset _now = new(2027, 1, 2, 9, 30, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void TheSecondBuildHearsWhoHasTheToolUntilItIsGivenBack()
    {
        if (!OperatingSystem.IsWindows())
            return;
        BuildTurn first = BuildLocks.Take(Tool, "Moth", _folder, _now);
        first.Held.Should().NotBeNull();
        BuildTurn second = BuildLocks.Take(Tool, "Beetle", _folder, _now);
        second.Held.Should().BeNull();
        second.By.Should().Be("Moth's build, which began at 2027-01-02 09:30 UTC");
        BuildLocks.Take(Tool.Replace("UE_5.9", "UE_5.9_Source", StringComparison.Ordinal), "Beetle", _folder, _now).Held!.Dispose();
        first.Held!.Dispose();
        using IDisposable? third = BuildLocks.Take(Tool, "Beetle", _folder, _now).Held;
        third.Should().NotBeNull();
    }

    [Fact]
    public async Task ABuildSomebodyElseStartedIsSeenByTheLockUnrealsOwnScriptHolds()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string held = Path.Combine(_folder, "Q-Engines-UE_5.9-Engine-Build-BatchFiles-Build.bat.lock");
        string script = Path.Combine(_folder, "holds.cmd");
        // As Build.bat does it.
        await File.WriteAllTextAsync(script, "@echo off\r\n9>\"" + held + "\" ping -n 4 127.0.0.1 >nul\r\n", TestContext.Current.CancellationToken);
        using Process other = Process.Start(new ProcessStartInfo("cmd.exe", ["/d", "/c", script]) { CreateNoWindow = true, UseShellExecute = false })!;
        BuildTurn turn = new(null, "");
        for (int i = 0; i < 100 && turn.By.Length == 0; i++)
        {
            turn.Held?.Dispose();
            await Task.Delay(100, TestContext.Current.CancellationToken);
            turn = BuildLocks.Take(Tool, "Moth", _folder, _now);
        }
        turn.Held.Should().BeNull();
        turn.By.Should().Be("a build that NetWatchr didn't start");
        await other.WaitForExitAsync(TestContext.Current.CancellationToken);
        using IDisposable? free = BuildLocks.Take(Tool, "Moth", _folder, _now).Held;
        free.Should().NotBeNull("the lock's file stays, but nobody holds it");
    }
}
