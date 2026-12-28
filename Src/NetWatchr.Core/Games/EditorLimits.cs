namespace NetWatchr.Core.Games;

/// <summary>
/// What a Unity build may take, so that an editor gone wrong can't take the machine with it (2026-12-28: one held 207 GB,
/// and other programs crashed for want of memory). Far above what a build needs, since the editor compiles and prepares
/// content in one process, and the same number as the Unity games' own scripts. No time limit: a first import takes long.
/// </summary>
public static class EditorLimits
{
    /// <summary>What the editor, and each process it starts, may commit.</summary>
    public const long ProcessMemory = 40L * 1024 * 1024 * 1024;

    public const double Gigabyte = 1024d * 1024 * 1024;

    /// <summary>Whether a failed run had reached its cap. An editor refused memory doesn't always say why it died.</summary>
    public static bool Reached(CompileRun run) => run.ExitCode != 0 && run.LargestProcess >= ProcessMemory / 100 * 95;
}
