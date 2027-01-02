using System.IO.Compression;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform;

/// <summary>Releases a game to itch.io from CI, and sets a repository up for it (<see cref="ReleaseRules"/>).</summary>
/// <param name="variable">Reads a variable of the environment.</param>
/// <param name="uploader">Puts itch.io's own tool, butler, in a folder and returns its path.</param>
/// <param name="github">GitHub's own tool, <c>gh</c>.</param>
public sealed class Releases(Func<string, string?> variable, Func<string, string> uploader, string github = "gh")
{
    public static Releases Here() => new(Environment.GetEnvironmentVariable, FetchButler);

    private ReleasePlace Place => new(variable("GITHUB_ACTIONS") == "true", variable("GITHUB_REF"), variable("GITHUB_EVENT_NAME"), variable(ReleaseRules.TargetName));

    /// <summary>Whether this run releases the game's version. By hand only the version is looked at.</summary>
    /// <returns><c>Release</c> is null when that can't be told.</returns>
    public (string? Version, bool? Release, string Why) Check(GameProject game)
    {
        if (ProjectVersions.Current(game) is not { } version)
            return (null, null, VersionBump.FileOf(game.Engine) + " has no version of the form major.minor.patch.");
        if (Place.InCi && ReleaseRules.NotHere(Place) is { } notHere)
            return (version, false, "Nothing to release: " + notHere);
        (IReadOnlyList<string> tags, string? problem) = ProjectVersions.Released(game.Folder);
        return problem is not null ? (version, null, problem)
            : ReleaseRules.NotNew(version, tags) is { } notNew ? (version, false, "Nothing to release: " + notNew)
            : (version, true, "Version " + version + " isn't released yet.");
    }

    /// <summary>Uploads a build that CI tested, then tags its version. Everything that can be wrong is looked at before the first byte goes.</summary>
    /// <param name="build">The build's folder.</param>
    /// <param name="dryRun">Say what would go, from any computer, and send nothing.</param>
    public CheckEnd Publish(GameProject game, string build, bool dryRun, Action<string> say)
    {
        if (!dryRun && ReleaseRules.NotHere(Place) is { } notHere)
            return Failed(notHere + " --dry-run shows what would go.");
        (string? version, bool? release, string why) = Check(game);
        if (version is null || release is null || (release == false && !dryRun))
            return Failed(why);
        build = Path.GetFullPath(build);
        if (!Directory.Exists(build))
            return Failed("there is no build at " + build + ".");
        string declaration = Path.Combine(game.Folder, ArchitectureCheck.FileName);
        bool split = File.Exists(declaration) && ArchitectureCheck.Sides(File.ReadAllText(declaration)).Server.Count > 0;
        IReadOnlyList<string> files = Handovers.Files(build);
        string[] shipped = [.. files.Where(Handover.Ships)];
        if (ReleaseRules.Unfit(game, shipped, split, each => File.ReadAllBytes(Path.Combine(build, each))) is { } unfit)
            return Failed(unfit);
        string target = variable(ReleaseRules.TargetName) is { Length: > 0 } named ? named : "(no " + ReleaseRules.TargetName + " here)";
        long size = shipped.Sum(each => new FileInfo(Path.Combine(build, each)).Length);
        string what = FormattableString.Invariant($"{game.Product} {version}, {shipped.Length} files, {size / (1024.0 * 1024):0} MB, to {target}:{ReleaseRules.Channel}");
        if (dryRun)
            return new CheckEnd(true, [why, .. files.Except(shipped).Select(each => each.Split('/')[0]).Distinct().Select(each => "Stays behind: " + each), "Would upload " + what + ". Nothing was sent."]);
        if (string.IsNullOrEmpty(variable(ReleaseRules.KeyName)))
            return Failed(ReleaseRules.KeyName + " isn't set here. CI passes the repository's secret, which release setup makes.");
        if (variable("GITHUB_SHA") is not { Length: 40 } commit)
            return Failed("GITHUB_SHA isn't set here, so the release can't be tagged.");

        string work = Path.Combine(BuildServer.Temporary ?? Path.GetTempPath(), "netwatchr-release-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (shipped.Length != files.Count)
            {
                say("Leaving out what is not for players.");
                string stage = Path.Combine(work, "stage");
                foreach (string file in shipped)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(stage, file))!);
                    File.Copy(Path.Combine(build, file), Path.Combine(stage, file));
                }
                build = stage;
            }
            string butler = uploader(Path.Combine(work, "butler"));
            say("Uploading " + what + ".");
            // It reads the key from the environment, as we did: it is on no command line.
            int exitCode = Programs.Run(butler, ["push", build, target + ":" + ReleaseRules.Channel, "--userversion", version], shown: true).ExitCode;
            if (exitCode != 0)
                return Failed("butler couldn't upload it (exit " + exitCode + "). There is no tag, so running the job again tries again.");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        {
            return Failed("nothing was uploaded: " + exception.Message);
        }
        finally
        {
            if (Directory.Exists(work))
                Directory.Delete(work, recursive: true);
        }
        // Straight to origin: a tag made here would outlive a failed push, and block the next try.
        (int tagged, _, string error) = Programs.Run("git", ["-C", game.Folder, "push", "origin", commit + ":refs/tags/v" + version]);
        return tagged == 0 ? new CheckEnd(true, ["Released " + version + ": " + ReleaseRules.PageOf(target)])
            : Failed(version + " was uploaded, but not tagged: " + error + ". Until v" + version + " is there, the next push to main uploads it again.");
    }

    /// <summary>Gives a repository the key and the page that its CI releases with.</summary>
    /// <param name="key">Asks for the key. It goes to GitHub on gh's input, and is written nowhere.</param>
    public CheckEnd Setup(string folder, string target, Func<string> key)
    {
        if (!ReleaseRules.IsTarget(target))
            return Failed(target + " isn't user/game.");
        (int found, string repository, string error) = Programs.Run(github, ["repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner"], folder);
        if (found != 0 || repository.Length == 0)
            return Failed("gh can't tell which GitHub repository this is: " + error);
        string secret = key().Trim();
        if (secret.Length == 0)
            return Failed("no key was entered. Nothing was changed.");
        (int set, _, error) = Programs.Run(github, ["secret", "set", ReleaseRules.KeyName, "--repo", repository], folder, secret);
        if (set != 0)
            return Failed("gh couldn't store the key: " + error);
        (set, _, error) = Programs.Run(github, ["variable", "set", ReleaseRules.TargetName, "--body", target, "--repo", repository], folder);
        return set != 0 ? Failed("the key is stored, but gh couldn't set " + ReleaseRules.TargetName + ": " + error)
            : new CheckEnd(true, [repository + " releases to " + ReleaseRules.PageOf(target) + " from now on.", "To undo it:", "gh secret delete " + ReleaseRules.KeyName + " --repo " + repository,
                "gh variable delete " + ReleaseRules.TargetName + " --repo " + repository]);
    }

    private static CheckEnd Failed(string problem) => new(false, ["FAIL: " + problem]);

    /// <summary>The newest butler, from the address that itch.io gives for automation.</summary>
    private static string FetchButler(string folder)
    {
        (string system, string name) = OperatingSystem.IsWindows() ? ("windows-amd64", "butler.exe") : ("linux-amd64", "butler");
        Directory.CreateDirectory(folder);
        string zip = Path.Combine(folder, "butler.zip"), path = Path.Combine(folder, name);
        using (HttpClient web = new())
        using (Stream from = web.GetStreamAsync(new Uri("https://broth.itch.zone/butler/" + system + "/LATEST/archive/default")).GetAwaiter().GetResult())
        using (FileStream to = File.Create(zip))
            from.CopyTo(to);
        ZipFile.ExtractToDirectory(zip, folder);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        return path;
    }
}
