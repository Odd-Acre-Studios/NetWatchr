using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform;

/// <summary>Gives a tested build to another CI job through the folder the runners share, and takes it there (<see cref="Handover"/>).</summary>
/// <param name="shared"><c>CI_HANDOFF</c>.</param>
public sealed class Handovers(string? shared, string? repository, string? run, TimeProvider time)
{
    private const string Build = "build", ListName = "sha256.txt";

    public static Handovers Here() =>
        new(Environment.GetEnvironmentVariable("CI_HANDOFF"), Environment.GetEnvironmentVariable("GITHUB_REPOSITORY"), Environment.GetEnvironmentVariable("GITHUB_RUN_ID"), TimeProvider.System);

    /// <summary>Copies a game's build there, and returns its hash, which the other job has to be told by CI itself. Old handovers of this repository go.</summary>
    public (string? Hash, IReadOnlyList<string> Said) Give(GameProject game, HandoverFor what)
    {
        (string? place, string? problem) = Handover.Place(shared, repository, run, what);
        if (place is null || (problem = Problem(game, what)) is not null)
            return (null, ["FAIL: " + problem]);

        // "Re-run all jobs" keeps the run's number. The list is written last, so half a handover is never taken for one.
        if (Directory.Exists(place))
            Directory.Delete(place, recursive: true);
        List<(string From, string To)> files = [];
        foreach (string part in Handover.Parts(game, what))
        {
            string from = Path.Combine(game.Folder, part);
            string top = what == HandoverFor.Release ? "" : part;
            if (Directory.Exists(from))
                files.AddRange(Files(from).Where(Handover.Ships).Select(each => (Path.Combine(from, each), top.Length == 0 ? each : top + "/" + each)));
            else if (File.Exists(from))
                files.Add((from, part));
        }
        string list = Copy(files, Path.Combine(place, Build));
        File.WriteAllText(Path.Combine(place, ListName), list);
        string hash = Handover.HashOf(list);
        return (hash, [.. RemoveOld(Path.GetDirectoryName(place)!), "Handed over " + Count(files.Count) + " to " + place + " (" + Handover.OutputName + " " + hash + ")."]);
    }

    /// <summary>Copies the build of this run into a folder, and proves that the copy is what was given.</summary>
    /// <param name="to">A folder that isn't there yet, or is empty.</param>
    public (bool Ok, IReadOnlyList<string> Said) Take(string to, HandoverFor what, string expected)
    {
        (string? place, string? problem) = Handover.Place(shared, repository, run, what);
        if (place is null)
            return Failed(problem!);
        to = Path.GetFullPath(to);
        if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any())
            return Failed(to + " isn't empty, and nothing in it is removed. Name a new folder.");
        string build = Path.Combine(place, Build), list = Path.Combine(place, ListName);
        if (!Directory.Exists(build) || !File.Exists(list))
            return Failed("there is no build at " + place + ". Handovers are removed after a day. " + Handover.RunAgain);
        string given = File.ReadAllText(list);
        if (!string.Equals(Handover.HashOf(given), expected, StringComparison.OrdinalIgnoreCase))
            return Failed("the list at " + list + " isn't the one that was given. " + Handover.RunAgain);

        // The copy is what gets used, so the copy is what is checked.
        IReadOnlyList<string> files = Files(build);
        Copy([.. files.Select(each => (Path.Combine(build, each), each))], to);
        IReadOnlyList<string> differences = Handover.Differences(given, Handover.List(Hashes(to, Files(to))));
        if (differences.Count > 0)
        {
            Directory.Delete(to, recursive: true);
            return new(false, [.. differences, "FAIL: the build at " + build + " isn't the one that was tested. " + Handover.RunAgain]);
        }
        if (!OperatingSystem.IsWindows())
        {
            foreach (string program in files.Where(Handover.IsProgram).Select(each => Path.Combine(to, each)))
                File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute);
        }
        return new(true, ["Took the tested build: " + Count(files.Count) + ", every hash matches. It is in " + to + "."]);

        static (bool, IReadOnlyList<string>) Failed(string problem) => (false, ["FAIL: " + problem]);
    }

    /// <summary>Why this can't be given: a part isn't built, or it isn't what it should be. A game's development build and its release share a folder.</summary>
    private static string? Problem(GameProject game, HandoverFor what)
    {
        UnityWorkspace workspace = new();
        if (game.Engine == GameEngine.Unity)
        {
            return what == HandoverFor.Release ? UnityBuildCheck.Problem(game, BuildKind.Release, workspace) ?? Servers()
                : UnityBuildCheck.Problem(game, BuildKind.LinuxServer, workspace) ?? UnityBuildCheck.Problem(game, BuildKind.LinuxClient, workspace);
        }
        // A game split into a server and a client ships both of its servers.
        string? Servers() => ArchitectureCheck.Sides(workspace.ReadText(Path.Combine(game.Folder, ArchitectureCheck.FileName)) ?? "").Server.Count == 0 ? null
            : UnityBuildCheck.Problem(game, BuildKind.LinuxServerRelease, workspace);

        string folder = Path.Combine(game.Folder, Handover.Parts(game, what)[0]);
        string[] programs = Directory.Exists(folder) ? Directory.GetFiles(folder, what == HandoverFor.Release ? "*.exe" : game.ProjectName + "Server*", SearchOption.AllDirectories) : [];
        if (programs.Length == 0)
            return "there is no program in " + folder + ". Build it first.";
        return what == HandoverFor.Release && TelemetryTrace.Find(workspace.Files(folder, "*"), workspace.ReadBytes) is { } telemetry
            ? "the release contains NetWatchr's telemetry (" + telemetry + "); it must not." : null;
    }

    /// <summary>Another runner may be removing the same one, which is no reason to fail.</summary>
    private IEnumerable<string> RemoveOld(string ours)
    {
        foreach (DirectoryInfo old in new DirectoryInfo(ours).GetDirectories().Where(each => Handover.IsHandover(each.Name) && each.LastWriteTimeUtc < time.GetUtcNow().UtcDateTime - Handover.Kept))
        {
            string said = "Removed an old handover: " + old.Name + ".";
            try
            {
                old.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                said = "An old handover couldn't be removed: " + old.Name + " (" + exception.Message + ").";
            }
            yield return said;
        }
    }

    /// <summary>Copies files and returns the list of what they were when they were read.</summary>
    private static string Copy(IReadOnlyList<(string From, string To)> files, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (string parent in files.Select(each => Path.GetDirectoryName(Path.Combine(folder, each.To))!).Distinct(StringComparer.Ordinal))
            Directory.CreateDirectory(parent);
        ConcurrentBag<(string, string)> hashes = [];
        Parallel.ForEach(files, s_atOnce, each =>
        {
            hashes.Add((each.To, Hash(each.From)));
            File.Copy(each.From, Path.Combine(folder, each.To));
        });
        return Handover.List(hashes);
    }

    private static readonly ParallelOptions s_atOnce = new() { MaxDegreeOfParallelism = 8 };

    private static IEnumerable<(string, string)> Hashes(string folder, IReadOnlyList<string> files) =>
        files.AsParallel().WithDegreeOfParallelism(s_atOnce.MaxDegreeOfParallelism).Select(each => (each, Hash(Path.Combine(folder, each))));

    private static string Hash(string file)
    {
        using FileStream stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>Every file below a folder, from that folder. A link isn't followed: it could lead anywhere.</summary>
    internal static IReadOnlyList<string> Files(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(each => Path.GetRelativePath(folder, each).Replace('\\', '/'))];

    private static string Count(int files) => files.ToString(CultureInfo.InvariantCulture) + (files == 1 ? " file" : " files");
}
