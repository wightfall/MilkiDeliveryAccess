using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class TabKeyRecoveryTrackerTests
    {
        private const float FrameDt = 0.016f;

        [Fact]
        public void NormalTabPressAndHold_FiresOnceAndReArmsOnRelease()
        {
            var tracker = new TabKeyRecoveryTracker();

            Assert.True(tracker.EvaluateTabPress(
                unityTabPressed: true,
                unityTabStuckHeld: false,
                osTabStateKnown: true,
                osTabDown: true,
                allowOsRisingFallback: true,
                dtSeconds: FrameDt,
                out bool recovered));
            Assert.False(recovered);
            Assert.True(tracker.IsCurrentPhysicalHoldConsumed);

            // Subsequent held frames must NOT re-fire
            Assert.False(tracker.EvaluateTabPress(false, true, true, true, true, FrameDt, out recovered));
            Assert.False(recovered);

            // Release re-arms cleanly
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, FrameDt, out recovered));
            Assert.False(tracker.IsCurrentPhysicalHoldConsumed);
        }

        [Fact]
        public void OverlaySilentClose_GameOverlayZeroToOneSnapOnHeldShiftTab_NeverDoubleFires()
        {
            var tracker = new TabKeyRecoveryTracker();

            // 1. Player presses Shift+Tab (holding for ~70ms); Unity fires once
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out bool recovered));
            Assert.False(recovered);

            // 2. Steam Overlay closes 35ms later while GameOverlayRenderer64 is STILL returning fake 0 from GetAsyncKeyState
            tracker.NotifyOverlaySilentClosed(settleSeconds: 0.085f);
            Assert.True(tracker.IsInPostOverlayOsSettle);
            Assert.True(tracker.IsCurrentPhysicalHoldConsumed);

            // Frame at t=35ms: fake 0 from GameOverlayRenderer64 must NOT re-arm OS fallback
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, 0.016f, out recovered));
            Assert.False(recovered);

            // Frame at t=45ms: GameOverlayRenderer64 stops zeroing -> GetAsyncKeyState snaps 0 -> 1 while STILL holding Press #1!
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, 0.016f, out recovered));
            Assert.False(recovered);
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, 0.016f, out recovered));
            Assert.False(recovered);

            // 3. Even after settle window finishes, while STILL holding Press #1 it must NOT double-fire
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, 0.050f, out recovered));
            Assert.False(recovered);
            Assert.False(tracker.IsInPostOverlayOsSettle);

            // 4. Once player releases Tab after settle, tracker cleanly re-arms
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, FrameDt, out _));
            Assert.False(tracker.IsCurrentPhysicalHoldConsumed);
        }

        [Fact]
        public void OverlaySilentClose_GenuineQuickUnityPressDuringSettle_FiresImmediatelyWithZeroDelay()
        {
            var tracker = new TabKeyRecoveryTracker();

            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
            tracker.NotifyOverlaySilentClosed(settleSeconds: 0.085f);

            // Player released early and tapped a genuine new plain Tab (or Shift+Tab) 20ms later;
            // Unity's cleared Keyboard.current reports unityTabPressed == true -> fires immediately!
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, 0.020f, out bool recovered));
            Assert.False(recovered);
        }

        [Fact]
        public void OsOneFrameAheadOfUnity_DoesNotDoubleFireNormalPlainTab()
        {
            var tracker = new TabKeyRecoveryTracker();

            // Frame N: GetAsyncKeyState sees Tab down 1ms before Unity InputSystem processes WM_INPUT
            // Because unityTabStuckHeld is false, tracker waits 1 frame for Unity!
            Assert.False(tracker.EvaluateTabPress(
                unityTabPressed: false,
                unityTabStuckHeld: false,
                osTabStateKnown: true,
                osTabDown: true,
                allowOsRisingFallback: true,
                dtSeconds: FrameDt,
                out bool recovered));
            Assert.False(recovered);

            // Frame N+1: Unity delivers unityTabPressed == true -> fires ONCE cleanly!
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out recovered));
            Assert.False(recovered);

            // Frame N+2: Still held -> no extra press
            Assert.False(tracker.EvaluateTabPress(false, true, true, true, true, FrameDt, out recovered));
            Assert.False(recovered);
        }

        [Fact]
        public void GenuineStuckUnityTab_RecoversImmediatelyViaOsEdgeAndAbsorbsLateUnityArrival()
        {
            var tracker = new TabKeyRecoveryTracker();

            // First press
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
            // Released cleanly (re-arms)
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, FrameDt, out _));

            // Next press: Unity's tabKey was stuck held (unityTabStuckHeld=true, unityTabPressed=false)
            Assert.True(tracker.EvaluateTabPress(
                unityTabPressed: false,
                unityTabStuckHeld: true,
                osTabStateKnown: true,
                osTabDown: true,
                allowOsRisingFallback: true,
                dtSeconds: FrameDt,
                out bool recovered));
            Assert.True(recovered);

            // If Unity somehow emits unityTabPressed 1 frame later for the SAME physical hold, absorb it (no double-fire!)
            Assert.False(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out recovered));
            Assert.False(recovered);
        }

        [Fact]
        public void DroppedUnityKeyDown_RecoversOnSecondConsecutiveOsDownFrame()
        {
            var tracker = new TabKeyRecoveryTracker();

            // Frame 1: OS down, Unity missed it (wait 1 frame)
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out bool recovered));
            Assert.False(recovered);

            // Frame 2: Still OS down, Unity still missed it -> OS fallback fires cleanly!
            Assert.True(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out recovered));
            Assert.True(recovered);

            // Frame 3: Still held -> does NOT re-fire
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out recovered));
            Assert.False(recovered);
        }

        [Fact]
        public void HeldShiftTab_KeyRepeatAfterKeyboardReset_DoesNotFireAgain()
        {
            var tracker = new TabKeyRecoveryTracker();
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
            tracker.NotifyOverlaySilentClosed();

            // Steam reports Tab as up for a moment, then down again, while the player never let go.
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, FrameDt, out _));
            for (int i = 0; i < 10; i++)
            {
                Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out _));
            }

            // Unity's keyboard was reset, so the key repeat arrives as a new press.
            Assert.False(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));

            // Released and pressed again: one more step, also when Windows shows the press a frame before Unity does.
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, true, FrameDt, out _));
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out _));
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
        }

        [Fact]
        public void ReleasedAndPressedAgainInOneLongFrame_FiresAgain()
        {
            var tracker = new TabKeyRecoveryTracker();
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
            for (int i = 0; i < 5; i++)
            {
                Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out _));
            }

            // The game froze; Unity saw both the release and the new press in this frame.
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, true, 0.3f, out _, unityTabReleased: true));

            // Still held: neither the hold nor a key repeat counts as another press.
            for (int i = 0; i < 20; i++)
            {
                Assert.False(tracker.EvaluateTabPress(false, false, true, true, true, FrameDt, out _));
            }
            Assert.False(tracker.EvaluateTabPress(true, false, true, true, true, FrameDt, out _));
        }

        [Fact]
        public void ReleasedJustBeforeALongFrame_NextPressFires()
        {
            var tracker = new TabKeyRecoveryTracker();
            bool Frame(bool pressed, bool down, bool released = false) => tracker.EvaluateTabPress(
                unityTabPressed: pressed, unityTabStuckHeld: false, osTabStateKnown: true, osTabDown: down,
                allowOsRisingFallback: true, dtSeconds: 0.016f, out _, unityTabReleased: released);

            Assert.True(Frame(pressed: true, down: true));
            for (int i = 0; i < 8; i++) Assert.False(Frame(pressed: false, down: true));

            // Unity read the release, then the game froze while Tab went down again.
            Assert.False(Frame(pressed: false, down: true, released: true));
            Assert.True(Frame(pressed: true, down: true));
            for (int i = 0; i < 8; i++) Assert.False(Frame(pressed: false, down: true));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void PressRightAfterTheOverlayClosed_CountsOnceWhenWindowsIsLate(bool silentClose)
        {
            var tracker = new TabKeyRecoveryTracker();
            if (silentClose) tracker.NotifyOverlaySilentClosed();
            else tracker.SyncPhysicalTabState(osTabStateKnown: true, osTabDown: false);

            int fired = 0;
            for (int frame = 0; frame < 20; frame++)
            {
                if (tracker.EvaluateTabPress(
                    unityTabPressed: frame == 0, unityTabStuckHeld: false, osTabStateKnown: true, osTabDown: frame >= 3,
                    allowOsRisingFallback: true, dtSeconds: 0.016f, out _))
                {
                    fired++;
                }
            }
            Assert.Equal(1, fired);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void FirstPressAfterTheOverlay_CountsWhenTabWasReleasedMeanwhile(bool released, bool expected)
        {
            var tracker = new TabKeyRecoveryTracker();
            bool Frame(bool pressed) => tracker.EvaluateTabPress(
                unityTabPressed: pressed, unityTabStuckHeld: false, osTabStateKnown: true, osTabDown: true,
                allowOsRisingFallback: true, dtSeconds: 0.016f, out _);

            Assert.True(Frame(pressed: true));
            for (int i = 0; i < 8; i++) Frame(pressed: false);
            tracker.NotifyOverlaySilentClosed(tabReleased: released);
            Assert.Equal(expected, Frame(pressed: true));
        }

        [Fact]
        public void AltTabOrManualOverlayClose_SyncPhysicalDownPreventsStrayTabLeak()
        {
            var tracker = new TabKeyRecoveryTracker();

            tracker.SyncPhysicalTabState(osTabStateKnown: true, osTabDown: true);
            Assert.False(tracker.EvaluateTabPress(false, false, true, true, allowOsRisingFallback: true, FrameDt, out bool recovered));
            Assert.False(recovered);

            // Releasing Tab and pressing a deliberate new Tab works
            Assert.False(tracker.EvaluateTabPress(false, false, true, false, allowOsRisingFallback: true, FrameDt, out _));
            Assert.True(tracker.EvaluateTabPress(true, false, true, true, allowOsRisingFallback: true, FrameDt, out recovered));
            Assert.False(recovered);
        }

        [Fact]
        public void AllowOsRisingFallbackFalse_AndOsUnavailable_WorkCleanly()
        {
            var tracker = new TabKeyRecoveryTracker();

            Assert.False(tracker.EvaluateTabPress(false, true, true, true, allowOsRisingFallback: false, FrameDt, out bool recovered));
            Assert.False(recovered);

            tracker.Reset();
            Assert.False(tracker.OsTabPreviouslyDown);
            Assert.False(tracker.IsCurrentPhysicalHoldConsumed);
            Assert.False(tracker.IsInPostOverlayOsSettle);

            // Non-Windows fallback mirrors unityTabPressed directly
            Assert.True(tracker.EvaluateTabPress(true, false, osTabStateKnown: false, osTabDown: false, true, FrameDt, out recovered));
            Assert.False(recovered);
            Assert.False(tracker.EvaluateTabPress(false, false, osTabStateKnown: false, osTabDown: true, true, FrameDt, out recovered));
            Assert.False(recovered);
        }

        [Theory]
        [InlineData(true, false, false, false, false, true)]
        [InlineData(false, true, false, false, false, true)]
        [InlineData(false, false, true, false, false, true)]
        [InlineData(false, false, true, true, false, false)]
        [InlineData(false, false, true, false, true, false)]
        [InlineData(false, false, true, true, true, false)]
        [InlineData(false, false, false, false, false, false)]
        public void ResolveShiftForTabChord_Matrix(
            bool shiftHeld,
            bool shiftPressedThisFrame,
            bool shiftReleasedThisFrame,
            bool shiftStuckClearedThisFrame,
            bool recentDeviceReset,
            bool expected)
        {
            Assert.Equal(
                expected,
                TabKeyRecoveryTracker.ResolveShiftForTabChord(
                    shiftHeld,
                    shiftPressedThisFrame,
                    shiftReleasedThisFrame,
                    shiftStuckClearedThisFrame,
                    recentDeviceReset));
        }
    }
}
