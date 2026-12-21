namespace NetWatchr.Platform.Tests;

/// <summary>Finding games on disk (0.18.0): only Unity projects that carry a netwatchr.json.</summary>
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
