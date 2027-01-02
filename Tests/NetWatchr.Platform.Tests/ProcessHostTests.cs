using System.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class ProcessHostTests
{
    private static ProcessSpec Waits(bool endsWithNetWatchr) => new("player", "ping", Path.GetTempPath(), ["-n", "60", "127.0.0.1"],
        Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", "unused.log"), Windowed: false) { EndsWithNetWatchr = endsWithNetWatchr };

    /// <summary><b>What breaks if this fails:</b> a driven game's window opens over Matt's work, or an argument with a space arrives in pieces.</summary>
    [Fact]
    public void AnUnseenGameGetsItsArgumentsWholeAndEndsWithNetWatchr()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string folder = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", "a folder " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string said = Path.Combine(folder, "said.txt");
            ProcessSpec spec = new("player", "powershell.exe", folder, ["-NoProfile", "-Command", "Set-Content -Path '" + said + "' -Value $PWD.Path; Start-Sleep 60"],
                Path.Combine(folder, "unused.log"), Windowed: true) { IsUnseen = true };
            using IGameProcess game = new ProcessHost().Start(spec);
            using Process watched = Process.GetProcessById(game.Id);
            SpinWait.SpinUntil(() => File.Exists(said) && new FileInfo(said).Length > 0, TimeSpan.FromSeconds(20)).Should().BeTrue();
            watched.MainWindowHandle.Should().Be(0, "no window of it is on this desktop");
            watched.HasExited.Should().BeFalse();
            game.Dispose();
            watched.WaitForExit(5000).Should().BeTrue();
            File.ReadAllText(said).Trim().Should().Be(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("a \\", "\"a \\\\\"")]
    [InlineData("say \"it\"", "\"say \\\"it\\\"\"")]
    public void ArgumentsAreQuotedAsWindowsProgramsReadThem(string argument, string quoted)
    {
        if (OperatingSystem.IsWindows())
            LimitedProcess.Quoted(argument).Should().Be(quoted);
    }

    /// <summary><b>What breaks if this fails:</b> a driven game runs on unseen after NetWatchr was killed (found by killing it, 2027-01-01), or a played one is closed with it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAGameNobodyCanSeeEndsWithNetWatchr(bool ends)
    {
        using IGameProcess game = new ProcessHost().Start(Waits(ends));
        using Process watched = Process.GetProcessById(game.Id);
        watched.HasExited.Should().BeFalse();
        // Windows closes the same handles when NetWatchr is killed.
        game.Dispose();
        try
        {
            watched.WaitForExit(ends ? 5000 : 500).Should().Be(ends);
        }
        finally
        {
            if (!watched.HasExited)
                watched.Kill();
        }
    }
}
