using System;
using System.Runtime.InteropServices;
using System.Text;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// This game's own window, for the half of a key press that Windows sends there: Unity's text fields read only that
    /// half. Nothing outside this process is ever sent anything.
    /// </summary>
    internal static class OwnWindow
    {
        private const uint KeyDown = 0x100;
        private const uint KeyUp = 0x101;
        private const uint Character = 0x102;

        private static IntPtr _found;

        public static bool IsThere => Find() != IntPtr.Zero;

        public static void Press(int code, bool down)
        {
            if (code != 0 && IsThere)
            {
                long scan = (long)MapVirtualKey((uint)code, 0) << 16;
                PostMessage(_found, down ? KeyDown : KeyUp, (IntPtr)code, (IntPtr)(1L | scan | (down ? 0L : 0xC0000000L)));
            }
        }

        public static void Write(char letter) => PostMessage(Find(), Character, (IntPtr)letter, (IntPtr)1);

        private static IntPtr Find()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_found == IntPtr.Zero)
            {
                EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
                {
                    StringBuilder kind = new StringBuilder(64);
                    GetClassName(window, kind, kind.Capacity);
                    if (kind.ToString() != "UnityWndClass")
                    {
                        return true;
                    }
                    _found = window;
                    return false;
                }, IntPtr.Zero);
            }
#endif
            return _found;
        }

        private delegate bool Seen(IntPtr window, IntPtr more);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(uint thread, Seen seen, IntPtr more);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int most);

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
        private static extern uint MapVirtualKey(uint code, uint kind);
    }
}
