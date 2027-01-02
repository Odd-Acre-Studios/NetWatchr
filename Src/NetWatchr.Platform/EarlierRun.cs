using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Gives a new driven run what an earlier one left: the saves of its players and its server, and in Unreal their settings. A copy, so the
/// earlier run stays as it ended and can be gone on from again.
/// </summary>
public static class EarlierRun
{
    public const string Last = "last";

    /// <summary>Unreal writes these beside the settings; they belong to the run they are of.</summary>
    private static readonly string[] s_left = ["Logs", "Crashes"];

    /// <summary>The folder of the run that is meant: a folder, or the game's last run of the same kind that left saves.</summary>
    /// <param name="players">As in <see cref="DrivePlan.Players"/>.</param>
    public static string? Find(GameProject game, string meant, int players)
    {
        if (meant != Last)
            return Directory.Exists(meant) ? Path.GetFullPath(meant) : null;
        string playtests = PlayRules.PlaytestsOf(game);
        return Directory.Exists(playtests)
            ? Directory.EnumerateDirectories(playtests, "*" + PlayRules.DriveSuffix).Where(each => PlayRules.StartedAt(Path.GetFileName(each)) is not null)
                .Where(each => HasSaves(players > 0 ? DriveRules.ServerHome(each) : each)).MaxBy(Path.GetFileName, StringComparer.Ordinal)
            : null;
    }

    /// <summary>Copies them into the new run's folder. Returns why it can't, or null.</summary>
    /// <param name="players">As in <see cref="DrivePlan.Players"/>.</param>
    public static string? CopyTo(string from, string runFolder, int players)
    {
        bool wasOnServer = Directory.Exists(DriveRules.SavesFolder(DriveRules.ServerHome(from)));
        if (!wasOnServer && !HasSaves(from))
            return "There are no saves in " + from + ".";
        if (wasOnServer != players > 0)
            return wasOnServer ? "That run was played on a server, so its world is the server's: give --players." : "That run was one player without a server: leave --players out.";
        if (Directory.Exists(DriveRules.SessionsFolder(from)) && new SessionDirectory(DriveRules.SessionsFolder(from)).Scan().Count > 0)
            return "That run is still being played: " + from;
        foreach (string home in Homes(from, players))
        {
            foreach (string part in new[] { DriveRules.SavesName, DriveRules.UserName }.Where(part => Directory.Exists(Path.Combine(home, part))))
            {
                if (FolderMirror.Make(Path.Combine(home, part), Path.Combine(runFolder, Path.GetRelativePath(from, home), part), s_left) is null)
                    return "The saves of that run can't be copied; something has them open: " + Path.Combine(home, part);
            }
        }
        return null;
    }

    /// <summary>The folders that hold saves in a run: its own, or one for the server and each player.</summary>
    private static IEnumerable<string> Homes(string run, int players) =>
        players == 0 ? [run] : Enumerable.Range(1, players).Select(number => DriveRules.HomeOf(run, players, number)).Prepend(DriveRules.ServerHome(run));

    private static bool HasSaves(string home) =>
        Directory.Exists(DriveRules.SavesFolder(home)) && Directory.EnumerateFileSystemEntries(DriveRules.SavesFolder(home)).Any();
}
