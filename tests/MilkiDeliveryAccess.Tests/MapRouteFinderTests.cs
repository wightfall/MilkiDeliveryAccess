using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Navigation;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class MapRouteFinderTests
    {
        private static readonly List<KeyValuePair<int, int>> Roads = new List<KeyValuePair<int, int>>
        {
            new KeyValuePair<int, int>(1, 2),
            new KeyValuePair<int, int>(3, 2),
            new KeyValuePair<int, int>(3, 4),
            new KeyValuePair<int, int>(1, 5),
            new KeyValuePair<int, int>(5, 4),
            new KeyValuePair<int, int>(8, 9),
        };

        [Fact]
        public void FindRoute_TakesTheFewestTripsAndUsesRoadsBothWays()
        {
            Assert.Equal(new[] { 5, 4 }, MapRouteFinder.FindRoute(1, 4, Roads));
            Assert.Equal(new[] { 5, 1 }, MapRouteFinder.FindRoute(4, 1, Roads));
            Assert.Equal(new[] { 2, 3 }, MapRouteFinder.FindRoute(1, 3, Roads));
        }

        [Fact]
        public void FindRoute_IsEmptyWhenThereIsNoWayOrNoTrip()
        {
            Assert.Empty(MapRouteFinder.FindRoute(1, 9, Roads));
            Assert.Empty(MapRouteFinder.FindRoute(1, 1, Roads));
        }

        [Theory]
        [InlineData(0, 10, "n")]
        [InlineData(10, 10, "ne")]
        [InlineData(10, 1, "e")]
        [InlineData(10, -10, "se")]
        [InlineData(1, -10, "s")]
        [InlineData(-10, -10, "sw")]
        [InlineData(-10, 0, "w")]
        [InlineData(-10, -1, "w")]
        [InlineData(-10, 10, "nw")]
        [InlineData(0, 0, null)]
        public void CompassPoint_UsesEightDirections(float dx, float dy, string? expected)
        {
            Assert.Equal(expected, MapRouteFinder.CompassPoint(dx, dy));
        }
    }
}
