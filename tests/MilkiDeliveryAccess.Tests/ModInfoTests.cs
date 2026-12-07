using MilkiDeliveryAccess.Core;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class ModInfoTests
    {
        [Fact]
        public void Metadata_HasExpectedIdentifiers()
        {
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.DemoPluginGuid));
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.Version));
            Assert.Equal("4694360", ModInfo.DemoSteamAppId);
            Assert.Equal("4259360", ModInfo.FullSteamAppId);
        }
    }
}
