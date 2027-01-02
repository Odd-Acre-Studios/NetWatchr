namespace NetWatchr.Core.Projects;

/// <summary>What a path from a project's folder (with forward slashes) says about whose file it is.</summary>
public static class ProjectPaths
{
    /// <summary>Whether it is somebody else's code, which isn't ours to correct.</summary>
    public static bool IsThirdParty(string path) =>
        path.StartsWith("ThirdParty/", StringComparison.Ordinal) || path.Contains("/ThirdParty/", StringComparison.Ordinal);
}
