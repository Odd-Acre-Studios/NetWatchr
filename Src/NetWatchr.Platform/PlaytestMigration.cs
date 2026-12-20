namespace NetWatchr.Platform;

/// <summary>
/// Moves a game's playtests out of its project folder, where NetWatchr kept them before 0.15.0
/// (<c>&lt;project&gt;/Logs/playtests</c>), into NetWatchr's own (<see cref="AppPaths.Playtests"/>), once: a
/// single-player session's three files become its folder (<c>session.log</c>, <c>player.log</c>, <c>server.log</c>), a
/// multiplayer session's folder moves as it is, and the old folder goes when it's empty (Matt, 2026-12-20: "I don't
/// want junk floating around from corrected mistakes"). An old headless log goes too (a check rewrites it in its new
/// place). Nothing is overwritten: a session already in the new place stays, and its old copy is left for a look.
/// </summary>
public static class PlaytestMigration
{
    /// <summary>Moves what's there; returns how many sessions moved.</summary>
    public static int Move(string projectFolder, string playtests)
    {
        string logs = Path.Combine(projectFolder, "Logs");
        string legacy = Path.Combine(logs, "playtests");
        int moved = 0;
        try
        {
            string headless = Path.Combine(logs, "player-headless.log");
            if (File.Exists(headless))
                File.Delete(headless);
            if (!Directory.Exists(legacy))
                return 0;
            Directory.CreateDirectory(playtests);
            foreach (string folder in Directory.EnumerateDirectories(legacy).ToList())
            {
                string target = Path.Combine(playtests, Path.GetFileName(folder));
                if (Directory.Exists(target))
                    continue;
                MoveFolder(folder, target);
                moved++;
            }
            foreach (string file in Directory.EnumerateFiles(legacy, "*.log").ToList())
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".player.log", StringComparison.Ordinal) || name.EndsWith(".server.log", StringComparison.Ordinal))
                    continue;
                string stamp = name[..^4];
                string target = Path.Combine(playtests, stamp);
                if (Directory.Exists(target))
                    continue;
                Directory.CreateDirectory(target);
                MoveFile(file, Path.Combine(target, PlayRecords.SessionLog));
                MoveFile(Path.Combine(legacy, stamp + ".player.log"), Path.Combine(target, "player.log"));
                MoveFile(Path.Combine(legacy, stamp + ".server.log"), Path.Combine(target, "server.log"));
                moved++;
            }
            if (!Directory.EnumerateFileSystemEntries(legacy).Any())
                Directory.Delete(legacy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file open in a viewer: the rest moves next time the game is loaded.
        }
        return moved;
    }

    private static void MoveFile(string from, string to)
    {
        if (File.Exists(from))
            File.Move(from, to);
    }

    /// <summary>A folder, moved even to another drive (Directory.Move only renames within one).</summary>
    private static void MoveFolder(string from, string to)
    {
        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(from, to);
            return;
        }
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.EnumerateDirectories(from))
            MoveFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
        Directory.Delete(from, recursive: true);
    }
}
