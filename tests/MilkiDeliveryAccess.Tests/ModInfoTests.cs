using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Updating;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class ModInfoTests
    {
        [Fact]
        public void Metadata_HasExpectedIdentifiers()
        {
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.DemoPluginGuid));
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.DemoPluginName));
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.FullPluginGuid));
            Assert.False(string.IsNullOrWhiteSpace(ModInfo.FullPluginName));
            Assert.Equal("1.4.0", ModInfo.Version);
            Assert.True(SemVer.TryParse(ModInfo.Version, out var parsedVersion));
            Assert.Equal(SemVer.Parse("1.4.0"), parsedVersion);
            Assert.Equal("wightfall", ModInfo.GitHubOwner);
            Assert.Equal("MilkiDeliveryAccess", ModInfo.GitHubRepo);
            Assert.Equal("4694360", ModInfo.DemoSteamAppId);
            Assert.Equal("4259360", ModInfo.FullSteamAppId);
        }
    }
}
