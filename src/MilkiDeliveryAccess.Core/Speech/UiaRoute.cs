using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// What the mod has to add to Prism's UIA backend, the general Windows route to a screen reader that has no direct
    /// one or is still starting.
    /// </summary>
    public static class UiaRoute
    {
        private const int FirstWindows11Build = 22000;
        private const string MessageWindowClassPrefix = "PrismUIANotificationWindow_";

        // No size, move, order or focus change; show it; do not wait for the thread that owns the window.
        private const uint ShowWithoutFocus = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0040 | 0x4000;

        private static readonly Lazy<bool> ReadOnThisWindows = new Lazy<bool>(() => IsReadOnWindowsBuild(GetWindowsBuild()));

        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OsVersionInfo info);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OsVersionInfo
        {
            public int Size;
            public int Major;
            public int Minor;
            public int Build;
            public int Platform;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string ServicePack;
        }

        /// <summary>
        /// On Windows 10 Narrator never reads messages that Prism sends through UIA and NVDA only sometimes does, and
        /// nothing reports that. The mod would be silent without knowing it, so it uses the Windows voice there.
        /// </summary>
        public static bool IsReadOnWindowsBuild(int build)
        {
            return build >= FirstWindows11Build;
        }

        public static bool IsReadOnThisWindows()
        {
            return ReadOnThisWindows.Value;
        }

        /// <summary>
        /// Prism 0.18 sends its messages from a hidden window, but screen readers only notice a window when it is shown.
        /// So show it, without any size and without the focus. Prism itself does the same from version 1.0 on.
        /// </summary>
        public static void ShowMessageWindow()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

            uint ownProcess = GetCurrentProcessId();
            var className = new StringBuilder(256);
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint process);
                if (process == ownProcess
                    && GetClassName(window, className, className.Capacity) > 0
                    && className.ToString().StartsWith(MessageWindowClassPrefix, StringComparison.Ordinal))
                {
                    SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, ShowWithoutFocus);
                }
                return true;
            }, IntPtr.Zero);
        }

        private static int GetWindowsBuild()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return 0;

            // Environment.OSVersion can report an older Windows, depending on the program that loads the mod.
            var info = new OsVersionInfo { ServicePack = string.Empty };
            info.Size = Marshal.SizeOf<OsVersionInfo>();
            return RtlGetVersion(ref info) == 0 ? info.Build : 0;
        }
    }
}
