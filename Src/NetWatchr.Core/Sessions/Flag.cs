namespace NetWatchr.Core.Sessions;

public enum FlagSeverity
{
    Info,
    Warn,
    Error,
}

/// <summary>Something that looks off in a process, worth a look: when, who, how bad, what kind and what.</summary>
public sealed record Flag(DateTimeOffset AtUtc, string Process, FlagSeverity Severity, string Kind, string Text);

/// <summary>
/// When something counts as off. Thresholds are deliberately plain numbers, tuned from playtests (proto-netcore 2a:
/// a localhost round trip is 50-60 ms; a server runs at 120 fps for a 60 Hz tick).
/// </summary>
public static class HealthRules
{
    /// <summary>The first seconds of a process are loading: no frame-rate or hitch flags then.</summary>
    public const double WarmUpSeconds = 5;

    /// <summary>A round trip this long is flagged when it is also well above the connection's usual.</summary>
    public const double SpikeFloorMs = 150;

    /// <summary>How far above the connection's median a round trip must be to count as a spike.</summary>
    public const double SpikeFactor = 2;

    /// <summary>
    /// A server below this can't keep its 60 Hz tick (Netcode then batches ticks). 5% under the tick rate, not at it: a
    /// frame rate measured over a quarter second reads 59.8 now and then on a server that's keeping up, and at exactly
    /// 60 a 3-hour soak flagged it every 10 seconds for minutes (proto-netcore, 2026-12-18: 170 of 42,275 samples under
    /// 59.5, the server steady at 60 throughout).
    /// </summary>
    public const double ServerMinimumFps = 57;

    /// <summary>A client below this plays badly enough to notice.</summary>
    public const double ClientMinimumFps = 30;

    /// <summary>A single frame this long is a visible hitch.</summary>
    public const double HitchMs = 250;

    /// <summary>The same flag (kind and text) again within this is counted, not repeated.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);
}
