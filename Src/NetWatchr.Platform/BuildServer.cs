namespace NetWatchr.Platform;

/// <summary>What only GitHub Actions needs: an engine's whole log on the page, and the logs of crashes where the workflow can upload them.</summary>
public static class BuildServer
{
    public static bool IsHere => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    /// <summary>The folder that GitHub empties before each job (<c>RUNNER_TEMP</c>).</summary>
    public static string? Temporary => Environment.GetEnvironmentVariable("RUNNER_TEMP");

    /// <param name="logs">What the engine wrote, each shown folded.</param>
    /// <param name="kept">
    /// Logs kept aside in the project. A runner keeps its workspace between jobs, so they are also put in <c>unity-crashes</c> in
    /// <paramref name="temporary"/>, which each job starts empty: uploading that sends no old ones again.
    /// </param>
    public static void Show(IReadOnlyList<string> logs, IReadOnlyList<string> kept, string? temporary, TextWriter to)
    {
        foreach (string log in logs.Where(File.Exists))
        {
            to.WriteLine("::group::" + Path.GetFileName(log));
            foreach (string line in File.ReadLines(log))
                to.WriteLine(line);
            to.WriteLine("::endgroup::");
        }
        foreach (string log in kept.Where(File.Exists))
        {
            to.WriteLine("::warning title=The engine crashed or ran out of memory::Its log is kept: " + log);
            if (string.IsNullOrEmpty(temporary))
                continue;
            string folder = Path.Combine(temporary, Core.Games.UnityRunner.CrashFolder);
            Directory.CreateDirectory(folder);
            File.Copy(log, Path.Combine(folder, Path.GetFileName(log)), overwrite: true);
        }
    }
}
