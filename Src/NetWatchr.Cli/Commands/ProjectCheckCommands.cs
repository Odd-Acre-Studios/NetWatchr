using System.ComponentModel;
using NetWatchr.Core.Games;
using NetWatchr.Platform;
using Spectre.Console.Cli;

namespace NetWatchr.Cli.Commands;

internal sealed class ProjectSettings : CommandSettings
{
    [CommandArgument(0, "<FOLDER>")]
    [Description("The project's folder, in a git repository.")]
    public string Folder { get; init; } = "";
}

/// <summary><c>netwatchr-cli spelling &lt;folder&gt;</c>: US English in every text file that git has or would add.</summary>
internal sealed class SpellingCommand : Command<ProjectSettings>
{
    public override int Execute(CommandContext context, ProjectSettings settings, CancellationToken cancellationToken) =>
        ProjectCheckText.Show(ProjectChecks.SpellingEnd(settings.Folder));
}

/// <summary><c>netwatchr-cli architecture &lt;folder&gt;</c>: whether a game's parts use only what they may.</summary>
internal sealed class ArchitectureCommand : Command<ProjectSettings>
{
    public override int Execute(CommandContext context, ProjectSettings settings, CancellationToken cancellationToken) =>
        ProjectCheckText.Show(ProjectChecks.ArchitectureEnd(settings.Folder));
}

/// <summary><c>netwatchr-cli build-limits</c>: that a compiler gone wrong is stopped here, tried on real programs.</summary>
internal sealed class BuildLimitsCommand : Command
{
    public override int Execute(CommandContext context, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            return ProjectCheckText.Fail("the limits are Windows' own, so they can only be proven on Windows.");
        int failed = 0;
        BuildLimitsCheck.RunAsync(
            proof =>
            {
                Console.Out.WriteLine((proof.Holds ? "ok: " : "FAIL: ") + proof.What);
                if (!proof.Holds)
                    failed++;
            }, cancellationToken).GetAwaiter().GetResult();
        if (failed > 0)
            return ProjectCheckText.Fail(failed + " build limit(s) not proven.");
        Console.Out.WriteLine("Build limits: OK.");
        return 0;
    }
}

internal static class ProjectCheckText
{
    /// <summary>What was found goes to stdout, and the sentence that it failed to stderr.</summary>
    public static int Show(CheckEnd end)
    {
        foreach (string line in end.Ok ? end.Said : end.Said.SkipLast(1))
            Console.Out.WriteLine(line);
        if (!end.Ok)
            Console.Error.WriteLine(end.Said[^1]);
        return end.Ok ? 0 : 1;
    }

    public static int Fail(string problem)
    {
        Console.Error.WriteLine("FAIL: " + problem);
        return 1;
    }
}
