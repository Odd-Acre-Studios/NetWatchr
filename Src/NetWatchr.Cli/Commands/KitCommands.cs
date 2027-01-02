using NetWatchr.Core.Games;
using NetWatchr.Platform;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

/// <summary><c>netwatchr-cli kit install &lt;folder&gt;</c>: puts NetWatchr's kit in a game, or a newer one over it.</summary>
internal sealed class KitInstallCommand : Command<GameSettings>
{
    public override int Execute(CommandContext context, GameSettings settings, CancellationToken cancellationToken)
    {
        if (KitText.Find(settings, out string cannot) is not { } kit)
            return KitText.Fail(cannot);
        if (kit.Install(settings.Folder) is { } problem)
            return KitText.Fail(problem);
        Console.Out.WriteLine("Kit " + kit.Version + " is in " + kit.FolderIn(settings.Folder) + ". Commit it with the game, and never change it there.");
        return 0;
    }
}

/// <summary><c>netwatchr-cli kit check &lt;folder&gt;</c>: whether a game has exactly this NetWatchr's kit, for its CI.</summary>
internal sealed class KitCheckCommand : Command<GameSettings>
{
    public override int Execute(CommandContext context, GameSettings settings, CancellationToken cancellationToken)
    {
        if (KitText.Find(settings, out string cannot) is not { } kit)
            return KitText.Fail(cannot);
        IReadOnlyList<string> problems = kit.Problems(settings.Folder);
        if (problems.Count > 0)
            return KitText.Fail(string.Join(Environment.NewLine + "FAIL: ", problems));
        Console.Out.WriteLine("Kit " + kit.Version + ": OK.");
        return 0;
    }
}

internal static class KitText
{
    /// <summary>The kit for the game's engine, or why there is none.</summary>
    public static KitFiles? Find(GameSettings settings, out string problem)
    {
        GameProject? game = settings.Load(out string? wrong);
        problem = game is null ? settings.Folder + ": " + wrong : "There is only a kit for Unity and Unreal so far.";
        return game is null ? null : KitFiles.For(game.Engine);
    }

    public static int Fail(string problem)
    {
        Console.Error.WriteLine("FAIL: " + problem);
        return 1;
    }
}
