using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class PlayRecordsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private GameProject Game() => new(_root, "Proto - Test", "Odd Acre Studios", "0.1.0", "6000.7.0f1", false);

    [Fact]
    public void AGrowingLogIsReadAsItsWrittenAndFromTheStartWhenReplaced()
    {
        Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, "Player.log");
        using var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        ILogFollower log = new PlayRecords().Follow(path);
        writer.Write("[play] 1.0 a\n[play] 2.0 b");
        log.ReadNew().Should().Equal("[play] 1.0 a");
        writer.Write("cd\n");
        log.ReadNew().Should().Equal(["[play] 2.0 bcd"], "a line written in two pieces is read whole");
        writer.Write("tail");
        log.ReadRest().Should().Equal("tail");
        writer.BaseStream.SetLength(0);
        writer.Write("[play] 0.1 new run\n");
        log.ReadNew().Should().Equal(["[play] 0.1 new run"], "a shorter file is a new run: read from its start");
    }

    [Fact]
    public void ASessionIsSavedWithItsLogsAndTheNewest20Kept()
    {
        string sessions = Path.Combine(_root, "Logs", "playtests");
        Directory.CreateDirectory(sessions);
        for (int day = 1; day <= 21; day++)
        {
            File.WriteAllText(Path.Combine(sessions, $"2026-11-{day:00}_10-00-00.log"), "old");
            File.WriteAllText(Path.Combine(sessions, $"2026-11-{day:00}_10-00-00.player.log"), "old");
        }
        string playerLog = Path.Combine(_root, "Player.log");
        File.WriteAllText(playerLog, "full log");

        using (IPlayRecord record = new PlayRecords().Begin(Game(), "2026-12-13_07-00-00", "# header\n# second"))
        {
            record.Write("1.2 session.started");
            record.Close("# The game closed (exit 0).", playerLog, null);
        }

        File.ReadAllLines(Path.Combine(sessions, "2026-12-13_07-00-00.log")).Should().Equal("# header", "# second", "1.2 session.started", "# The game closed (exit 0).");
        File.ReadAllText(Path.Combine(sessions, "2026-12-13_07-00-00.player.log")).Should().Be("full log");
        File.Exists(Path.Combine(sessions, "2026-11-02_10-00-00.log")).Should().BeFalse("the oldest go, their player logs too");
        File.Exists(Path.Combine(sessions, "2026-11-02_10-00-00.player.log")).Should().BeFalse();
        Directory.GetFiles(sessions, "*.log").Count(f => !f.EndsWith(".player.log", StringComparison.Ordinal)).Should().Be(20);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
