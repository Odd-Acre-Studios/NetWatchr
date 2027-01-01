using System.Globalization;

namespace NetWatchr.Core.Diagnostics;

/// <summary>Where diagnostic lines go (the app's log file). Lines arrive already redacted.</summary>
public interface IDiagSink
{
    void Write(DiagLevel level, string scope, string message);
}

public enum DiagLevel
{
    Info,
    Warn,
    Error,
}

/// <summary>
/// Every diagnostic line NetWatchr writes, as a typed method (the Klakr, RingView and StreamWall pattern):
/// the text lives here and nowhere else, and everything passes through the <see cref="LogRedactor"/>, so a
/// log someone attaches to an issue never carries a user's folder, an address on their network or an email.
/// </summary>
public sealed class DiagLog(IDiagSink sink, LogRedactor redactor)
{
    public LogRedactor Redactor => redactor;

    public void AppStarted(string version, bool devCopy) =>
        Emit(DiagLevel.Info, "App", "NetWatchr " + version + (devCopy ? " started (dev copy)" : " started"));

    public void AppStopped() => Emit(DiagLevel.Info, "App", "stopped");

    public void UiError(string what, Exception error) => Emit(DiagLevel.Error, "UI", what + ": " + error.Message);

    public void UpdatesDisabled() => Emit(DiagLevel.Info, "Updates", "not an installed copy; updates are off");

    public void UpdateFound(string version) => Emit(DiagLevel.Info, "Updates", "found v" + version + "; downloading");

    public void UpdateDownloaded(string version) => Emit(DiagLevel.Info, "Updates", "v" + version + " downloaded; installs on quit");

    public void UpdateInstalling(string version) => Emit(DiagLevel.Info, "Updates", "restarting into v" + version);

    public void UpdateFailed(string error) => Emit(DiagLevel.Warn, "Updates", "check failed: " + error);

    // Sessions: processes by product, name (label or role) and id; nothing else of the game's is logged here.

    public void ProcessFound(string product, string name, string role, int processId) =>
        Emit(DiagLevel.Info, "Sessions", F($"found {product} {name} ({role}, process {processId})"));

    public void ProcessEnded(string product, string name, int processId, bool unregistered) =>
        Emit(unregistered ? DiagLevel.Info : DiagLevel.Warn, "Sessions",
            F($"{product} {name} (process {processId}) ") + (unregistered ? "ended" : "lost: stopped without unregistering"));

    public void Flagged(string process, string severity, string kind) => Emit(DiagLevel.Info, "Sessions", process + ": " + severity + " flag (" + kind + ")");

    public void RecordingStarted(string product) => Emit(DiagLevel.Info, "Recording", "recording a " + product + " session");

    public void RecordingsPruned(int count) => Emit(DiagLevel.Info, "Recording", F($"deleted {count} old recording(s) past the limits"));

    public void PlaytestsPruned(int count) => Emit(DiagLevel.Info, "Recording", F($"deleted {count} old playtest session(s) past the limit"));

    public void RecordingFailed(string error) => Emit(DiagLevel.Warn, "Recording", "recording stopped: " + error);

    public void SettingsUnreadable(string? keptAs) => Emit(DiagLevel.Warn, "Settings", "the settings file can't be read; started with the defaults; "
        + (keptAs is null ? "it couldn't be moved, so nothing is saved over it" : "kept it as " + keptAs));

    public void SettingsSaveFailed() => Emit(DiagLevel.Warn, "Settings", "settings could not be saved; keeping them for this run");

    // Games: builds and launches, by product and label.

    public void BuildStarted(string product, string kind, int run) =>
        Emit(DiagLevel.Info, "Games", F($"building {product} ({kind}), run {run}"));

    public void BuildFinished(string product, bool succeeded, int runs, int burstCrashes) =>
        Emit(succeeded ? DiagLevel.Info : DiagLevel.Warn, "Games",
            F($"{product} build {(succeeded ? "succeeded" : "failed")} after {runs} run(s); {burstCrashes} Burst crash(es)"));

    public void BuildStopped(string product, string kind, TimeSpan grace) =>
        Emit(DiagLevel.Warn, "Games", F($"{product} ({kind}) built, but Unity didn't exit within {grace.TotalSeconds:0} s; stopped it"));

    public void EditorOutOfMemory(string product, string kind, double limitGb) =>
        Emit(DiagLevel.Warn, "Games", F($"{product} ({kind}): Unity reached its limit of {limitGb:0} GB of memory and failed"));

    public void CompilerBroke(string product, string why, double largestGb, bool again) =>
        Emit(DiagLevel.Warn, "Games", F($"{product}'s compiler {why} (largest process {largestGb:0.0} GB); {(again ? "trying once more" : "giving up")}"));

    public void LaunchStarted(string product, int clients, bool headless, int port) =>
        Emit(DiagLevel.Info, "Games", F($"launching {product}: a server and {clients} {(headless ? "headless " : "")}client(s) on port {port}"));

    public void ProcessLaunched(string product, string label, int processId) =>
        Emit(DiagLevel.Info, "Games", F($"started {product} {label} (process {processId})"));

    public void ProcessStopped(int processId, string how) => Emit(DiagLevel.Info, "Games", F($"process {processId}: {how}"));

    /// <summary>
    /// Something Matt did in the window (a button, a choice), so a playtest's log shows what was tried, not only what
    /// resulted (2026-12-13: Tile, Open log and Cancel left no trace).
    /// </summary>
    public void CommandSent(string process, int processId, string name) =>
        Emit(DiagLevel.Info, "Sessions", F($"sent {name} to {process} (process {processId})"));

    /// <summary>
    /// An error nothing caught, with its stack (redacted), written before the app closes: the M4 playtest's crash was
    /// only in Windows' event log.
    /// </summary>
    /// <summary>
    /// The whole exception, inner ones included with their stacks: an unobserved task's arrives wrapped and rethrown by
    /// the finalizer, with no stack of its own (2026-12-15's "Access is denied" said nothing about where).
    /// </summary>
    public void Crashed(string where, Exception error) => Emit(DiagLevel.Error, "Crash", where + ": " + error);

    public void PumpStalled(TimeSpan gap) =>
        Emit(DiagLevel.Warn, "Sessions", F($"the pump didn't run for {gap.TotalSeconds:0.0} s (sessions weren't read meanwhile)"));

    public void UserAction(string what) => Emit(DiagLevel.Info, "User", what);

    private void Emit(DiagLevel level, string scope, string message) => sink.Write(level, scope, redactor.Redact(message));

    internal static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
