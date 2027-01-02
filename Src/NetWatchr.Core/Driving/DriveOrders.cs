namespace NetWatchr.Core.Driving;

/// <summary>More to do in a game that stays up.</summary>
/// <param name="Steps">Empty when the game should quit.</param>
/// <param name="Most">How long they may take; the game stays up when it takes longer.</param>
/// <param name="Left">Canceled when whoever asked has gone.</param>
/// <param name="Done">Told how it went, once.</param>
public sealed record DriveOrder(IReadOnlyList<DriveStep> Steps, TimeSpan Most, IProgress<string> Said, CancellationToken Left, Action<DriveResult> Done)
{
    public bool IsQuit => Steps.Count == 0;
}

/// <summary>Where a game that stays up gets more to do. Asked on the session's own thread.</summary>
public interface IDriveOrders
{
    DriveOrder? Next();
}
