using NetWatchr.Core.Checks;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>Reads a game folder's project files into a <see cref="GameProject"/>.</summary>
public static class GameProjectLoader
{
    /// <summary>
    /// Reads a game's project and gives it its playtests folder (<see cref="PlaytestsFolderFor"/>), moving any it kept
    /// in its own folder (before 0.15.0) there first (<see cref="PlaytestMigration"/>).
    /// </summary>
    public static (GameProject? Game, string? Problem) Load(string folder) => Load(folder, AppPaths.Playtests);

    public static (GameProject? Game, string? Problem) Load(string folder, string playtestsRoot)
    {
        (GameProject? game, string? problem) = Read(folder);
        if (game is null)
            return (null, problem);
        game = game with { PlaytestsFolder = PlaytestsFolderFor(playtestsRoot, game.Product), HasKit = KitFiles.For(game.Engine)?.IsIn(folder) ?? false };
        PlaytestMigration.Move(game.Folder, game.PlaytestsFolder);
        return (game, null);
    }

    /// <summary>A game's playtests folder: under the root, named for its product (characters a folder can't hold replaced).</summary>
    public static string PlaytestsFolderFor(string playtestsRoot, string product) =>
        Path.Combine(playtestsRoot, string.Concat(product.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim());

    private static (GameProject? Game, string? Problem) Read(string folder)
    {
        string? Read(params string[] parts)
        {
            string path = Path.Combine([folder, .. parts]);
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        if (!Directory.Exists(folder))
            return (null, "the folder doesn't exist");
        if (GameDiscovery.UnrealProject(folder) is { } unreal)
        {
            string name = Path.GetFileNameWithoutExtension(unreal);
            return UnrealProjectReader.Read(Path.GetFullPath(folder), name, Read(Path.GetFileName(unreal)) ?? "", Read("Config", "DefaultGame.ini"),
                File.Exists(Path.Combine(folder, "Source", name + "Server.Target.cs")), Read(GameManifest.FileName), UnrealEngines.Find);
        }
        if (Read(GodotProjectReader.FileName) is { } godot)
            return GodotProjectReader.Read(Path.GetFullPath(folder), godot, Read(GameManifest.FileName));
        return GameProjectReader.Read(Path.GetFullPath(folder), Read("ProjectSettings", "ProjectVersion.txt"),
            Read("ProjectSettings", "ProjectSettings.asset"), Read("Packages", "manifest.json"), AssemblyNames(folder), Read(GameManifest.FileName));
    }

    /// <summary>The names of the project's assembly definitions, under Assets/ only (never Library/ or Packages/).</summary>
    private static IEnumerable<string> AssemblyNames(string folder)
    {
        string assets = Path.Combine(folder, "Assets");
        try
        {
            return Directory.Exists(assets)
                ? Directory.EnumerateFiles(assets, "*.asmdef", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList()
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>
/// The engine and the project's files, for <see cref="GameBuilder"/>. Unity's editors are found the way the Unity Hub
/// keeps them: <c>UNITY_ROOT</c> if set, else the Hub's own "editors folder" setting, else its default folder.
/// </summary>
public sealed class UnityWorkspace : IBuildWorkspace
{
    public int? Cores { get; init; }

    public BuildTurn TakeTurn(string tool, string who) =>
        OperatingSystem.IsWindows() ? BuildLocks.Take(tool, who, Path.GetTempPath(), DateTimeOffset.UtcNow) : new BuildTurn(new MemoryStream(), "");

    public string? EditorPath(string unityVersion)
    {
        foreach (string root in EditorRoots())
        {
            string editor = Path.Combine(root, unityVersion, "Editor", "Unity.exe");
            if (File.Exists(editor))
                return editor;
        }
        return null;
    }

    /// <summary>Where installed editors may be, most specific first.</summary>
    public static IEnumerable<string> EditorRoots()
    {
        if (Environment.GetEnvironmentVariable("UNITY_ROOT") is { Length: > 0 } fromEnvironment)
            yield return fromEnvironment;
        string hubSetting = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub", "secondaryInstallPath.json");
        string? fromHub = null;
        try
        {
            if (File.Exists(hubSetting))
                fromHub = JsonSerializer.Deserialize<string>(File.ReadAllText(hubSetting));
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            fromHub = null;
        }
        if (!string.IsNullOrWhiteSpace(fromHub))
            yield return fromHub;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
    }

    public bool IsBuildServer => BuildServer.IsHere;

    public string? EnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public async Task<CompileRun> RunEditorAsync(string editor, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken) =>
        // The limits are Windows' own; elsewhere the editor runs without them. What it leaves behind stays: Unity's license
        // helper serves every Unity on the machine, other projects' included.
        OperatingSystem.IsWindows()
            ? await LimitedProcess.RunAsync(editor, arguments, EditorLimits.ProcessMemory, Timeout.InfiniteTimeSpan, cancellationToken, endsAll: false, environment, Cores).ConfigureAwait(false)
            : new CompileRun(await RunPlainAsync(editor, arguments, cancellationToken).ConfigureAwait(false), false, 0);

    private static async Task<int> RunPlainAsync(string shell, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(shell) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The engine didn't start.");
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return process.ExitCode;
    }

    public async Task<CompileRun> CompileAsync(string tool, IReadOnlyList<string> arguments, CompileLimits limits, IReadOnlyDictionary<string, string>? environment,
        CancellationToken cancellationToken) =>
        // Unreal's batch files are for Windows only, and so are the limits.
        OperatingSystem.IsWindows()
            ? await LimitedProcess.RunAsync(tool, arguments, limits.ProcessMemory, limits.Time, cancellationToken, environment: environment, cores: Cores).ConfigureAwait(false)
            : new CompileRun(await RunPlainAsync(tool, arguments, cancellationToken).ConfigureAwait(false), false, 0);

    public async Task<(int ExitCode, string Output)> RunForTextAsync(string tool, IReadOnlyList<string> arguments, string folder, CancellationToken cancellationToken)
    {
        ProcessStartInfo start = new(tool) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        StringBuilder said = new();
        using Process process = new() { StartInfo = start };
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, tool + " isn't installed, or isn't on the PATH.");
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        lock (said)
            return (process.ExitCode, said.ToString());

        void Keep(object sender, DataReceivedEventArgs line)
        {
            lock (said)
                said.Append(line.Data).Append('\n');
        }
    }

    public string? ReadText(string path)
    {
        try
        {
            // Shared: the editor may still hold its log for a moment after exiting.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public byte[]? ReadBytes(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;

    public void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public bool IsInUse(string path)
    {
        try
        {
            using FileStream open = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public bool DeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void DeleteFolder(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    public void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool FolderExists(string path) => Directory.Exists(path);

    public IReadOnlyList<string> Files(string folder, string pattern) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories).Order(StringComparer.Ordinal)] : [];

    public bool MoveFolder(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public long? MirrorFolder(string from, string to, IReadOnlyList<string> leave) => FolderMirror.Make(from, to, leave);

    public (string Path, DateTimeOffset At)? LastChange(IReadOnlyList<string> paths)
    {
        FileInfo? last = paths.Where(Directory.Exists).SelectMany(BuildFreshness.OwnFiles)
            .Concat(paths.Where(File.Exists).Select(each => new FileInfo(each))).MaxBy(When);
        return last is null ? null : (last.FullName, When(last));

        // Both dates: a file copied, or switched to in git, can be older than when it got here.
        static DateTime When(FileInfo file) => file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc;
    }
}

/// <summary>Starts game processes as play-net.ps1 does, with their console output read and dropped.</summary>
public sealed class ProcessHost : IProcessHost
{
    public IGameProcess Start(ProcessSpec spec)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(spec.LogPath)!);
        if (spec.IsUnseen)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Only Windows has a desktop nobody sees.");
            (Process unseen, IDisposable holds) = LimitedProcess.StartUnseen(spec);
            return new GameProcess(unseen, tie: holds);
        }
        var start = new ProcessStartInfo(spec.Executable)
        {
            WorkingDirectory = spec.WorkingFolder,
            UseShellExecute = false,
            // The player prints its memory setup to the console; what matters is in its -logFile. Read and dropped,
            // so it neither shows nor fills a pipe and stalls the game.
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Kept open for as long as NetWatchr runs: such a container quits when its input ends.
            RedirectStandardInput = spec.Container is not null && spec.EndsWithNetWatchr,
            CreateNoWindow = !spec.Windowed,
        };
        foreach (string argument in spec.Arguments)
            start.ArgumentList.Add(argument);
        Process process = Process.Start(start) ?? throw new InvalidOperationException("The game didn't start: " + spec.Executable);
        SafeFileHandle? tie = spec.EndsWithNetWatchr && OperatingSystem.IsWindows() ? LimitedProcess.EndWithNetWatchr(process) : null;
        // Its first lines are kept (a container that never started says why here); the rest is read and dropped.
        var first = new List<string>();
        void Keep(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;
            lock (first)
            {
                if (first.Count < ProcessNote.OutputKept)
                    first.Add(line);
            }
        }
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new GameProcess(process, first, tie);
    }

    public void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    public int FreeUdpPort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    public int FreeTcpPort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    public string? DockerProblem()
    {
        (int exit, string output) = Docker(TimeSpan.FromSeconds(15), "info", "--format", "{{.ServerVersion}} {{.OSType}}");
        if (exit == -1)
            return "Docker isn't installed: docker wasn't found.";
        if (exit != 0)
            return "Docker isn't running.";
        return output.Contains("linux", StringComparison.OrdinalIgnoreCase) ? null : "Docker runs Windows containers; switch it to Linux containers.";
    }

    public void KillContainer(string container) => Docker(TimeSpan.FromSeconds(15), "kill", container);

    public IReadOnlyList<string> RunningContainers(string prefix) =>
        Docker(TimeSpan.FromSeconds(15), "ps", "--filter", "name=^" + prefix, "--format", "{{.Names}}").Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool FileExists(string path) => File.Exists(path);

    public void EnsureFolder(string path) => Directory.CreateDirectory(path);

    /// <summary>Runs the docker CLI and waits: its exit code (-1 when it isn't there or didn't finish) and its output.</summary>
    private static (int Exit, string Output) Docker(TimeSpan wait, params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using Process process = Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(wait))
            {
                process.Kill();
                return (-1, "");
            }
            return (process.ExitCode, output.Result);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, "");
        }
    }

    private sealed class GameProcess(Process process, List<string>? first = null, IDisposable? tie = null) : IGameProcess
    {
        public int Id { get; } = process.Id;

        public IReadOnlyList<string> FirstOutput
        {
            get
            {
                if (first is null)
                    return [];
                lock (first)
                    return first.ToList();
            }
        }

        public bool HasExited
        {
            get
            {
                try
                {
                    return process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public int? ExitCode
        {
            get
            {
                try
                {
                    return process.HasExited ? process.ExitCode : null;
                }
                catch (InvalidOperationException)
                {
                    return null;
                }
            }
        }

        public void Kill()
        {
            try
            {
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }

        public void Dispose()
        {
            tie?.Dispose();
            process.Dispose();
        }
    }
}
