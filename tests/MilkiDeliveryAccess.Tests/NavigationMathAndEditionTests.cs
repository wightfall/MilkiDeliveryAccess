using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Navigation;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class NavigationMathAndEditionTests
    {
        [Fact]
        public void DistanceAndOffset_UsesMetersPerUnit2()
        {
            Assert.Equal(2.0f, NavigationMath.MetersPerUnit);
            Assert.Equal(5.0f, NavigationMath.ComputeRelativeOffset(10f, 15f), 4);
            Assert.Equal(-5.0f, NavigationMath.ComputeRelativeOffset(15f, 10f), 4);
            Assert.Equal(10.0f, NavigationMath.ComputeDistanceMeters(10f, 15f), 4);
            Assert.Equal(10.0f, NavigationMath.ComputeDistanceMeters(15f, 10f), 4);
            Assert.Equal(10, NavigationMath.ComputeRoundedMeters(10f, 15f));
            Assert.Equal(3, NavigationMath.ComputeRoundedMeters(0f, 1.25f)); // 2.5m rounds away from zero -> 3
        }

        [Theory]
        [InlineData(10f, 10f, RelativeDirection.Here)]
        [InlineData(10f, 10.75f, RelativeDirection.Here)]
        [InlineData(10f, 9.25f, RelativeDirection.Here)]
        [InlineData(10f, 10.76f, RelativeDirection.Right)]
        [InlineData(10f, 9.24f, RelativeDirection.Left)]
        [InlineData(0f, -20f, RelativeDirection.Left)]
        [InlineData(0f, 20f, RelativeDirection.Right)]
        public void ComputeDirection_ReturnsExpectedDirection(float playerX, float targetX, RelativeDirection expected)
        {
            Assert.Equal(expected, NavigationMath.ComputeDirection(playerX, targetX));
        }

        [Theory]
        [InlineData(0f, 0f, 0f)]
        [InlineData(0f, 6f, 0.5f)]
        [InlineData(0f, -6f, -0.5f)]
        [InlineData(0f, 12f, 1f)]
        [InlineData(0f, -12f, -1f)]
        [InlineData(0f, 100f, 1f)]
        [InlineData(0f, -100f, -1f)]
        public void ComputeStereoPan_ClampsToMinusOnePlusOne(float playerX, float targetX, float expected)
        {
            Assert.Equal(expected, NavigationMath.ComputeStereoPan(playerX, targetX), 4);
        }

        [Fact]
        public void ComputeStereoPan_NonPositiveMaxDistance_ReturnsZero()
        {
            Assert.Equal(0f, NavigationMath.ComputeStereoPan(0f, 10f, maxPanDistanceUnits: 0f));
            Assert.Equal(0f, NavigationMath.ComputeStereoPan(0f, -10f, maxPanDistanceUnits: -5f));
        }

        [Fact]
        public void BeaconPitchAndPulseInterval_AreMonotonicWithDistance()
        {
            float[] distances = { 0f, 2f, 5f, 10f, 15f, 20f, 35f };

            // Exact boundary values
            Assert.Equal(NavigationMath.MaxBeaconPitchHz, NavigationMath.ComputeBeaconPitchHz(0f, 0f), 3);
            Assert.Equal(NavigationMath.MinBeaconPitchHz, NavigationMath.ComputeBeaconPitchHz(0f, NavigationMath.MaxBeaconRangeUnits), 3);
            Assert.Equal(NavigationMath.MinBeaconPitchHz, NavigationMath.ComputeBeaconPitchHz(0f, 100f), 3);

            Assert.Equal(NavigationMath.MinBeaconPulseSeconds, NavigationMath.ComputeBeaconPulseIntervalSeconds(0f, 0f), 4);
            Assert.Equal(NavigationMath.MaxBeaconPulseSeconds, NavigationMath.ComputeBeaconPulseIntervalSeconds(0f, NavigationMath.MaxBeaconRangeUnits), 4);
            Assert.Equal(NavigationMath.MaxBeaconPulseSeconds, NavigationMath.ComputeBeaconPulseIntervalSeconds(0f, 100f), 4);

            // Pitch strictly decreases as distance increases within range; pulse interval strictly increases
            for (int i = 1; i < distances.Length; i++)
            {
                float prevPitch = NavigationMath.ComputeBeaconPitchHz(0f, distances[i - 1]);
                float currPitch = NavigationMath.ComputeBeaconPitchHz(0f, distances[i]);
                Assert.True(currPitch <= prevPitch, $"Pitch should decrease with distance ({distances[i - 1]} -> {distances[i]})");

                float prevPulse = NavigationMath.ComputeBeaconPulseIntervalSeconds(0f, distances[i - 1]);
                float currPulse = NavigationMath.ComputeBeaconPulseIntervalSeconds(0f, distances[i]);
                Assert.True(currPulse >= prevPulse, $"Pulse interval should increase with distance ({distances[i - 1]} -> {distances[i]})");

                if (distances[i] <= NavigationMath.MaxBeaconRangeUnits)
                {
                    Assert.True(currPitch < prevPitch);
                    Assert.True(currPulse > prevPulse);
                }
            }
        }

        [Fact]
        public void SortLeftToRight_SortsByXWithDeterministicTieBreaker()
        {
            var items = new[]
            {
                (Name: "ShopTruck", X: 12.5f),
                (Name: "Cow", X: -4.0f),
                (Name: "Signpost", X: 3.0f),
                (Name: "Bed", X: -4.0f),
                (Name: "Mailbox", X: 0.0f)
            };

            var sorted = NavigationMath.SortLeftToRight(items, i => i.X, i => i.Name);
            Assert.Equal(new[] { "Bed", "Cow", "Mailbox", "Signpost", "ShopTruck" }, sorted.ConvertAll(i => i.Name));

            Assert.Throws<ArgumentNullException>(() => NavigationMath.SortLeftToRight<(string, float)>(null!, i => i.Item2));
            Assert.Throws<ArgumentNullException>(() => NavigationMath.SortLeftToRight(items, null!));
        }

        [Fact]
        public void ComputeManualRideTargetX_ClampsAroundStopCenterAtZeroAndPostTravelOffsets()
        {
            // Location centered at X = 0, radius = 10 -> bounds [-10, +10]
            float right0 = NavigationMath.ComputeManualRideTargetX(currentX: -6f, centerX: 0f, radius: 10f, axis: 1f, stepDistance: 1.25f, out int edge0);
            Assert.Equal(0, edge0);
            Assert.Equal(-4.75f, right0, 3);

            float leftEdge0 = NavigationMath.ComputeManualRideTargetX(currentX: -9.95f, centerX: 0f, radius: 10f, axis: -1f, stepDistance: 1.25f, out int edgeLeft0);
            Assert.Equal(-1, edgeLeft0);
            Assert.Equal(-10f, leftEdge0, 3);

            // Post-travel location centered at X = 100 (Length=100), radius = 10 -> bounds [90, 110]
            float right100 = NavigationMath.ComputeManualRideTargetX(currentX: 100f, centerX: 100f, radius: 10f, axis: 1f, stepDistance: 1.25f, out int edgeR100);
            Assert.Equal(0, edgeR100);
            Assert.Equal(101.25f, right100, 3);

            float left100 = NavigationMath.ComputeManualRideTargetX(currentX: 90.5f, centerX: 100f, radius: 10f, axis: -1f, stepDistance: 1.25f, out int edgeL100);
            Assert.Equal(0, edgeL100);
            Assert.Equal(90f, left100, 3);

            float atRightEdge100 = NavigationMath.ComputeManualRideTargetX(currentX: 109.95f, centerX: 100f, radius: 10f, axis: 1f, stepDistance: 1.25f, out int edgeHitR100);
            Assert.Equal(1, edgeHitR100);
            Assert.Equal(110f, atRightEdge100, 3);

            // Long bridge location centered at X = 200, radius = 10 -> bounds [190, 210]
            float atLeftEdge200 = NavigationMath.ComputeManualRideTargetX(currentX: 190.05f, centerX: 200f, radius: 10f, axis: -1f, stepDistance: 1.25f, out int edgeHitL200);
            Assert.Equal(-1, edgeHitL200);
            Assert.Equal(190f, atLeftEdge200, 3);
        }

        [Fact]
        public void EditionMetadata_DemoAndFull_HaveVerifiedSteamAndAssetProperties()
        {
            Assert.Equal(2, EditionMetadata.All.Length);

            var demo = EditionMetadata.Get(GameEdition.Demo);
            Assert.Same(EditionMetadata.Demo, demo);
            Assert.Equal(GameEdition.Demo, demo.Edition);
            Assert.Equal(ModInfo.DemoSteamAppId, demo.SteamAppId);
            Assert.Equal("Milki Delivery Demo", demo.DisplayName);
            Assert.Equal("Milki Delivery Demo", demo.DefaultSteamFolderName);
            Assert.Equal("MilkiDelivery.exe", demo.ExecutableName);
            Assert.Equal("MilkiDelivery_Data", demo.DataFolderName);
            Assert.Equal("MilkiDeliveryAccess-Demo-", demo.ReleaseAssetPrefix);
            Assert.True(demo.IsModSupported);

            var full = EditionMetadata.Get(GameEdition.Full);
            Assert.Same(EditionMetadata.Full, full);
            Assert.Equal(GameEdition.Full, full.Edition);
            Assert.Equal(ModInfo.FullSteamAppId, full.SteamAppId);
            Assert.Equal("Milki Delivery", full.DisplayName);
            Assert.Equal("Milki Delivery", full.DefaultSteamFolderName);
            Assert.Equal("MilkiDelivery.exe", full.ExecutableName);
            Assert.Equal("MilkiDelivery_Data", full.DataFolderName);
            Assert.Equal("MilkiDeliveryAccess-Full-", full.ReleaseAssetPrefix);
            Assert.False(full.IsModSupported);

            Assert.Throws<ArgumentOutOfRangeException>(() => EditionMetadata.Get(GameEdition.Unknown));
        }
    }
}
