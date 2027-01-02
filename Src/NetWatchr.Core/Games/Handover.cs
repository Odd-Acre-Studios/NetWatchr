using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>What a build is handed over for.</summary>
public enum HandoverFor
{
    /// <summary>The network check, on a Linux runner.</summary>
    Check,

    /// <summary>The release, which may land on another Windows runner.</summary>
    Release,
}

/// <summary>
/// The rules for handing a tested build from one CI job to another, through the folder the runners share: what goes, where, and the proof that what arrives is
/// what was given. That proof is one hash, which travels through CI itself (<c>build-hash</c>) and not through the folder.
/// </summary>
public static partial class Handover
{
    /// <summary>In CI's outputs: the hash the other job asks for.</summary>
    public const string OutputName = "build-hash";

    private const int DifferencesShown = 10;

    /// <summary>Long enough to run a failed job again the same day.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    public const string RunAgain = "Use \"Re-run all jobs\", which builds and tests it again. \"Re-run failed jobs\" can't.";

    /// <summary>The handover's folder in the shared one, or what is wrong with what CI says.</summary>
    /// <param name="repository"><c>GITHUB_REPOSITORY</c>, as <c>owner/name</c>.</param>
    /// <param name="run"><c>GITHUB_RUN_ID</c>.</param>
    public static (string? Folder, string? Problem) Place(string? shared, string? repository, string? run, HandoverFor what) =>
        string.IsNullOrEmpty(shared) ? (null, "CI_HANDOFF isn't set here. It names the folder that the runners share.")
            : repository is null || !Repository().IsMatch(repository) ? (null, "GITHUB_REPOSITORY isn't set here, or isn't owner/name.")
            : run is null || !Run().IsMatch(run) ? (null, "GITHUB_RUN_ID isn't set here, or isn't a number.")
            : (Path.Combine(shared, repository.Replace('/', '_'), run + (what == HandoverFor.Release ? "-release" : "-check")), null);

    /// <summary>Whether a folder among a repository's handovers is one, by its name: <c>123-release</c>, and the run's own (<c>123</c>), where jobs leave each other notes.</summary>
    public static bool IsHandover(string name) => HandoverName().IsMatch(name);

    /// <summary>The folders and files of a game that go, from its own folder. A release's are at the top of the handover; a check's keep their place.</summary>
    public static IReadOnlyList<string> Parts(GameProject game, HandoverFor what)
    {
        bool unreal = game.Engine == GameEngine.Unreal;
        if (what == HandoverFor.Release)
            return [Relative(game, unreal ? game.PackageFolder(release: true) : game.BuildFolder)];
        string server = Relative(game, game.ServerBuildFolder);
        // What NetWatchr reads to know the game.
        return unreal ? [server, game.ProjectName + ".uproject", "Config/DefaultGame.ini", "Source/" + game.ProjectName + "Server.Target.cs", GameManifest.FileName]
            : [server, Relative(game, game.LinuxClientBuildFolder), "ProjectSettings/ProjectVersion.txt", "ProjectSettings/ProjectSettings.asset", "Packages/manifest.json", GameManifest.FileName];
    }

    /// <summary>What an engine leaves beside a build for its makers: Unity says so in the folder's name.</summary>
    /// <param name="path">From the build's folder, with forward slashes.</param>
    public static bool Ships(string path) =>
        !path.EndsWith(".debug", StringComparison.OrdinalIgnoreCase)
        && !path.Split('/').SkipLast(1).Any(each => each.Contains("DontShip", StringComparison.OrdinalIgnoreCase) || each.Contains("DoNotShip", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a file has to be allowed to run on Linux: a copy through Windows loses that.</summary>
    public static bool IsProgram(string path) =>
        path.EndsWith(".x86_64", StringComparison.Ordinal) || path.EndsWith(".sh", StringComparison.Ordinal)
        || (path.Contains("/Binaries/Linux/", StringComparison.Ordinal) && !Path.GetFileName(path).Contains('.', StringComparison.Ordinal));

    /// <summary>The list that goes beside a build: a line for each file, in an order that is always the same.</summary>
    public static string List(IEnumerable<(string Path, string Hash)> files) =>
        string.Join('\n', files.OrderBy(each => each.Path, StringComparer.Ordinal).Select(each => each.Hash + "  " + each.Path));

    public static string HashOf(string list) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(list)));

    /// <summary>What differs between the list that was given and the files that arrived; empty when nothing does.</summary>
    public static IReadOnlyList<string> Differences(string given, string arrived)
    {
        HashSet<string> before = [.. given.Split('\n')], after = [.. arrived.Split('\n')];
        List<string> found = [.. before.Except(after).Select(each => "tested: " + each), .. after.Except(before).Select(each => "found:  " + each)];
        return found.Count <= DifferencesShown ? found : [.. found.Take(DifferencesShown), "and " + (found.Count - DifferencesShown) + " more"];
    }

    private static string Relative(GameProject game, string folder) => Path.GetRelativePath(game.Folder, folder).Replace('\\', '/');

    [GeneratedRegex(@"^[A-Za-z0-9_-][A-Za-z0-9._-]*/[A-Za-z0-9_-][A-Za-z0-9._-]*\z")]
    private static partial Regex Repository();

    [GeneratedRegex(@"^[0-9]+\z")]
    private static partial Regex Run();

    [GeneratedRegex(@"^[0-9]+(-[a-z0-9]+)?\z")]
    private static partial Regex HandoverName();
}
