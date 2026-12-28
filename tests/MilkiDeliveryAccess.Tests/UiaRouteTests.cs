using System.Runtime.InteropServices;
using MilkiDeliveryAccess.Core.Speech;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class UiaRouteTests
    {
        [Theory]
        [InlineData(0, false)]
        [InlineData(19045, false)]
        [InlineData(22000, true)]
        [InlineData(26100, true)]
        public void Narrator_ReadsTheMessagesFromWindows11On(int windowsBuild, bool expected)
        {
            Assert.Equal(expected, UiaRoute.IsReadOnWindowsBuild(windowsBuild));
        }

        [Fact]
        public void ThisComputer_AnswersWithoutAnError()
        {
            bool read = UiaRoute.IsReadOnThisWindows();
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) Assert.False(read);

            // No message window exists here, so this must simply do nothing.
            UiaRoute.ShowMessageWindow();
        }
    }
}
