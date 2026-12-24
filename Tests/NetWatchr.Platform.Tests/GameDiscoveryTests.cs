using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary>Finding games on disk (0.18.0): only Unity and Unreal projects that carry a netwatchr.json.</summary>
public sealed class GameDiscoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"));

    private string Project(string name, bool manifest)
    {
        string folder = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        File.WriteAllText(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: 6000.7.0f1\n");
        if (manifest)
            File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        return folder;
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> a new game cloned beside the others isn't found, or every old Unity project on the
    /// machine floods the games list.
    /// </summary>
    [Fact]
    public void OnlyProjectsWithAManifestAreFound()
    {
        string game = Project("b-game", manifest: true);
        string other = Project("a-game", manifest: true);
        Project("old-project", manifest: false);
        Directory.CreateDirectory(Path.Combine(_root, "not-unity"));
        File.WriteAllText(Path.Combine(_root, "not-unity", "netwatchr.json"), "{}");

        GameDiscovery.Find([_root, Path.Combine(_root, "missing")]).Should().Equal(other, game);
    }

    [Fact]
    public void AnUnrealProjectWithAManifestIsFoundAndRead()
    {
        string folder = Path.Combine(_root, "raid");
        Directory.CreateDirectory(Path.Combine(folder, "Source"));
        File.WriteAllText(Path.Combine(folder, "Raid.uproject"), """{"EngineAssociation":"0.0-none"}""");
        GameDiscovery.IsGame(folder).Should().BeFalse("it hasn't asked to be found");
        File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "Source", "RaidServer.Target.cs"), "");
        GameDiscovery.Find([_root]).Should().Equal(folder);

        GameProject game = GameProjectLoader.Load(folder, Path.Combine(_root, "playtests")).Game!;
        (game.Product, game.Engine, game.Networked, game.EngineFolder).Should().Be(("Raid", GameEngine.Unreal, true, ""));
    }

    /// <summary>
    /// <b>What breaks if this fails:</b> an old build plays without a word, or every commit calls a current one stale.
    /// </summary>
    [Fact]
    public void AnUnrealBuildIsStaleOnlyWhenItsCodeIsNewer()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Source"));
        Directory.CreateDirectory(Path.Combine(_root, "Content"));
        var game = new GameProject(_root, "Raid", "", "0.0.1", "5.9", true) { Engine = GameEngine.Unreal, ProjectName = "Raid" };
        File.WriteAllText(game.ProjectFile, "{}");
        File.WriteAllText(Path.Combine(_root, "Source", "A.cpp"), "");
        BuildFreshness.Problem(game).Should().BeNull("there's no build to judge");
        Directory.CreateDirectory(game.BuildFolder);
        File.WriteAllText(game.BuildOutput, "");
        File.SetLastWriteTimeUtc(game.BuildOutput, DateTime.UtcNow.AddMinutes(1));
        File.WriteAllText(Path.Combine(_root, "Content", "Map.umap"), "");
        File.SetLastWriteTimeUtc(Path.Combine(_root, "Content", "Map.umap"), DateTime.UtcNow.AddMinutes(5));
        BuildFreshness.Problem(game).Should().BeNull("content isn't built");
        File.SetLastWriteTimeUtc(Path.Combine(_root, "Source", "A.cpp"), DateTime.UtcNow.AddMinutes(5));
        BuildFreshness.Problem(game).Should().Contain("A.cpp");
    }

    [Fact]
    public void TheListedGamesOwnFoldersAreLookedIn()
    {
        string listed = Path.Combine(_root, "game");
        GameDiscovery.Roots(["D:/more"], [listed, listed + "\\"]).Should().Equal("D:/more", _root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
