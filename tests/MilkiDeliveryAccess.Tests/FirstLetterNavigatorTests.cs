using System;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class FirstLetterNavigatorTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Fact]
        public void SingleLetterCycling_EnglishAndDigits_WrapsAndRespectsBoundary()
        {
            string[] labels = { "Play", "Save", "Settings", "Sound", "Credits", "100m Milestone", "25m Milestone" };
            var nav = new FirstLetterNavigator();

            // From index 0 ("Play"), 's' cycles Save (1) -> Settings (2) -> Sound (3) -> wraps to Save (1)
            var r1 = nav.HandleCharacter(labels, 0, 's', wrap: true, timestampMs: 100);
            Assert.True(r1.Matched);
            Assert.Equal(1, r1.Index);
            Assert.False(r1.Wrapped);
            Assert.False(r1.HitBoundary);
            Assert.Equal("s", r1.Query);

            // Repeat same letter within BufferTimeoutMs (case-insensitive 'S') -> cycles to next!
            var r2 = nav.HandleCharacter(labels, r1.Index, 'S', wrap: true, timestampMs: 250);
            Assert.True(r2.Matched);
            Assert.Equal(2, r2.Index);
            Assert.False(r2.Wrapped);
            Assert.Equal("s", r2.Query);

            var r3 = nav.HandleCharacter(labels, r2.Index, 's', wrap: true, timestampMs: 400);
            Assert.True(r3.Matched);
            Assert.Equal(3, r3.Index);
            Assert.False(r3.Wrapped);

            // Next 's' wraps back to Save (1)
            var r4 = nav.HandleCharacter(labels, r3.Index, 's', wrap: true, timestampMs: 550);
            Assert.True(r4.Matched);
            Assert.Equal(1, r4.Index);
            Assert.True(r4.Wrapped);
            Assert.False(r4.HitBoundary);

            // With wrap = false at last 's' (index 3), earlier 's' exists -> stays put with HitBoundary = true
            var clamped = nav.HandleCharacter(labels, 3, 's', wrap: false, timestampMs: 700);
            Assert.False(clamped.Matched);
            Assert.Equal(3, clamped.Index);
            Assert.False(clamped.Wrapped);
            Assert.True(clamped.HitBoundary);
            Assert.Equal("s", clamped.Query);

            // Digit jump after timeout (> 550ms)
            var d1 = nav.HandleCharacter(labels, 0, '2', wrap: true, timestampMs: 2000);
            Assert.True(d1.Matched);
            Assert.Equal(6, d1.Index);
            Assert.Equal("2", d1.Query);

            var d2 = nav.HandleCharacter(labels, 6, '1', wrap: true, timestampMs: 3000);
            Assert.True(d2.Matched);
            Assert.Equal(5, d2.Index);
            Assert.True(d2.Wrapped);
        }

        [Fact]
        public void MultiCharPrefixTypeAhead_WithinTimeoutMatchesAndResetsAfterTimeoutOrExplicitReset()
        {
            string[] labels = { "Play", "Continue", "Credits", "Settings", "Sound" };
            var nav = new FirstLetterNavigator(bufferTimeoutMs: 550);
            Assert.Equal(550, nav.BufferTimeoutMs);

            // Type 'c' -> jumps to Continue (1)
            var r1 = nav.HandleCharacter(labels, 0, 'c', wrap: true, timestampMs: 1000);
            Assert.True(r1.Matched);
            Assert.Equal(1, r1.Index);
            Assert.Equal("c", r1.Query);

            // Type 'r' within 550ms -> buffer becomes "cr", jumps to Credits (2)
            var r2 = nav.HandleCharacter(labels, r1.Index, 'r', wrap: true, timestampMs: 1300);
            Assert.True(r2.Matched);
            Assert.Equal(2, r2.Index);
            Assert.False(r2.Wrapped);
            Assert.Equal("cr", r2.Query);
            Assert.Equal("cr", nav.CurrentBuffer);
            Assert.True(nav.HasActiveBuffer);

            // Type 'e' within 550ms -> stays on Credits (2) because cycleFromNext = false
            var r3 = nav.HandleCharacter(labels, r2.Index, 'e', wrap: true, timestampMs: 1550);
            Assert.True(r3.Matched);
            Assert.Equal(2, r3.Index);
            Assert.Equal("cre", r3.Query);

            // Wait > 550ms -> buffer resets and starts fresh with 's' -> 'e' -> 't' -> 't' (repeated non-first char!)
            var s1 = nav.HandleCharacter(labels, 2, 's', wrap: true, timestampMs: 2200);
            Assert.Equal(3, s1.Index);
            Assert.Equal("s", s1.Query);
            var s2 = nav.HandleCharacter(labels, s1.Index, 'e', wrap: true, timestampMs: 2400);
            var s3 = nav.HandleCharacter(labels, s2.Index, 't', wrap: true, timestampMs: 2600);
            var s4 = nav.HandleCharacter(labels, s3.Index, 't', wrap: true, timestampMs: 2800);
            Assert.True(s4.Matched);
            Assert.Equal(3, s4.Index);
            Assert.Equal("sett", s4.Query);

            // Explicit Reset() clears stale buffer even within 550ms
            nav.Reset();
            Assert.False(nav.HasActiveBuffer);
            Assert.Equal(string.Empty, nav.CurrentBuffer);

            var afterReset = nav.HandleCharacter(labels, 3, 'p', wrap: true, timestampMs: 2850);
            Assert.True(afterReset.Matched);
            Assert.Equal(0, afterReset.Index);
            Assert.True(afterReset.Wrapped);
            Assert.Equal("p", afterReset.Query);
        }

        [Fact]
        public void ThaiCharacters_ConsonantsLeadingVowelsCombiningMarksAndDigits_WorkInNaturalKeyboardOrder()
        {
            string[] labels =
            {
                "เล่นเกม",
                "ตั้งค่า",
                "ต่างหู",
                "กระเป๋าเก็บของ",
                "เครดิตผู้พัฒนา",
                "เควสต์",
                "แผนที่ชนบท",
                "โหมดเสียงอ่านกระชับ",
                "๑ ขวด"
            };

            var nav = new FirstLetterNavigator();

            // Single Thai consonants
            var m1 = nav.HandleCharacter(labels, 0, 'ก', wrap: true, timestampMs: 100);
            Assert.True(m1.Matched);
            Assert.Equal(3, m1.Index);

            // Thai leading vowel 'เ': matches เครดิต (4) -> เควสต์ (5) -> wraps to เล่นเกม (0)
            var v1 = nav.HandleCharacter(labels, 3, 'เ', wrap: true, timestampMs: 1000);
            Assert.True(v1.Matched);
            Assert.Equal(4, v1.Index);

            var v2 = nav.HandleCharacter(labels, v1.Index, 'เ', wrap: true, timestampMs: 1200);
            Assert.True(v2.Matched);
            Assert.Equal(5, v2.Index);

            var v3 = nav.HandleCharacter(labels, v2.Index, 'เ', wrap: true, timestampMs: 1400);
            Assert.True(v3.Matched);
            Assert.Equal(0, v3.Index);
            Assert.True(v3.Wrapped);

            // Multi-char Thai prefix with leading vowel: เ -> ค -> ว matches เควสต์ (5) directly
            nav.Reset();
            var p1 = nav.HandleCharacter(labels, 0, 'เ', wrap: true, timestampMs: 2000);
            Assert.Equal(4, p1.Index);
            var p2 = nav.HandleCharacter(labels, p1.Index, 'ค', wrap: true, timestampMs: 2150);
            Assert.Equal(4, p2.Index);
            var p3 = nav.HandleCharacter(labels, p2.Index, 'ว', wrap: true, timestampMs: 2300);
            Assert.True(p3.Matched);
            Assert.Equal(5, p3.Index);
            Assert.Equal("เคว", p3.Query, StringComparer.Ordinal);

            // Other Thai leading vowels แ and โ
            nav.Reset();
            var ae = nav.HandleCharacter(labels, 0, 'แ', wrap: true, timestampMs: 3000);
            Assert.True(ae.Matched);
            Assert.Equal(6, ae.Index);

            nav.Reset();
            var o = nav.HandleCharacter(labels, 0, 'โ', wrap: true, timestampMs: 4000);
            Assert.True(o.Matched);
            Assert.Equal(7, o.Index);

            // Thai combining marks (vowel ั and tone ้) in multi-char prefix: ต -> ั -> ้ matches ตั้งค่า (1)
            nav.Reset();
            // Bare combining mark alone on empty buffer is ignored
            var bareMark = nav.HandleCharacter(labels, 0, 'ั', wrap: true, timestampMs: 5000);
            Assert.False(bareMark.Matched);
            Assert.Equal(string.Empty, bareMark.Query);

            var t1 = nav.HandleCharacter(labels, 0, 'ต', wrap: true, timestampMs: 5100);
            Assert.Equal(1, t1.Index);
            var t2 = nav.HandleCharacter(labels, t1.Index, 'ั', wrap: true, timestampMs: 5200);
            Assert.True(t2.Matched);
            Assert.Equal(1, t2.Index);
            var t3 = nav.HandleCharacter(labels, t2.Index, '้', wrap: true, timestampMs: 5300);
            Assert.True(t3.Matched);
            Assert.Equal(1, t3.Index);
            Assert.Equal("ตั้", t3.Query, StringComparer.Ordinal);

            // Thai digit ๑
            nav.Reset();
            var thaiDigit = nav.HandleCharacter(labels, 0, '๑', wrap: true, timestampMs: 6000);
            Assert.True(thaiDigit.Matched);
            Assert.Equal(8, thaiDigit.Index);
        }

        [Fact]
        public void Normalization_StripsRichTextTagsLeadingPunctuationWhitespaceBulletsAndSymbols()
        {
            string[] labels =
            {
                "  [Play]  ",
                "(Credits)",
                "• Settings",
                "- Back",
                "★ <b><color=#ffcc00>Quests</color></b>",
                "---"
            };

            Assert.Equal("Play]", FirstLetterNavigator.NormalizeLabel(labels[0]));
            Assert.Equal("Credits)", FirstLetterNavigator.NormalizeLabel(labels[1]));
            Assert.Equal("Settings", FirstLetterNavigator.NormalizeLabel(labels[2]));
            Assert.Equal("Back", FirstLetterNavigator.NormalizeLabel(labels[3]));
            Assert.Equal("Quests", FirstLetterNavigator.NormalizeLabel(labels[4]));
            Assert.Equal(string.Empty, FirstLetterNavigator.NormalizeLabel(labels[5]));

            Assert.Equal(0, FirstLetterNavigator.FindMatch(labels, -1, "p", cycleFromNext: true, wrap: true).Index);
            Assert.Equal(1, FirstLetterNavigator.FindMatch(labels, -1, "cr", cycleFromNext: false, wrap: true).Index);
            Assert.Equal(2, FirstLetterNavigator.FindMatch(labels, -1, "s", cycleFromNext: true, wrap: true).Index);
            Assert.Equal(3, FirstLetterNavigator.FindMatch(labels, -1, "b", cycleFromNext: true, wrap: true).Index);
            Assert.Equal(4, FirstLetterNavigator.FindMatch(labels, -1, "q", cycleFromNext: true, wrap: true).Index);
        }

        [Fact]
        public void EdgeCases_SoleMatchNoMatchInvalidInputsAndNegativeTimeout_HandledCleanly()
        {
            string[] labels = { "Alpha", "Beta", "Gamma" };

            // Sole match at currentIndex when cycleFromNext=true stays matched without falsely saying no-match
            var sole = FirstLetterNavigator.FindMatch(labels, 1, "b", cycleFromNext: true, wrap: true);
            Assert.True(sole.Matched);
            Assert.Equal(1, sole.Index);
            Assert.False(sole.Wrapped);
            Assert.False(sole.HitBoundary);

            // Earlier match when wrap=false -> HitBoundary=true, Matched=false, Index=currentIndex
            var earlierBlocked = FirstLetterNavigator.FindMatch(labels, 2, "a", cycleFromNext: true, wrap: false);
            Assert.False(earlierBlocked.Matched);
            Assert.Equal(2, earlierBlocked.Index);
            Assert.False(earlierBlocked.Wrapped);
            Assert.True(earlierBlocked.HitBoundary);

            // No match anywhere -> Matched=false, Index=-1, HitBoundary=false
            var none = FirstLetterNavigator.FindMatch(labels, 1, "z", cycleFromNext: true, wrap: false);
            Assert.False(none.Matched);
            Assert.Equal(-1, none.Index);
            Assert.False(none.Wrapped);
            Assert.False(none.HitBoundary);
            Assert.Equal("z", none.Query);

            // Empty labels / blank query / punctuation-only query / out-of-range index
            Assert.False(FirstLetterNavigator.FindMatch(Array.Empty<string>(), 0, "a", true, true).Matched);
            Assert.False(FirstLetterNavigator.FindMatch(labels, 0, "   ", true, true).Matched);
            Assert.False(FirstLetterNavigator.FindMatch(labels, 0, "[•-]", true, true).Matched);
            var outOfRange = FirstLetterNavigator.FindMatch(labels, 99, "g", true, true);
            Assert.True(outOfRange.Matched);
            Assert.Equal(2, outOfRange.Index);

            // Non-navigable chars ignored by HandleCharacter
            var nav = new FirstLetterNavigator(bufferTimeoutMs: -50);
            Assert.Equal(FirstLetterNavigator.DefaultBufferTimeoutMs, nav.BufferTimeoutMs);
            Assert.False(nav.HandleCharacter(labels, 0, ' ', true, 10).Matched);
            Assert.False(nav.HandleCharacter(labels, 0, '\r', true, 20).Matched);
            Assert.False(nav.HandleCharacter(labels, 0, '[', true, 30).Matched);
            Assert.False(nav.HasActiveBuffer);
        }

        [Theory]
        [InlineData("en", "m", "zzzz")]
        [InlineData("th", "ต", "ฮฮฮ")]
        public void ModelHelpers_ReferenceBrowserModSettingsAndWorldScanner_WorkCleanly(
            string lang,
            string validQuery,
            string missingQuery)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            // 1. ReferenceBrowserModel
            var browser = new ReferenceBrowserModel();
            browser.Open(loc);
            var bHit = browser.FindFirstLetter(validQuery, loc, cycleFromNext: true);
            Assert.True(bHit.Moved);
            Assert.False(bHit.HitBoundary);
            AssertCleanSpeech(bHit.Announcement, lang, "Browser hit");

            var bMissSilent = browser.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(bMissSilent.Moved);
            Assert.False(bMissSilent.HitBoundary);
            Assert.Equal(string.Empty, bMissSilent.Announcement);

            browser.AnnounceFirstLetterNoMatch = true;
            var bMiss = browser.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(bMiss.Moved);
            Assert.False(bMiss.HitBoundary);
            Assert.Contains(missingQuery, bMiss.Announcement, StringComparison.Ordinal);
            AssertCleanSpeech(bMiss.Announcement, lang, "Browser miss");

            // 2. ModSettingsMenuModel (including canceling reset confirmation on move)
            var settingsModel = new ModSettingsMenuModel();
            settingsModel.Open(loc);
            settingsModel.Last(loc);
            settingsModel.Activate(loc); // pending reset confirmation
            Assert.True(settingsModel.IsResetConfirmationPending);

            var sHit = settingsModel.FindFirstLetter(lang == "en" ? "first" : "นำทาง", loc, cycleFromNext: true);
            Assert.True(sHit.Moved);
            Assert.True(sHit.Wrapped);
            Assert.True(settingsModel.LastWrapped);
            Assert.False(settingsModel.LastHitBoundary);
            Assert.False(settingsModel.IsResetConfirmationPending);
            Assert.Equal("first_letter_navigation", settingsModel.CurrentItem!.Id);
            AssertCleanSpeech(sHit.Announcement, lang, "ModSettings hit");

            // Disable wrap and search for earlier heading/item -> HitBoundary
            settingsModel.Settings.WrapMenus = false;
            var sBoundary = settingsModel.FindFirstLetter(lang == "en" ? "language" : "ภาษา", loc, cycleFromNext: true);
            Assert.False(sBoundary.Moved);
            Assert.True(sBoundary.HitBoundary);
            Assert.True(settingsModel.LastHitBoundary);

            var sMissSilent = settingsModel.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(sMissSilent.Moved);
            Assert.Equal(string.Empty, sMissSilent.Announcement);

            settingsModel.Settings.AnnounceFirstLetterNoMatch = true;
            var sMiss = settingsModel.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(sMiss.Moved);
            Assert.Contains(missingQuery, sMiss.Announcement, StringComparison.Ordinal);
            AssertCleanSpeech(sMiss.Announcement, lang, "ModSettings miss");

            // 3. WorldScannerModel
            var scanner = new WorldScannerModel();
            // Empty category -> HitBoundary
            var emptyRes = scanner.FindFirstLetter("a", loc, cycleFromNext: true);
            Assert.False(emptyRes.Moved);
            Assert.True(emptyRes.HitBoundary);

            scanner.UpdateEntries(new[]
            {
                new ScannerEntry("1", lang == "en" ? "Milki" : "มิลกี้", "Cow", ScannerCategory.Resources, 1f, 2f, RelativeDirection.Left),
                new ScannerEntry("2", "", lang == "en" ? "Signpost" : "ป้ายบอกทาง", ScannerCategory.TravelAndExits, 5f, 4f, RelativeDirection.Right),
                new ScannerEntry("3", lang == "en" ? "Mailbox" : "ตู้จดหมาย", "Station", ScannerCategory.ShopAndStations, 9f, 8f, RelativeDirection.Right)
            });

            // Matches TypeLabel fallback when Name is empty
            var wType = scanner.FindFirstLetter(lang == "en" ? "s" : "ป", loc, cycleFromNext: true);
            Assert.True(wType.Moved);
            Assert.Equal("2", wType.Entry!.Id);
            AssertCleanSpeech(wType.Announcement, lang, "Scanner type hit");

            // Wrap back to index 0
            var wWrap = scanner.FindFirstLetter(lang == "en" ? "mi" : "มิ", loc, cycleFromNext: false);
            Assert.True(wWrap.Moved);
            Assert.True(wWrap.Wrapped);
            Assert.True(scanner.LastWrapped);
            Assert.Equal("1", wWrap.Entry!.Id);

            // Miss (default silent vs opt-in spoken)
            var wMissSilent = scanner.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(wMissSilent.Moved);
            Assert.Equal(string.Empty, wMissSilent.Announcement);

            scanner.AnnounceFirstLetterNoMatch = true;
            var wMiss = scanner.FindFirstLetter(missingQuery, loc, cycleFromNext: true);
            Assert.False(wMiss.Moved);
            Assert.Contains(missingQuery, wMiss.Announcement, StringComparison.Ordinal);
            AssertCleanSpeech(wMiss.Announcement, lang, "Scanner miss");
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.False(AccidentalDoublePeriodRegex.IsMatch(text), $"Double period in {lang} ({context}): '{text}'");
            Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(text), $"Redundant period in {lang} ({context}): '{text}'");
            if (lang == "th")
            {
                Assert.False(StrayThaiPeriodRegex.IsMatch(text), $"Stray ASCII period in TH ({context}): '{text}'");
            }
        }
    }
}
