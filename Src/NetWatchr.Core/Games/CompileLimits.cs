using System.Text.RegularExpressions;

namespace NetWatchr.Core.Games;

/// <summary>How one run of a compile, or of Unity's editor, ended: its exit code, whether it was stopped for taking too long, and its largest process.</summary>
public sealed record CompileRun(int ExitCode, bool TimedOut, long LargestProcess);

/// <summary>
/// What a compile may take, so that a compiler gone wrong can't take the machine with it (2026-12-27: one cl.exe held
/// 245 GB). The numbers are the ones the Unreal games' own scripts use (<c>scripts/lib/Limits.ps1</c>). Only compiling
/// is limited: an engine preparing content may need more.
/// </summary>
public static partial class CompileLimits
{
    /// <summary>What each process of a compile may commit.</summary>
    public const long ProcessMemory = 16L * 1024 * 1024 * 1024;

    /// <summary>One more try when the compiler itself broke; none for a mistake in the code.</summary>
    public const int Runs = 2;

    public static readonly TimeSpan Time = TimeSpan.FromMinutes(30);

    /// <summary>Why a run failed when the compiler is to blame and not the code, or null.</summary>
    public static string? Broke(CompileRun run, string log)
    {
        if (run.TimedOut)
            return "took over " + Time.TotalMinutes.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " minutes";
        // One that dies at its cap doesn't always say why, so a hard crash or a peak at the cap counts too.
        return run.ExitCode != 0 && (run.ExitCode < 0 || run.LargestProcess >= ProcessMemory / 100 * 95 || BrokeLine().IsMatch(log))
            ? "crashed or ran out of memory"
            : null;
    }

    [GeneratedRegex(@"fatal error C1001|INTERNAL COMPILER ERROR|fatal error C1002|fatal error C1060|out of heap space|fatal error C1076|fatal error C3859|LNK1102|LLVM ERROR: out of memory|PLEASE submit a bug report|std::bad_alloc|exited with code -\d{10}|0xC0000(005|0FD|409)", RegexOptions.IgnoreCase)]
    private static partial Regex BrokeLine();
}
