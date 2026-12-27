using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class TabBurstTrackerTests
    {
        private static void Press(TabBurstTracker tracker, bool shift = false, bool ctrlOrAlt = false)
        {
            tracker.OnKeyboardEvent(true, shift, ctrlOrAlt);
            tracker.OnKeyboardEvent(false, shift, ctrlOrAlt);
        }

        /// <summary>Runs one frame in which Unity saw Tab, then idle frames, and lists the presses (true = with Shift).</summary>
        private static List<bool> Run(TabBurstTracker tracker, bool tabPressed, bool shift)
        {
            var result = new List<bool>();
            for (int frame = 0; frame < 12; frame++)
            {
                bool frameShift = frame == 0 && shift;
                if (tracker.NextFrame(frame == 0 && tabPressed, ref frameShift)) result.Add(frameShift);
            }
            return result;
        }

        [Fact]
        public void OnePress_CountsOnceWithTheNormalShiftState()
        {
            var tracker = new TabBurstTracker();
            Press(tracker);
            Assert.Equal(new[] { true }, Run(tracker, tabPressed: true, shift: true));
        }

        [Fact]
        public void SeveralPressesInOneFrame_AllCountInOrder()
        {
            var tracker = new TabBurstTracker();
            Press(tracker, shift: true);
            Press(tracker);
            Press(tracker);
            Assert.Equal(new[] { true, false, false }, Run(tracker, tabPressed: true, shift: true));
        }

        [Fact]
        public void HeldTab_IsOnePress()
        {
            var tracker = new TabBurstTracker();
            for (int i = 0; i < 10; i++) tracker.OnKeyboardEvent(true, false, false);
            Assert.Single(Run(tracker, tabPressed: true, shift: false));
        }

        [Fact]
        public void PressWhileOthersWait_KeepsTheOrder()
        {
            var tracker = new TabBurstTracker();
            Press(tracker);
            Press(tracker);
            bool shift = false;
            Assert.True(tracker.NextFrame(true, ref shift));
            Press(tracker, shift: true);
            shift = true;
            Assert.True(tracker.NextFrame(true, ref shift));
            Assert.False(shift);
            shift = false;
            Assert.True(tracker.NextFrame(false, ref shift));
            Assert.True(shift);
            Assert.False(tracker.NextFrame(false, ref shift));
        }

        [Fact]
        public void IgnoredPressesAndOtherShortcuts_DoNotCount()
        {
            var tracker = new TabBurstTracker();
            Press(tracker);
            Press(tracker);
            Assert.Empty(Run(tracker, tabPressed: false, shift: false));

            Press(tracker, ctrlOrAlt: true);
            Press(tracker, ctrlOrAlt: true);
            Assert.Single(Run(tracker, tabPressed: true, shift: false));
        }

        [Fact]
        public void Discard_ForgetsWaitingPresses()
        {
            var tracker = new TabBurstTracker();
            Press(tracker);
            Press(tracker);
            bool shift = false;
            Assert.True(tracker.NextFrame(true, ref shift));
            tracker.Discard();
            Assert.False(tracker.NextFrame(false, ref shift));
        }

        [Fact]
        public void VeryManyPresses_AreLimited()
        {
            var tracker = new TabBurstTracker();
            for (int i = 0; i < 50; i++) Press(tracker);
            Assert.Equal(TabBurstTracker.MaxWaitingPresses, Run(tracker, tabPressed: true, shift: false).Count);
        }
    }
}
