using System.Security;
using Microsoft.Win32;

namespace NetWatchr.Platform;

/// <summary>
/// Finds an installed Unreal Engine by its version: <c>UE_ROOT</c> (the folder that holds <c>UE_5.9</c>) if set, else where
/// Windows has it registered: a launcher's install for the whole machine, or a build registered for this user.
/// </summary>
public static class UnrealEngines
{
    public static string? Find(string version) => Candidates(version).FirstOrDefault(folder => File.Exists(Path.Combine(folder, "Engine", "Build", "BatchFiles", "Build.bat")));

    private static IEnumerable<string> Candidates(string version)
    {
        if (Environment.GetEnvironmentVariable("UE_ROOT") is { Length: > 0 } root)
            yield return Path.Combine(root, "UE_" + version);
        if (!OperatingSystem.IsWindows())
            yield break;
        if (Registered(@"HKEY_LOCAL_MACHINE\SOFTWARE\EpicGames\Unreal Engine\" + version, "InstalledDirectory") is { } installed)
            yield return installed;
        if (Registered(@"HKEY_CURRENT_USER\Software\Epic Games\Unreal Engine\Builds", version) is { } build)
            yield return build;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? Registered(string key, string value)
    {
        try
        {
            return Registry.GetValue(key, value, null) is string { Length: > 0 } folder ? Path.GetFullPath(folder) : null;
        }
        catch (Exception exception) when (exception is SecurityException or IOException or ArgumentException)
        {
            return null;
        }
    }
}
