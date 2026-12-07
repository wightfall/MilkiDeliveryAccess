using System;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class VolumePresetFormatterTests
    {
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Theory]
        [InlineData(0, 3, VolumePresetLevel.Muted, 0, "Muted", "ปิดเสียง")]
        [InlineData(1, 3, VolumePresetLevel.Low, 33, "Low", "เบา")]
        [InlineData(2, 3, VolumePresetLevel.Normal, 67, "Normal", "ปกติ")]
        [InlineData(3, 3, VolumePresetLevel.Loud, 100, "Loud", "ดังมาก")]
        public void ThreeStepSettingBars_MatchVerifiedGameDbPresets_InEnAndTh(
            int current,
            int max,
            VolumePresetLevel expectedLevel,
            int expectedPercent,
            string expectedEn,
            string expectedTh)
        {
            Assert.Equal(expectedLevel, VolumePresetFormatter.GetPresetLevel(current, max));
            Assert.Equal(expectedPercent, VolumePresetFormatter.ToPercent(current, max));

            var loc = new LocalizationManager();
            loc.SetLanguage("en");
            Assert.Equal(expectedEn, VolumePresetFormatter.GetPresetName(current, max, loc));
            Assert.Equal($"{expectedEn}, {expectedPercent}%, {current} of {max}",
                VolumePresetFormatter.Format(current, max, loc, announcePosition: true, includePercent: true));
            Assert.Equal($"{expectedEn}, {expectedPercent}%",
                VolumePresetFormatter.Format(current, max, loc, announcePosition: false, includePercent: true));
            Assert.Equal($"{expectedEn}, {current} of {max}",
                VolumePresetFormatter.Format(current, max, loc, announcePosition: true, includePercent: false));
            Assert.Equal(expectedEn,
                VolumePresetFormatter.Format(current, max, loc, announcePosition: false, includePercent: false));

            loc.SetLanguage("th");
            string thFull = VolumePresetFormatter.Format(current, max, loc, announcePosition: true, includePercent: true);
            string thStepOnly = VolumePresetFormatter.Format(current, max, loc, announcePosition: true, includePercent: false);
            string thNameOnly = VolumePresetFormatter.Format(current, max, loc, announcePosition: false, includePercent: false);
            Assert.Equal(expectedTh, thNameOnly);
            Assert.Contains(expectedTh, thFull, StringComparison.Ordinal);
            Assert.Contains($"{expectedPercent}%", thFull, StringComparison.Ordinal);
            Assert.DoesNotContain("%", thStepOnly, StringComparison.Ordinal);
            Assert.DoesNotMatch(StrayThaiPeriodRegex, thFull);
            Assert.DoesNotMatch(StrayThaiPeriodRegex, thStepOnly);
        }

        [Theory]
        [InlineData(-5, 3, VolumePresetLevel.Muted, 0)]
        [InlineData(99, 3, VolumePresetLevel.Loud, 100)]
        [InlineData(0, 0, VolumePresetLevel.Muted, 0)]
        [InlineData(1, -2, VolumePresetLevel.Muted, 0)]
        [InlineData(1, 1, VolumePresetLevel.Maximum, 100)]
        [InlineData(1, 2, VolumePresetLevel.Normal, 50)]
        [InlineData(2, 2, VolumePresetLevel.Maximum, 100)]
        [InlineData(1, 4, VolumePresetLevel.Low, 25)]
        [InlineData(2, 4, VolumePresetLevel.Normal, 50)]
        [InlineData(3, 4, VolumePresetLevel.High, 75)]
        [InlineData(4, 4, VolumePresetLevel.Maximum, 100)]
        [InlineData(1, 5, VolumePresetLevel.VeryLow, 20)]
        [InlineData(4, 5, VolumePresetLevel.Loud, 80)]
        [InlineData(5, 5, VolumePresetLevel.Maximum, 100)]
        [InlineData(1, 6, VolumePresetLevel.VeryLow, 17)]
        [InlineData(4, 6, VolumePresetLevel.High, 67)]
        [InlineData(6, 6, VolumePresetLevel.Maximum, 100)]
        [InlineData(0, 10, VolumePresetLevel.Muted, 0)]
        [InlineData(2, 10, VolumePresetLevel.VeryLow, 20)]
        [InlineData(4, 10, VolumePresetLevel.Low, 40)]
        [InlineData(5, 10, VolumePresetLevel.Normal, 50)]
        [InlineData(7, 10, VolumePresetLevel.High, 70)]
        [InlineData(9, 10, VolumePresetLevel.Loud, 90)]
        [InlineData(10, 10, VolumePresetLevel.Maximum, 100)]
        public void OtherMaxValuesAndOutOfRangeInputs_ClampAndMapCleanly(
            int current,
            int max,
            VolumePresetLevel expectedLevel,
            int expectedPercent)
        {
            Assert.Equal(expectedLevel, VolumePresetFormatter.GetPresetLevel(current, max));
            Assert.Equal(expectedPercent, VolumePresetFormatter.ToPercent(current, max));
        }

        [Fact]
        public void Format_WithZeroMax_OmitsStepEvenWhenAnnouncePositionIsTrue()
        {
            var loc = new LocalizationManager();
            Assert.Equal("Muted, 0%", VolumePresetFormatter.Format(0, 0, loc, announcePosition: true, includePercent: true));
            Assert.Equal("Muted", VolumePresetFormatter.Format(0, 0, loc, announcePosition: true, includePercent: false));
            Assert.Throws<ArgumentNullException>(() => VolumePresetFormatter.Format(1, 3, null!));
        }
    }
}
