using System.Diagnostics;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class ProcessHostTests
{
    private static ProcessSpec Waits(bool endsWithNetWatchr) => new("player", "ping", Path.GetTempPath(), ["-n", "60", "127.0.0.1"],
        Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", "unused.log"), Windowed: false) { EndsWithNetWatchr = endsWithNetWatchr };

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
