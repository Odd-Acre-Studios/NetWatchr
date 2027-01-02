using System.Text;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform;

/// <summary>Raises a game's version in its own settings. It commits nothing.</summary>
public static class ProjectVersions
{
    public static CheckEnd Raise(GameProject game, VersionPart part, string? exact)
    {
        string file = VersionBump.FileOf(game.Engine);
        if (Current(game) is not { } current)
            return Failed(file + " has no version of the form major.minor.patch.");
        (IReadOnlyList<string> released, string? problem) = Released(game.Folder);
        if (problem is not null)
            return Failed(problem);
        (string? next, problem) = VersionBump.Next(current, part, exact, released);
        if (next is null)
            return Failed(problem!);
        File.WriteAllBytes(Path.Combine(game.Folder, file), Encoding.Latin1.GetBytes(VersionBump.Replace(game.Engine, Settings(game), next)));
        string git = "git -C \"" + game.Folder + "\" ";
        return new CheckEnd(true, ["Version " + current + " -> " + next + ". Pushing it asks for its release:", git + "add " + file, git + "commit -m \"Release " + next + "\""]);

        static CheckEnd Failed(string problem) => new(false, ["FAIL: " + problem]);
    }

    /// <summary>The version in the game's settings, or null when it has none of the form major.minor.patch.</summary>
    public static string? Current(GameProject game) => VersionBump.Current(game.Engine, Settings(game));

    /// <summary>Byte for byte, whatever the text is in: only the version's own digits ever change.</summary>
    private static string Settings(GameProject game)
    {
        string path = Path.Combine(game.Folder, VersionBump.FileOf(game.Engine));
        return File.Exists(path) ? Encoding.Latin1.GetString(File.ReadAllBytes(path)) : "";
    }

    /// <summary>The release tags at <c>origin</c>, asked there: the ones here can be old.</summary>
    public static (IReadOnlyList<string> Tags, string? Problem) Released(string folder)
    {
        (int exitCode, string listed, string error) = Programs.Run("git", ["-C", folder, "ls-remote", "--tags", "origin", "refs/tags/v*"]);
        return exitCode == 0 ? (VersionBump.Tags(listed), null) : ([], "git can't tell which versions are released: " + error);
    }
}
