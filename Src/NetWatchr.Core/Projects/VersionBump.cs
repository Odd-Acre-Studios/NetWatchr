using System.Text.RegularExpressions;
using NetWatchr.Core.Games;

namespace NetWatchr.Core.Projects;

public enum VersionPart
{
    Patch,
    Minor,
    Major,
}

/// <summary>A project's next version, and the one line of its settings that says it. Raising it is how a release is asked for.</summary>
public static partial class VersionBump
{
    /// <summary>The file with the version, from the project's folder.</summary>
    public static string FileOf(GameEngine engine) => engine == GameEngine.Unreal ? "Config/DefaultGame.ini" : "ProjectSettings/ProjectSettings.asset";

    /// <summary>The version in that file, or null when it has none of the form major.minor.patch.</summary>
    public static string? Current(GameEngine engine, string settings) => Line(engine).Match(settings) is { Success: true } line && Read(line.Groups[2].Value) is not null ? line.Groups[2].Value : null;

    /// <summary>The same text with another version, and nothing else changed.</summary>
    public static string Replace(GameEngine engine, string settings, string version) => Line(engine).Replace(settings, line => line.Groups[1].Value + version, 1);

    /// <param name="current">The version now.</param>
    /// <param name="exact">The version asked for, or null for the next one.</param>
    /// <param name="released">The versions that were released already, as their tags name them (<c>v0.2.0</c>).</param>
    public static (string? Next, string? Problem) Next(string current, VersionPart part, string? exact, IEnumerable<string> released)
    {
        if (Read(current) is not { } now)
            return (null, "the version now, " + current + ", isn't major.minor.patch.");
        string next = exact ?? part switch
        {
            VersionPart.Major => now.Major + 1 + ".0.0",
            VersionPart.Minor => now.Major + "." + (now.Minor + 1) + ".0",
            _ => now.Major + "." + now.Minor + "." + (now.Build + 1),
        };
        if (Read(next) is not { } wanted)
            return (null, next + " isn't major.minor.patch, for example 0.2.0.");
        if (wanted <= now)
            return (null, next + " isn't higher than the version now, " + current + ".");
        Version? last = Last(released);
        return last is null || wanted > last ? (next, null)
            : (null, wanted == last ? next + " was released already." : next + " isn't higher than the last release, " + last + ". Name a higher one with --to.");
    }

    /// <summary>The highest version that was released, or null.</summary>
    public static Version? Last(IEnumerable<string> tags) => tags.Select(tag => tag.StartsWith('v') ? Read(tag[1..]) : null).Max();

    /// <summary>The tags in what <c>git ls-remote --tags</c> prints.</summary>
    public static IReadOnlyList<string> Tags(string listed) => [.. Tag().Matches(listed).Select(each => each.Groups[1].Value)];

    private static Version? Read(string text) => Form().IsMatch(text) && Version.TryParse(text, out Version? version) ? version : null;

    private static Regex Line(GameEngine engine) => engine == GameEngine.Unreal ? UnrealLine() : UnityLine();

    [GeneratedRegex(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z")]
    private static partial Regex Form();

    [GeneratedRegex(@"^(  bundleVersion: )([^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex UnityLine();

    [GeneratedRegex(@"^(ProjectVersion=)([^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex UnrealLine();

    [GeneratedRegex(@"refs/tags/([^\s^]+)\r?$", RegexOptions.Multiline)]
    private static partial Regex Tag();
}
