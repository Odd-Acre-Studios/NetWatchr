using System.Globalization;

namespace NetWatchr.Core.Games;

/// <summary>The right to run an engine's build tool, which runs once at a time on a computer, or who has it now.</summary>
/// <param name="Held">Gives the turn back when disposed; null when somebody else has it.</param>
/// <param name="By">Who has it, as the end of "Waiting for ...".</param>
public sealed record BuildTurn(IDisposable? Held, string By);

/// <summary>
/// Waits for another build before its own begins. Unreal's tool waits by itself, but says nothing, and the minutes it waits would
/// count toward the time a compile may take (<see cref="CompileLimits"/>): one waited about 45 (2027-01-02).
/// </summary>
public static class BuildTurns
{
    public static readonly TimeSpan Look = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan SayAgain = TimeSpan.FromMinutes(5);

    public static async Task<IDisposable> WaitAsync(IBuildWorkspace workspace, TimeProvider time, string tool, string who, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        DateTimeOffset began = time.GetUtcNow();
        DateTimeOffset sayAt = began;
        string told = "";
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BuildTurn turn = workspace.TakeTurn(tool, who);
            DateTimeOffset now = time.GetUtcNow();
            if (turn.Held is { } held)
            {
                if (told.Length > 0)
                    progress?.Report("The other build is done, after " + Minutes(now - began) + ".");
                return held;
            }
            if (turn.By != told || now >= sayAt)
            {
                progress?.Report("Waiting for " + turn.By + (told.Length > 0 ? ", " + Minutes(now - began) + " so far" : "") + ". This engine builds one thing at a time.");
                told = turn.By;
                sayAt = now + SayAgain;
            }
            await Task.Delay(Look, time, cancellationToken).ConfigureAwait(true);
        }
    }

    private static string Minutes(TimeSpan span) => span < TimeSpan.FromMinutes(1)
        ? span.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s" : span.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " min";
}
