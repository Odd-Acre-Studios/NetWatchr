using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Finds Odd Acre games without being told where they are (Matt, 2026-12-21: "make it so it autodiscovers games"):
/// every folder directly inside a root that is a Unity or Unreal project with a <c>netwatchr.json</c> at its root.
/// </summary>
public static class GameDiscovery
{
    /// <summary>
    /// Where to look: the roots Matt named, and the folder each game he already has sits in (his games live side by
    /// side, so a new one cloned beside them is found with nothing set up).
    /// </summary>
    public static IReadOnlyList<string> Roots(IEnumerable<string> named, IEnumerable<string> gameFolders) =>
        named.Concat(gameFolders.Select(folder => Path.GetDirectoryName(Path.GetFullPath(folder.TrimEnd('\\', '/')))).OfType<string>())
            .Where(root => root.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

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

    /// <summary>A Unity or Unreal project with a <c>netwatchr.json</c>: a game asks to be found, so old projects nobody plays stay out.</summary>
    public static bool IsGame(string folder)
    {
        try
        {
            return File.Exists(Path.Combine(folder, GameManifest.FileName))
                && (File.Exists(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt")) || UnrealProject(folder) is not null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The folder's <c>.uproject</c>, which makes it an Unreal project, or null.</summary>
    public static string? UnrealProject(string folder) => Directory.EnumerateFiles(folder, "*.uproject").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
}
