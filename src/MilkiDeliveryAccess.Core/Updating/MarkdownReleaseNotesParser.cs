using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MilkiDeliveryAccess.Core.Updating
{
    public enum ReleaseNotesBlockKind
    {
        Heading1 = 0,
        Heading2 = 1,
        Heading3 = 2,
        BulletItem = 3,
        NumberedItem = 4,
        Paragraph = 5,
        Quote = 6,
        Divider = 7
    }

    public sealed class ReleaseNotesSpan
    {
        public string Text { get; }
        public bool IsBold { get; }
        public bool IsItalic { get; }
        public bool IsCode { get; }
        public string? LinkUrl { get; }

        public ReleaseNotesSpan(
            string text,
            bool isBold = false,
            bool isItalic = false,
            bool isCode = false,
            string? linkUrl = null)
        {
            Text = text ?? string.Empty;
            IsBold = isBold;
            IsItalic = isItalic;
            IsCode = isCode;
            LinkUrl = string.IsNullOrWhiteSpace(linkUrl) ? null : linkUrl;
        }
    }

    public sealed class ReleaseNotesBlock
    {
        public ReleaseNotesBlockKind Kind { get; }
        public int IndentLevel { get; }
        public IReadOnlyList<ReleaseNotesSpan> Spans { get; }
        public int? ListNumber { get; }
        public string PlainText { get; }

        public ReleaseNotesBlock(
            ReleaseNotesBlockKind kind,
            IReadOnlyList<ReleaseNotesSpan>? spans,
            int indentLevel = 0,
            int? listNumber = null)
        {
            Kind = kind;
            IndentLevel = indentLevel < 0 ? 0 : indentLevel;
            Spans = spans ?? Array.Empty<ReleaseNotesSpan>();
            ListNumber = listNumber;

            if (Spans.Count == 0)
            {
                PlainText = string.Empty;
            }
            else if (Spans.Count == 1)
            {
                PlainText = Spans[0].Text;
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 0; i < Spans.Count; i++)
                {
                    sb.Append(Spans[i].Text);
                }
                PlainText = sb.ToString();
            }
        }
    }

    public sealed class ReleaseNotesLink
    {
        public string Label { get; }
        public string Url { get; }

        public ReleaseNotesLink(string label, string url)
        {
            Url = url ?? string.Empty;
            Label = string.IsNullOrWhiteSpace(label) ? Url : label.Trim();
        }

        public override string ToString()
        {
            return string.Equals(Label, Url, StringComparison.OrdinalIgnoreCase)
                ? Url
                : $"{Label} ({Url})";
        }
    }

    public sealed class ReleaseNotesDocument
    {
        public static ReleaseNotesDocument Empty { get; } = new ReleaseNotesDocument(
            Array.Empty<ReleaseNotesBlock>(),
            Array.Empty<ReleaseNotesLink>(),
            string.Empty);

        public IReadOnlyList<ReleaseNotesBlock> Blocks { get; }
        public IReadOnlyList<ReleaseNotesLink> Links { get; }
        public string PlainText { get; }

        public ReleaseNotesDocument(
            IReadOnlyList<ReleaseNotesBlock>? blocks,
            IReadOnlyList<ReleaseNotesLink>? links,
            string? plainText)
        {
            Blocks = blocks ?? Array.Empty<ReleaseNotesBlock>();
            Links = links ?? Array.Empty<ReleaseNotesLink>();
            PlainText = plainText ?? string.Empty;
        }
    }

    /// <summary>
    /// Zero-dependency GitHub-style Markdown parser converting release notes into structured blocks,
    /// deduplicated clickable links, and clean screen-reader-friendly plain text without raw Markdown syntax.
    /// </summary>
    public static class MarkdownReleaseNotesParser
    {
        private const string BulletPrefix = "\u2022 ";

        public static ReleaseNotesDocument Parse(string? markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return ReleaseNotesDocument.Empty;
            }

            string normalized = markdown!.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = normalized.Split('\n');

            var blocks = new List<ReleaseNotesBlock>();
            var links = new List<ReleaseNotesLink>();
            var linkIndexByUrl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var paragraphLines = new List<string>();
            bool inFence = false;
            char fenceChar = '\0';
            int fenceLen = 0;
            int fenceIndent = 0;
            var fenceCodeLines = new List<string>();
            bool inHtmlComment = false;

            void FlushParagraph()
            {
                if (paragraphLines.Count == 0)
                {
                    return;
                }

                string joined = string.Join(" ", paragraphLines).Trim();
                paragraphLines.Clear();
                if (joined.Length == 0)
                {
                    return;
                }

                var spans = ParseInline(joined, links, linkIndexByUrl);
                if (spans.Count > 0)
                {
                    blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.Paragraph, spans));
                }
            }

            void FlushFence()
            {
                int start = 0;
                int end = fenceCodeLines.Count - 1;
                while (start <= end && string.IsNullOrWhiteSpace(fenceCodeLines[start]))
                {
                    start++;
                }
                while (end >= start && string.IsNullOrWhiteSpace(fenceCodeLines[end]))
                {
                    end--;
                }

                for (int k = start; k <= end; k++)
                {
                    string codeLine = fenceCodeLines[k].TrimEnd();
                    if (codeLine.Length == 0)
                    {
                        continue;
                    }

                    blocks.Add(new ReleaseNotesBlock(
                        ReleaseNotesBlockKind.Paragraph,
                        new[] { new ReleaseNotesSpan(codeLine, isCode: true) },
                        indentLevel: fenceIndent));
                }

                fenceCodeLines.Clear();
                inFence = false;
                fenceChar = '\0';
                fenceLen = 0;
                fenceIndent = 0;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];

                if (inFence)
                {
                    if (IsClosingFence(rawLine, fenceChar, fenceLen))
                    {
                        FlushFence();
                    }
                    else
                    {
                        fenceCodeLines.Add(rawLine);
                    }
                    continue;
                }

                string line = StripHtmlComments(rawLine, ref inHtmlComment);
                if (string.IsNullOrWhiteSpace(line))
                {
                    FlushParagraph();
                    continue;
                }

                if (TryParseOpeningFence(line, out char openChar, out int openLen, out int openIndent))
                {
                    FlushParagraph();
                    inFence = true;
                    fenceChar = openChar;
                    fenceLen = openLen;
                    fenceIndent = openIndent;
                    fenceCodeLines.Clear();
                    continue;
                }

                if (IsHorizontalRule(line))
                {
                    FlushParagraph();
                    if (blocks.Count > 0 && blocks[blocks.Count - 1].Kind != ReleaseNotesBlockKind.Divider)
                    {
                        blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.Divider, Array.Empty<ReleaseNotesSpan>()));
                    }
                    continue;
                }

                if (TryParseAtxHeading(line, out ReleaseNotesBlockKind headingKind, out string headingText))
                {
                    FlushParagraph();
                    var spans = ParseInline(headingText, links, linkIndexByUrl);
                    if (spans.Count > 0)
                    {
                        blocks.Add(new ReleaseNotesBlock(headingKind, spans));
                    }
                    continue;
                }

                if (TryParseBlockquote(line, out int quoteIndent, out string quoteText))
                {
                    FlushParagraph();
                    if (quoteText.Length > 0)
                    {
                        var spans = ParseQuoteContent(quoteText, links, linkIndexByUrl);
                        if (spans.Count > 0)
                        {
                            blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.Quote, spans, indentLevel: quoteIndent));
                        }
                    }
                    continue;
                }

                if (TryParseBulletItem(line, out int bulletIndent, out string bulletText))
                {
                    FlushParagraph();
                    var spans = ParseInline(bulletText, links, linkIndexByUrl);
                    if (spans.Count > 0)
                    {
                        blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.BulletItem, spans, indentLevel: bulletIndent));
                    }
                    continue;
                }

                if (TryParseNumberedItem(line, out int numIndent, out int listNumber, out string numText))
                {
                    FlushParagraph();
                    var spans = ParseInline(numText, links, linkIndexByUrl);
                    if (spans.Count > 0)
                    {
                        blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.NumberedItem, spans, indentLevel: numIndent, listNumber: listNumber));
                    }
                    continue;
                }

                string trimmedLine = line.Trim();
                if (trimmedLine.Length > 0)
                {
                    // Strip Markdown hard-break trailing backslash.
                    if (trimmedLine.EndsWith("\\", StringComparison.Ordinal) &&
                        !trimmedLine.EndsWith("\\\\", StringComparison.Ordinal))
                    {
                        trimmedLine = trimmedLine.Substring(0, trimmedLine.Length - 1).TrimEnd();
                    }

                    if (trimmedLine.Length > 0)
                    {
                        paragraphLines.Add(trimmedLine);
                    }
                }
            }

            if (inFence)
            {
                FlushFence();
            }

            FlushParagraph();

            // Remove trailing divider if present.
            while (blocks.Count > 0 && blocks[blocks.Count - 1].Kind == ReleaseNotesBlockKind.Divider)
            {
                blocks.RemoveAt(blocks.Count - 1);
            }

            if (blocks.Count == 0 && links.Count == 0)
            {
                return ReleaseNotesDocument.Empty;
            }

            string plainText = RenderPlainText(blocks);
            return new ReleaseNotesDocument(blocks, links, plainText);
        }

        /// <summary>
        /// Produces a concise screen-reader-friendly summary limited to at most <paramref name="maxLines"/> lines,
        /// suitable for the Installer's inline "What's New" panel.
        /// </summary>
        public static string FormatSummary(string? markdown, int maxLines = 18)
        {
            if (string.IsNullOrWhiteSpace(markdown) || maxLines <= 0)
            {
                return string.Empty;
            }

            ReleaseNotesDocument doc = Parse(markdown);
            if (string.IsNullOrEmpty(doc.PlainText))
            {
                return string.Empty;
            }

            string[] lines = doc.PlainText.Split('\n');
            int total = lines.Length;
            while (total > 0 && string.IsNullOrWhiteSpace(lines[total - 1]))
            {
                total--;
            }

            if (total == 0)
            {
                return string.Empty;
            }

            if (total <= maxLines)
            {
                return string.Join("\n", lines, 0, total);
            }

            if (maxLines == 1)
            {
                string first = lines[0].TrimEnd();
                return first.EndsWith("...", StringComparison.Ordinal) ? first : first + "...";
            }

            int keep = maxLines - 1;
            while (keep > 0 && string.IsNullOrWhiteSpace(lines[keep - 1]))
            {
                keep--;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < keep; i++)
            {
                sb.Append(lines[i]).Append('\n');
            }
            sb.Append("...");
            return sb.ToString();
        }

        private static string RenderPlainText(IReadOnlyList<ReleaseNotesBlock> blocks)
        {
            var sb = new StringBuilder();
            ReleaseNotesBlock? prev = null;

            for (int i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];

                if (block.Kind == ReleaseNotesBlockKind.Divider)
                {
                    if (sb.Length > 0 && !EndsWithDoubleNewline(sb))
                    {
                        EnsureSingleNewline(sb);
                        sb.Append('\n');
                    }
                    prev = block;
                    continue;
                }

                string text = block.PlainText.Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    bool prevIsHeading = prev != null && IsHeading(prev.Kind);
                    bool curIsHeading = IsHeading(block.Kind);
                    bool prevIsList = prev != null && (prev.Kind == ReleaseNotesBlockKind.BulletItem || prev.Kind == ReleaseNotesBlockKind.NumberedItem);
                    bool curIsList = block.Kind == ReleaseNotesBlockKind.BulletItem || block.Kind == ReleaseNotesBlockKind.NumberedItem;
                    bool prevIsCode = prev != null && IsCodeOnlyBlock(prev);
                    bool curIsCode = IsCodeOnlyBlock(block);
                    bool prevIsQuote = prev != null && prev.Kind == ReleaseNotesBlockKind.Quote;
                    bool curIsQuote = block.Kind == ReleaseNotesBlockKind.Quote;
                    bool prevIsDivider = prev != null && prev.Kind == ReleaseNotesBlockKind.Divider;

                    if (prevIsDivider)
                    {
                        if (!EndsWithDoubleNewline(sb))
                        {
                            EnsureSingleNewline(sb);
                            sb.Append('\n');
                        }
                    }
                    else if (curIsHeading)
                    {
                        EnsureBlankLine(sb);
                    }
                    else if (prevIsHeading)
                    {
                        EnsureSingleNewline(sb);
                    }
                    else if ((prevIsList && curIsList) || (prevIsCode && curIsCode) || (prevIsQuote && curIsQuote))
                    {
                        EnsureSingleNewline(sb);
                    }
                    else
                    {
                        EnsureBlankLine(sb);
                    }
                }

                switch (block.Kind)
                {
                    case ReleaseNotesBlockKind.Heading1:
                    case ReleaseNotesBlockKind.Heading2:
                    case ReleaseNotesBlockKind.Heading3:
                        sb.Append(text);
                        break;

                    case ReleaseNotesBlockKind.BulletItem:
                        AppendIndent(sb, block.IndentLevel);
                        sb.Append(BulletPrefix).Append(text);
                        break;

                    case ReleaseNotesBlockKind.NumberedItem:
                        AppendIndent(sb, block.IndentLevel);
                        sb.Append((block.ListNumber ?? 1).ToString(CultureInfo.InvariantCulture))
                          .Append(". ")
                          .Append(text);
                        break;

                    case ReleaseNotesBlockKind.Quote:
                        AppendIndent(sb, block.IndentLevel + 1);
                        sb.Append(text);
                        break;

                    default:
                        AppendIndent(sb, block.IndentLevel);
                        sb.Append(text);
                        break;
                }

                prev = block;
            }

            return sb.ToString().Trim('\n');
        }

        private static bool IsHeading(ReleaseNotesBlockKind kind) =>
            kind == ReleaseNotesBlockKind.Heading1 ||
            kind == ReleaseNotesBlockKind.Heading2 ||
            kind == ReleaseNotesBlockKind.Heading3;

        private static bool IsCodeOnlyBlock(ReleaseNotesBlock block) =>
            block.Kind == ReleaseNotesBlockKind.Paragraph &&
            block.Spans.Count == 1 &&
            block.Spans[0].IsCode;

        private static void AppendIndent(StringBuilder sb, int level)
        {
            for (int i = 0; i < level * 2; i++)
            {
                sb.Append(' ');
            }
        }

        private static void EnsureSingleNewline(StringBuilder sb)
        {
            if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
            {
                sb.Append('\n');
            }
        }

        private static void EnsureBlankLine(StringBuilder sb)
        {
            if (sb.Length == 0) return;
            EnsureSingleNewline(sb);
            if (!EndsWithDoubleNewline(sb))
            {
                sb.Append('\n');
            }
        }

        private static bool EndsWithDoubleNewline(StringBuilder sb) =>
            sb.Length >= 2 && sb[sb.Length - 1] == '\n' && sb[sb.Length - 2] == '\n';

        private static int CountLeadingIndent(string line, out int index)
        {
            int spaces = 0;
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == ' ')
                {
                    spaces++;
                    i++;
                }
                else if (c == '\t')
                {
                    spaces += 2;
                    i++;
                }
                else
                {
                    break;
                }
            }
            index = i;
            return spaces;
        }

        private static string StripHtmlComments(string line, ref bool inComment)
        {
            if (!inComment && line.IndexOf("<!--", StringComparison.Ordinal) < 0)
            {
                return line;
            }

            var sb = new StringBuilder(line.Length);
            int pos = 0;
            while (pos < line.Length)
            {
                if (inComment)
                {
                    int closeIdx = line.IndexOf("-->", pos, StringComparison.Ordinal);
                    if (closeIdx < 0)
                    {
                        return sb.ToString();
                    }
                    inComment = false;
                    pos = closeIdx + 3;
                }
                else
                {
                    int openIdx = line.IndexOf("<!--", pos, StringComparison.Ordinal);
                    if (openIdx < 0)
                    {
                        sb.Append(line, pos, line.Length - pos);
                        break;
                    }
                    sb.Append(line, pos, openIdx - pos);
                    inComment = true;
                    pos = openIdx + 4;
                }
            }

            return sb.ToString();
        }

        private static bool TryParseOpeningFence(string line, out char fenceChar, out int fenceLen, out int indentLevel)
        {
            fenceChar = '\0';
            fenceLen = 0;
            indentLevel = 0;

            int spaces = CountLeadingIndent(line, out int i);
            if (i >= line.Length) return false;

            char c = line[i];
            if (c != '`' && c != '~') return false;

            int start = i;
            while (i < line.Length && line[i] == c)
            {
                i++;
            }

            int len = i - start;
            if (len < 3) return false;

            // CommonMark: backtick fence info string cannot contain backticks (prevents matching inline ```code```).
            if (c == '`' && line.IndexOf('`', i) >= 0)
            {
                return false;
            }

            fenceChar = c;
            fenceLen = len;
            indentLevel = spaces / 2;
            return true;
        }

        private static bool IsClosingFence(string line, char fenceChar, int minLen)
        {
            CountLeadingIndent(line, out int i);
            if (i >= line.Length || line[i] != fenceChar)
            {
                return false;
            }

            int start = i;
            while (i < line.Length && line[i] == fenceChar)
            {
                i++;
            }

            if (i - start < minLen)
            {
                return false;
            }

            while (i < line.Length)
            {
                if (line[i] != ' ' && line[i] != '\t')
                {
                    return false;
                }
                i++;
            }

            return true;
        }

        private static bool IsHorizontalRule(string line)
        {
            CountLeadingIndent(line, out int i);
            if (i >= line.Length) return false;

            char marker = line[i];
            if (marker != '-' && marker != '*' && marker != '_')
            {
                return false;
            }

            int count = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == marker)
                {
                    count++;
                }
                else if (c != ' ' && c != '\t')
                {
                    return false;
                }
                i++;
            }

            return count >= 3;
        }

        private static bool TryParseAtxHeading(string line, out ReleaseNotesBlockKind kind, out string text)
        {
            kind = ReleaseNotesBlockKind.Paragraph;
            text = string.Empty;

            int spaces = CountLeadingIndent(line, out int i);
            if (spaces > 3 || i >= line.Length || line[i] != '#')
            {
                return false;
            }

            int start = i;
            while (i < line.Length && line[i] == '#' && (i - start) <= 6)
            {
                i++;
            }

            int level = i - start;
            if (level < 1 || level > 6)
            {
                return false;
            }

            if (i < line.Length && line[i] != ' ' && line[i] != '\t')
            {
                return false;
            }

            string rest = i < line.Length ? line.Substring(i).Trim() : string.Empty;

            // Strip optional closing ATX hashes ("## Title ##" -> "Title").
            if (rest.Length > 0 && rest[rest.Length - 1] == '#')
            {
                int end = rest.Length - 1;
                while (end >= 0 && rest[end] == '#')
                {
                    end--;
                }
                if (end < 0)
                {
                    rest = string.Empty;
                }
                else if (rest[end] == ' ' || rest[end] == '\t')
                {
                    rest = rest.Substring(0, end).TrimEnd();
                }
            }

            kind = level switch
            {
                1 => ReleaseNotesBlockKind.Heading1,
                2 => ReleaseNotesBlockKind.Heading2,
                _ => ReleaseNotesBlockKind.Heading3
            };
            text = rest;
            return true;
        }

        private static bool TryParseBlockquote(string line, out int indentLevel, out string text)
        {
            indentLevel = 0;
            text = string.Empty;

            CountLeadingIndent(line, out int i);
            if (i >= line.Length || line[i] != '>')
            {
                return false;
            }

            int depth = 0;
            while (i < line.Length && line[i] == '>')
            {
                depth++;
                i++;
                if (i < line.Length && line[i] == ' ')
                {
                    i++;
                }
                while (i < line.Length && line[i] == ' ' && i + 1 < line.Length && line[i + 1] == '>')
                {
                    i++;
                }
            }

            indentLevel = Math.Max(0, depth - 1);
            text = i < line.Length ? line.Substring(i).Trim() : string.Empty;
            return true;
        }

        private static IReadOnlyList<ReleaseNotesSpan> ParseQuoteContent(
            string quoteText,
            List<ReleaseNotesLink> links,
            Dictionary<string, int> linkIndexByUrl)
        {
            // Cleanly transform GitHub alert markers like "[!NOTE] text" -> bold "Note" + text.
            string[] markers = { "[!NOTE]", "[!TIP]", "[!IMPORTANT]", "[!WARNING]", "[!CAUTION]" };
            string[] labels = { "Note", "Tip", "Important", "Warning", "Caution" };
            for (int m = 0; m < markers.Length; m++)
            {
                if (quoteText.StartsWith(markers[m], StringComparison.OrdinalIgnoreCase))
                {
                    string after = quoteText.Substring(markers[m].Length).TrimStart();
                    var result = new List<ReleaseNotesSpan>();
                    if (after.Length == 0)
                    {
                        result.Add(new ReleaseNotesSpan(labels[m], isBold: true));
                    }
                    else
                    {
                        result.Add(new ReleaseNotesSpan(labels[m] + ": ", isBold: true));
                        result.AddRange(ParseInline(after, links, linkIndexByUrl));
                    }
                    return CoalesceSpans(result);
                }
            }

            return ParseInline(quoteText, links, linkIndexByUrl);
        }

        private static bool TryParseBulletItem(string line, out int indentLevel, out string text)
        {
            indentLevel = 0;
            text = string.Empty;

            int spaces = CountLeadingIndent(line, out int i);
            if (i + 1 >= line.Length) return false;

            char marker = line[i];
            if (marker != '-' && marker != '*' && marker != '+')
            {
                return false;
            }

            if (line[i + 1] != ' ' && line[i + 1] != '\t')
            {
                return false;
            }

            indentLevel = spaces / 2;
            text = line.Substring(i + 2).Trim();
            return true;
        }

        private static bool TryParseNumberedItem(string line, out int indentLevel, out int listNumber, out string text)
        {
            indentLevel = 0;
            listNumber = 1;
            text = string.Empty;

            int spaces = CountLeadingIndent(line, out int i);
            int numStart = i;
            while (i < line.Length && char.IsDigit(line[i]) && (i - numStart) < 9)
            {
                i++;
            }

            if (i == numStart || i + 1 >= line.Length)
            {
                return false;
            }

            char sep = line[i];
            if (sep != '.' && sep != ')')
            {
                return false;
            }

            if (line[i + 1] != ' ' && line[i + 1] != '\t')
            {
                return false;
            }

            if (!int.TryParse(line.Substring(numStart, i - numStart), NumberStyles.None, CultureInfo.InvariantCulture, out listNumber))
            {
                listNumber = 1;
            }

            indentLevel = spaces / 2;
            text = line.Substring(i + 2).Trim();
            return true;
        }

        private static List<ReleaseNotesSpan> ParseInline(
            string text,
            List<ReleaseNotesLink> links,
            Dictionary<string, int> linkIndexByUrl)
        {
            var raw = new List<ReleaseNotesSpan>();
            ParseInlineRecursive(text, 0, text.Length, isBold: false, isItalic: false, linkUrl: null, raw, links, linkIndexByUrl);
            return CoalesceSpans(raw);
        }

        private static void ParseInlineRecursive(
            string text,
            int start,
            int end,
            bool isBold,
            bool isItalic,
            string? linkUrl,
            List<ReleaseNotesSpan> output,
            List<ReleaseNotesLink> links,
            Dictionary<string, int> linkIndexByUrl)
        {
            var plain = new StringBuilder();
            int pos = start;

            void FlushPlain()
            {
                if (plain.Length == 0) return;
                string decoded = DecodeHtmlEntities(plain.ToString());
                plain.Clear();
                if (decoded.Length > 0)
                {
                    output.Add(new ReleaseNotesSpan(decoded, isBold, isItalic, isCode: false, linkUrl: linkUrl));
                }
            }

            while (pos < end)
            {
                char c = text[pos];

                // 1. Backslash escape
                if (c == '\\' && pos + 1 < end && IsEscapableMarkdownChar(text[pos + 1]))
                {
                    plain.Append(text[pos + 1]);
                    pos += 2;
                    continue;
                }

                // 2. Inline code span (`...` or ``...``)
                if (c == '`')
                {
                    int tickCount = CountRun(text, pos, end, '`');
                    int closeIdx = FindClosingBackticks(text, pos + tickCount, end, tickCount);
                    if (closeIdx >= 0)
                    {
                        FlushPlain();
                        string code = text.Substring(pos + tickCount, closeIdx - (pos + tickCount));
                        if (code.Length >= 2 && code[0] == ' ' && code[code.Length - 1] == ' ' && !IsAllSpaces(code))
                        {
                            code = code.Substring(1, code.Length - 2);
                        }
                        if (code.Length > 0)
                        {
                            output.Add(new ReleaseNotesSpan(code, isBold, isItalic, isCode: true, linkUrl: linkUrl));
                        }
                        pos = closeIdx + tickCount;
                        continue;
                    }
                }

                // 3. Inline image: ![alt](url) -> renders alt text cleanly without raw syntax
                if (c == '!' && pos + 1 < end && text[pos + 1] == '[')
                {
                    if (TryParseMarkdownLink(text, pos + 1, end, out int labelStart, out int labelEnd, out _, out int afterLink))
                    {
                        FlushPlain();
                        if (labelEnd > labelStart)
                        {
                            ParseInlineRecursive(text, labelStart, labelEnd, isBold, isItalic, linkUrl, output, links, linkIndexByUrl);
                        }
                        pos = afterLink;
                        continue;
                    }
                }

                // 4. Markdown link: [label](url)
                if (c == '[' && linkUrl == null)
                {
                    if (TryParseMarkdownLink(text, pos, end, out int labelStart, out int labelEnd, out string rawUrl, out int afterLink))
                    {
                        FlushPlain();
                        string cleanUrl = DecodeHtmlEntities(rawUrl.Trim());
                        string? safeUrl = IsAllowedLinkUrl(cleanUrl) ? cleanUrl : null;

                        var labelSpans = new List<ReleaseNotesSpan>();
                        if (labelEnd > labelStart)
                        {
                            ParseInlineRecursive(text, labelStart, labelEnd, isBold, isItalic, safeUrl, labelSpans, links, linkIndexByUrl);
                        }

                        string labelPlain = ConcatSpanText(labelSpans).Trim();
                        if (labelSpans.Count == 0 && safeUrl != null)
                        {
                            output.Add(new ReleaseNotesSpan(safeUrl, isBold, isItalic, isCode: false, linkUrl: safeUrl));
                            RegisterLink(links, linkIndexByUrl, safeUrl, safeUrl);
                        }
                        else
                        {
                            output.AddRange(labelSpans);
                            if (safeUrl != null)
                            {
                                RegisterLink(links, linkIndexByUrl, labelPlain.Length > 0 ? labelPlain : safeUrl, safeUrl);
                            }
                        }

                        pos = afterLink;
                        continue;
                    }
                }

                // 5. Autolink <https://...> or simple inline HTML tags (<br>, <a href="...">)
                if (c == '<')
                {
                    if (linkUrl == null && TryParseAutolink(text, pos, end, out string autoUrl, out int afterAuto))
                    {
                        FlushPlain();
                        string cleanUrl = DecodeHtmlEntities(autoUrl);
                        output.Add(new ReleaseNotesSpan(cleanUrl, isBold, isItalic, isCode: false, linkUrl: cleanUrl));
                        RegisterLink(links, linkIndexByUrl, cleanUrl, cleanUrl);
                        pos = afterAuto;
                        continue;
                    }

                    if (TryParseBreakTag(text, pos, end, out int afterBr))
                    {
                        if (plain.Length > 0 && plain[plain.Length - 1] != ' ')
                        {
                            plain.Append(' ');
                        }
                        pos = afterBr;
                        continue;
                    }

                    if (linkUrl == null && TryParseHtmlAnchor(text, pos, end, out string href, out int innerStart, out int innerEnd, out int afterAnchor))
                    {
                        FlushPlain();
                        string cleanHref = DecodeHtmlEntities(href.Trim());
                        string? safeHref = IsAllowedLinkUrl(cleanHref) ? cleanHref : null;
                        var anchorSpans = new List<ReleaseNotesSpan>();
                        ParseInlineRecursive(text, innerStart, innerEnd, isBold, isItalic, safeHref, anchorSpans, links, linkIndexByUrl);
                        string anchorLabel = ConcatSpanText(anchorSpans).Trim();
                        if (anchorSpans.Count == 0 && safeHref != null)
                        {
                            output.Add(new ReleaseNotesSpan(safeHref, isBold, isItalic, isCode: false, linkUrl: safeHref));
                            RegisterLink(links, linkIndexByUrl, safeHref, safeHref);
                        }
                        else
                        {
                            output.AddRange(anchorSpans);
                            if (safeHref != null)
                            {
                                RegisterLink(links, linkIndexByUrl, anchorLabel.Length > 0 ? anchorLabel : safeHref, safeHref);
                            }
                        }
                        pos = afterAnchor;
                        continue;
                    }
                }

                // 6. Bare URL (https://... or http://...)
                if (linkUrl == null && (c == 'h' || c == 'H') && StartsWithHttpScheme(text, pos, end))
                {
                    if (TryParseBareUrl(text, pos, end, out string bareUrl, out int afterUrl))
                    {
                        FlushPlain();
                        string cleanUrl = DecodeHtmlEntities(bareUrl);
                        output.Add(new ReleaseNotesSpan(cleanUrl, isBold, isItalic, isCode: false, linkUrl: cleanUrl));
                        RegisterLink(links, linkIndexByUrl, cleanUrl, cleanUrl);
                        pos = afterUrl;
                        continue;
                    }
                }

                // 7. Strikethrough (~~...~~) — strip raw tildes cleanly
                if (c == '~' && pos + 1 < end && text[pos + 1] == '~')
                {
                    int closeStrike = FindSimpleDelimiter(text, pos + 2, end, '~', 2);
                    if (closeStrike > pos + 2)
                    {
                        FlushPlain();
                        ParseInlineRecursive(text, pos + 2, closeStrike, isBold, isItalic, linkUrl, output, links, linkIndexByUrl);
                        pos = closeStrike + 2;
                        continue;
                    }
                }

                // 8. Bold / Italic / Bold+Italic (* and _)
                if (c == '*' || c == '_')
                {
                    int run = CountRun(text, pos, end, c);
                    int tryMax = Math.Min(run, 3);
                    bool matched = false;

                    for (int len = tryMax; len >= 1; len--)
                    {
                        if (!CanOpenEmphasis(text, pos, end, c, len, start))
                        {
                            continue;
                        }

                        int closeIdx = FindClosingEmphasis(text, pos + len, end, c, len);
                        if (closeIdx > pos + len)
                        {
                            FlushPlain();
                            bool nextBold = isBold || len >= 2;
                            bool nextItalic = isItalic || len == 1 || len == 3;
                            ParseInlineRecursive(text, pos + len, closeIdx, nextBold, nextItalic, linkUrl, output, links, linkIndexByUrl);
                            pos = closeIdx + len;
                            matched = true;
                            break;
                        }
                    }

                    if (matched)
                    {
                        continue;
                    }
                }

                plain.Append(c);
                pos++;
            }

            FlushPlain();
        }

        private static bool CanOpenEmphasis(string text, int pos, int end, char delim, int len, int sliceStart)
        {
            if (pos + len >= end) return false;
            char after = text[pos + len];
            if (char.IsWhiteSpace(after)) return false;

            if (delim == '_' && pos > sliceStart && char.IsLetterOrDigit(text[pos - 1]))
            {
                return false;
            }

            return true;
        }

        private static bool CanCloseEmphasis(string text, int closePos, int end, char delim, int len, int contentStart)
        {
            if (closePos <= contentStart) return false;
            char before = text[closePos - 1];
            if (char.IsWhiteSpace(before)) return false;

            if (delim == '_' && closePos + len < end && char.IsLetterOrDigit(text[closePos + len]))
            {
                return false;
            }

            return true;
        }

        private static int FindClosingEmphasis(string text, int contentStart, int end, char delim, int len)
        {
            int i = contentStart;
            int openInnerLen = 0;

            while (i < end)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < end && IsEscapableMarkdownChar(text[i + 1]))
                {
                    i += 2;
                    continue;
                }

                if (c == '`')
                {
                    int ticks = CountRun(text, i, end, '`');
                    int closeTicks = FindClosingBackticks(text, i + ticks, end, ticks);
                    if (closeTicks >= 0)
                    {
                        i = closeTicks + ticks;
                        continue;
                    }
                    i += ticks;
                    continue;
                }

                if (c == '[' && TryParseMarkdownLink(text, i, end, out _, out _, out _, out int afterLink))
                {
                    i = afterLink;
                    continue;
                }

                if (c == delim)
                {
                    int run = CountRun(text, i, end, delim);

                    if (run == len && openInnerLen == 0 && CanCloseEmphasis(text, i, end, delim, len, contentStart))
                    {
                        return i;
                    }

                    if (len == 2 && run == 1)
                    {
                        if (openInnerLen == 1 && CanCloseEmphasis(text, i, end, delim, 1, contentStart))
                        {
                            openInnerLen = 0;
                        }
                        else if (openInnerLen == 0 && CanOpenEmphasis(text, i, end, delim, 1, contentStart))
                        {
                            openInnerLen = 1;
                        }
                    }
                    else if (len == 1 && run == 2)
                    {
                        if (openInnerLen == 2 && CanCloseEmphasis(text, i, end, delim, 2, contentStart))
                        {
                            openInnerLen = 0;
                        }
                        else if (openInnerLen == 0 && CanOpenEmphasis(text, i, end, delim, 2, contentStart))
                        {
                            openInnerLen = 2;
                        }
                    }
                    else if (run > len)
                    {
                        // Handle combined closing runs such as "**bold *and italic***" or "*italic **and bold***".
                        // Require non-whitespace before the entire run (at index i) so an opening run like " ***bar"
                        // is never misread as a closing delimiter.
                        if (openInnerLen > 0 &&
                            run == len + openInnerLen &&
                            CanCloseEmphasis(text, i, end, delim, run, contentStart))
                        {
                            return i + (run - len);
                        }
                    }

                    i += run;
                    continue;
                }

                i++;
            }

            return -1;
        }

        private static int FindSimpleDelimiter(string text, int contentStart, int end, char delim, int len)
        {
            if (contentStart >= end || char.IsWhiteSpace(text[contentStart]))
            {
                return -1;
            }

            int i = contentStart;
            while (i < end)
            {
                if (text[i] == '\\' && i + 1 < end)
                {
                    i += 2;
                    continue;
                }

                if (text[i] == '`')
                {
                    int ticks = CountRun(text, i, end, '`');
                    int closeTicks = FindClosingBackticks(text, i + ticks, end, ticks);
                    i = closeTicks >= 0 ? closeTicks + ticks : i + ticks;
                    continue;
                }

                if (text[i] == delim)
                {
                    int run = CountRun(text, i, end, delim);
                    if (run >= len && i > contentStart && !char.IsWhiteSpace(text[i - 1]))
                    {
                        return i;
                    }
                    i += run;
                    continue;
                }

                i++;
            }

            return -1;
        }

        private static int FindClosingBackticks(string text, int start, int end, int tickCount)
        {
            int i = start;
            while (i < end)
            {
                if (text[i] == '`')
                {
                    int run = CountRun(text, i, end, '`');
                    if (run == tickCount)
                    {
                        return i;
                    }
                    i += run;
                    continue;
                }
                i++;
            }
            return -1;
        }

        private static bool TryParseMarkdownLink(
            string text,
            int openBracket,
            int end,
            out int labelStart,
            out int labelEnd,
            out string url,
            out int afterLink)
        {
            labelStart = 0;
            labelEnd = 0;
            url = string.Empty;
            afterLink = openBracket;

            if (openBracket >= end || text[openBracket] != '[')
            {
                return false;
            }

            int depth = 1;
            int i = openBracket + 1;
            while (i < end && depth > 0)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < end)
                {
                    i += 2;
                    continue;
                }
                if (c == '`')
                {
                    int ticks = CountRun(text, i, end, '`');
                    int closeTicks = FindClosingBackticks(text, i + ticks, end, ticks);
                    i = closeTicks >= 0 ? closeTicks + ticks : i + ticks;
                    continue;
                }
                if (c == '[')
                {
                    depth++;
                }
                else if (c == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        break;
                    }
                }
                i++;
            }

            if (depth != 0 || i + 1 >= end || text[i + 1] != '(')
            {
                return false;
            }

            labelStart = openBracket + 1;
            labelEnd = i;

            int u = i + 2;
            while (u < end && (text[u] == ' ' || text[u] == '\t'))
            {
                u++;
            }

            if (u >= end) return false;

            if (text[u] == '<')
            {
                int closeAngle = text.IndexOf('>', u + 1);
                if (closeAngle < 0 || closeAngle >= end)
                {
                    return false;
                }

                string innerUrl = text.Substring(u + 1, closeAngle - (u + 1)).Trim();
                int closeParen = FindLinkClosingParen(text, closeAngle + 1, end);
                if (closeParen < 0)
                {
                    return false;
                }

                url = innerUrl;
                afterLink = closeParen + 1;
                return url.Length > 0;
            }

            int urlStart = u;
            int parenDepth = 0;
            int urlEnd = -1;
            int finalParen = -1;

            while (u < end)
            {
                char c = text[u];
                if (c == '\\' && u + 1 < end)
                {
                    u += 2;
                    continue;
                }
                if (c == '(')
                {
                    parenDepth++;
                }
                else if (c == ')')
                {
                    if (parenDepth == 0)
                    {
                        if (urlEnd < 0) urlEnd = u;
                        finalParen = u;
                        break;
                    }
                    parenDepth--;
                }
                else if ((c == ' ' || c == '\t') && parenDepth == 0)
                {
                    urlEnd = u;
                    finalParen = FindLinkClosingParen(text, u + 1, end);
                    break;
                }
                u++;
            }

            if (finalParen < 0 || urlEnd <= urlStart)
            {
                return false;
            }

            url = text.Substring(urlStart, urlEnd - urlStart).Trim();
            afterLink = finalParen + 1;
            return url.Length > 0;
        }

        private static int FindLinkClosingParen(string text, int start, int end)
        {
            int i = start;
            char quote = '\0';
            while (i < end)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < end)
                {
                    i += 2;
                    continue;
                }
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    i++;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    quote = c;
                    i++;
                    continue;
                }
                if (c == ')')
                {
                    return i;
                }
                if (c == ' ' || c == '\t')
                {
                    i++;
                    continue;
                }
                return -1;
            }
            return -1;
        }

        private static bool TryParseAutolink(string text, int start, int end, out string url, out int after)
        {
            url = string.Empty;
            after = start;

            int close = text.IndexOf('>', start + 1);
            if (close < 0 || close >= end)
            {
                return false;
            }

            string candidate = text.Substring(start + 1, close - (start + 1));
            if (candidate.Length == 0 || candidate.IndexOfAny(new[] { ' ', '\t', '<', '>' }) >= 0)
            {
                return false;
            }

            if (!IsAllowedLinkUrl(candidate))
            {
                return false;
            }

            url = candidate;
            after = close + 1;
            return true;
        }

        private static bool TryParseBreakTag(string text, int start, int end, out int after)
        {
            after = start;
            int close = text.IndexOf('>', start + 1);
            if (close < 0 || close >= end || close - start > 10)
            {
                return false;
            }

            string inner = text.Substring(start + 1, close - (start + 1)).Trim();
            if (string.Equals(inner, "br", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(inner, "br/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(inner, "br /", StringComparison.OrdinalIgnoreCase))
            {
                after = close + 1;
                return true;
            }
            return false;
        }

        private static bool TryParseHtmlAnchor(
            string text,
            int start,
            int end,
            out string href,
            out int innerStart,
            out int innerEnd,
            out int after)
        {
            href = string.Empty;
            innerStart = 0;
            innerEnd = 0;
            after = start;

            if (start + 3 >= end || (text[start + 1] != 'a' && text[start + 1] != 'A') || !char.IsWhiteSpace(text[start + 2]))
            {
                return false;
            }

            int openTagEnd = text.IndexOf('>', start + 2);
            if (openTagEnd < 0 || openTagEnd >= end)
            {
                return false;
            }

            string attrs = text.Substring(start + 2, openTagEnd - (start + 2));
            int hrefIdx = attrs.IndexOf("href", StringComparison.OrdinalIgnoreCase);
            if (hrefIdx < 0) return false;

            int eq = attrs.IndexOf('=', hrefIdx + 4);
            if (eq < 0) return false;

            int q = eq + 1;
            while (q < attrs.Length && char.IsWhiteSpace(attrs[q])) q++;
            if (q >= attrs.Length || (attrs[q] != '"' && attrs[q] != '\'')) return false;

            char quoteChar = attrs[q];
            int qEnd = attrs.IndexOf(quoteChar, q + 1);
            if (qEnd <= q + 1) return false;

            int closeTagStart = text.IndexOf("</a>", openTagEnd + 1, end - (openTagEnd + 1), StringComparison.OrdinalIgnoreCase);
            if (closeTagStart < 0) return false;

            href = attrs.Substring(q + 1, qEnd - (q + 1));
            innerStart = openTagEnd + 1;
            innerEnd = closeTagStart;
            after = closeTagStart + 4;
            return true;
        }

        private static bool StartsWithHttpScheme(string text, int pos, int end)
        {
            int remaining = end - pos;
            if (remaining >= 8 && string.Compare(text, pos, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0)
            {
                return true;
            }
            return remaining >= 7 && string.Compare(text, pos, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static bool TryParseBareUrl(string text, int start, int end, out string url, out int after)
        {
            url = string.Empty;
            after = start;

            int i = start;
            while (i < end)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c) || c == '<' || c == '>' || c == '"' || c == '[' || c == ']' || c == '`')
                {
                    break;
                }
                i++;
            }

            int trimmedEnd = i;
            while (trimmedEnd > start)
            {
                char last = text[trimmedEnd - 1];
                if (last == '.' || last == ',' || last == ';' || last == ':' || last == '!' || last == '?' || last == '\'' || last == '"')
                {
                    trimmedEnd--;
                    continue;
                }

                if (last == ')' && HasExcessClosing(text, start, trimmedEnd, '(', ')'))
                {
                    trimmedEnd--;
                    continue;
                }

                if (last == '}' && HasExcessClosing(text, start, trimmedEnd, '{', '}'))
                {
                    trimmedEnd--;
                    continue;
                }

                break;
            }

            string candidate = text.Substring(start, trimmedEnd - start);
            int minLen = candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 9 : 8;
            if (candidate.Length < minLen)
            {
                return false;
            }

            url = candidate;
            after = trimmedEnd;
            return true;
        }

        private static bool HasExcessClosing(string text, int start, int end, char open, char close)
        {
            int opens = 0;
            int closes = 0;
            for (int i = start; i < end; i++)
            {
                if (text[i] == open) opens++;
                else if (text[i] == close) closes++;
            }
            return closes > opens;
        }

        private static bool IsAllowedLinkUrl(string url)
        {
            return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        }

        private static void RegisterLink(
            List<ReleaseNotesLink> links,
            Dictionary<string, int> indexByUrl,
            string label,
            string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;

            string trimmedUrl = url.Trim();
            string trimmedLabel = string.IsNullOrWhiteSpace(label) ? trimmedUrl : label.Trim();

            if (indexByUrl.TryGetValue(trimmedUrl, out int existingIdx))
            {
                // Keep first occurrence order, but upgrade a bare URL label when a descriptive label appears.
                var existing = links[existingIdx];
                bool existingIsBare = string.Equals(existing.Label, existing.Url, StringComparison.OrdinalIgnoreCase);
                bool newIsDescriptive = !string.Equals(trimmedLabel, trimmedUrl, StringComparison.OrdinalIgnoreCase);
                if (existingIsBare && newIsDescriptive)
                {
                    links[existingIdx] = new ReleaseNotesLink(trimmedLabel, existing.Url);
                }
                return;
            }

            indexByUrl[trimmedUrl] = links.Count;
            links.Add(new ReleaseNotesLink(trimmedLabel, trimmedUrl));
        }

        private static List<ReleaseNotesSpan> CoalesceSpans(List<ReleaseNotesSpan> input)
        {
            var result = new List<ReleaseNotesSpan>(input.Count);
            for (int i = 0; i < input.Count; i++)
            {
                var span = input[i];
                if (span.Text.Length == 0) continue;

                if (result.Count > 0)
                {
                    var prev = result[result.Count - 1];
                    if (prev.IsBold == span.IsBold &&
                        prev.IsItalic == span.IsItalic &&
                        prev.IsCode == span.IsCode &&
                        string.Equals(prev.LinkUrl, span.LinkUrl, StringComparison.Ordinal))
                    {
                        result[result.Count - 1] = new ReleaseNotesSpan(
                            prev.Text + span.Text,
                            prev.IsBold,
                            prev.IsItalic,
                            prev.IsCode,
                            prev.LinkUrl);
                        continue;
                    }
                }

                result.Add(span);
            }
            return result;
        }

        private static string ConcatSpanText(IReadOnlyList<ReleaseNotesSpan> spans)
        {
            if (spans.Count == 0) return string.Empty;
            if (spans.Count == 1) return spans[0].Text;
            var sb = new StringBuilder();
            for (int i = 0; i < spans.Count; i++)
            {
                sb.Append(spans[i].Text);
            }
            return sb.ToString();
        }

        private static int CountRun(string text, int start, int end, char ch)
        {
            int i = start;
            while (i < end && text[i] == ch)
            {
                i++;
            }
            return i - start;
        }

        private static bool IsAllSpaces(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != ' ') return false;
            }
            return true;
        }

        private static bool IsEscapableMarkdownChar(char c) =>
            c == '\\' || c == '`' || c == '*' || c == '_' ||
            c == '{' || c == '}' || c == '[' || c == ']' ||
            c == '(' || c == ')' || c == '#' || c == '+' ||
            c == '-' || c == '.' || c == '!' || c == '>' ||
            c == '|' || c == '~';

        private static string DecodeHtmlEntities(string text)
        {
            if (text.IndexOf('&') < 0)
            {
                return text;
            }

            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '&')
                {
                    int semi = text.IndexOf(';', i + 1);
                    if (semi > i + 1 && semi - i <= 12)
                    {
                        string entity = text.Substring(i + 1, semi - (i + 1));
                        string? decoded = DecodeSingleEntity(entity);
                        if (decoded != null)
                        {
                            sb.Append(decoded);
                            i = semi + 1;
                            continue;
                        }
                    }
                }

                sb.Append(text[i]);
                i++;
            }

            return sb.ToString();
        }

        private static string? DecodeSingleEntity(string entity)
        {
            switch (entity)
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
                case "nbsp": return " ";
                case "ndash": return "-";
                case "mdash": return "-";
                case "hellip": return "...";
            }

            if (entity.Length >= 2 && entity[0] == '#')
            {
                int codePoint;
                bool parsed;
                if (entity[1] == 'x' || entity[1] == 'X')
                {
                    parsed = int.TryParse(entity.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out codePoint);
                }
                else
                {
                    parsed = int.TryParse(entity.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out codePoint);
                }

                if (parsed && codePoint > 0 && codePoint <= 0x10FFFF && (codePoint < 0xD800 || codePoint > 0xDFFF))
                {
                    return char.ConvertFromUtf32(codePoint);
                }
            }

            return null;
        }
    }
}
