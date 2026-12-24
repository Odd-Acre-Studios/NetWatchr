using System.Text.RegularExpressions;
using NetWatchr.Core.Checks;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Platform;

/// <summary>
/// Reads a session folder (a game's <c>&lt;playtests&gt;/&lt;UTC&gt;-net/</c>) for the check: each process's split logs
/// (its folder: play, connections, commands, problems) and the error lines of its Unity log (<c>&lt;label&gt;.log</c>).
/// </summary>
public static partial class SessionReader
{
    public static readonly string[] SplitLogFiles = ["session.json", "play.jsonl", "connections.jsonl", "commands.jsonl", "metrics.jsonl", "problems.jsonl"];

    public static IReadOnlyList<CheckedProcess> Read(string sessionFolder)
    {
        var processes = new List<CheckedProcess>();
        var labels = Directory.EnumerateDirectories(sessionFolder).Select(Path.GetFileName).OfType<string>()
            .Concat(Directory.EnumerateFiles(sessionFolder, "*.log").Select(Path.GetFileNameWithoutExtension).OfType<string>())
            .Where(label => label == "server" || label.StartsWith("client", StringComparison.Ordinal))
            .Distinct().OrderBy(label => label == "server" ? "" : label, StringComparer.Ordinal);
        foreach (string label in labels)
        {
            string folder = Path.Combine(sessionFolder, label);
            var sizes = new Dictionary<string, long>();
            foreach (string file in SplitLogFiles)
            {
                string path = Path.Combine(folder, file);
                if (File.Exists(path))
                    sizes[file] = new FileInfo(path).Length;
            }
            List<GameEvent> events = [.. Messages(folder, "play.jsonl").OfType<GameEvent>(), .. Messages(folder, "connections.jsonl").OfType<GameEvent>()];
            events.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
            processes.Add(new CheckedProcess(label, events, Messages(folder, "problems.jsonl").OfType<Problem>().ToList(),
                LogErrors(Path.Combine(sessionFolder, label + ".log")), sizes, Messages(folder, "commands.jsonl").OfType<GameEvent>().ToList()));
        }
        return processes;
    }

    private static IEnumerable<TelemetryMessage> Messages(string folder, string file)
    {
        string path = Path.Combine(folder, file);
        if (!File.Exists(path))
            yield break;
        foreach (string line in ReadLines(path))
        {
            if (TelemetryParser.Parse(line) is { } message)
                yield return message;
        }
    }

    /// <summary>
    /// A real error in a Unity log: an exception's own line ("SomethingException: ..."), or Unity's [Error]. Stack traces
    /// name methods like GetOrCreateSystemsAndLogException, which aren't errors. In an Unreal log, an Error or Fatal line.
    /// </summary>
    private static List<string> LogErrors(string path) =>
        File.Exists(path) ? ReadLines(path).Where(line => ErrorLine().IsMatch(line)).Select(line => line.Trim()).Take(3).ToList() : [];

    /// <summary>Lines of a file another process may still be writing.</summary>
    private static IEnumerable<string> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    [GeneratedRegex(@"^\s*[\w.]+Exception: |\[Error\]|^(?:\[[\d.:-]+\]\[\s*\d+\])?Log\w+: (?:Error|Fatal): ")]
    private static partial Regex ErrorLine();
}
