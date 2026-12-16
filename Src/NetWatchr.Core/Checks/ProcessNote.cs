using System.Globalization;

namespace NetWatchr.Core.Checks;

/// <summary>
/// What's known of a process that didn't do its part (a client that never joined): whether it had already exited and
/// how, whether it wrote its Unity log, and the first lines it printed. Without it, a client that never started left
/// nothing to explain why (proto-character's CI, 2026-12-16).
/// </summary>
public static class ProcessNote
{
    /// <summary>How many of a process's first console lines are kept.</summary>
    public const int OutputKept = 20;

    /// <summary>How many of them a note shows.</summary>
    public const int OutputShown = 5;

    private const int LineLength = 200;

    /// <param name="exited">Whether it had exited before the session ended (not stopped by NetWatchr).</param>
    /// <param name="exitCode">Its exit code, when it had exited and the code could be read.</param>
    /// <param name="wroteLog">Whether its Unity log exists.</param>
    /// <param name="firstOutput">The first lines it printed.</param>
    public static string Describe(bool exited, int? exitCode, bool wroteLog, IReadOnlyList<string> firstOutput)
    {
        var parts = new List<string>
        {
            exited ? "it exited early" + (exitCode is { } code ? ", exit code " + code.ToString(CultureInfo.InvariantCulture) : "") : "it was still running",
            wroteLog ? "it wrote its Unity log" : "it wrote no Unity log",
        };
        List<string> shown = firstOutput.Where(line => !string.IsNullOrWhiteSpace(line)).Take(OutputShown)
            .Select(line => line.Length > LineLength ? line[..LineLength] + "..." : line).ToList();
        parts.Add(shown.Count == 0 ? "it printed nothing" : "it printed: " + string.Join(" | ", shown));
        return string.Join("; ", parts);
    }
}
