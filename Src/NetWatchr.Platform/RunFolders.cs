using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>Gives every driven run a folder of its own.</summary>
public static class RunFolders
{
    /// <summary>
    /// A new folder that nobody else gets, named for a second nobody has yet. Asking first whether it is there isn't enough: two runs that
    /// started in the same moment both heard no, and each took the other's game for its own (2027-01-02). Moving fails for all but one.
    /// </summary>
    public static string New(GameProject game, DateTimeOffset at)
    {
        string mine = Path.Combine(PlayRules.PlaytestsOf(game), "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mine);
        for (; ; at = at.AddSeconds(1))
        {
            string folder = DriveRules.RunFolder(game, at);
            try
            {
                Directory.Move(mine, folder);
                return folder;
            }
            catch (IOException) when (Directory.Exists(folder))
            {
            }
        }
    }
}
