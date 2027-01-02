using System.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a compiler gone wrong takes the whole machine's memory, as one did on 2026-12-27.</summary>
public sealed class LimitedProcessTests
{
    // Windows' own PowerShell: the Store's starts itself outside the job, which no compiler does.
    private static readonly string s_powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private const long Megabyte = 1024 * 1024;

    /// <summary>Commits memory without writing to it, so the machine never holds it: blocks of 256 MB, as many as it gets.</summary>
    private static string[] Greedy(int blocks) =>
        ["-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(
            "try { foreach ($i in 1.." + blocks + ") { $null = [Runtime.InteropServices.Marshal]::AllocHGlobal([IntPtr]256MB) } } catch { exit 3 }; exit 7"))];

    [Fact]
    public async Task AProgramThatWantsTooMuchMemoryIsRefusedIt()
    {
        CompileRun run = await LimitedProcess.RunAsync(s_powerShell, Greedy(16), 1024 * Megabyte, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
        run.ExitCode.Should().Be(3, "it was refused");
        run.TimedOut.Should().BeFalse();
        run.LargestProcess.Should().BeInRange(512 * Megabyte, 1024 * Megabyte);
    }

    [Fact]
    public async Task AProgramWithinItsLimitsRunsAndItsExitCodeComesBack()
    {
        CompileRun run = await LimitedProcess.RunAsync(s_powerShell, Greedy(2), 2048 * Megabyte, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
        run.ExitCode.Should().Be(7);
        run.LargestProcess.Should().BeGreaterThan(512 * Megabyte);
    }

    [Theory]
    [InlineData(1, 1, 15)]
    [InlineData(4, 20, 50)]
    public async Task AProgramGetsTheCoresItWasToldAndNoMoreHoweverManyItsThreadsWant(int cores, int atLeast, int atMost)
    {
        // Its threads burn for two seconds of the clock; it ends with how many tenths of a core that came to.
        string burns = "Add-Type -TypeDefinition 'using System; using System.Diagnostics; using System.Threading; public static class Burn { public static int Run() { Stopwatch w = Stopwatch.StartNew(); Thread[] all = new Thread[8]; TimeSpan before = Process.GetCurrentProcess().TotalProcessorTime; for (int i = 0; i < 8; i++) { all[i] = new Thread(() => { while (w.ElapsedMilliseconds < 2000) { } }); all[i].Start(); } foreach (Thread each in all) each.Join(); return (int)((Process.GetCurrentProcess().TotalProcessorTime - before).TotalSeconds / w.Elapsed.TotalSeconds * 10); } }'; exit [Burn]::Run()";
        string[] arguments = ["-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(burns))];
        CompileRun run = await LimitedProcess.RunAsync(s_powerShell, arguments, 4096 * Megabyte, TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken, cores: cores);
        run.ExitCode.Should().BeInRange(atLeast, atMost, "tenths of a core");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneThatHangsOrIsCanceledEndsWithAllItStarted(bool canceled)
    {
        // A copy with a name of its own, so that no other ping counts.
        string name = "netwatchr-ping-" + Guid.NewGuid().ToString("N");
        string ping = Path.Combine(Path.GetTempPath(), name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ping);
        using var cancel = new CancellationTokenSource();
        var watch = Stopwatch.StartNew();
        Task<CompileRun> running = LimitedProcess.RunAsync(ping, ["-n", "300", "127.0.0.1"],
            1024 * Megabyte, canceled ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(2), cancel.Token);
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Process.GetProcessesByName(name).Should().ContainSingle("it runs until it's stopped");
        if (canceled)
        {
            await cancel.CancelAsync();
            await FluentActions.Awaiting(() => running).Should().ThrowAsync<OperationCanceledException>();
        }
        else
            (await running).TimedOut.Should().BeTrue();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Process.GetProcessesByName(name).Should().BeEmpty();
        File.Delete(ping);
    }

    /// <summary><b>What breaks if this fails:</b> a finished build ends Unity's license helper, which another open Unity is using.</summary>
    [Fact]
    public async Task WhatItLeavesBehindStaysWhenToldSo()
    {
        string name = "netwatchr-ping-" + Guid.NewGuid().ToString("N");
        string ping = Path.Combine(Path.GetTempPath(), name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ping);
        string code = "Start-Process -WindowStyle Hidden '" + ping + "' '-n 300 127.0.0.1'; exit 4";
        CompileRun run = await LimitedProcess.RunAsync(s_powerShell, ["-NoProfile", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(code))],
            1024 * Megabyte, Timeout.InfiniteTimeSpan, TestContext.Current.CancellationToken, endsAll: false);
        run.ExitCode.Should().Be(4);
        Process left = Process.GetProcessesByName(name).Should().ContainSingle().Subject;
        left.Kill();
        await left.WaitForExitAsync(TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        File.Delete(ping);
    }

    [Fact]
    public async Task ABatchFileInAFolderWithSpacesGetsItsArguments()
    {
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", "with (a) space " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string batch = Path.Combine(folder, "Build it.bat");
            await File.WriteAllTextAsync(batch, "@>\"%~dp0said.txt\" echo %~1^|%~2^|%MSBUILDDISABLENODEREUSE%\r\n@exit /b 5\r\n", TestContext.Current.CancellationToken);
            CompileRun run = await LimitedProcess.RunAsync(batch, ["-Project=" + Path.Combine(folder, "A.uproject"), "plain"], 1024 * Megabyte, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            run.ExitCode.Should().Be(5);
            (await File.ReadAllTextAsync(Path.Combine(folder, "said.txt"), TestContext.Current.CancellationToken)).Trim()
                .Should().Be("-Project=" + Path.Combine(folder, "A.uproject") + "|plain|1");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
