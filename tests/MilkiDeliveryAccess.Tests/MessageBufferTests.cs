using System;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class MessageBufferTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Fact]
        public void AllSixCategories_Exist_AndInvalidCapacityThrows()
        {
            Assert.Equal(6, Enum.GetValues(typeof(BufferCategory)).Length);
            Assert.Equal(
                new[]
                {
                    BufferCategory.All,
                    BufferCategory.Dialogue,
                    BufferCategory.Quests,
                    BufferCategory.Deliveries,
                    BufferCategory.Travel,
                    BufferCategory.TimeAndStatus
                },
                MessageBufferModel.AllCategories);

            Assert.Throws<ArgumentOutOfRangeException>(() => new MessageBufferModel(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MessageBufferModel(-10));
        }

        [Fact]
        public void Add_LogsToAllAndCategory_IgnoresWhitespace_AndDeduplicatesConsecutivePerBucket()
        {
            var buf = new MessageBufferModel();
            var ts = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

            Assert.False(buf.Add(BufferCategory.Dialogue, null));
            Assert.False(buf.Add(BufferCategory.Dialogue, ""));
            Assert.False(buf.Add(BufferCategory.Dialogue, "   \r\n\t "));

            Assert.True(buf.Add(BufferCategory.Dialogue, "  Baba: Hello Neha!  ", ts));
            Assert.Equal(1, buf.GetCount(BufferCategory.Dialogue));
            Assert.Equal(1, buf.GetCount(BufferCategory.All));
            Assert.Equal("Baba: Hello Neha!", buf.GetEntries(BufferCategory.Dialogue)[0].Text);
            Assert.Equal(ts, buf.GetEntries(BufferCategory.Dialogue)[0].TimestampUtc);

            // Immediate consecutive duplicate in same category is skipped
            Assert.False(buf.Add(BufferCategory.Dialogue, "Baba: Hello Neha!"));
            Assert.Equal(1, buf.GetCount(BufferCategory.Dialogue));
            Assert.Equal(1, buf.GetCount(BufferCategory.All));

            // Different category adds cleanly
            Assert.True(buf.Add(BufferCategory.Quests, "New quest: Deliver milk."));
            Assert.Equal(2, buf.GetCount(BufferCategory.All));
            Assert.Equal(1, buf.GetCount(BufferCategory.Quests));

            // Still consecutive inside Dialogue bucket -> skipped
            Assert.False(buf.Add(BufferCategory.Dialogue, "Baba: Hello Neha!"));
            // Different text in Dialogue breaks consecutive run
            Assert.True(buf.Add(BufferCategory.Dialogue, "Baba: Thank you!"));
            Assert.True(buf.Add(BufferCategory.Dialogue, "Baba: Hello Neha!"));
            Assert.Equal(3, buf.GetCount(BufferCategory.Dialogue));
            Assert.Equal(4, buf.GetCount(BufferCategory.All));

            // Adding directly to BufferCategory.All adds only to All
            Assert.True(buf.Add(BufferCategory.All, "General gameplay note."));
            Assert.Equal(5, buf.GetCount(BufferCategory.All));
            Assert.Equal(0, buf.GetCount(BufferCategory.Travel));

            // Invalid enum maps safely to All
            Assert.True(buf.Add((BufferCategory)999, "Fallback note."));
            Assert.Equal(6, buf.GetCount(BufferCategory.All));
        }

        [Fact]
        public void CapacityEviction_PreservesActiveReviewCursor_AndIndependentPerCategoryCursors()
        {
            var loc = new LocalizationManager();
            var buf = new MessageBufferModel(capacityPerCategory: 3, wrapNavigation: true);

            buf.Add(BufferCategory.Dialogue, "D1");
            buf.Add(BufferCategory.Quests, "Q1");
            buf.Add(BufferCategory.Travel, "T1");
            // Cursor snapped to newest (index 2 = "T1") while un-moved
            Assert.Equal(2, buf.CurrentIndex);
            Assert.Equal("T1", buf.CurrentEntry!.Text);

            // Step back onto "Q1" (index 1)
            var back = buf.PreviousMessage(loc);
            Assert.True(back.Moved);
            Assert.Equal(1, buf.CurrentIndex);
            Assert.Equal("Q1", buf.CurrentEntry!.Text);

            // New arrival overflows capacity 3 (evicts "D1"): cursor shifts 1 -> 0 so it stays pinned on "Q1"!
            buf.Add(BufferCategory.Deliveries, "V1");
            Assert.Equal(3, buf.GetCount(BufferCategory.All));
            Assert.Equal(0, buf.CurrentIndex);
            Assert.Equal("Q1", buf.CurrentEntry!.Text);

            // Another arrival evicts "Q1" itself: cursor clamps safely to 0 ("T1")
            buf.Add(BufferCategory.TimeAndStatus, "S1");
            Assert.Equal(3, buf.GetCount(BufferCategory.All));
            Assert.Equal(0, buf.CurrentIndex);
            Assert.Equal("T1", buf.CurrentEntry!.Text);

            // Independent cursor per category
            buf.Add(BufferCategory.Dialogue, "D2");
            buf.Add(BufferCategory.Dialogue, "D3");
            buf.SetCategory(BufferCategory.Dialogue);
            Assert.Equal(2, buf.CurrentIndex); // "D3"
            buf.PreviousMessage(loc);
            Assert.Equal(1, buf.CurrentIndex); // "D2"

            buf.SetCategory(BufferCategory.All);
            Assert.Equal(0, buf.CurrentIndex); // still preserved in All
            buf.SetCategory(BufferCategory.Dialogue);
            Assert.Equal(1, buf.CurrentIndex); // still "D2" in Dialogue
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void NavigationWrapBoundaryPositionsSingularPluralAndClear_WorkCleanlyInEnAndTh(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            var buf = new MessageBufferModel(capacityPerCategory: 20, wrapNavigation: true, announcePositions: true);

            // Empty buffer behavior across message & category navigation
            foreach (var r in new[]
            {
                buf.PreviousMessage(loc),
                buf.NextMessage(loc),
                buf.FirstMessage(loc),
                buf.LastMessage(loc)
            })
            {
                Assert.True(r.IsEmpty);
                Assert.False(r.Moved);
                Assert.True(r.HitBoundary);
                Assert.False(r.Wrapped);
                Assert.False(string.IsNullOrWhiteSpace(r.Announcement));
                AssertCleanSpeech(r.Announcement, lang, "empty message nav");
            }

            string emptyCat = buf.FormatCategoryAnnouncement(loc);
            AssertCleanSpeech(emptyCat, lang, "empty cat");
            if (lang == "en")
            {
                Assert.Contains("empty", emptyCat, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("category 1 of 6", emptyCat, StringComparison.Ordinal);
            }

            // Populate All (3 messages) + TimeAndStatus (1 message)
            buf.Add(BufferCategory.Dialogue, "Hello there.", langCode: lang);
            buf.Add(BufferCategory.Quests, "Visit the shop.", langCode: lang);
            buf.Add(BufferCategory.TimeAndStatus, "Morning started.", langCode: lang);

            // Singular vs plural category counts + FirstCategory / LastCategory / Wrap
            var lastCat = buf.LastCategory(loc);
            Assert.True(lastCat.Moved);
            Assert.False(lastCat.HitBoundary);
            Assert.False(lastCat.Wrapped);
            Assert.False(lastCat.IsEmpty);
            Assert.Equal(BufferCategory.TimeAndStatus, lastCat.Category);
            AssertCleanSpeech(lastCat.Announcement, lang, "lastCat");
            if (lang == "en")
            {
                Assert.Contains("1 message", lastCat.Announcement, StringComparison.Ordinal);
                Assert.DoesNotContain("1 messages", lastCat.Announcement, StringComparison.Ordinal);
                Assert.Contains("category 6 of 6", lastCat.Announcement, StringComparison.Ordinal);
            }

            // Already at last category -> HitBoundary = true, Moved = false
            var lastAgain = buf.LastCategory(loc);
            Assert.False(lastAgain.Moved);
            Assert.True(lastAgain.HitBoundary);
            Assert.False(lastAgain.Wrapped);

            // Wrap NextCategory: TimeAndStatus -> All
            var wrappedCat = buf.NextCategory(loc);
            Assert.True(wrappedCat.Moved);
            Assert.True(wrappedCat.Wrapped);
            Assert.False(wrappedCat.HitBoundary);
            Assert.True(buf.LastWrapped);
            Assert.Equal(BufferCategory.All, wrappedCat.Category);
            AssertCleanSpeech(wrappedCat.Announcement, lang, "wrappedCat");
            if (lang == "en")
            {
                Assert.Contains("3 messages", wrappedCat.Announcement, StringComparison.Ordinal);
                Assert.Contains("category 1 of 6", wrappedCat.Announcement, StringComparison.Ordinal);
            }

            // Wrap PreviousCategory: All -> TimeAndStatus, then FirstCategory -> All
            var wrappedPrevCat = buf.PreviousCategory(loc);
            Assert.True(wrappedPrevCat.Wrapped);
            Assert.Equal(BufferCategory.TimeAndStatus, wrappedPrevCat.Category);
            var firstCat = buf.FirstCategory(loc);
            Assert.True(firstCat.Moved);
            Assert.False(firstCat.Wrapped);
            Assert.Equal(BufferCategory.All, firstCat.Category);

            // Message First / Last / Wrap
            var firstMsg = buf.FirstMessage(loc);
            Assert.True(firstMsg.Moved);
            Assert.Equal(0, buf.CurrentIndex);
            AssertCleanSpeech(firstMsg.Announcement, lang, "firstMsg");
            var firstAgain = buf.FirstMessage(loc);
            Assert.False(firstAgain.Moved);
            Assert.True(firstAgain.HitBoundary);

            var wrapPrevMsg = buf.PreviousMessage(loc);
            Assert.True(wrapPrevMsg.Moved);
            Assert.True(wrapPrevMsg.Wrapped);
            Assert.False(wrapPrevMsg.HitBoundary);
            Assert.Equal(2, buf.CurrentIndex);
            AssertCleanSpeech(wrapPrevMsg.Announcement, lang, "wrapPrevMsg");

            var wrapNextMsg = buf.NextMessage(loc);
            Assert.True(wrapNextMsg.Moved);
            Assert.True(wrapNextMsg.Wrapped);
            Assert.Equal(0, buf.CurrentIndex);

            var lastMsg = buf.LastMessage(loc);
            Assert.True(lastMsg.Moved);
            Assert.Equal(2, buf.CurrentIndex);

            // WrapNavigation = false -> HitBoundary instead of Wrapped
            buf.WrapNavigation = false;
            var clampMsg = buf.NextMessage(loc);
            Assert.False(clampMsg.Moved);
            Assert.True(clampMsg.HitBoundary);
            Assert.False(clampMsg.Wrapped);
            Assert.False(buf.LastWrapped);

            var clampCat = buf.PreviousCategory(loc);
            Assert.False(clampCat.Moved);
            Assert.True(clampCat.HitBoundary);
            Assert.False(clampCat.Wrapped);

            // AnnouncePositions = false omits positions everywhere
            buf.AnnouncePositions = false;
            string msgNoPos = buf.FormatCurrentMessageAnnouncement(loc);
            string catNoPos = buf.FormatCategoryAnnouncement(loc);
            AssertCleanSpeech(msgNoPos, lang, "msgNoPos");
            AssertCleanSpeech(catNoPos, lang, "catNoPos");
            Assert.DoesNotContain(lang == "en" ? "Message " : "ข้อความที่ ", msgNoPos, StringComparison.Ordinal);
            Assert.DoesNotContain(lang == "en" ? "category " : "หมวดหมู่ ", catNoPos, StringComparison.Ordinal);

            // Single-message category does not report Wrapped=true on step
            buf.WrapNavigation = true;
            buf.SetCategory(BufferCategory.TimeAndStatus);
            var singleStep = buf.NextMessage(loc);
            Assert.False(singleStep.Moved);
            Assert.False(singleStep.Wrapped);
            Assert.False(singleStep.HitBoundary);

            // Clear resets all buckets & cursors
            buf.Clear(resetActiveCategory: true);
            Assert.Equal(BufferCategory.All, buf.ActiveCategory);
            Assert.Equal(0, buf.CurrentCount);
            Assert.Equal(-1, buf.CurrentIndex);
            Assert.Null(buf.CurrentEntry);
            foreach (var cat in MessageBufferModel.AllCategories)
            {
                Assert.Equal(0, buf.GetCount(cat));
                Assert.Equal(-1, buf.GetCursor(cat));
            }
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.DoesNotMatch(AccidentalDoublePeriodRegex, text);
            Assert.DoesNotMatch(RedundantPeriodAfterPunctRegex, text);
            if (lang == "th")
            {
                Assert.DoesNotMatch(StrayThaiPeriodRegex, text);
            }
            Assert.False(string.IsNullOrWhiteSpace(context));
        }
    }
}
