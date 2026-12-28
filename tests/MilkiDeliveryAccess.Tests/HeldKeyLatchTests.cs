using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class HeldKeyLatchTests
    {
        [Fact]
        public void HeldKey_IsAcceptedOnce_AndAgainAfterRelease()
        {
            var latch = new HeldKeyLatch();

            Assert.True(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));
            // Unity's state was reset, so key repeats arrive as new presses while the key is still down.
            Assert.False(latch.Accept(pressed: false, osStateKnown: true, osKeyDown: true));
            Assert.False(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));
            Assert.False(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));

            Assert.False(latch.Accept(pressed: false, osStateKnown: true, osKeyDown: false));
            Assert.True(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));
        }

        [Fact]
        public void QuickTaps_ReleasedBeforeTheFrame_AreAllAccepted()
        {
            var latch = new HeldKeyLatch();

            Assert.True(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: false));
            Assert.True(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: false));
        }

        [Fact]
        public void KeyStillHeldAfterIgnoredPress_IsNotAccepted_UntilReleased()
        {
            var latch = new HeldKeyLatch();

            Assert.False(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true, ignore: true));
            Assert.False(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));
            Assert.False(latch.Accept(pressed: false, osStateKnown: true, osKeyDown: false));
            Assert.True(latch.Accept(pressed: true, osStateKnown: true, osKeyDown: true));
        }

        [Fact]
        public void UnknownOsState_NeverBlocksAPress()
        {
            var latch = new HeldKeyLatch();

            Assert.True(latch.Accept(pressed: true, osStateKnown: false, osKeyDown: false));
            Assert.True(latch.Accept(pressed: true, osStateKnown: false, osKeyDown: false));
        }
    }
}
