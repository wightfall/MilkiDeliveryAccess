using System;
using System.Globalization;

namespace MilkiDeliveryAccess.Core.Input
{
    public enum SteamOverlayTransition
    {
        None = 0,
        Opened = 1,
        Closed = 2
    }

    /// <summary>
    /// Pure, platform-agnostic state machine that tracks Steam Overlay open/close state for a
    /// specific game process by parsing appended ASCII lines from Steam's overlay logs, plus deterministic decision helpers for low-level keyboard hook filtering.
    /// <c>gameoverlay_renderer*.txt</c> is written by one game process each and names it in the first line.
    /// <c>gameoverlay_ui.txt</c> is shared: when a second Steam game starts, its lines can no longer be told apart.
    /// </summary>
    public sealed class SteamOverlayTracker
    {
        private const string ConnectingToPidMarker = "connecting to: pid:";
        private const string OverlayEnableMarker = "Overlay enable requested";
        private const string OverlayDisableMarker = "Overlay disable requested";
        private const string OverlayShutdownMarker = "Shutting down overlay";
        private const string RendererSlotMarker = "Log slot ";
        private const string RendererPidMarker = ", pid ";
        private const string RendererShowMarker = "- Showing overlay";
        private const string RendererHideMarker = "- Hiding overlay";

        public int TargetProcessId { get; }
        public bool MatchedCurrentPid { get; private set; }
        public bool IsOverlayOpen { get; private set; }

        public SteamOverlayTracker(int targetProcessId)
        {
            if (targetProcessId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(targetProcessId), "Process ID must be positive.");
            }
            TargetProcessId = targetProcessId;
        }

        public void Reset(bool preserveMatchedPid = false)
        {
            IsOverlayOpen = false;
            if (!preserveMatchedPid)
            {
                MatchedCurrentPid = false;
            }
        }

        public SteamOverlayTransition ProcessLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return SteamOverlayTransition.None;
            }

            string text = line!;

            bool isRendererHeader = TryParseRendererPid(text, out int parsedPid);
            int pidMarkerIdx = isRendererHeader ? -1 : text.IndexOf(ConnectingToPidMarker, StringComparison.OrdinalIgnoreCase);
            if (isRendererHeader || pidMarkerIdx >= 0)
            {
                if (isRendererHeader || TryParseLeadingInt(text, pidMarkerIdx + ConnectingToPidMarker.Length, out parsedPid))
                {
                    bool wasOpen = IsOverlayOpen;
                    MatchedCurrentPid = parsedPid == TargetProcessId;
                    IsOverlayOpen = false;
                    return wasOpen ? SteamOverlayTransition.Closed : SteamOverlayTransition.None;
                }
                return SteamOverlayTransition.None;
            }

            if (!MatchedCurrentPid)
            {
                return SteamOverlayTransition.None;
            }

            if (text.IndexOf(OverlayEnableMarker, StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf(RendererShowMarker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (!IsOverlayOpen)
                {
                    IsOverlayOpen = true;
                    return SteamOverlayTransition.Opened;
                }
                return SteamOverlayTransition.None;
            }

            if (text.IndexOf(OverlayDisableMarker, StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf(OverlayShutdownMarker, StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf(RendererHideMarker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (IsOverlayOpen)
                {
                    IsOverlayOpen = false;
                    return SteamOverlayTransition.Closed;
                }
                return SteamOverlayTransition.None;
            }

            return SteamOverlayTransition.None;
        }

        /// <summary>
        /// Reads the process ID from the first line of a <c>gameoverlay_renderer*.txt</c> log:
        /// <c>... - Log slot 0, pid 34144, parent pid 13524 steam.exe</c>.
        /// </summary>
        public static bool TryParseRendererPid(string? line, out int pid)
        {
            pid = 0;
            if (string.IsNullOrEmpty(line)) return false;

            int slotIdx = line!.IndexOf(RendererSlotMarker, StringComparison.OrdinalIgnoreCase);
            if (slotIdx < 0) return false;

            int pidIdx = line.IndexOf(RendererPidMarker, slotIdx, StringComparison.OrdinalIgnoreCase);
            return pidIdx >= 0 && TryParseLeadingInt(line, pidIdx + RendererPidMarker.Length, out pid);
        }

        public SteamOverlayTransition SetOverlayOpenForDebug(bool open)
        {
            if (open == IsOverlayOpen)
            {
                return SteamOverlayTransition.None;
            }

            IsOverlayOpen = open;
            return open ? SteamOverlayTransition.Opened : SteamOverlayTransition.Closed;
        }

        /// <summary>
        /// Decodes raw log bytes without throwing on localized non-UTF8 weekday prefixes (such as
        /// Windows-874 Thai timestamps in <c>gameoverlay_ui.txt</c>), preserving all printable ASCII
        /// and line breaks verbatim.
        /// </summary>
        public static string DecodeAsciiSafe(byte[] buffer, int count)
        {
            if (buffer == null || count <= 0)
            {
                return string.Empty;
            }

            int len = Math.Min(count, buffer.Length);
            char[] chars = new char[len];
            for (int i = 0; i < len; i++)
            {
                byte b = buffer[i];
                if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t' || (b >= 0x20 && b <= 0x7E))
                {
                    chars[i] = (char)b;
                }
                else
                {
                    chars[i] = '?';
                }
            }
            return new string(chars);
        }

        /// <summary>
        /// Returns true when the low-level keyboard hook should consume <c>Shift+Tab</c> before
        /// <c>GameOverlayRenderer64.dll</c> sees it, preventing Steam Overlay from opening (or catching
        /// a rapid follow-up <c>Shift+Tab</c> tapped while auto-dismiss is closing the overlay) while
        /// delivering backward navigation directly into the mod.
        /// </summary>
        public static bool ShouldConsumeShiftTab(
            bool isGameForeground,
            bool enableShiftTabNavigation,
            bool isOverlayOpen,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool insertHeld,
            bool autoDismissInProgress = false)
        {
            return isGameForeground
                && enableShiftTabNavigation
                && (!isOverlayOpen || autoDismissInProgress)
                && !isSynthetic
                && shiftHeld
                && !ctrlHeld
                && !altHeld
                && !winHeld
                && !insertHeld;
        }

        /// <summary>
        /// Returns true when the low-level keyboard hook should consume a plain <c>Tab</c> press
        /// tapped while Steam Overlay is being auto-dismissed after <c>Shift+Tab</c>, so switching
        /// immediately from <c>Shift+Tab</c> to plain <c>Tab</c> is never swallowed by the closing overlay.
        /// </summary>
        public static bool ShouldConsumeForwardTabDuringAutoDismiss(
            bool isGameForeground,
            bool enableShiftTabNavigation,
            bool isOverlayOpen,
            bool autoDismissInProgress,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool insertHeld)
        {
            return isGameForeground
                && enableShiftTabNavigation
                && isOverlayOpen
                && autoDismissInProgress
                && !isSynthetic
                && !shiftHeld
                && !ctrlHeld
                && !altHeld
                && !winHeld
                && !insertHeld;
        }

        /// <summary>
        /// Tells whether a <c>Tab</c> key-down seen while the overlay is being dismissed is only the key repeat of the
        /// <c>Shift+Tab</c> that opened it. Windows starts repeating a key 250 ms after the press at the earliest.
        /// </summary>
        public static bool IsHeldShiftTabRepeat(double secondsSinceShiftTabPress, bool tabReleasedSincePress)
        {
            return !tabReleasedSincePress && secondsSinceShiftTabPress >= 0.2;
        }

        /// <summary>
        /// Returns true when the low-level keyboard hook should consume <c>F8</c> while Steam Overlay
        /// is open and request closing Steam Overlay cleanly.
        /// </summary>
        public static bool ShouldConsumeCloseOverlayHotkey(
            bool isGameForeground,
            bool isOverlayOpen,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld)
        {
            return isGameForeground
                && isOverlayOpen
                && !isSynthetic
                && !shiftHeld
                && !ctrlHeld
                && !altHeld
                && !winHeld;
        }

        /// <summary>
        /// Returns true when an <c>F8</c> key-down that was passed on to the game should start the check for an
        /// overlay that swallows keys. Unity reports only the first key-down of a held key, so Windows key repeats
        /// (<paramref name="wasAlreadyDown"/>) must not start it.
        /// </summary>
        public static bool ShouldWatchForSwallowedCloseHotkey(
            bool wasAlreadyDown,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld)
        {
            return !wasAlreadyDown && !shiftHeld && !ctrlHeld && !altHeld && !winHeld;
        }

        /// <summary>
        /// Returns true when Steam Overlay opened immediately after the mod intercepted <c>Shift+Tab</c>
        /// (because Windows Raw Input <c>WM_INPUT</c> bypasses <c>WH_KEYBOARD_LL</c> for
        /// <c>GameOverlayRenderer64.dll</c>), indicating the mod should auto-dismiss Steam Overlay cleanly.
        /// </summary>
        public static bool ShouldAutoDismissOverlay(
            bool enableShiftTabNavigation,
            double secondsSinceConsumedShiftTab,
            double autoDismissWindowSeconds = 1.0)
        {
            return enableShiftTabNavigation
                && autoDismissWindowSeconds > 0.0
                && secondsSinceConsumedShiftTab >= 0.0
                && secondsSinceConsumedShiftTab <= autoDismissWindowSeconds;
        }

        /// <summary>
        /// Returns true while speech emission should remain held during and immediately after a
        /// synthetic Escape auto-dismiss of Steam Overlay so screen readers (such as NVDA) finish
        /// processing the synthetic keystroke before receiving the navigation announcement.
        /// </summary>
        public static bool ShouldHoldSpeechForAutoDismiss(
            bool autoDismissInProgress,
            bool sendingSyntheticClose,
            double secondsSinceSyntheticKeyUp,
            double postKeyUpSettleSeconds = 0.045)
        {
            if (autoDismissInProgress || sendingSyntheticClose)
            {
                return true;
            }

            return postKeyUpSettleSeconds > 0.0
                && secondsSinceSyntheticKeyUp >= 0.0
                && secondsSinceSyntheticKeyUp < postKeyUpSettleSeconds;
        }

        private static bool TryParseLeadingInt(string text, int startIndex, out int value)
        {
            value = 0;
            int i = startIndex;
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
            {
                i++;
            }

            int digitStart = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                i++;
            }

            if (i <= digitStart)
            {
                return false;
            }

            return int.TryParse(
                text.Substring(digitStart, i - digitStart),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out value);
        }
    }
}
