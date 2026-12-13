namespace NetWatchr.Platform;

/// <summary>
/// Where the app keeps its data: <c>%APPDATA%\NetWatchr\App\</c> (settings, <c>logs\</c>, and from M2 the
/// recorded sessions) for the installed copy, <c>%APPDATA%\NetWatchr\Dev\</c> for every other run.
/// </summary>
/// <remarks>
/// <b>Never under <c>%LOCALAPPDATA%\NetWatchr</c>.</b> That is Velopack's install folder
/// (<see cref="InstallRoot"/>): the installer refuses to install over an existing folder, and uninstalling
/// deletes it whole (StreamWall found this when its first release would not install). <c>AppPathsTests</c>
/// pins this.
/// </remarks>
public sealed class AppPaths(string root)
{
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Velopack's per-user install folder (packId NetWatchr). No data may live in it.</summary>
    public static string InstallRoot => Path.Combine(Local, "NetWatchr");

    public static AppPaths ForCurrentUser(bool dev = false) =>
        new(Path.Combine(Roaming, "NetWatchr", dev ? "Dev" : "App"));

    public string Root { get; } = root;

    public string Settings => Path.Combine(Root, "settings.json");

    public string Logs => Path.Combine(Root, "logs");
}
