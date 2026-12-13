namespace NetWatchr.Core.Recording;

/// <summary>A recorded session on disk, as retention sees it.</summary>
public sealed record RecordingEntry(string Folder, DateTimeOffset StartedUtc, long Bytes, bool Pinned);

/// <summary>
/// Which recordings to delete: keep the newest <see cref="MostKept"/> or <see cref="MostBytes"/>, whichever is
/// reached first; a pinned one is never deleted and doesn't count against either (Matt, 2026-12-13: "adjust if we
/// lose data we need").
/// </summary>
public static class RecordingRetention
{
    public const int MostKept = 50;
    public const long MostBytes = 2L * 1024 * 1024 * 1024;

    public static IReadOnlyList<RecordingEntry> ToDelete(IEnumerable<RecordingEntry> recordings, string? keep = null,
        int mostKept = MostKept, long mostBytes = MostBytes)
    {
        var doomed = new List<RecordingEntry>();
        int kept = 0;
        long bytes = 0;
        bool full = false;
        foreach (RecordingEntry recording in recordings.OrderByDescending(r => r.StartedUtc))
        {
            if (recording.Pinned || string.Equals(recording.Folder, keep, StringComparison.OrdinalIgnoreCase))
                continue;
            // Once a limit is reached everything older goes, even a small one that would still fit: oldest first.
            full = full || kept >= mostKept || bytes + recording.Bytes > mostBytes;
            if (!full)
            {
                kept++;
                bytes += recording.Bytes;
            }
            else
            {
                doomed.Add(recording);
            }
        }
        return doomed;
    }
}
