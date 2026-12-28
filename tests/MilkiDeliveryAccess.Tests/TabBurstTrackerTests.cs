using System.Collections.Generic;
using System.Linq;
using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class TabBurstTrackerTests
    {
        /// <summary>
        /// Sends keyboard events. Each character is one change: S and s hold and release Shift, C and c Ctrl, A and a Alt.
        /// T, E, N and P press and release Tab, Enter, Numpad Enter and Space.
        /// </summary>
        private static void Send(TabBurstTracker tracker, string events, ref TabBurstKeys held)
        {
            foreach (char c in events)
            {
                TabBurstKeys now = held;
                switch (c)
                {
                    case 'S': case 's': now.Shift = c == 'S'; break;
                    case 'C': case 'c': now.Ctrl = c == 'C'; break;
                    case 'A': case 'a': now.Alt = c == 'A'; break;
                    case 'T': now.Tab = true; break;
                    case 'E': now.Enter = true; break;
                    case 'N': now.NumpadEnter = true; break;
                    default: now.Space = true; break;
                }
                tracker.OnKeyboardEvent(now);
                if (char.IsUpper(c) && "TENP".IndexOf(c) >= 0)
                {
                    tracker.OnKeyboardEvent(held);
                }
                else
                {
                    held = now;
                }
            }
        }

        private static void Send(TabBurstTracker tracker, string events)
        {
            var held = new TabBurstKeys();
            Send(tracker, events, ref held);
        }

        private static string Describe(TabBurstKeys keys)
        {
            string text = keys.Tab ? (keys.Ctrl ? "C" : string.Empty) + (keys.Shift ? "S" : string.Empty) + "T" : string.Empty;
            if (keys.Enter) text += "E";
            if (keys.NumpadEnter) text += "N";
            if (keys.Space) text += "P";
            return text;
        }

        /// <summary>Runs one frame with the given normal result, then idle frames, and lists what each frame hands out.</summary>
        private static string Run(TabBurstTracker tracker, TabBurstKeys frame)
        {
            var result = new List<string>();
            for (int i = 0; i < 12; i++)
            {
                result.Add(Describe(tracker.NextFrame(i == 0 ? frame : new TabBurstKeys())));
            }
            return string.Join(" ", result.Where(text => text.Length > 0));
        }

        private static TabBurstKeys Frame(bool tab = true, bool shift = false, bool ctrl = false, bool enter = false, bool numpad = false, bool space = false) =>
            new TabBurstKeys { Tab = tab, Shift = shift, Ctrl = ctrl, Enter = enter, NumpadEnter = numpad, Space = space };

        [Theory]
        // One press: the Shift state found the normal way counts, unless Shift changed during the frame
        [InlineData("T", false, false, "T")]
        [InlineData("T", true, false, "ST")]
        [InlineData("STs", true, false, "ST")]
        [InlineData("TS", true, false, "T")]
        [InlineData("TC", false, true, "T")]
        [InlineData("CTc", false, false, "CT")]
        // Several presses keep their order and their own modifiers
        [InlineData("STsTT", true, false, "ST T T")]
        [InlineData("TSTs", true, false, "T ST")]
        [InlineData("CTTc", false, false, "CT CT")]
        // Alt+Tab belongs to Windows
        [InlineData("ATTa", false, false, "T")]
        public void TabPresses(string events, bool shift, bool ctrl, string expected)
        {
            var tracker = new TabBurstTracker();
            Send(tracker, events);
            Assert.Equal(expected, Run(tracker, Frame(shift: shift, ctrl: ctrl)));
        }

        [Fact]
        public void ShiftReleasedBeforeTabInOneFrame_IsPlainTab()
        {
            var tracker = new TabBurstTracker();
            var held = new TabBurstKeys();
            Send(tracker, "S", ref held);
            tracker.NextFrame(new TabBurstKeys());
            Send(tracker, "sT", ref held);
            Assert.Equal("T", Run(tracker, Frame(shift: true)));
        }

        [Fact]
        public void HeldShiftThatUnityForgot_StillCounts()
        {
            var tracker = new TabBurstTracker();
            var held = new TabBurstKeys();
            Send(tracker, "S", ref held);
            tracker.NextFrame(new TabBurstKeys());

            // The keyboard was reset while Shift stayed down; only Windows still knows about it.
            tracker.ForgetModifiers();
            Send(tracker, "T");
            Assert.Equal("ST", Run(tracker, Frame(shift: true)));
        }

        [Fact]
        public void HeldTab_IsOnePress()
        {
            var tracker = new TabBurstTracker();
            for (int i = 0; i < 10; i++) tracker.OnKeyboardEvent(new TabBurstKeys { Tab = true });
            Assert.Equal("T", Run(tracker, Frame()));
        }

        [Fact]
        public void PressWhileOthersWait_KeepsTheOrder()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "TT");
            Assert.Equal("T", Describe(tracker.NextFrame(Frame())));
            Send(tracker, "STs");
            Assert.Equal("T", Describe(tracker.NextFrame(Frame(shift: true))));
            Assert.Equal("ST", Run(tracker, new TabBurstKeys()));
        }

        [Fact]
        public void PressesTheNormalWayDidNotAccept_DoNotCount()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "TT");
            Assert.Equal(string.Empty, Run(tracker, new TabBurstKeys()));
        }

        [Theory]
        [InlineData("TE", "T E")]
        [InlineData("TTE", "T T E")]
        [InlineData("ET", "E T")]
        [InlineData("TETE", "T E T E")]
        public void EnterAndTabInOneFrame_KeepTheirOrder(string events, string expected)
        {
            var tracker = new TabBurstTracker();
            Send(tracker, events);
            Assert.Equal(expected, Run(tracker, Frame(enter: true)));
        }

        [Fact]
        public void NumpadEnterAndSpace_KeepTheirOrderToo()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "TN");
            Assert.Equal("T N", Run(tracker, Frame(numpad: true)));
            Send(tracker, "TP");
            Assert.Equal("T P", Run(tracker, Frame(space: true)));
        }

        [Fact]
        public void WithoutTab_NothingIsDelayed()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "EP");
            Assert.Equal("EP", Run(tracker, Frame(tab: false, enter: true, space: true)));
        }

        [Fact]
        public void TabFoundWithoutAnEvent_StillCounts()
        {
            Assert.Equal("ST", Run(new TabBurstTracker(), Frame(shift: true)));
        }

        [Fact]
        public void Discard_ForgetsWaitingPresses()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "TTE");
            Assert.Equal("T", Describe(tracker.NextFrame(Frame(enter: true))));
            tracker.Discard();
            Assert.Equal(string.Empty, Run(tracker, new TabBurstKeys()));
        }

        [Fact]
        public void DiscardActivations_KeepsTab()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, "TTE");
            Assert.Equal("T", Describe(tracker.NextFrame(Frame(enter: true))));
            tracker.DiscardActivations();
            Assert.Equal("T", Run(tracker, new TabBurstKeys()));
        }

        [Fact]
        public void VeryManyPresses_AreLimited()
        {
            var tracker = new TabBurstTracker();
            Send(tracker, new string('T', 50));
            Assert.Equal(TabBurstTracker.MaxWaitingPresses, Run(tracker, Frame()).Split(' ').Length);
        }
    }
}
