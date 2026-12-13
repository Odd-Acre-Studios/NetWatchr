using System.Diagnostics;
using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Single-player sessions on disk, where the template's play.ps1 kept them: the game's <c>Logs/playtests/&lt;UTC&gt;.log</c>
/// (the gameplay lines under a header), <c>.player.log</c> (the full player log, which Unity overwrites every run)
/// and <c>.server.log</c> (a networked game's background server); the newest 20 kept.
/// </summary>
public sealed class PlayRecords : IPlayRecords
{
    /// <summary>Unity's own place for a player's log: <c>%USERPROFILE%\AppData\LocalLow\&lt;company&gt;\&lt;product&gt;\Player.log</c>.</summary>
    public string PlayerLog(GameProject game) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", game.Company, game.Product, "Player.log");

    public ILogFollower Follow(string path) => new FileFollower(path);

    public IPlayRecord Begin(GameProject game, string stamp, string header)
    {
        string folder = Path.Combine(game.LogsFolder, "playtests");
        Directory.CreateDirectory(folder);
        IEnumerable<string> sessions = Directory.EnumerateFiles(folder, "*.log").Select(Path.GetFileName).OfType<string>()
            .Where(name => !name.EndsWith(".player.log", StringComparison.Ordinal) && !name.EndsWith(".server.log", StringComparison.Ordinal));
        foreach (string old in PlayRules.ToDelete(sessions))
        {
            foreach (string companion in new[] { old, old[..^4] + ".player.log", old[..^4] + ".server.log" })
            {
                try
                {
                    File.Delete(Path.Combine(folder, companion));
                }
                catch (IOException)
                {
                    // Open in a viewer: the next session deletes it.
                }
            }
        }
        return new PlayRecord(Path.Combine(folder, stamp + ".log"), header);
    }

    public (string Name, string Commit, bool Dirty) Repository(GameProject game)
    {
        string commit = Git(game.Folder, "rev-parse", "--short", "HEAD").Trim();
        bool dirty = Git(game.Folder, "status", "--porcelain").Trim().Length > 0;
        return (Path.GetFileName(game.Folder.TrimEnd('\\', '/')), commit.Length > 0 ? commit : "?", dirty);
    }

    private static string Git(string folder, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-C");
            start.ArgumentList.Add(folder);
            foreach (string argument in arguments)
                start.ArgumentList.Add(argument);
            using Process git = Process.Start(start)!;
            string output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? output : "";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    private sealed class PlayRecord : IPlayRecord
    {
        private readonly StreamWriter _writer;

        public PlayRecord(string path, string header)
        {
            Path = path;
            _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            foreach (string line in header.Split('\n'))
                _writer.WriteLine(line);
        }

        public string Path { get; }

        public void Write(string line) => _writer.WriteLine(line);

        public void Close(string closingLine, string playerLog, string? serverLog)
        {
            _writer.WriteLine(closingLine);
            string stem = Path[..^4];
            CopyShared(playerLog, stem + ".player.log");
            if (serverLog is not null)
                CopyShared(serverLog, stem + ".server.log");
        }

        public void Dispose() => _writer.Dispose();

        /// <summary>Copies a log the game (or its server, still stopping) may still hold open.</summary>
        private static void CopyShared(string from, string to)
        {
            if (!File.Exists(from))
                return;
            using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = new FileStream(to, FileMode.Create, FileAccess.Write);
            source.CopyTo(target);
        }
    }

    /// <summary>
    /// Reads what's appended to a file another process writes, from where it left off, keeping a partial last line for
    /// the next read; starts over if the file got shorter (a new run replaced it).
    /// </summary>
    private sealed class FileFollower(string path) : ILogFollower
    {
        private long _offset;
        private string _partial = "";

        public DateTimeOffset? LastWriteUtc => File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;

        public IReadOnlyList<string> ReadNew() => Read(keepPartial: true);

        public IReadOnlyList<string> ReadRest() => Read(keepPartial: false);

        private List<string> Read(bool keepPartial)
        {
            if (!File.Exists(path))
                return [];
            string text;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length < _offset)
                {
                    _offset = 0;
                    _partial = "";
                }
                stream.Seek(_offset, SeekOrigin.Begin);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                text = _partial + reader.ReadToEnd();
                _offset = stream.Length;
            }
            catch (IOException)
            {
                return [];
            }
            List<string> lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
            _partial = keepPartial ? lines[^1] : "";
            if (keepPartial)
                lines.RemoveAt(lines.Count - 1);
            return lines;
        }
    }
}
