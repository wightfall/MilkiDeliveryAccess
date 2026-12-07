using MilkiDeliveryAccess.Core.Text;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class TextSanitizerTests
    {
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
    }
}
