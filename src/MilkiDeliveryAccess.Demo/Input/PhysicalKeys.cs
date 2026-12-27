using System;
using System.Runtime.InteropServices;

namespace MilkiDeliveryAccess.Demo.Input
{
    /// <summary>
    /// Reads whether a key is really down. Steam replaces <c>GetAsyncKeyState</c> inside the game and answers "up" for
    /// every key while its overlay has the keyboard; the function underneath tells the truth.
    /// </summary>
    internal static class PhysicalKeys
    {
        private static volatile bool _unavailable = Environment.OSVersion.Platform != PlatformID.Win32NT;

        [DllImport("win32u.dll", EntryPoint = "NtUserGetAsyncKeyState")]
        private static extern short NtUserGetAsyncKeyState(int virtualKey);

        /// <summary>Returns false when the state cannot be read, for example on an old Windows version.</summary>
        public static bool TryIsDown(int virtualKey, out bool down)
        {
            down = false;
            if (_unavailable) return false;

            try
            {
                down = (NtUserGetAsyncKeyState(virtualKey) & 0x8000) != 0;
                return true;
            }
            catch (Exception)
            {
                _unavailable = true;
                return false;
            }
        }
    }
}
