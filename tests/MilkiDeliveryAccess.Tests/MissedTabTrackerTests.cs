using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class MissedTabTrackerTests
    {
        private static MissedTabTracker Started(bool tabDown = false)
        {
            var tracker = new MissedTabTracker();
            tracker.Start(tabDown);
            return tracker;
        }

        [Fact]
        public void PressThatNobodyGot_IsTakenOnce_WithItsShiftState()
        {
            var tracker = Started(tabDown: true);
            Assert.True(tracker.Observe(1.00, tabDown: false, shiftDown: true, mayCount: true));
            tracker.Observe(1.05, tabDown: true, shiftDown: true, mayCount: true);
            tracker.Observe(1.10, tabDown: false, shiftDown: false, mayCount: true);
            tracker.Observe(1.15, tabDown: true, shiftDown: false, mayCount: true);

            Assert.Equal(new[] { true, false }, tracker.TakeMissed(1.2));
            Assert.Empty(tracker.TakeMissed(1.2));
        }

        [Fact]
        public void HeldTab_IsNotANewPress()
        {
            var tracker = Started(tabDown: true);
            for (double t = 1.0; t < 2.0; t += 0.1)
            {
                Assert.False(tracker.Observe(t, tabDown: true, shiftDown: true, mayCount: true));
            }
            Assert.Empty(tracker.TakeMissed(2.0));
        }

        [Fact]
        public void PressThatUnityAlsoGot_IsNotTaken()
        {
            var tracker = Started();
            tracker.Observe(1.0, true, false, true);
            Assert.True(tracker.AcceptUnityTab(1.01, out bool withShift));
            Assert.False(withShift);
            Assert.Empty(tracker.TakeMissed(1.1));
        }

        [Fact]
        public void ThreadLaterThanUnity_StillCountsOnce()
        {
            var tracker = Started();
            Assert.True(tracker.AcceptUnityTab(1.00, out _));
            tracker.Observe(1.02, true, false, true);
            Assert.Empty(tracker.TakeMissed(1.1));
        }

        [Fact]
        public void ThreadLaterThanUnity_DoesNotTurnTheNextTabIntoShiftTab()
        {
            var tracker = Started();
            Assert.True(tracker.AcceptUnityTab(1.000, out _));
            tracker.Observe(1.002, true, shiftDown: true, mayCount: true);
            tracker.Observe(1.060, false, false, true);

            tracker.Observe(1.200, true, shiftDown: false, mayCount: true);
            Assert.True(tracker.AcceptUnityTab(1.205, out bool withShift));
            Assert.False(withShift);
        }

        [Fact]
        public void ThreadLaterThanUnity_AddsNoStepWhenTheOverlayOpensOnTheNextPress()
        {
            var tracker = Started();
            Assert.True(tracker.AcceptUnityTab(1.000, out _));
            tracker.Observe(1.002, true, shiftDown: false, mayCount: true);
            tracker.Observe(1.060, false, false, true);

            tracker.Observe(1.200, true, shiftDown: true, mayCount: true);
            Assert.True(tracker.AcceptUnityTab(1.205, out _));
            Assert.Empty(tracker.TakeMissed(1.3));
        }

        [Fact]
        public void UnityTabWithForgottenShift_GetsTheRealShift()
        {
            var tracker = Started();
            tracker.Observe(1.0, true, shiftDown: true, mayCount: true);
            Assert.True(tracker.AcceptUnityTab(1.2, out bool withShift));
            Assert.True(withShift);
        }

        [Fact]
        public void PressTakenByTheHook_IsNotTakenAgain()
        {
            var tracker = Started();
            tracker.NotifyHookTab(1.0);
            tracker.Observe(1.05, true, false, true);
            tracker.Observe(1.12, false, false, true);
            Assert.Empty(tracker.TakeMissed(1.2));

            tracker.Observe(1.3, true, false, true);
            Assert.Equal(new[] { false }, tracker.TakeMissed(1.35));
        }

        [Fact]
        public void OwnTab_IsNeitherNotedNorAcceptedFromUnity()
        {
            var tracker = Started();
            tracker.BeginOwnTab();
            Assert.False(tracker.Observe(1.00, true, true, true));
            tracker.EndOwnTab(1.04);
            tracker.Observe(1.05, true, true, true);
            tracker.Observe(1.08, false, false, true);

            Assert.False(tracker.AcceptUnityTab(1.1, out _));
            Assert.Empty(tracker.TakeMissed(1.1));

            // Only one press was the mod's own.
            Assert.True(tracker.AcceptUnityTab(1.2, out _));
        }

        [Fact]
        public void OwnTabThatNeverArrived_DoesNotCostALaterPress()
        {
            var tracker = Started();
            tracker.BeginOwnTab();
            tracker.EndOwnTab(1.0);
            Assert.True(tracker.AcceptUnityTab(1.5, out _));
        }

        [Fact]
        public void PlayersPressRightAfterOwnTab_IsAccepted()
        {
            var tracker = Started();
            tracker.BeginOwnTab();
            tracker.EndOwnTab(1.0);
            tracker.Observe(1.1, true, false, true);
            Assert.True(tracker.AcceptUnityTab(1.11, out _));
        }

        [Fact]
        public void PressThatBelongsElsewhere_AndOldPresses_AreIgnored()
        {
            var tracker = Started();
            tracker.Observe(1.0, true, false, mayCount: false);
            tracker.Observe(1.1, false, false, true);
            Assert.Empty(tracker.TakeMissed(1.2));

            tracker.Observe(2.0, true, false, true);
            Assert.Empty(tracker.TakeMissed(2.0 + MissedTabTracker.MaxNoteAgeSeconds));
        }

        [Fact]
        public void Start_ForgetsLeftovers()
        {
            var tracker = Started();
            tracker.Observe(1.0, true, true, true);
            tracker.Start(tabDown: false);
            Assert.Empty(tracker.TakeMissed(1.1));
        }

        [Fact]
        public void KeepsOnlyAFewPresses()
        {
            var tracker = Started();
            for (int i = 0; i < 10; i++)
            {
                tracker.Observe(1.0 + i * 0.1, true, false, true);
                tracker.Observe(1.05 + i * 0.1, false, false, true);
            }
            Assert.Equal(MissedTabTracker.MaxNotes, tracker.TakeMissed(2.0).Count);
        }
    }
}
