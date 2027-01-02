using System.Text;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Tests;

/// <summary>A computer whose files are in memory and whose engines do what the test says.</summary>
internal sealed class MemoryWorkspace : IBuildWorkspace
{
    public Dictionary<string, string> Disk { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Variables { get; } = [];
    public List<(string Tool, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string>? Environment)> Ran { get; } = [];

    /// <summary>Folders with an open file in them.</summary>
    public HashSet<string> Held { get; } = [];

    /// <summary>What a program does, given its name and arguments: the files it writes, and its exit code.</summary>
    public Func<string, IReadOnlyList<string>, int> Run { get; set; } = (_, _) => 0;

    /// <summary>What the editor waits for before it ends.</summary>
    public Task EditorEnds { get; set; } = Task.CompletedTask;

    public DateTimeOffset Changed { get; set; }

    public bool IsBuildServer { get; set; }

    public int? Cores { get; set; }

    /// <summary>Another build that has the engine's tool now.</summary>
    public string? Builds { get; set; }

    public BuildTurn TakeTurn(string tool, string who) => Builds is { } other ? new BuildTurn(null, other) : new BuildTurn(new MemoryStream(), "");

    public string? EditorPath(string unityVersion) => "unity.exe";

    public string? EnvironmentVariable(string name) => Variables.GetValueOrDefault(name);

    public async Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        CompileRun run = await CompileAsync(editor, arguments, CompileLimits.Ours, environment, cancellationToken);
        await EditorEnds.WaitAsync(cancellationToken);
        return run;
    }

    public Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Ran.Add((Path.GetFileName(tool), arguments, environment is null ? null : new Dictionary<string, string>(environment)));
        return Task.FromResult(new CompileRun(Run(Path.GetFileName(tool), arguments), false, 0));
    }

    public Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Nothing here reads a program.");

    public string? ReadText(string path) => Disk.GetValueOrDefault(path);

    public byte[]? ReadBytes(string path) => Disk.TryGetValue(path, out string? text) ? Encoding.UTF8.GetBytes(text) : null;

    public void WriteBytes(string path, byte[] bytes) => Disk[path] = Encoding.UTF8.GetString(bytes);

    public bool DeleteFile(string path)
    {
        Disk.Remove(path);
        return true;
    }

    public bool IsInUse(string path) => false;

    public void DeleteFolder(string path)
    {
        foreach (string file in In(path))
            Disk.Remove(file);
    }

    public void CopyFile(string from, string to) => Disk[to] = Disk[from];

    public bool FileExists(string path) => Disk.ContainsKey(path);

    public bool FolderExists(string path) => In(path).Count > 0;

    public IReadOnlyList<string> Files(string folder, string pattern) =>
        [.. In(folder).Where(each => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(each))).Order(StringComparer.Ordinal)];

    public bool MoveFolder(string from, string to)
    {
        if (Held.Contains(from) || FolderExists(to))
            return false;
        Copy(from, to);
        DeleteFolder(from);
        return true;
    }

    public long? MirrorFolder(string from, string to, IReadOnlyList<string> leave)
    {
        if (Held.Contains(to))
            return null;
        DeleteFolder(to);
        Copy(from, to);
        return 5 * 1024 * 1024;
    }

    public (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths) => ("changed.cpp", Changed);

    private void Copy(string from, string to)
    {
        foreach (string file in In(from))
            Disk[to + file[from.Length..]] = Disk[file];
    }

    private List<string> In(string folder) => [.. Disk.Keys.Where(each => each.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))];
}
