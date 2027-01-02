using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary><b>What breaks if these fail:</b> a run starts on the wrong saves, or changes those of the run it goes on from.</summary>
public sealed class EarlierRunTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("netwatchr-earlier-").FullName;
    private readonly GameProject _game;

    public EarlierRunTests() => _game = new GameProject("G", "Moth", "Odd Acre Studios", "0.0.1", "5.9", Networked: true) { PlaytestsFolder = _folder };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Run(string name, params string[] files)
    {
        string run = Path.Combine(_folder, name);
        Directory.CreateDirectory(run);
        foreach (string file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(run, file))!);
            File.WriteAllText(Path.Combine(run, file), name);
        }
        return run;
    }

    [Fact]
    public void TheLastRunOfTheSameKindThatLeftSavesIsFound()
    {
        string alone = Run("2027-01-02_05-00-00-drive", "saves/name.txt");
        string served = Run("2027-01-02_06-00-00-drive", "server/saves/world.db");
        Run("2027-01-02_07-00-00-drive", "player1.log");
        Run("2027-01-02_08-00-00-net", "saves/name.txt");
        EarlierRun.Find(_game, "last", 0).Should().Be(alone);
        EarlierRun.Find(_game, "last", 2).Should().Be(served);
        EarlierRun.Find(_game, served, 0).Should().Be(served);
        EarlierRun.Find(_game, Path.Combine(_folder, "nowhere"), 0).Should().BeNull();
    }

    [Fact]
    public void SavesAndSettingsAreCopiedForEveryoneAndTheEarlierRunStaysAsItIs()
    {
        string earlier = Run("2027-01-02_05-00-00-drive", "server/saves/world.db", "player1/saves/key.txt", "player1/user/Saved/Config/Keys.ini", "player1/user/Saved/Logs/old.log", "player1/shots/shot-001.png");
        string now = Run("2027-01-02_06-00-00-drive");
        EarlierRun.CopyTo(earlier, now, 2).Should().BeNull();
        Directory.EnumerateFiles(now, "*", SearchOption.AllDirectories).Select(each => Path.GetRelativePath(now, each).Replace('\\', '/')).Should()
            .BeEquivalentTo("server/saves/world.db", "player1/saves/key.txt", "player1/user/Saved/Config/Keys.ini");
        File.WriteAllText(Path.Combine(now, "server", "saves", "world.db"), "changed");
        File.ReadAllText(Path.Combine(earlier, "server", "saves", "world.db")).Should().Be("2027-01-02_05-00-00-drive");
    }

    [Fact]
    public void ARunOfTheOtherKindOrWithoutSavesIsRefused()
    {
        string now = Run("2027-01-02_09-00-00-drive");
        EarlierRun.CopyTo(Run("2027-01-02_05-00-00-drive", "saves/name.txt"), now, 2).Should().Contain("without a server");
        EarlierRun.CopyTo(Run("2027-01-02_06-00-00-drive", "server/saves/world.db"), now, 0).Should().Contain("give --players");
        EarlierRun.CopyTo(Run("2027-01-02_07-00-00-drive", "player1.log"), now, 0).Should().Contain("no saves");
        Directory.EnumerateFileSystemEntries(now).Should().BeEmpty();
    }
}
