using NetWatchr.Core.Games;

namespace NetWatchr.Platform.Tests;

/// <summary>Finding games on disk (0.18.0): only Unity, Unreal and Godot projects that carry a netwatchr.json.</summary>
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
    public void AGodotProjectWithAManifestIsFoundAndRead()
    {
        string folder = Path.Combine(_root, "garden");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "project.godot"), "[application]\r\n\r\nconfig/name=\"The \\\"Garden\\\"\"\r\nconfig/version=\"0.2.0\"\r\nconfig/features=PackedStringArray(\"4.7\", \"C#\")\r\n");
        GameDiscovery.IsGame(folder).Should().BeFalse("it hasn't asked to be found");
        File.WriteAllText(Path.Combine(folder, "netwatchr.json"), "{}");
        GameDiscovery.Find([_root]).Should().Equal(folder);

        GameProject game = GameProjectLoader.Load(folder, Path.Combine(_root, "playtests")).Game!;
        (game.Product, game.Version, game.Engine, game.EngineVersion, game.Networked).Should().Be(("The \"Garden\"", "0.2.0", GameEngine.Godot, "4.7", false));
        game.Unsupported.Should().NotBeNull();

        File.WriteAllText(Path.Combine(folder, "project.godot"), "config_version=5");
        GameProjectLoader.Load(folder, Path.Combine(_root, "playtests")).Problem.Should().Contain("no name");
    }

    [Fact]
    public void TheGamesFolderIsGuessedFromWhereMostExistingGamesSit()
    {
        string one = Project(Path.Combine("games", "one"), manifest: true);
        string two = Project(Path.Combine("games", "two"), manifest: true);
        string template = Project(Path.Combine("templates", "template"), manifest: true);
        string games = Path.Combine(_root, "games");
        GameDiscovery.GuessGamesFolder([Path.Combine(_root, "gone-1"), Path.Combine(_root, "gone-2"), Path.Combine(_root, "gone-3"), template, one, two + Path.DirectorySeparatorChar]).Should().Be(games);
        GameDiscovery.GuessGamesFolder([]).Should().BeNull();
        GameDiscovery.GuessAppsFolder(games).Should().BeNull("there's no apps folder beside it");
        Directory.CreateDirectory(Path.Combine(_root, "apps"));
        GameDiscovery.GuessAppsFolder(games).Should().Be(Path.Combine(_root, "apps"));
        GameDiscovery.GuessAppsFolder(null).Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
