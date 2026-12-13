using System.Globalization;
using System.Text;
using NetWatchr.Core.Recording;
using NetWatchr.Core.Sessions;

namespace NetWatchr.Platform;

/// <summary>
/// Recorded sessions on disk: <c>&lt;root&gt;\&lt;yyyyMMdd-HHmmss&gt;Z-&lt;product&gt;\</c>, with a folder per process holding
/// a file per kind (<c>play.jsonl</c>, <c>connections.jsonl</c>, <c>commands.jsonl</c>, <c>metrics.jsonl</c>,
/// <c>problems.jsonl</c>), and the session's <c>summary.json</c>. A <c>pinned</c> file in a recording keeps it forever.
/// </summary>
public sealed class RecordingStore(string root) : IRecordingStore
{
    public const string PinnedMarker = "pinned";
    private const string StampFormat = "yyyyMMdd-HHmmss";

    public string Root { get; } = root;

    public IRecording Begin(string product, DateTimeOffset startedUtc)
    {
        string name = startedUtc.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture) + "Z-" + Safe(product);
        string folder = Path.Combine(Root, name);
        for (int n = 2; Directory.Exists(folder); n++)
            folder = Path.Combine(Root, name + "-" + n.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        return new FileRecording(folder);
    }

    public IReadOnlyList<RecordingEntry> List()
    {
        if (!Directory.Exists(Root))
            return [];
        var entries = new List<RecordingEntry>();
        foreach (string folder in Directory.EnumerateDirectories(Root))
        {
            string name = Path.GetFileName(folder);
            DateTimeOffset started = name.Length >= StampFormat.Length
                && DateTime.TryParseExact(name[..StampFormat.Length], StampFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime stamp)
                ? new DateTimeOffset(stamp, TimeSpan.Zero)
                : new DateTimeOffset(Directory.GetCreationTimeUtc(folder), TimeSpan.Zero);
            long bytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            entries.Add(new RecordingEntry(folder, started, bytes, File.Exists(Path.Combine(folder, PinnedMarker))));
        }
        return entries;
    }

    public int Prune(string? keep)
    {
        int deleted = 0;
        foreach (RecordingEntry doomed in RecordingRetention.ToDelete(List(), keep))
        {
            try
            {
                Directory.Delete(doomed.Folder, recursive: true);
                deleted++;
            }
            catch (IOException)
            {
                // Open in a viewer; the next prune gets it.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return deleted;
    }

    public static void Pin(string folder, bool pinned)
    {
        string marker = Path.Combine(folder, PinnedMarker);
        if (pinned)
            File.WriteAllText(marker, "Kept by NetWatchr's retention until unpinned.\n");
        else if (File.Exists(marker))
            File.Delete(marker);
    }

    private static string Safe(string text)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new(text.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return safe.Length == 0 ? "game" : safe;
    }

    private sealed class FileRecording(string folder) : IRecording
    {
        private readonly Dictionary<string, StreamWriter> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Folder { get; } = folder;

        public void Write(string process, string file, string line)
        {
            string key = process + "/" + file;
            if (!_files.TryGetValue(key, out StreamWriter? writer))
            {
                string directory = Path.Combine(Folder, Safe(process));
                Directory.CreateDirectory(directory);
                // Flushed every line and shared for reading: a recording can be read while the session runs, and survives a crash.
                writer = new StreamWriter(new FileStream(Path.Combine(directory, file), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
                _files[key] = writer;
            }
            writer.WriteLine(line);
        }

        public void Finish(string summaryJson)
        {
            File.WriteAllText(Path.Combine(Folder, "summary.json"), summaryJson + "\n", new UTF8Encoding(false));
            Dispose();
        }

        public void Dispose()
        {
            foreach (StreamWriter writer in _files.Values)
                writer.Dispose();
            _files.Clear();
        }
    }
}
