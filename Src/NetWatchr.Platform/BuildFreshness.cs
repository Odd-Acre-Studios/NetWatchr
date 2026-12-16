using System.Diagnostics;
using System.Globalization;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Whether a game's Windows build is older than its project: its last commit, or a file changed since in Assets,
/// Packages or ProjectSettings. Matt played a build from before the feature he was testing, with nothing to say so
/// (2026-12-16).
/// </summary>
public static class BuildFreshness
{
    /// <summary>Why the build is stale, for the user; null when it's current (or there's no build to judge).</summary>
    public static string? Problem(GameProject game)
    {
        if (!File.Exists(game.Executable))
            return null;
        DateTime built = File.GetLastWriteTimeUtc(game.Executable);
        if (LastCommit(game.Folder) is { } committed && committed > built)
            return "The build (" + Stamp(built) + ") is older than the last commit to the project (" + Stamp(committed) + ").";
        if (NewestChange(game.Folder, built) is { } changed)
            return "The build (" + Stamp(built) + ") is older than " + changed.Path + " (changed " + Stamp(changed.At) + ").";
        return null;
    }

    /// <summary>
    /// The newest file git sees as changed or new in the project's folders, if changed after the build. Only what git
    /// reports: a build rewrites ProjectSettings.asset and puts it back as it was, which a scan by date would count.
    /// </summary>
    private static (string Path, DateTime At)? NewestChange(string folder, DateTime after)
    {
        (string Path, DateTime At)? newest = null;
        foreach (string line in Git(folder, "status", "--porcelain", "--untracked-files=all", "--", "Assets", "Packages", "ProjectSettings")
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 4)
                continue;
            string relative = line[3..].Trim().Trim('"');
            if (relative.Contains(" -> ", StringComparison.Ordinal))
                relative = relative[(relative.IndexOf(" -> ", StringComparison.Ordinal) + 4)..];
            string file = Path.Combine(folder, relative);
            if (!File.Exists(file))
                continue;
            DateTime at = File.GetLastWriteTimeUtc(file);
            if (at > after && (newest is null || at > newest.Value.At))
                newest = (relative, at);
        }
        return newest;
    }

    private static DateTime? LastCommit(string folder) =>
        long.TryParse(Git(folder, "log", "-1", "--format=%ct", "--", "Assets", "Packages", "ProjectSettings").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
            : null;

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
            git.StandardError.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? output : "";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    private static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
}
