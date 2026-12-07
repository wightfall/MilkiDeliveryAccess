using System;
using System.Linq;
using MilkiDeliveryAccess.Core.Updating;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class MarkdownReleaseNotesParserTests
    {
        [Fact]
        public void Parse_NullOrWhitespace_ReturnsEmptyDocument()
        {
            Assert.Empty(MarkdownReleaseNotesParser.Parse(null).Blocks);
            Assert.Empty(MarkdownReleaseNotesParser.Parse("   \r\n\t ").Links);
            Assert.Equal(string.Empty, MarkdownReleaseNotesParser.Parse("").PlainText);
            Assert.Equal(string.Empty, MarkdownReleaseNotesParser.FormatSummary(null, 10));
            Assert.Equal(string.Empty, MarkdownReleaseNotesParser.FormatSummary("# Hi", 0));
        }

        [Fact]
        public void Parse_AtxHeadingsH1ThroughH6_AndClosingHashes()
        {
            string md = "# Title #\n## Section ##\n### Sub\n#### H4\n##### H5\n###### H6";
            var doc = MarkdownReleaseNotesParser.Parse(md);

            Assert.Equal(6, doc.Blocks.Count);
            Assert.Equal(
                new[]
                {
                    ReleaseNotesBlockKind.Heading1,
                    ReleaseNotesBlockKind.Heading2,
                    ReleaseNotesBlockKind.Heading3,
                    ReleaseNotesBlockKind.Heading3,
                    ReleaseNotesBlockKind.Heading3,
                    ReleaseNotesBlockKind.Heading3
                },
                doc.Blocks.Select(b => b.Kind).ToArray());
            Assert.Equal("Title", doc.Blocks[0].PlainText);
            Assert.Equal("Section", doc.Blocks[1].PlainText);
            Assert.DoesNotContain("#", doc.PlainText, StringComparison.Ordinal);
        }

        [Fact]
        public void Parse_ListsInlineFormattingQuotesAlertsCodeAndDividers_ProducesCleanPlainText()
        {
            string md = @"
<!-- release template comment -->
## What's Changed

- **Granular toggles** for `AnnouncePositions` &amp; `F6` (__bold underscore__)
  * Nested *italic* and _underscore italic_ and ***both***
  + Keep mod_en_txt and 2 * 3 * 4 intact
1. Step one with **bold *and italic*** and **foo ***bar*** baz**
2) Step two with ~~old~~ ``code with ` tick``

> [!NOTE]
> Remember &lt;Shift+F1&gt; &quot;Sound Cues&quot; &#39;preview&#39;.

```csharp
var literal = ""**not bold** ### not heading"";
```

---

Paragraph line one
continues on line two.
";

            var doc = MarkdownReleaseNotesParser.Parse(md);

            var bullets = doc.Blocks.Where(b => b.Kind == ReleaseNotesBlockKind.BulletItem).ToList();
            Assert.Equal(3, bullets.Count);
            Assert.Equal(0, bullets[0].IndentLevel);
            Assert.Equal(1, bullets[1].IndentLevel);
            Assert.Equal(1, bullets[2].IndentLevel);
            Assert.Contains(bullets[0].Spans, s => s.Text == "Granular toggles" && s.IsBold);
            Assert.Contains(bullets[0].Spans, s => s.Text == "AnnouncePositions" && s.IsCode);
            Assert.Contains(bullets[0].Spans, s => s.Text == "bold underscore" && s.IsBold);
            Assert.Contains(bullets[1].Spans, s => s.Text == "italic" && s.IsItalic && !s.IsBold);
            Assert.Contains(bullets[1].Spans, s => s.Text == "underscore italic" && s.IsItalic && !s.IsBold);
            Assert.Contains(bullets[1].Spans, s => s.Text == "both" && s.IsBold && s.IsItalic);
            Assert.Contains(bullets[2].Spans, s => s.Text.Contains("mod_en_txt") && !s.IsItalic);
            Assert.Contains("2 * 3 * 4", bullets[2].PlainText);

            var numbered = doc.Blocks.Where(b => b.Kind == ReleaseNotesBlockKind.NumberedItem).ToList();
            Assert.Equal(2, numbered.Count);
            Assert.Equal(1, numbered[0].ListNumber);
            Assert.Equal(2, numbered[1].ListNumber);
            Assert.Contains(numbered[0].Spans, s => s.Text == "and italic" && s.IsBold && s.IsItalic);
            Assert.Contains(numbered[0].Spans, s => s.Text == "bar" && s.IsBold && s.IsItalic);
            Assert.Contains(numbered[1].Spans, s => s.Text == "code with ` tick" && s.IsCode);

            var quotes = doc.Blocks.Where(b => b.Kind == ReleaseNotesBlockKind.Quote).ToList();
            Assert.Equal(2, quotes.Count);
            Assert.Equal("Note", quotes[0].PlainText);
            Assert.True(quotes[0].Spans[0].IsBold);
            Assert.Equal("Remember <Shift+F1> \"Sound Cues\" 'preview'.", quotes[1].PlainText);

            Assert.Contains(doc.Blocks, b => b.Kind == ReleaseNotesBlockKind.Divider);
            Assert.Contains(doc.Blocks, b => b.Kind == ReleaseNotesBlockKind.Paragraph && b.Spans.Count == 1 && b.Spans[0].IsCode);
            Assert.Contains(doc.Blocks, b => b.Kind == ReleaseNotesBlockKind.Paragraph && b.PlainText == "Paragraph line one continues on line two.");

            // Zero raw Markdown syntax in PlainText (note literal code block line preserves code text cleanly without ``` fences)
            Assert.DoesNotContain("- **", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("## What's", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("```", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("---", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("~~", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("release template comment", doc.PlainText, StringComparison.Ordinal);
            Assert.Contains("\u2022 Granular toggles", doc.PlainText, StringComparison.Ordinal);
        }

        [Fact]
        public void Parse_LinksAutolinksBareUrlsDeduplicationAndSecurity()
        {
            string md = @"
- Download [**Installer Zip**](https://github.com/wightfall/MilkiDeliveryAccess/releases/v1.2.0 ""Release"")
- Duplicate bare: (see https://github.com/wightfall/MilkiDeliveryAccess/releases/v1.2.0).
- Balanced parens: [Milk](https://en.wikipedia.org/wiki/Milk_(drink)) and https://en.wikipedia.org/wiki/Cow_(animal),
- Badge: [![CI](https://img.shields.io/badge.svg)](https://github.com/wightfall/MilkiDeliveryAccess/actions)
- Standalone image: ![Logo](https://example.com/logo.png) and relative [Guide](docs/guide.md)
- Autolink: <https://github.com/wightfall/MilkiDeliveryAccess>
- Upgrade bare label later: https://example.com/docs then [Official Docs](https://example.com/docs)
- Blocked schemes: [bad1](javascript:alert(1)) [bad2](file:///C:/Windows/win.ini)
- Mailto: [Contact](mailto:access@example.com)
- HTML anchor: <a href=""https://example.com/html"">HTML Link</a>
";

            var doc = MarkdownReleaseNotesParser.Parse(md);

            Assert.Equal(8, doc.Links.Count);
            Assert.Equal(("Installer Zip", "https://github.com/wightfall/MilkiDeliveryAccess/releases/v1.2.0"), (doc.Links[0].Label, doc.Links[0].Url));
            Assert.Equal(("Milk", "https://en.wikipedia.org/wiki/Milk_(drink)"), (doc.Links[1].Label, doc.Links[1].Url));
            Assert.Equal(("https://en.wikipedia.org/wiki/Cow_(animal)", "https://en.wikipedia.org/wiki/Cow_(animal)"), (doc.Links[2].Label, doc.Links[2].Url));
            Assert.Equal(("CI", "https://github.com/wightfall/MilkiDeliveryAccess/actions"), (doc.Links[3].Label, doc.Links[3].Url));
            Assert.Equal(("https://github.com/wightfall/MilkiDeliveryAccess", "https://github.com/wightfall/MilkiDeliveryAccess"), (doc.Links[4].Label, doc.Links[4].Url));
            // Order preserved from first bare occurrence, label upgraded to descriptive label
            Assert.Equal(("Official Docs", "https://example.com/docs"), (doc.Links[5].Label, doc.Links[5].Url));
            Assert.Equal(("Contact", "mailto:access@example.com"), (doc.Links[6].Label, doc.Links[6].Url));
            Assert.Equal(("HTML Link", "https://example.com/html"), (doc.Links[7].Label, doc.Links[7].Url));

            Assert.DoesNotContain(doc.Links, l => l.Url.StartsWith("javascript:"));
            Assert.DoesNotContain(doc.Links, l => l.Url.StartsWith("file:"));
            Assert.DoesNotContain(doc.Links, l => l.Url.Contains("logo.png"));
            Assert.DoesNotContain(doc.Links, l => l.Url.Contains("badge.svg"));
            Assert.DoesNotContain("](https://", doc.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("![", doc.PlainText, StringComparison.Ordinal);
            Assert.Contains("Logo and relative Guide", doc.PlainText, StringComparison.Ordinal);
        }

        [Fact]
        public void Parse_UnclosedFence_And_RealisticGitHubReleaseNotes_FormatSummary()
        {
            string unclosed = "Text\n~~~\nline inside fence\n";
            var uDoc = MarkdownReleaseNotesParser.Parse(unclosed);
            Assert.Equal(2, uDoc.Blocks.Count);
            Assert.True(uDoc.Blocks[1].Spans[0].IsCode);
            Assert.Equal("line inside fence", uDoc.Blocks[1].PlainText);

            string releaseMd = string.Join("\n", Enumerable.Range(1, 25).Select(i => $"- **Change {i}**: Improved `feature_{i}`"));
            releaseMd = "### Release v1.2.0\n\n" + releaseMd + "\n\n**Full Changelog**: https://github.com/wightfall/MilkiDeliveryAccess/compare/v1.1.0...v1.2.0";

            var full = MarkdownReleaseNotesParser.Parse(releaseMd);
            Assert.DoesNotContain("- **", full.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("###", full.PlainText, StringComparison.Ordinal);
            Assert.DoesNotContain("`", full.PlainText, StringComparison.Ordinal);
            Assert.Single(full.Links);

            string summary = MarkdownReleaseNotesParser.FormatSummary(releaseMd, maxLines: 10);
            string[] summaryLines = summary.Split('\n');
            Assert.True(summaryLines.Length <= 10);
            Assert.Equal("...", summaryLines[summaryLines.Length - 1]);
            Assert.DoesNotContain("- **", summary, StringComparison.Ordinal);
            Assert.DoesNotContain("###", summary, StringComparison.Ordinal);

            string oneLine = MarkdownReleaseNotesParser.FormatSummary(releaseMd, maxLines: 1);
            Assert.Single(oneLine.Split('\n'));
            Assert.EndsWith("...", oneLine);
        }
    }
}
