using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Finds Odd Acre games without being told where they are (Matt, 2026-12-21: "make it so it autodiscovers games"):
/// every folder directly inside a root that is a Unity, Unreal or Godot project with a <c>netwatchr.json</c> at its root.
/// </summary>
public static class GameDiscovery
{
    /// <summary>
    /// The games folder of someone who never chose one: where most of the listed games that still exist sit, or null
    /// with none (settings from before 2027-01-01 only list games).
    /// </summary>
    public static string? GuessGamesFolder(IEnumerable<string> gameFolders) =>
        gameFolders.Where(Directory.Exists).Select(folder => Path.GetDirectoryName(Path.GetFullPath(folder.TrimEnd('\\', '/')))).OfType<string>()
            .GroupBy(root => root, StringComparer.OrdinalIgnoreCase).MaxBy(root => root.Count())?.Key;

    /// <summary>The apps folder of someone who never chose one: <c>apps</c> beside the games folder, if it's there.</summary>
    public static string? GuessAppsFolder(string? gamesFolder) =>
        Path.GetDirectoryName(gamesFolder) is { } parent && Path.Combine(parent, "apps") is { } apps && Directory.Exists(apps) ? apps : null;

    /// <summary>A folder that was deleted or moved, not one on a drive that isn't connected now.</summary>
    public static bool IsGone(string folder) => !Directory.Exists(folder) && Directory.Exists(Path.GetPathRoot(Path.GetFullPath(folder)));

    /// <summary>The game folders in the roots, in name order (a root that can't be read is skipped).</summary>
    public static IReadOnlyList<string> Find(IEnumerable<string> roots)
    {
        var found = new List<string>();
        foreach (string root in roots)
        {
            IEnumerable<string> folders;
            try
            {
                folders = Directory.Exists(root) ? Directory.EnumerateDirectories(root).ToList() : [];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            found.AddRange(folders.Where(IsGame));
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A Unity, Unreal or Godot project with a <c>netwatchr.json</c>: a game asks to be found, so old projects nobody plays stay out.</summary>
    public static bool IsGame(string folder)
    {
        try
        {
            return File.Exists(Path.Combine(folder, GameManifest.FileName))
                && (File.Exists(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt")) || File.Exists(Path.Combine(folder, GodotProjectReader.FileName))
                    || UnrealProject(folder) is not null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The folder's <c>.uproject</c>, which makes it an Unreal project, or null.</summary>
    public static string? UnrealProject(string folder) => Directory.EnumerateFiles(folder, "*.uproject").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
}
