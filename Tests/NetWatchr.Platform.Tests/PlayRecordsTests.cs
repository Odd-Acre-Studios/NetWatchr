using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

public sealed class PlayRecordsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private GameProject Game() => new(_root, "Test Game", "Odd Acre Studios", "0.1.0", "6000.7.0f1", false) { PlaytestsFolder = Path.Combine(_root, "playtests") };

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
    public void ASessionIsSavedInItsOwnFolderWithItsLogsAndTheNewest20Kept()
    {
        string playtests = Path.Combine(_root, "playtests");
        for (int day = 1; day <= 21; day++)
        {
            string old = Path.Combine(playtests, $"2026-11-{day:00}_10-00-00");
            Directory.CreateDirectory(Path.Combine(old, "shots"));
            File.WriteAllText(Path.Combine(old, "session.log"), "old");
        }
        Directory.CreateDirectory(Path.Combine(playtests, "2026-10-01_10-00-00-net"));
        Directory.CreateDirectory(Path.Combine(playtests, "2026-10-01-weapons"));
        string playerLog = Path.Combine(_root, "Player.log");
        string serverLog = Path.Combine(_root, "server.log");
        File.WriteAllText(playerLog, "full log");
        File.WriteAllText(serverLog, "server log");

        using (IPlayRecord record = new PlayRecords().Begin(Game(), "2026-12-13_07-00-00", "# header\n# second"))
        {
            record.Write("1.2 session.started");
            record.Close("# The game closed (exit 0).", playerLog, serverLog);
        }

        string session = Path.Combine(playtests, "2026-12-13_07-00-00");
        File.ReadAllLines(Path.Combine(session, "session.log")).Should().Equal("# header", "# second", "1.2 session.started", "# The game closed (exit 0).");
        File.ReadAllText(Path.Combine(session, "player.log")).Should().Be("full log");
        File.ReadAllText(Path.Combine(session, "server.log")).Should().Be("server log");
        Directory.Exists(Path.Combine(playtests, "2026-11-02_10-00-00")).Should().BeFalse("the oldest go, with everything in them (shots too)");
        Directory.GetDirectories(playtests).Count(f => PlayRules.StartedAt(Path.GetFileName(f)) is not null && !f.EndsWith("-net", StringComparison.Ordinal)).Should().Be(20);
        Directory.Exists(Path.Combine(playtests, "2026-10-01-weapons")).Should().BeTrue("a folder the game's own tests made isn't a session");
        Directory.Exists(Path.Combine(playtests, "2026-10-01_10-00-00-net")).Should().BeTrue("a multiplayer session isn't a single-player one");
        Directory.Exists(Path.Combine(_root, "Logs")).Should().BeFalse("nothing in the game's project folder");
    }

    [Fact]
    public void OldPlaytestsMoveOutOfTheProjectFolderIntoSessionFoldersOnce()
    {
        string legacy = Path.Combine(_root, "Logs", "playtests");
        Directory.CreateDirectory(Path.Combine(legacy, "2026-12-01_10-00-00-net"));
        File.WriteAllText(Path.Combine(legacy, "2026-12-01_10-00-00-net", "client1.log"), "client");
        File.WriteAllText(Path.Combine(legacy, "2026-12-02_10-00-00.log"), "session");
        File.WriteAllText(Path.Combine(legacy, "2026-12-02_10-00-00.player.log"), "player");
        File.WriteAllText(Path.Combine(legacy, "2026-12-02_10-00-00.server.log"), "server");
        File.WriteAllText(Path.Combine(_root, "Logs", "player-headless.log"), "headless");
        File.WriteAllText(Path.Combine(_root, "Logs", "build-Win64.log"), "a build's log stays");
        string playtests = Path.Combine(_root, "moved");

        PlaytestMigration.Move(_root, playtests).Should().Be(2);

        File.ReadAllText(Path.Combine(playtests, "2026-12-01_10-00-00-net", "client1.log")).Should().Be("client");
        File.ReadAllText(Path.Combine(playtests, "2026-12-02_10-00-00", "session.log")).Should().Be("session");
        File.ReadAllText(Path.Combine(playtests, "2026-12-02_10-00-00", "player.log")).Should().Be("player");
        File.ReadAllText(Path.Combine(playtests, "2026-12-02_10-00-00", "server.log")).Should().Be("server");
        Directory.Exists(legacy).Should().BeFalse("emptied, then removed");
        File.Exists(Path.Combine(_root, "Logs", "player-headless.log")).Should().BeFalse("a check writes it in its new place");
        File.Exists(Path.Combine(_root, "Logs", "build-Win64.log")).Should().BeTrue();
        PlaytestMigration.Move(_root, playtests).Should().Be(0, "once");
    }

    [Fact]
    public void ALoadedGameKeepsItsPlaytestsUnderItsProductNameNotItsFolder()
    {
        GameProjectLoader.PlaytestsFolderFor("R", "Firefly Row").Should().Be(Path.Combine("R", "Firefly Row"));
        GameProjectLoader.PlaytestsFolderFor("R", "A: \"B\"").Should().NotContain("\"");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
