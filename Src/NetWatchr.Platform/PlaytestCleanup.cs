using NetWatchr.Core.Games;
using NetWatchr.Core.Recording;

namespace NetWatchr.Platform;

/// <summary>
/// Keeps the playtests folder within its limit (<see cref="PlaytestRetention"/>). Only folders NetWatchr named for a
/// session's start are ever counted or deleted: a game's own tests keep results beside them, and those are theirs.
/// </summary>
public static class PlaytestCleanup
{
    /// <summary>A session on its way out; one that couldn't be finished goes the next time.</summary>
    private const string Leaving = ".deleting";

    /// <summary>Deletes what's past the limit in every game's folder; returns how many sessions went.</summary>
    public static int Prune(string root, TimeProvider? time = null, long mostBytes = PlaytestRetention.MostBytes)
    {
        int deleted = 0;
        foreach (string left in Sessions(root, Leaving))
            TryDelete(left);
        IEnumerable<RecordingEntry> sessions = Sessions(root, "").Select(Entry).OfType<RecordingEntry>().ToList();
        foreach (RecordingEntry doomed in PlaytestRetention.ToDelete(sessions, (time ?? TimeProvider.System).GetUtcNow(), mostBytes))
        {
            if (TryRemove(doomed.Folder))
                deleted++;
        }
        return deleted;
    }

    /// <summary>
    /// Keeps the newest runs of one driven game, the one about to start included (<see cref="PlayRules.SessionsKept"/>). They are
    /// quick to make and full of pictures, and would push out the playtests somebody played.
    /// </summary>
    public static void PruneDrives(string gamePlaytests)
    {
        if (!Directory.Exists(gamePlaytests))
            return;
        IEnumerable<string> runs = Directory.EnumerateDirectories(gamePlaytests, "*" + PlayRules.DriveSuffix).Select(Path.GetFileName).OfType<string>()
            .Where(name => PlayRules.StartedAt(name) is not null && !File.Exists(Path.Combine(gamePlaytests, name, RecordingStore.PinnedMarker)));
        foreach (string old in PlayRules.ToDelete(runs))
            TryRemove(Path.Combine(gamePlaytests, old));
    }

    /// <summary>Deletes a session whole, or leaves it whole: Windows refuses to rename a folder with an open file in it.</summary>
    private static bool TryRemove(string folder)
    {
        try
        {
            Directory.Move(folder, folder + Leaving);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        TryDelete(folder + Leaving);
        return true;
    }

    /// <summary>The session folders of every game whose names end in <paramref name="suffix"/> after the session's own name.</summary>
    private static List<string> Sessions(string root, string suffix)
    {
        try
        {
            return Directory.Exists(root)
                ? Directory.EnumerateDirectories(root).SelectMany(Directory.EnumerateDirectories)
                    .Where(folder => folder.EndsWith(suffix, StringComparison.Ordinal) && PlayRules.StartedAt(Path.GetFileName(folder)[..^suffix.Length]) is not null)
                    .ToList()
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A session as retention sees it, or null when it can't be read (another NetWatchr just deleted it).</summary>
    private static RecordingEntry? Entry(string folder)
    {
        try
        {
            long bytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            return new RecordingEntry(folder, PlayRules.StartedAt(Path.GetFileName(folder))!.Value, bytes, File.Exists(Path.Combine(folder, RecordingStore.PinnedMarker)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next run finishes it.
        }
    }
}
