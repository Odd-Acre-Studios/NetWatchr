using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using NetWatchr.Core.Games;
using NetWatchr.Core.Projects;

namespace NetWatchr.Platform;

/// <summary>Reads a project's files for the checks in Core. It writes nothing there.</summary>
public static class ProjectChecks
{
    /// <summary>The checks that come before a game's tests: they only read text, so they take a moment.</summary>
    public static IReadOnlyList<Func<CheckEnd>> BeforeTests(string folder) => [() => SpellingEnd(folder), () => ArchitectureEnd(folder)];

    /// <summary>US English in every text file that git has or would add.</summary>
    public static CheckEnd SpellingEnd(string folder)
    {
        (IReadOnlyList<Misspelling> found, int files, string? problem) = Spelling(folder);
        return problem is not null ? Failed([], problem)
            : found.Count > 0 ? Failed(found.Select(each => each.Path + ":" + each.Line + "  " + each.Found + " -> " + each.Right),
                found.Count + " British spelling(s). Everything is US English: code, comments, docs, scripts and commit messages.")
            : new CheckEnd(true, ["US English: OK (" + files + " files, " + SpellingCheck.Ours.Words + " words)."]);
    }

    /// <summary>Whether a game's parts use only what they may.</summary>
    public static CheckEnd ArchitectureEnd(string folder)
    {
        (ArchitectureResult? result, string? problem) = Architecture(folder);
        return result is null ? Failed([], problem!)
            : result.Problems.Count > 0 ? Failed(result.Problems, result.Problems.Count + " architecture problem(s). If one part seems to need another, propose a change to Contracts instead.")
            : new CheckEnd(true, ["Architecture: OK (" + result.Parts + " parts match " + ArchitectureCheck.FileName + ")."]);
    }

    private static CheckEnd Failed(IEnumerable<string> found, string problem) => new(false, [.. found, "FAIL: " + problem]);

    /// <summary>The British spellings in a project and how many files were read, or why it can't be checked.</summary>
    public static (IReadOnlyList<Misspelling> Found, int Files, string? Problem) Spelling(string folder)
    {
        (IReadOnlyList<string> files, string? problem) = Files(folder);
        if (problem is not null)
            return ([], 0, problem);
        List<string> read = files.Where(SpellingCheck.Reads).ToList();
        if (read.Count == 0)
            return ([], 0, folder + " has no files to check.");
        List<Misspelling> found = read.AsParallel().AsOrdered().SelectMany(path => SpellingCheck.Ours.Find(path, File.ReadLines(Path.Combine(folder, path)))).ToList();
        return (found, read.Count, null);
    }

    /// <summary>What is wrong with how a game's parts use each other, or why it can't be checked.</summary>
    public static (ArchitectureResult? Result, string? Problem) Architecture(string folder)
    {
        bool unreal = Directory.Exists(folder) && GameDiscovery.UnrealProject(folder) is not null;
        if (!unreal && !File.Exists(Path.Combine(folder, "ProjectSettings", "ProjectVersion.txt")))
            return (null, folder + " isn't a Unity or Unreal project.");
        string declaration = Path.Combine(folder, ArchitectureCheck.FileName);
        if (!File.Exists(declaration))
            return (null, "the game doesn't declare its parts: " + ArchitectureCheck.FileName + " is missing.");
        (IReadOnlyList<string> files, string? problem) = Files(folder);
        if (problem is not null)
            return (null, problem);
        string declared = File.ReadAllText(declaration);
        return (unreal
            ? ArchitectureCheck.Unreal(declared, Read(path => path.StartsWith("Source/", StringComparison.Ordinal) && path.EndsWith(".Build.cs", StringComparison.Ordinal)))
            : ArchitectureCheck.Unity(declared, Read(path => path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase))), null);

        List<CodeFile> Read(Func<string, bool> wanted) => files.Where(wanted).Select(path =>
        {
            string full = Path.Combine(folder, path);
            return new CodeFile(path, File.ReadAllText(full), File.Exists(full + ".meta") ? File.ReadAllText(full + ".meta") : null);
        }).ToList();
    }

    /// <summary>Every file git has or would add, from the folder, with forward slashes. One that was deleted and not yet committed is left out.</summary>
    private static (IReadOnlyList<string> Files, string? Problem) Files(string folder)
    {
        if (!Directory.Exists(folder))
            return ([], "the folder " + folder + " doesn't exist.");
        ProcessStartInfo start = new("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string argument in new[] { "-C", folder, "ls-files", "--cached", "--others", "--exclude-standard", "-z" })
            start.ArgumentList.Add(argument);
        try
        {
            using Process git = Process.Start(start)!;
            Task<string> error = git.StandardError.ReadToEndAsync();
            string listed = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode != 0
                ? ([], "git can't list the files of " + folder + ": " + error.GetAwaiter().GetResult().Trim())
                : (listed.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Where(path => File.Exists(Path.Combine(folder, path))).ToList(), null);
        }
        catch (Win32Exception)
        {
            return ([], "git isn't installed, or isn't on the PATH.");
        }
    }
}
