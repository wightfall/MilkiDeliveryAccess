using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class WorldScannerTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        private static List<ScannerEntry> BuildSampleWorld()
        {
            return new List<ScannerEntry>
            {
                new ScannerEntry("shop_truck", "Yoyo's Truck", "Shop", ScannerCategory.ShopAndStations, worldX: 15f, distanceMeters: 30f, RelativeDirection.Right),
                new ScannerEntry("hay_1", "Hay Bale", "Resource", ScannerCategory.Resources, worldX: -12f, distanceMeters: 24f, RelativeDirection.Left),
                new ScannerEntry("npc_baba", "Baba", "Villager", ScannerCategory.NpcAndDelivery, worldX: -2f, distanceMeters: 4f, RelativeDirection.Left, hasQuest: true, hasDelivery: true),
                new ScannerEntry("signpost", "Crossroads Signpost", "Signpost", ScannerCategory.TravelAndExits, worldX: 22f, distanceMeters: 44f, RelativeDirection.Right),
                new ScannerEntry("berry_2", "Wild Berries", "Resource", ScannerCategory.Resources, worldX: 0.2f, distanceMeters: 0.4f, RelativeDirection.Here),
                new ScannerEntry("npc_pipo", "Pipo", "Villager", ScannerCategory.NpcAndDelivery, worldX: 8f, distanceMeters: 16f, RelativeDirection.Right, hasDelivery: true)
            };
        }

        [Fact]
        public void AllFiveCategories_ExistAndFilterCorrectly_WithLeftToRightSorting()
        {
            Assert.Equal(5, Enum.GetValues(typeof(ScannerCategory)).Length);
            Assert.Equal(new[]
            {
                ScannerCategory.All,
                ScannerCategory.NpcAndDelivery,
                ScannerCategory.Resources,
                ScannerCategory.ShopAndStations,
                ScannerCategory.TravelAndExits
            }, WorldScannerModel.AllCategories);

            var scanner = new WorldScannerModel();
            scanner.UpdateEntries(BuildSampleWorld(), sortLeftToRight: true);

            Assert.Equal(ScannerCategory.All, scanner.ActiveCategory);
            Assert.Equal(6, scanner.AllEntries.Count);
            Assert.Equal(6, scanner.FilteredEntries.Count);
            Assert.Equal(
                new[] { "hay_1", "npc_baba", "berry_2", "npc_pipo", "shop_truck", "signpost" },
                scanner.FilteredEntries.Select(e => e.Id).ToArray());
            Assert.Equal(0, scanner.CurrentIndex);
            Assert.Equal("hay_1", scanner.CurrentEntry!.Id);

            scanner.SetCategory(ScannerCategory.NpcAndDelivery);
            Assert.Equal(new[] { "npc_baba", "npc_pipo" }, scanner.FilteredEntries.Select(e => e.Id).ToArray());
            Assert.Equal("npc_baba", scanner.CurrentEntry!.Id);

            scanner.SetCategory(ScannerCategory.Resources);
            Assert.Equal(new[] { "hay_1", "berry_2" }, scanner.FilteredEntries.Select(e => e.Id).ToArray());

            scanner.SetCategory(ScannerCategory.ShopAndStations);
            Assert.Equal(new[] { "shop_truck" }, scanner.FilteredEntries.Select(e => e.Id).ToArray());

            scanner.SetCategory(ScannerCategory.TravelAndExits);
            Assert.Equal(new[] { "signpost" }, scanner.FilteredEntries.Select(e => e.Id).ToArray());

            // Invalid enum falls back cleanly to All
            scanner.SetCategory((ScannerCategory)99);
            Assert.Equal(ScannerCategory.All, scanner.ActiveCategory);
            Assert.Equal(6, scanner.FilteredEntries.Count);

            var badCtor = new WorldScannerModel((ScannerCategory)(-5));
            Assert.Equal(ScannerCategory.All, badCtor.ActiveCategory);
        }

        [Fact]
        public void UpdateEntries_PreservesSelectedIdAndSupportsUnsortedMode()
        {
            var loc = new LocalizationManager();
            var scanner = new WorldScannerModel();
            var items = BuildSampleWorld();
            scanner.UpdateEntries(items, sortLeftToRight: true);

            // Move selection to npc_pipo
            scanner.NextItem(loc); // npc_baba
            scanner.NextItem(loc); // berry_2
            scanner.NextItem(loc); // npc_pipo
            Assert.Equal("npc_pipo", scanner.CurrentEntry!.Id);

            // Refresh entries with updated distances/order; selection must stay on npc_pipo
            var updated = new[]
            {
                new ScannerEntry("hay_1", "Hay Bale", "Resource", ScannerCategory.Resources, -20f, 40f, RelativeDirection.Left),
                new ScannerEntry("npc_pipo", "Pipo", "Villager", ScannerCategory.NpcAndDelivery, 3f, 6f, RelativeDirection.Right)
            };
            scanner.UpdateEntries(updated, sortLeftToRight: true);
            Assert.Equal(1, scanner.CurrentIndex);
            Assert.Equal("npc_pipo", scanner.CurrentEntry!.Id);

            // Refresh without npc_pipo -> resets to index 0
            scanner.UpdateEntries(new[] { updated[0] }, sortLeftToRight: true);
            Assert.Equal(0, scanner.CurrentIndex);
            Assert.Equal("hay_1", scanner.CurrentEntry!.Id);

            // Unsorted mode preserves caller order
            var rawOrder = new[]
            {
                new ScannerEntry("z", "Z", "Type", ScannerCategory.Resources, 50f, 100f, RelativeDirection.Right),
                new ScannerEntry("a", "A", "Type", ScannerCategory.Resources, -50f, 100f, RelativeDirection.Left)
            };
            scanner.UpdateEntries(rawOrder, sortLeftToRight: false);
            Assert.Equal(new[] { "z", "a" }, scanner.FilteredEntries.Select(e => e.Id).ToArray());

            // Null entries clears cleanly
            scanner.UpdateEntries(null);
            Assert.Empty(scanner.AllEntries);
            Assert.Empty(scanner.FilteredEntries);
            Assert.Equal(-1, scanner.CurrentIndex);
            Assert.Null(scanner.CurrentEntry);
        }

        [Fact]
        public void CategoryAndItemStepping_WithWrapOnAndOff_SetsLastHitBoundaryAccurately()
        {
            var loc = new LocalizationManager();
            var scanner = new WorldScannerModel(ScannerCategory.All, wrapNavigation: true);
            scanner.UpdateEntries(BuildSampleWorld());

            // Wrap = true: NextCategory cycles all 5 and wraps back to All
            Assert.Equal(ScannerCategory.NpcAndDelivery, scanner.NextCategory(loc).Category);
            Assert.Equal(ScannerCategory.Resources, scanner.NextCategory(loc).Category);
            Assert.Equal(ScannerCategory.ShopAndStations, scanner.NextCategory(loc).Category);
            Assert.Equal(ScannerCategory.TravelAndExits, scanner.NextCategory(loc).Category);
            var wrappedCat = scanner.NextCategory(loc);
            Assert.Equal(ScannerCategory.All, wrappedCat.Category);
            Assert.True(wrappedCat.Moved);
            Assert.False(wrappedCat.HitBoundary);
            Assert.True(wrappedCat.Wrapped);
            Assert.True(scanner.LastWrapped);
            Assert.False(scanner.LastHitBoundary);

            // Wrap = true: PreviousCategory wraps from All -> TravelAndExits
            var wrappedPrevCat = scanner.PreviousCategory(loc);
            Assert.Equal(ScannerCategory.TravelAndExits, wrappedPrevCat.Category);
            Assert.True(wrappedPrevCat.Moved);
            Assert.False(wrappedPrevCat.HitBoundary);
            Assert.True(wrappedPrevCat.Wrapped);

            // Switch to NpcAndDelivery (2 items: npc_baba, npc_pipo)
            var setSame = scanner.SetCategory(ScannerCategory.NpcAndDelivery, loc);
            Assert.True(setSame.Moved);
            Assert.False(scanner.SetCategory(ScannerCategory.NpcAndDelivery, loc).Moved);

            // Wrap = true item navigation
            Assert.Equal("npc_baba", scanner.CurrentEntry!.Id);
            var prevWrap = scanner.PreviousItem(loc);
            Assert.True(prevWrap.Moved);
            Assert.False(prevWrap.HitBoundary);
            Assert.True(prevWrap.Wrapped);
            Assert.Equal("npc_pipo", prevWrap.Entry!.Id);

            var nextWrap = scanner.NextItem(loc);
            Assert.True(nextWrap.Moved);
            Assert.False(nextWrap.HitBoundary);
            Assert.True(nextWrap.Wrapped);
            Assert.Equal("npc_baba", nextWrap.Entry!.Id);

            // FirstItem / LastItem
            var firstAlready = scanner.FirstItem(loc);
            Assert.False(firstAlready.Moved);
            Assert.False(firstAlready.HitBoundary);

            var toLast = scanner.LastItem(loc);
            Assert.True(toLast.Moved);
            Assert.Equal("npc_pipo", toLast.Entry!.Id);
            Assert.False(scanner.LastItem(loc).Moved);

            var toFirst = scanner.FirstItem(loc);
            Assert.True(toFirst.Moved);
            Assert.Equal("npc_baba", toFirst.Entry!.Id);

            // Wrap = false: item boundaries
            scanner.WrapNavigation = false;
            var hitStart = scanner.PreviousItem(loc);
            Assert.False(hitStart.Moved);
            Assert.True(hitStart.HitBoundary);
            Assert.False(hitStart.Wrapped);
            Assert.False(scanner.LastWrapped);
            Assert.True(scanner.LastHitBoundary);
            Assert.Equal("npc_baba", scanner.CurrentEntry!.Id);

            var stepRight = scanner.NextItem(loc);
            Assert.True(stepRight.Moved);
            Assert.False(stepRight.HitBoundary);
            Assert.False(scanner.LastHitBoundary);
            Assert.Equal("npc_pipo", scanner.CurrentEntry!.Id);

            var hitEnd = scanner.NextItem(loc);
            Assert.False(hitEnd.Moved);
            Assert.True(hitEnd.HitBoundary);
            Assert.True(scanner.LastHitBoundary);
            Assert.Equal("npc_pipo", scanner.CurrentEntry!.Id);

            // Wrap = false: category boundaries
            scanner.SetCategory(ScannerCategory.All, loc);
            var hitCatStart = scanner.PreviousCategory(loc);
            Assert.False(hitCatStart.Moved);
            Assert.True(hitCatStart.HitBoundary);
            Assert.True(scanner.LastHitBoundary);
            Assert.Equal(ScannerCategory.All, scanner.ActiveCategory);

            scanner.SetCategory(ScannerCategory.TravelAndExits, loc);
            var hitCatEnd = scanner.NextCategory(loc);
            Assert.False(hitCatEnd.Moved);
            Assert.True(hitCatEnd.HitBoundary);
            Assert.True(scanner.LastHitBoundary);
            Assert.Equal(ScannerCategory.TravelAndExits, scanner.ActiveCategory);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void EmptyAreaAndEmptyCategory_ReturnLocalizedCleanMessagesWithBoundaryFlag(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            // 1. Completely empty area
            var emptyScanner = new WorldScannerModel();
            emptyScanner.UpdateEntries(Array.Empty<ScannerEntry>());

            string areaSummary = emptyScanner.FormatAreaSummary(loc);
            Assert.False(string.IsNullOrWhiteSpace(areaSummary));
            AssertCleanSpeech(areaSummary, lang, "empty area summary");

            string current = emptyScanner.FormatCurrentAnnouncement(loc);
            Assert.Equal(areaSummary, current);

            foreach (var result in new[]
            {
                emptyScanner.NextItem(loc),
                emptyScanner.PreviousItem(loc),
                emptyScanner.FirstItem(loc),
                emptyScanner.LastItem(loc)
            })
            {
                Assert.False(result.Moved);
                Assert.True(result.HitBoundary);
                Assert.True(emptyScanner.LastHitBoundary);
                Assert.Null(result.Entry);
                Assert.False(string.IsNullOrWhiteSpace(result.Announcement));
                AssertCleanSpeech(result.Announcement, lang, "empty item action");
            }

            // 2. Populated area, but active category has zero matching objects
            var partialScanner = new WorldScannerModel();
            partialScanner.UpdateEntries(new[]
            {
                new ScannerEntry("hay_1", "Hay", "Resource", ScannerCategory.Resources, 1f, 2f, RelativeDirection.Right)
            });

            var switchRes = partialScanner.SetCategory(ScannerCategory.ShopAndStations, loc);
            Assert.True(switchRes.Moved);
            Assert.Null(switchRes.Entry);
            Assert.Contains(WorldScannerModel.GetCategoryName(ScannerCategory.ShopAndStations, loc), switchRes.Announcement);
            AssertCleanSpeech(switchRes.Announcement, lang, "empty category switch");
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void AnnouncementsAndSummary_AllCategoriesDirectionsAndTags_HaveZeroDoubleOrStrayPeriods(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            var scanner = new WorldScannerModel();
            scanner.UpdateEntries(BuildSampleWorld());

            // Area summary in All highlights nearest object (berry_2 at 0.4m, NOT hay_1 which is leftmost)
            string summaryAll = scanner.FormatAreaSummary(loc);
            Assert.Contains("6", summaryAll);
            Assert.Contains("Wild Berries", summaryAll);
            AssertCleanSpeech(summaryAll, lang, "summary All");

            // Check every category header, summary, and item announcement
            foreach (ScannerCategory cat in WorldScannerModel.AllCategories)
            {
                string catName = WorldScannerModel.GetCategoryName(cat, loc);
                Assert.NotEqual(WorldScannerModel.GetCategoryNameKey(cat), catName);
                AssertCleanSpeech(catName, lang, $"catName {cat}");

                var catRes = scanner.SetCategory(cat, loc);
                Assert.Contains(catName, catRes.Announcement);
                AssertCleanSpeech(catRes.Announcement, lang, $"switch {cat}");

                string catSummary = scanner.FormatAreaSummary(loc);
                AssertCleanSpeech(catSummary, lang, $"summary {cat}");

                for (int i = 0; i < scanner.FilteredEntries.Count; i++)
                {
                    string itemAnn = scanner.FormatCurrentAnnouncement(loc, includePosition: true);
                    AssertCleanSpeech(itemAnn, lang, $"item {cat}[{i}]");
                    scanner.NextItem(loc);
                }
            }

            // Entry with quest + delivery tags, Here/Left/Right directions, negative distance clamp, name == type
            var tagged = new ScannerEntry("t1", "Baba.", "Villager.", ScannerCategory.NpcAndDelivery, 0f, -5f, RelativeDirection.Here, hasQuest: true, hasDelivery: true);
            Assert.Equal(0f, tagged.DistanceMeters);
            Assert.Equal(0, tagged.RoundedMeters);
            string taggedAnn = scanner.FormatEntryAnnouncement(tagged, loc, index: 0, total: 3, includePosition: true);
            Assert.Contains(loc.T("scanner.tag.delivery"), taggedAnn);
            Assert.Contains(loc.T("scanner.tag.quest"), taggedAnn);
            Assert.Contains(loc.T("mod.dir.here"), taggedAnn);
            AssertCleanSpeech(taggedAnn, lang, "tagged entry");

            // Name == TypeLabel avoids repeating the same word twice
            var sameNameType = new ScannerEntry("s1", "Signpost", "signpost", ScannerCategory.TravelAndExits, 5f, 10.6f, RelativeDirection.Right);
            Assert.Equal(11, sameNameType.RoundedMeters);
            string sameAnn = scanner.FormatEntryAnnouncement(sameNameType, loc, includePosition: false);
            Assert.Single(Regex.Matches(sameAnn, "Signpost", RegexOptions.IgnoreCase));
            Assert.Contains("11", sameAnn);
            AssertCleanSpeech(sameAnn, lang, "same name/type");

            // Type-only entry when name is blank
            var typeOnly = new ScannerEntry("s2", "", "Mailbox", ScannerCategory.ShopAndStations, -3f, 6f, RelativeDirection.Left);
            string typeOnlyAnn = scanner.FormatEntryAnnouncement(typeOnly, loc, includePosition: false);
            Assert.Contains("Mailbox", typeOnlyAnn);
            Assert.Contains("6", typeOnlyAnn);
            AssertCleanSpeech(typeOnlyAnn, lang, "type only");
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void SingleObjectAndAnnouncePositionsFalse_UseSingularAvoidDuplicateAndOmitTargetPositions(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            var scanner = new WorldScannerModel();
            scanner.UpdateEntries(new[]
            {
                new ScannerEntry("cow_milki", "Milki", "Cow", ScannerCategory.NpcAndDelivery, 2f, 4f, RelativeDirection.Right)
            });

            string summary = scanner.FormatAreaSummary(loc);
            string openAnn = scanner.FormatOpenAnnouncement(loc);
            var catSwitch = scanner.SetCategory(ScannerCategory.NpcAndDelivery, loc);

            AssertCleanSpeech(summary, lang, "single summary");
            AssertCleanSpeech(openAnn, lang, "single open");
            AssertCleanSpeech(catSwitch.Announcement, lang, "single catSwitch");

            // Never repeats the single object twice
            Assert.Single(Regex.Matches(summary, "Milki"));
            Assert.Single(Regex.Matches(openAnn, "Milki"));

            if (lang == "en")
            {
                Assert.Contains("1 object", summary);
                Assert.DoesNotContain("1 objects", summary);
                Assert.DoesNotContain("Nearest:", summary);
                Assert.Contains("1 object", openAnn);
                Assert.DoesNotContain("1 objects", openAnn);
                Assert.Contains("Target 1 of 1", openAnn);
                Assert.Contains("1 object", catSwitch.Announcement);
                Assert.DoesNotContain("1 objects", catSwitch.Announcement);
            }

            // AnnouncePositions = false omits Target X of Y everywhere
            scanner.AnnouncePositions = false;
            string posMarker = lang == "en" ? "Target " : "เป้าหมายที่ ";
            Assert.DoesNotContain(posMarker, scanner.FormatOpenAnnouncement(loc));
            Assert.DoesNotContain(posMarker, scanner.FormatCurrentAnnouncement(loc));
            Assert.DoesNotContain(posMarker, scanner.SetCategory(ScannerCategory.All, loc).Announcement);
            Assert.DoesNotContain(posMarker, scanner.NextItem(loc).Announcement);

            // Multi-object case where selected leftmost item IS also the nearest -> FormatOpenAnnouncement avoids repeating it twice
            scanner.AnnouncePositions = true;
            scanner.UpdateEntries(new[]
            {
                new ScannerEntry("near_left", "Baba", "Villager", ScannerCategory.NpcAndDelivery, -1f, 2f, RelativeDirection.Left),
                new ScannerEntry("far_right", "Pipo", "Villager", ScannerCategory.NpcAndDelivery, 20f, 40f, RelativeDirection.Right)
            });
            string openNearestIsSelected = scanner.FormatOpenAnnouncement(loc);
            AssertCleanSpeech(openNearestIsSelected, lang, "nearest == selected");
            Assert.Single(Regex.Matches(openNearestIsSelected, "Baba"));
            if (lang == "en")
            {
                Assert.Contains("2 objects", openNearestIsSelected);
                Assert.Contains("Target 1 of 2", openNearestIsSelected);
            }
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void FormatEntryAnnouncement_DoesNotDuplicateDeliveryOrQuestTagAlreadyInName(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            string delivTag = loc.T("scanner.tag.delivery");
            string questTag = loc.T("scanner.tag.quest");
            var scanner = new WorldScannerModel();
            var entry = new ScannerEntry(
                "grandma",
                $"Grandma Yuma ({delivTag}, {questTag})",
                loc.T("scanner.cat.NpcAndDelivery"),
                ScannerCategory.NpcAndDelivery,
                worldX: 4f,
                distanceMeters: 8f,
                RelativeDirection.Right,
                hasQuest: true,
                hasDelivery: true);

            string formatted = scanner.FormatEntryAnnouncement(entry, loc, index: 0, total: 1);
            AssertCleanSpeech(formatted, lang, "dedupe tags");
            Assert.Single(Regex.Matches(formatted, Regex.Escape(delivTag), RegexOptions.IgnoreCase));
            Assert.Single(Regex.Matches(formatted, Regex.Escape(questTag), RegexOptions.IgnoreCase));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void FormatEntryAnnouncement_DeduplicatesQuestReadyAndObjectiveTags(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            string questTag = loc.T("scanner.tag.quest");
            string readyCue = loc.T("mod.visual.quest_complete_ready");
            string objCue = loc.T("mod.visual.quest_objective");
            var scanner = new WorldScannerModel();

            var readyEntry = new ScannerEntry(
                "yoyo",
                $"Yoyo ({readyCue})",
                loc.T("scanner.cat.NpcAndDelivery"),
                ScannerCategory.NpcAndDelivery,
                worldX: 2f,
                distanceMeters: 4f,
                RelativeDirection.Right,
                hasQuest: true);
            string formattedReady = scanner.FormatEntryAnnouncement(readyEntry, loc, index: 0, total: 1);
            AssertCleanSpeech(formattedReady, lang, "dedupe ready quest cue");
            Assert.Contains(readyCue, formattedReady);
            Assert.DoesNotContain(questTag, formattedReady);

            var objEntry = new ScannerEntry(
                "machine",
                $"Vending Machine ({objCue})",
                loc.T("scanner.cat.ShopAndStations"),
                ScannerCategory.ShopAndStations,
                worldX: 5f,
                distanceMeters: 10f,
                RelativeDirection.Right,
                hasQuest: true);
            string formattedObj = scanner.FormatEntryAnnouncement(objEntry, loc, index: 0, total: 1);
            AssertCleanSpeech(formattedObj, lang, "dedupe objective quest cue");
            Assert.Contains(objCue, formattedObj);
            Assert.DoesNotContain(questTag, formattedObj);
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.False(AccidentalDoublePeriodRegex.IsMatch(text), $"Double period in {lang} ({context}): '{text}'");
            Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(text), $"Redundant period after punctuation in {lang} ({context}): '{text}'");
            if (lang == "th")
            {
                Assert.False(StrayThaiPeriodRegex.IsMatch(text), $"Stray ASCII period in TH ({context}): '{text}'");
            }
        }
    }
}
