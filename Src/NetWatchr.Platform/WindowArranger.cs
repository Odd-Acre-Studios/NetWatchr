using System.Diagnostics;
using System.Runtime.InteropServices;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>
/// Places game windows with Win32: Unity's player can't be told where to open, so NetWatchr waits for its window and
/// moves it. The client area for a tile comes from the frame a Unity player window has (caption, border).
/// </summary>
public sealed partial class WindowArranger : IWindowArranger
{
    public static readonly TimeSpan WindowWait = TimeSpan.FromSeconds(30);

    // A Unity player window: overlapped with a caption, system menu and minimize box.
    private const uint PlayerStyle = 0x00C00000 | 0x00080000 | 0x00020000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    public WindowRect ClientArea(WindowRect outer)
    {
        var frame = new Rect { Right = 100, Bottom = 100 };
        if (!AdjustWindowRectEx(ref frame, PlayerStyle, false, 0))
            return outer;
        int extraWidth = frame.Right - frame.Left - 100;
        int extraHeight = frame.Bottom - frame.Top - 100;
        return outer with { Width = Math.Max(160, outer.Width - extraWidth), Height = Math.Max(90, outer.Height - extraHeight) };
    }

    public async Task<bool> PlaceAsync(int processId, WindowRect outer, CancellationToken cancellationToken)
    {
        DateTime until = DateTime.UtcNow + WindowWait;
        while (DateTime.UtcNow < until)
        {
            IntPtr window = MainWindow(processId);
            if (window != IntPtr.Zero)
                return SetWindowPos(window, IntPtr.Zero, outer.X, outer.Y, outer.Width, outer.Height, SwpNoZOrder | SwpNoActivate);
            await Task.Delay(200, cancellationToken).ConfigureAwait(true);
        }
        return false;
    }

    private static IntPtr MainWindow(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.HasExited ? IntPtr.Zero : process.MainWindowHandle;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustWindowRectEx(ref Rect rect, uint style, [MarshalAs(UnmanagedType.Bool)] bool menu, uint extendedStyle);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
