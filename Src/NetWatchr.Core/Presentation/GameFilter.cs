using NetWatchr.Core.Games;

namespace NetWatchr.Core.Presentation;

/// <summary>Which games the list shows, by their state (Matt, 2027-01-01). Only Hidden and All show a hidden game.</summary>
public sealed class GameFilter
{
    private readonly Func<GameProject?, bool, bool> _shows;

    private GameFilter(string name, Func<GameProject?, bool, bool> shows) => (Name, _shows) = (name, shows);

    public static GameFilter NotHidden { get; } = new("Not hidden", (_, hidden) => !hidden);
    public static GameFilter Networked { get; } = new("Networked", (game, hidden) => !hidden && game is { Unsupported: null, Networked: true });
    public static GameFilter NotNetworked { get; } = new("Not networked", (game, hidden) => !hidden && game is { Unsupported: null, Networked: false });
    public static GameFilter CantStart { get; } = new("Can't be started", (game, hidden) => !hidden && game is not { Unsupported: null });
    public static GameFilter Hidden { get; } = new("Hidden", (_, hidden) => hidden);
    public static GameFilter All { get; } = new("All", (_, _) => true);

    public static IReadOnlyList<GameFilter> Choices { get; } = [NotHidden, Networked, NotNetworked, CantStart, Hidden, All];

    public string Name { get; }

    /// <summary>Whether a game is listed; one that couldn't be read has no project.</summary>
    public bool Shows(GameProject? game, bool hidden) => _shows(game, hidden);

    public override string ToString() => Name;
}
