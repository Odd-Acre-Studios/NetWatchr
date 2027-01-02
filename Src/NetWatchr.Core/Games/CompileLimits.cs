using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>How one run of a compile, or of Unity's editor, ended: its exit code, whether it was stopped for taking too long, and its largest process.</summary>
public sealed record CompileRun(int ExitCode, bool TimedOut, long LargestProcess);

/// <summary>A compile's last run, how many runs it had, and why it failed when the compiler is to blame and not the code.</summary>
public sealed record CompileEnd(CompileRun Run, int Runs, string? Broke);

/// <summary>
/// What a compile may take, so that a compiler gone wrong can't take the machine with it (2026-12-27: one cl.exe held
/// 245 GB). <see cref="Ours"/> is the same for every game. Only compiling is limited: an engine preparing content may need more.
/// </summary>
/// <param name="ProcessMemory">What each process of a compile may commit.</param>
public sealed partial record CompileLimits(long ProcessMemory, TimeSpan Time)
{
    /// <summary>One more try when the compiler itself broke; none for a mistake in the code.</summary>
    public const int MostRuns = 2;

    public static CompileLimits Ours { get; } = new(16L * 1024 * 1024 * 1024, TimeSpan.FromMinutes(30));

    /// <summary>Runs a compile, and once more when the compiler itself broke.</summary>
    /// <param name="compile">Runs it, given which run it is.</param>
    /// <param name="log">What the last run said.</param>
    /// <param name="broke">Told after each run that broke: the run, why, and whether it is tried again.</param>
    public async Task<CompileEnd> RunAsync(Func<int, Task<CompileRun>> compile, Func<string> log, Action<CompileRun, string, bool>? broke = null)
    {
        for (int run = 1; ; run++)
        {
            CompileRun ended = await compile(run).ConfigureAwait(true);
            string? why = Broke(ended, log());
            if (why is not null)
                broke?.Invoke(ended, why, run < MostRuns);
            if (why is null || run == MostRuns)
                return new CompileEnd(ended, run, why);
        }
    }

    private string? Broke(CompileRun run, string log)
    {
        if (run.TimedOut)
            return "took over " + Time.TotalMinutes.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " minutes";
        // One that dies at its cap doesn't always say why, so a hard crash or a peak at the cap counts too.
        return run.ExitCode != 0 && (run.ExitCode < 0 || run.LargestProcess >= ProcessMemory / 100 * 95 || BrokeLine().IsMatch(log))
            ? "crashed or ran out of memory"
            : null;
    }

    [GeneratedRegex(@"fatal error C1001|INTERNAL COMPILER ERROR|fatal error C1002|fatal error C1060|out of heap space|fatal error C1076|fatal error C3859|LNK1102|LLVM ERROR: out of memory|PLEASE submit a bug report|std::bad_alloc|exited with code -\d{10}|0xC0000(005|0FD|409)", RegexOptions.IgnoreCase)]
    private static partial Regex BrokeLine();
}
