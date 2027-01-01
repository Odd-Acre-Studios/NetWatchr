namespace NetWatchr.Core.Recording;

/// <summary>
/// Which playtest sessions to delete (2027-01-01: they had grown to 3 GB): past <see cref="MostBytes"/> for all games
/// together, the oldest go first. A pinned one is never deleted and doesn't count; one from the last day is never deleted
/// either, since it may still be running or about to be read.
/// </summary>
public static class PlaytestRetention
{
    public const long MostBytes = 2L * 1024 * 1024 * 1024;

    public static readonly TimeSpan AlwaysKept = TimeSpan.FromDays(1);

    public static IReadOnlyList<RecordingEntry> ToDelete(IEnumerable<RecordingEntry> sessions, DateTimeOffset now, long mostBytes = MostBytes)
    {
        var doomed = new List<RecordingEntry>();
        long bytes = 0;
        foreach (RecordingEntry session in sessions.Where(each => !each.Pinned).OrderByDescending(each => each.StartedUtc))
        {
            bytes += session.Bytes;
            if (bytes > mostBytes && now - session.StartedUtc >= AlwaysKept)
                doomed.Add(session);
        }
        return doomed;
    }
}
