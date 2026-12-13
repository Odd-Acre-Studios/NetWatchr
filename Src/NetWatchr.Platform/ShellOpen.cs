using System.Diagnostics;

namespace NetWatchr.Platform;

/// <summary>Shows a folder in Explorer.</summary>
public static class ShellOpen
{
    public static void Folder(string folder)
    {
        using Process? explorer = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
    }
}
