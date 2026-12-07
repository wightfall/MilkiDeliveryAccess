using System;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Diagnostics;
using MilkiDeliveryAccess.Core.Localization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class PatchHealthReportTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Fact]
        public void EmptyAndHealthyReports_ReturnHealthySummaryAndEmptyWarnings()
        {
            var loc = new LocalizationManager();
            var report = new PatchHealthReport();

            Assert.Equal(0, report.TotalCount);
            Assert.Equal(0, report.SucceededCount);
            Assert.Equal(0, report.FailedCount);
            Assert.True(report.IsFullyHealthy);
            Assert.Empty(report.AllHooks);
            Assert.Empty(report.FailedHooks);
            Assert.Contains("0 hooks", report.FormatSummary(), StringComparison.Ordinal);
            Assert.Equal(string.Empty, report.FormatFailedDetails());
            Assert.Equal(string.Empty, report.FormatWarningAnnouncement(loc));

            report.RecordSuccess("UI", "MenuPatch", "MenuManager.Open");
            report.RecordSuccess("Quests", "RewardPatch", "QuestsManager.GiveReward");

            Assert.Equal(2, report.TotalCount);
            Assert.Equal(2, report.SucceededCount);
            Assert.Equal(0, report.FailedCount);
            Assert.True(report.IsFullyHealthy);
            Assert.Equal(2, report.AllHooks.Count);
            Assert.Empty(report.FailedHooks);
            Assert.Null(report.AllHooks[0].ErrorMessage);
            Assert.Contains("[OK]", report.AllHooks[0].ToString(), StringComparison.Ordinal);
            Assert.Contains("2/2", report.FormatSummary(), StringComparison.Ordinal);
            Assert.Contains("healthy", report.FormatSummary(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(string.Empty, report.FormatFailedDetails());

            foreach (string lang in new[] { "en", "th" })
            {
                Assert.True(loc.SetLanguage(lang));
                Assert.Equal(string.Empty, report.FormatWarningAnnouncement(loc));
            }
        }

        [Fact]
        public void PartialFailureReport_FormatsSummaryDetailsAndCleanBilingualWarnings()
        {
            var report = new PatchHealthReport();
            report.RecordSuccess("UI", "FocusPatch", "EventSystem.SetSelectedGameObject");
            report.RecordFailure("Quests", "GiveRewardPatch", "QuestsManager.GiveReward", "  Method not found  ");
            report.RecordFailure("FX", "MoneyFxPatch", "", null);
            report.RecordSuccess("World", "TravelPatch", "TravelManager.StartTrip");

            Assert.Equal(4, report.TotalCount);
            Assert.Equal(2, report.SucceededCount);
            Assert.Equal(2, report.FailedCount);
            Assert.False(report.IsFullyHealthy);
            Assert.Equal(4, report.AllHooks.Count);
            Assert.Equal(2, report.FailedHooks.Count);

            var fail1 = report.FailedHooks[0];
            Assert.Equal("Quests", fail1.GroupName);
            Assert.Equal("GiveRewardPatch", fail1.PatchName);
            Assert.Equal("QuestsManager.GiveReward", fail1.TargetDescription);
            Assert.False(fail1.Succeeded);
            Assert.Equal("Method not found", fail1.ErrorMessage);
            Assert.Contains("[FAIL]", fail1.ToString(), StringComparison.Ordinal);

            var fail2 = report.FailedHooks[1];
            Assert.Null(fail2.ErrorMessage);
            Assert.Contains("Unknown error", fail2.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("()", fail2.ToString(), StringComparison.Ordinal);

            string summary = report.FormatSummary();
            Assert.Contains("2/4", summary, StringComparison.Ordinal);
            Assert.Contains("2 failed", summary, StringComparison.Ordinal);

            string details = report.FormatFailedDetails();
            string[] lines = details.Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.Contains("[Quests] GiveRewardPatch (QuestsManager.GiveReward): Method not found", lines[0], StringComparison.Ordinal);
            Assert.Contains("[FX] MoneyFxPatch: Unknown error", lines[1], StringComparison.Ordinal);
            Assert.DoesNotContain("FocusPatch", details, StringComparison.Ordinal);

            var loc = new LocalizationManager();
            Assert.Throws<ArgumentNullException>(() => report.FormatWarningAnnouncement(null!));

            foreach (string lang in new[] { "en", "th" })
            {
                Assert.True(loc.SetLanguage(lang));
                string warning = report.FormatWarningAnnouncement(loc);
                Assert.False(string.IsNullOrWhiteSpace(warning));
                Assert.Contains("2", warning, StringComparison.Ordinal);
                Assert.Contains("4", warning, StringComparison.Ordinal);
                Assert.Contains("LogOutput.log", warning, StringComparison.Ordinal);
                Assert.False(AccidentalDoublePeriodRegex.IsMatch(warning), $"Double period in {lang}: '{warning}'");
                Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(warning), $"Redundant period in {lang}: '{warning}'");
                if (lang == "th")
                {
                    Assert.False(StrayThaiPeriodRegex.IsMatch(warning), $"Stray ASCII period in TH: '{warning}'");
                }
            }
        }
    }
}
