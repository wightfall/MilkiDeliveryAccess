using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Text;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class TextSanitizerTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("   \t\r\n  ", "")]
        [InlineData("<b></b><i></i><color=#0000></color>", "")]
        public void Sanitize_NullEmptyOrTagOnly_ReturnsEmpty(string? input, string expected)
        {
            Assert.Equal(expected, TextSanitizer.Sanitize(input));
            Assert.Equal(expected, TextSanitizer.Sanitize(input, collapseNewlines: true));
        }

        [Fact]
        public void Sanitize_StripsTmpRichTextTags_PreservingText()
        {
            string raw = "<b>Hello</b> <i>Neha</i>! <size=120%>Milk</size> <sprite=\"icons\" index=0> <color=#FFAA00>10 coins</color> <#00FF00>OK</color>";
            string cleaned = TextSanitizer.Sanitize(raw, collapseNewlines: true);
            Assert.Equal("Hello Neha! Milk 10 coins OK", cleaned);
        }

        [Fact]
        public void Sanitize_PreservesFullDialogueTextThroughTypewriterHiddenTag()
        {
            string raw = "Welcome to <color=#0000>Nodoka Fields!</color>";
            Assert.Equal("Welcome to Nodoka Fields!", TextSanitizer.Sanitize(raw));
        }

        [Theory]
        [InlineData("Welcome to <color=#0000>Nodoka Fields!</color>", "Welcome to")]
        [InlineData("<b>Hi</b> <color=#00000000>hidden tail</color>", "Hi")]
        [InlineData("Already completely visible.", "Already completely visible.")]
        [InlineData(null, "")]
        [InlineData("", "")]
        public void ExtractVisibleTypewriterPrefix_HidesInvisibleTail(string? raw, string expected)
        {
            Assert.Equal(expected, TextSanitizer.ExtractVisibleTypewriterPrefix(raw));
        }

        [Fact]
        public void Sanitize_NormalizesSmartQuotesEllipsesDashesAndEntities()
        {
            string raw = "I\u2019m \u201CYoyo\u201D\u2026 milk &amp; cookies \u2014 &lt;fresh&gt; &apos;now&apos; &#39;ok&#39;&nbsp;\u200B\uFEFF";
            string cleaned = TextSanitizer.Sanitize(raw, collapseNewlines: true);
            Assert.Equal("I'm \"Yoyo\"... milk & cookies - <fresh> 'now' 'ok'", cleaned);
        }

        [Fact]
        public void Sanitize_HandlesBrTagsAndMultilineNormalization()
        {
            string raw = "Line 1<br>  Line 2  <br/> \r\n\r\n Line 3\rLine 4  ";
            Assert.Equal("Line 1\nLine 2\nLine 3\nLine 4", TextSanitizer.Sanitize(raw, collapseNewlines: false));
            Assert.Equal("Line 1 Line 2 Line 3 Line 4", TextSanitizer.Sanitize(raw, collapseNewlines: true));
        }

        [Fact]
        public void NormalizeForLookup_CollapsesNewlinesAndSmartTypography()
        {
            string raw = "  <b>When you\u2019re</b>\n  settled\u2026  ";
            Assert.Equal("When you're settled...", TextSanitizer.NormalizeForLookup(raw));
        }

        [Theory]
        [InlineData("en", true)]
        [InlineData("EN-US", true)]
        [InlineData("en_GB", true)]
        [InlineData("de", true)]
        [InlineData("fr", true)]
        [InlineData("fr-CA", true)]
        [InlineData("es", true)]
        [InlineData("ru", true)]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData("th", false)]
        [InlineData("th-TH", false)]
        [InlineData("th_TH", false)]
        [InlineData("lo", false)]
        [InlineData("km", false)]
        [InlineData("my", false)]
        [InlineData("ja", false)]
        [InlineData("ja-JP", false)]
        [InlineData("zh", false)]
        [InlineData("zh-CN", false)]
        [InlineData("zh-TW", false)]
        public void UsesAsciiPeriod_ClassifiesLanguagesAccurately(string? langCode, bool expected)
        {
            Assert.Equal(expected, TextSanitizer.UsesAsciiPeriod(langCode));
        }

        [Theory]
        [InlineData(null, "en", "")]
        [InlineData("   <b></b>  ", "en", "")]
        [InlineData("Main Menu..", "en", "Main Menu.")]
        [InlineData("Hello.. World..", "en", "Hello. World.")]
        [InlineData("Welcome!. Press Enter?. Next:. Done;. Wait,.", "en", "Welcome! Press Enter? Next: Done; Wait,")]
        [InlineData("Wait ! . Really ? . Label : .", "en", "Wait ! Really ? Label :")]
        [InlineData("Loading...", "en", "Loading...")]
        [InlineData("Wait\u2026 Please..", "en", "Wait... Please.")]
        [InlineData("Version v1.1.0 is ready..", "en", "Version v1.1.0 is ready.")]
        [InlineData("Distance 12.5 m..", "en", "Distance 12.5 m.")]
        [InlineData("Open MilkiDelivery.exe..", "en", "Open MilkiDelivery.exe.")]
        public void NormalizeForSpeech_English_EliminatesDoubleAndRedundantPeriodsWhilePreservingEllipses(
            string? input, string langCode, string expected)
        {
            string actual = TextSanitizer.NormalizeForSpeech(input, langCode);
            Assert.Equal(expected, actual);
            Assert.DoesNotMatch(AccidentalDoublePeriodRegex, actual);
        }

        [Theory]
        [InlineData("เปิดเมนูหลักแล้ว.", "th", "เปิดเมนูหลักแล้ว")]
        [InlineData("เปิดเมนูแล้ว. กด Enter เพื่อเลือก.", "th", "เปิดเมนูแล้ว กด Enter เพื่อเลือก")]
        [InlineData("ยินดีต้อนรับ.. กดตกลง!.", "th", "ยินดีต้อนรับ กดตกลง!")]
        [InlineData("เวลา 8:30 น. เช้า", "th", "เวลา 8:30 น. เช้า")]
        [InlineData("เวลา 14:00 น.", "th", "เวลา 14:00 น.")]
        [InlineData("น.", "th", "น.")]
        [InlineData("ระยะทาง 12.5 เมตร.", "th", "ระยะทาง 12.5 เมตร")]
        [InlineData("เวอร์ชัน v1.1.0 พร้อมใช้งาน.", "th", "เวอร์ชัน v1.1.0 พร้อมใช้งาน")]
        [InlineData("ไม่พบไฟล์ MilkiDelivery.exe ในโฟลเดอร์.", "th", "ไม่พบไฟล์ MilkiDelivery.exe ในโฟลเดอร์")]
        [InlineData("กำลังโหลด...", "th", "กำลังโหลด...")]
        [InlineData("รอสักครู่\u2026", "th", "รอสักครู่...")]
        [InlineData("เวลา 8:30 น. เวอร์ชัน v1.1.0 ระยะ 12.5 เมตร ไฟล์ MilkiDelivery.exe กำลังโหลด...", "th",
            "เวลา 8:30 น. เวอร์ชัน v1.1.0 ระยะ 12.5 เมตร ไฟล์ MilkiDelivery.exe กำลังโหลด...")]
        public void NormalizeForSpeech_Thai_StripsStraySentencePeriodsAndPreservesExceptions(
            string input, string langCode, string expected)
        {
            string actual = TextSanitizer.NormalizeForSpeech(input, langCode);
            Assert.Equal(expected, actual);
            Assert.DoesNotMatch(AccidentalDoublePeriodRegex, actual);
        }

        [Fact]
        public void JoinSentences_English_JoinsCleanlyWithoutDoubleOrRedundantPeriods()
        {
            Assert.Equal(string.Empty, TextSanitizer.JoinSentences("en", null));
            Assert.Equal(string.Empty, TextSanitizer.JoinSentences("en", null, "", "   ", "<b></b>"));
            Assert.Equal("Single line.", TextSanitizer.JoinSentences("en", "Single line.."));

            Assert.Equal(
                "Main Menu. Play, button, 1 of 5",
                TextSanitizer.JoinSentences("en", "Main Menu", "Play, button, 1 of 5"));

            Assert.Equal(
                "Mod loaded. Welcome! Ready? Label: Wait... Done.",
                TextSanitizer.JoinSentences("en", "Mod loaded.", "Welcome!", "Ready?", "Label:", "Wait...", "Done.."));

            string joined = TextSanitizer.JoinSentences("en", "Notice!.", "Confirm?.", "Total:.", "Item 1 of 2..");
            Assert.Equal("Notice! Confirm? Total: Item 1 of 2.", joined);
            Assert.DoesNotMatch(AccidentalDoublePeriodRegex, joined);
            Assert.DoesNotContain("!.", joined, System.StringComparison.Ordinal);
            Assert.DoesNotContain("?.", joined, System.StringComparison.Ordinal);
            Assert.DoesNotContain(":.", joined, System.StringComparison.Ordinal);
        }

        [Fact]
        public void JoinSentences_NonAsciiPeriodLanguages_JoinsWithSpacesAndNoStrayPeriods()
        {
            string th = TextSanitizer.JoinSentences(
                "th",
                "โหลดม็อดเรียบร้อยแล้ว.",
                "จดหมายแจ้งข่าวเดโม.",
                "เวลา 8:30 น.",
                "ระยะ 12.5 เมตร.",
                "เวอร์ชัน v1.1.0.",
                "ไฟล์ MilkiDelivery.exe.",
                "กำลังโหลด...");

            Assert.Equal(
                "โหลดม็อดเรียบร้อยแล้ว จดหมายแจ้งข่าวเดโม เวลา 8:30 น. ระยะ 12.5 เมตร เวอร์ชัน v1.1.0 ไฟล์ MilkiDelivery.exe กำลังโหลด...",
                th);
            Assert.DoesNotMatch(AccidentalDoublePeriodRegex, th);

            // Other non-ASCII-period languages join with space and never append '.'
            Assert.Equal("メニュー 開始", TextSanitizer.JoinSentences("ja", "メニュー", "開始"));
            Assert.Equal("主菜单 开始游戏", TextSanitizer.JoinSentences("zh", "主菜单", "开始游戏"));
            Assert.Equal("ໜ້າຫຼັກ ເລີ່ມເກມ", TextSanitizer.JoinSentences("lo", "ໜ້າຫຼັກ", "ເລີ່ມເກມ"));
        }
    }
}
