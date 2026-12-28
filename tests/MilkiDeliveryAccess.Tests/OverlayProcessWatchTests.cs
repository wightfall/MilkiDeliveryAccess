using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class OverlayProcessWatchTests
    {
        [Fact]
        public void GoneForGood_IsReportedAtTheThirdMiss()
        {
            var watch = new OverlayProcessWatch();
            Assert.False(watch.Report(isRunning: true));
            Assert.False(watch.Report(isRunning: false));
            Assert.False(watch.Report(isRunning: false));
            Assert.True(watch.Report(isRunning: false));
        }

        [Fact]
        public void RestartedBySteam_StartsCountingAgain()
        {
            var watch = new OverlayProcessWatch();
            watch.Report(isRunning: true);
            watch.Report(isRunning: false);
            watch.Report(isRunning: false);
            Assert.False(watch.Report(isRunning: true));
            Assert.False(watch.Report(isRunning: false));
            Assert.False(watch.Report(isRunning: false));
            Assert.True(watch.Report(isRunning: false));
        }

        [Fact]
        public void NeverSeen_IsNotReported_AlsoAfterReset()
        {
            var watch = new OverlayProcessWatch();
            for (int i = 0; i < 10; i++) Assert.False(watch.Report(isRunning: false));

            watch.Report(isRunning: true);
            watch.Reset();
            for (int i = 0; i < 10; i++) Assert.False(watch.Report(isRunning: false));
        }
    }
}
