using System;
using System.Text;
using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class SteamOverlayTrackerTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-42)]
        public void Constructor_NonPositivePid_Throws(int badPid)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SteamOverlayTracker(badPid));
        }

        [Fact]
        public void ProcessLine_IgnoresOtherPidAndTracksCurrentPidOpenCloseAndShutdown()
        {
            var tracker = new SteamOverlayTracker(4528);
            Assert.False(tracker.MatchedCurrentPid);
            Assert.False(tracker.IsOverlayOpen);

            // Stale lines from an earlier game session must be ignored
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("Tue Dec 15 05:00:00 2026 UTC - GameOverlay process connecting to: pid: 1111"));
            Assert.False(tracker.MatchedCurrentPid);
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("Tue Dec 15 05:00:05 2026 UTC - Overlay enable requested by game"));
            Assert.False(tracker.IsOverlayOpen);

            // Current process attaches
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("Tue Dec 15 06:43:23 2026 UTC - GameOverlay process connecting to: pid: 4528"));
            Assert.True(tracker.MatchedCurrentPid);
            Assert.False(tracker.IsOverlayOpen);

            // Overlay opens (including localized non-ASCII timestamp prefix decoded as '?')
            Assert.Equal(SteamOverlayTransition.Opened, tracker.ProcessLine("?. ?.?. 15 06:44:05 2026 UTC - Overlay enable requested by game"));
            Assert.True(tracker.IsOverlayOpen);

            // Duplicate enable line produces no extra transition
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("?. ?.?. 15 06:44:06 2026 UTC - Overlay enable requested by game"));
            Assert.True(tracker.IsOverlayOpen);

            // Overlay closes
            Assert.Equal(SteamOverlayTransition.Closed, tracker.ProcessLine("?. ?.?. 15 06:44:08 2026 UTC - Overlay disable requested by game"));
            Assert.False(tracker.IsOverlayOpen);

            // Duplicate disable produces no extra transition
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("?. ?.?. 15 06:44:09 2026 UTC - Overlay disable requested by game"));

            // Re-open then shut down overlay unexpectedly -> closes cleanly
            Assert.Equal(SteamOverlayTransition.Opened, tracker.ProcessLine("?. ?.?. 15 06:45:28 2026 UTC - Overlay enable requested by game"));
            Assert.True(tracker.IsOverlayOpen);
            Assert.Equal(SteamOverlayTransition.Closed, tracker.ProcessLine("?. ?.?. 15 06:45:40 2026 UTC - Shutting down overlay"));
            Assert.False(tracker.IsOverlayOpen);
        }

        [Theory]
        [InlineData(0.26, false, true)]   // still held: key repeat
        [InlineData(0.26, true, false)]   // let go and pressed again
        [InlineData(0.10, false, false)]  // too early for a key repeat, so a quick Tab tap
        public void IsHeldShiftTabRepeat_OnlyWhileTabWasNeverReleased(double seconds, bool released, bool expected)
        {
            Assert.Equal(expected, SteamOverlayTracker.IsHeldShiftTabRepeat(seconds, released));
        }

        [Fact]
        public void ProcessLine_RendererLogOfThisGame_TracksOpenAndClose()
        {
            var tracker = new SteamOverlayTracker(34144);
            tracker.ProcessLine("Fri Dec 25 01:15:02 2026 UTC - Log slot 0, pid 34144, parent pid 13524 steam.exe (no log)");
            Assert.True(tracker.MatchedCurrentPid);

            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("Fri Dec 25 01:15:49 2026 UTC - Detected hot-key via base input, now requesting overlay enable"));
            Assert.Equal(SteamOverlayTransition.Opened, tracker.ProcessLine("Fri Dec 25 01:15:49 2026 UTC - Showing overlay and saving cursor show count: -1"));
            Assert.Equal(SteamOverlayTransition.None, tracker.ProcessLine("Fri Dec 25 01:15:49 2026 UTC - ESC press detected, requesting overlay disable"));
            Assert.Equal(SteamOverlayTransition.Closed, tracker.ProcessLine("Fri Dec 25 01:15:49 2026 UTC - Hiding overlay and restoring cursor show count: -1"));
        }

        [Theory]
        [InlineData("Fri Dec 25 01:15:03 2026 UTC - Log slot 1, pid 19176, parent pid 34144 MilkiDelivery.exe (log slot 0)", true, 19176)]
        [InlineData("?. ?.?. 25 01:15:08 2026 UTC - GameOverlay process connecting to: pid: 34144", false, 0)]
        [InlineData("Fri Dec 25 01:15:02 2026 UTC - Process ID: 34144", false, 0)]
        [InlineData("", false, 0)]
        public void TryParseRendererPid_ReadsOnlyTheHeader(string line, bool expected, int expectedPid)
        {
            Assert.Equal(expected, SteamOverlayTracker.TryParseRendererPid(line, out int pid));
            Assert.Equal(expectedPid, pid);
        }

        [Fact]
        public void ProcessLine_AnotherPidConnectingWhileOpen_ClosesAndUnmatches()
        {
            var tracker = new SteamOverlayTracker(4528);
            tracker.ProcessLine("GameOverlay process connecting to: pid: 4528");
            Assert.Equal(SteamOverlayTransition.Opened, tracker.ProcessLine("Overlay enable requested by game"));
            Assert.True(tracker.IsOverlayOpen);

            Assert.Equal(SteamOverlayTransition.Closed, tracker.ProcessLine("GameOverlay process connecting to: pid: 9999"));
            Assert.False(tracker.IsOverlayOpen);
            Assert.False(tracker.MatchedCurrentPid);
        }

        [Fact]
        public void DecodeAsciiSafe_PreservesAsciiThroughLocalizedNonUtf8Bytes()
        {
            // Simulated Windows-874 Thai weekday prefix bytes (0xCD, 0x2E, 0x20, 0xB8, 0x2E, 0xA4, 0x2E) + ASCII Steam line
            byte[] thaiPrefix = { 0xCD, 0x2E, 0x20, 0xB8, 0x2E, 0xA4, 0x2E };
            byte[] asciiSuffix = Encoding.ASCII.GetBytes(" 15 06:44:05 2026 UTC - Overlay enable requested by game\r\n");
            byte[] combined = new byte[thaiPrefix.Length + asciiSuffix.Length];
            Buffer.BlockCopy(thaiPrefix, 0, combined, 0, thaiPrefix.Length);
            Buffer.BlockCopy(asciiSuffix, 0, combined, thaiPrefix.Length, asciiSuffix.Length);

            string decoded = SteamOverlayTracker.DecodeAsciiSafe(combined, combined.Length);
            Assert.Contains("Overlay enable requested by game", decoded);

            var tracker = new SteamOverlayTracker(4528);
            tracker.ProcessLine("GameOverlay process connecting to: pid: 4528");
            Assert.Equal(SteamOverlayTransition.Opened, tracker.ProcessLine(decoded.TrimEnd('\r', '\n')));
            Assert.True(tracker.IsOverlayOpen);
        }

        [Fact]
        public void SetOverlayOpenForDebug_EmitsSingleTransitionOnChange()
        {
            var tracker = new SteamOverlayTracker(100);
            Assert.Equal(SteamOverlayTransition.None, tracker.SetOverlayOpenForDebug(false));
            Assert.Equal(SteamOverlayTransition.Opened, tracker.SetOverlayOpenForDebug(true));
            Assert.True(tracker.IsOverlayOpen);
            Assert.Equal(SteamOverlayTransition.None, tracker.SetOverlayOpenForDebug(true));
            Assert.Equal(SteamOverlayTransition.Closed, tracker.SetOverlayOpenForDebug(false));
            Assert.False(tracker.IsOverlayOpen);
        }

        [Fact]
        public void Reset_ClearsOpenAndOptionallyPidMatch()
        {
            var tracker = new SteamOverlayTracker(4528);
            tracker.ProcessLine("GameOverlay process connecting to: pid: 4528");
            tracker.ProcessLine("Overlay enable requested by game");
            Assert.True(tracker.IsOverlayOpen);
            Assert.True(tracker.MatchedCurrentPid);

            tracker.Reset(preserveMatchedPid: true);
            Assert.False(tracker.IsOverlayOpen);
            Assert.True(tracker.MatchedCurrentPid);

            tracker.Reset(preserveMatchedPid: false);
            Assert.False(tracker.IsOverlayOpen);
            Assert.False(tracker.MatchedCurrentPid);
        }

        [Theory]
        // Overlay already open (user opened manually, NOT auto-dismiss) -> allow Shift+Tab through so user can close Steam Overlay
        [InlineData(true, true, true, false, true, false, false, false, false, false, false)]
        // Overlay open during auto-dismiss -> consume rapid follow-up Shift+Tab so it queues instead of being swallowed!
        [InlineData(true, true, true, false, true, false, false, false, false, true, true)]
        // Exact match: game foreground, Shift+Tab enabled, overlay closed, real key, Shift only -> consume!
        [InlineData(true, true, false, false, true, false, false, false, false, false, true)]
        // Game not foreground -> never intercept other apps!
        [InlineData(false, true, false, false, true, false, false, false, false, false, false)]
        // Setting disabled -> allow Steam Overlay to open normally on Shift+Tab
        [InlineData(true, false, false, false, true, false, false, false, false, false, false)]
        // Synthetic SendInput from mod -> pass through
        [InlineData(true, true, false, true, true, false, false, false, false, false, false)]
        // Shift not held (plain Tab) -> pass through
        [InlineData(true, true, false, false, false, false, false, false, false, false, false)]
        // Ctrl+Shift+Tab -> pass through
        [InlineData(true, true, false, false, true, true, false, false, false, false, false)]
        // Alt+Shift+Tab (Windows task switcher) -> pass through
        [InlineData(true, true, false, false, true, false, true, false, false, false, false)]
        // Win+Shift+Tab -> pass through
        [InlineData(true, true, false, false, true, false, false, true, false, false, false)]
        // NVDA Insert+Shift+Tab -> pass through
        [InlineData(true, true, false, false, true, false, false, false, true, false, false)]
        public void ShouldConsumeShiftTab_Matrix(
            bool isGameFg,
            bool enableShiftTab,
            bool isOverlayOpen,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool insertHeld,
            bool autoDismissInProgress,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldConsumeShiftTab(
                    isGameFg, enableShiftTab, isOverlayOpen, isSynthetic,
                    shiftHeld, ctrlHeld, altHeld, winHeld, insertHeld, autoDismissInProgress));
        }

        [Theory]
        // Plain Tab while overlay is open AND auto-dismiss is closing it -> consume & queue forward Tab!
        [InlineData(true, true, true, true, false, false, false, false, false, false, true)]
        // Overlay open manually (NOT auto-dismiss) -> pass through so user can navigate Steam Overlay with Tab!
        [InlineData(true, true, true, false, false, false, false, false, false, false, false)]
        // Overlay closed -> pass through to Unity normally
        [InlineData(true, true, false, true, false, false, false, false, false, false, false)]
        // Shift held -> handled by ShouldConsumeShiftTab instead
        [InlineData(true, true, true, true, false, true, false, false, false, false, false)]
        // Ctrl / Alt / Win / Insert / Synthetic / Disabled / Unfocused -> pass through
        [InlineData(true, true, true, true, false, false, true, false, false, false, false)]
        [InlineData(true, true, true, true, false, false, false, true, false, false, false)]
        [InlineData(true, true, true, true, false, false, false, false, true, false, false)]
        [InlineData(true, true, true, true, false, false, false, false, false, true, false)]
        [InlineData(true, true, true, true, true, false, false, false, false, false, false)]
        [InlineData(true, false, true, true, false, false, false, false, false, false, false)]
        [InlineData(false, true, true, true, false, false, false, false, false, false, false)]
        public void ShouldConsumeForwardTabDuringAutoDismiss_Matrix(
            bool isGameFg,
            bool enableShiftTab,
            bool isOverlayOpen,
            bool autoDismissInProgress,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool insertHeld,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldConsumeForwardTabDuringAutoDismiss(
                    isGameFg, enableShiftTab, isOverlayOpen, autoDismissInProgress, isSynthetic,
                    shiftHeld, ctrlHeld, altHeld, winHeld, insertHeld));
        }

        [Theory]
        // Exact match: game foreground, overlay open, real key, bare F8 -> consume & close!
        [InlineData(true, true, false, false, false, false, false, true)]
        // Game not foreground -> never consume
        [InlineData(false, true, false, false, false, false, false, false)]
        // Overlay closed -> pass through to Unity for normal F8 recovery/status
        [InlineData(true, false, false, false, false, false, false, false)]
        // Synthetic -> pass through
        [InlineData(true, true, true, false, false, false, false, false)]
        // Modified F8 chords (Shift/Ctrl/Alt/Win + F8) -> pass through
        [InlineData(true, true, false, true, false, false, false, false)]
        [InlineData(true, true, false, false, true, false, false, false)]
        [InlineData(true, true, false, false, false, true, false, false)]
        [InlineData(true, true, false, false, false, false, true, false)]
        public void ShouldConsumeCloseOverlayHotkey_Matrix(
            bool isGameFg,
            bool isOverlayOpen,
            bool isSynthetic,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldConsumeCloseOverlayHotkey(
                    isGameFg, isOverlayOpen, isSynthetic,
                    shiftHeld, ctrlHeld, altHeld, winHeld));
        }

        [Theory]
        [InlineData(false, false, false, false, false, true)]
        // Key repeat of a held F8: Unity reports only the first press, so a repeat proves nothing
        [InlineData(true, false, false, false, false, false)]
        [InlineData(false, true, false, false, false, false)]
        [InlineData(false, false, true, false, false, false)]
        [InlineData(false, false, false, true, false, false)]
        [InlineData(false, false, false, false, true, false)]
        public void ShouldWatchForSwallowedCloseHotkey_Matrix(
            bool wasAlreadyDown,
            bool shiftHeld,
            bool ctrlHeld,
            bool altHeld,
            bool winHeld,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldWatchForSwallowedCloseHotkey(wasAlreadyDown, shiftHeld, ctrlHeld, altHeld, winHeld));
        }

        [Theory]
        [InlineData(true, 0.0, 1.0, true)]
        [InlineData(true, 0.05, 1.0, true)]
        [InlineData(true, 1.0, 1.0, true)]
        [InlineData(true, 1.01, 1.0, false)]
        [InlineData(true, -0.01, 1.0, false)]
        [InlineData(false, 0.05, 1.0, false)]
        [InlineData(true, 0.05, 0.0, false)]
        public void ShouldAutoDismissOverlay_Matrix(
            bool enableShiftTab,
            double secondsSinceShiftTab,
            double windowSeconds,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldAutoDismissOverlay(
                    enableShiftTab, secondsSinceShiftTab, windowSeconds));
        }

        [Theory]
        // Still auto-dismissing overlay -> hold speech
        [InlineData(true, false, -1.0, 0.045, true)]
        // Still sending synthetic VK_ESCAPE -> hold speech
        [InlineData(false, true, -1.0, 0.045, true)]
        // Just finished VK_ESCAPE key-up (within 45 ms NVDA settle window) -> hold speech
        [InlineData(false, false, 0.0, 0.045, true)]
        [InlineData(false, false, 0.020, 0.045, true)]
        [InlineData(false, false, 0.044, 0.045, true)]
        // Settle window elapsed -> release speech cleanly!
        [InlineData(false, false, 0.045, 0.045, false)]
        [InlineData(false, false, 0.100, 0.045, false)]
        // Negative/no key-up timestamp and inactive -> do not hold
        [InlineData(false, false, -1.0, 0.045, false)]
        // Zero settle window -> release immediately when inactive
        [InlineData(false, false, 0.0, 0.0, false)]
        public void ShouldHoldSpeechForAutoDismiss_Matrix(
            bool autoDismissInProgress,
            bool sendingSyntheticClose,
            double secondsSinceKeyUp,
            double settleSeconds,
            bool expected)
        {
            Assert.Equal(
                expected,
                SteamOverlayTracker.ShouldHoldSpeechForAutoDismiss(
                    autoDismissInProgress, sendingSyntheticClose, secondsSinceKeyUp, settleSeconds));
        }
    }
}
