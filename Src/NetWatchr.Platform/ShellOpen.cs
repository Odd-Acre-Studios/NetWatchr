using System.Diagnostics;

namespace NetWatchr.Platform;

/// <summary>Shows a folder in Explorer, or opens a file with its usual program.</summary>
public static class ShellOpen
{
    public static void Folder(string folder)
    {
        using Process? explorer = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
    }

    /// <summary>A folder in Explorer; a file with the program Windows opens it with (a log in the text editor).</summary>
    public static void Path(string path)
    {
        if (Directory.Exists(path))
        {
            Folder(path);
            return;
        }
        using Process? opened = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
