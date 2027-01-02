using System.ComponentModel;
using NetWatchr.Core.Projects;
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
    public override int Execute(CommandContext context, ProjectSettings settings, CancellationToken cancellationToken)
    {
        (IReadOnlyList<Misspelling> found, int files, string? problem) = ProjectChecks.Spelling(settings.Folder);
        if (problem is not null)
            return ProjectCheckText.Fail(problem);
        foreach (Misspelling each in found)
            Console.Out.WriteLine(each.Path + ":" + each.Line + "  " + each.Found + " -> " + each.Right);
        if (found.Count > 0)
            return ProjectCheckText.Fail(found.Count + " British spelling(s). Everything is US English: code, comments, docs, scripts and commit messages.");
        Console.Out.WriteLine("US English: OK (" + files + " files, " + SpellingCheck.Ours.Words + " words).");
        return 0;
    }
}

/// <summary><c>netwatchr-cli architecture &lt;folder&gt;</c>: whether a game's parts use only what they may.</summary>
internal sealed class ArchitectureCommand : Command<ProjectSettings>
{
    public override int Execute(CommandContext context, ProjectSettings settings, CancellationToken cancellationToken)
    {
        (ArchitectureResult? result, string? problem) = ProjectChecks.Architecture(settings.Folder);
        if (result is null)
            return ProjectCheckText.Fail(problem!);
        foreach (string each in result.Problems)
            Console.Out.WriteLine(each);
        if (result.Problems.Count > 0)
            return ProjectCheckText.Fail(result.Problems.Count + " architecture problem(s). If one part seems to need another, propose a change to Contracts instead.");
        Console.Out.WriteLine("Architecture: OK (" + result.Parts + " parts match " + ArchitectureCheck.FileName + ").");
        return 0;
    }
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
    public static int Fail(string problem)
    {
        Console.Error.WriteLine("FAIL: " + problem);
        return 1;
    }
}
