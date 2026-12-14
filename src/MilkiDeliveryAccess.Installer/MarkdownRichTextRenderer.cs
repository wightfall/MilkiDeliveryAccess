using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Updating;

namespace MilkiDeliveryAccess.Installer
{
    /// <summary>
    /// Renders parsed <see cref="ReleaseNotesDocument"/> structures into a read-only WinForms
    /// <see cref="RichTextBox"/> using styled typography (bold headings, bullets, numbered lists,
    /// inline code, quotes, links) with zero raw Markdown symbols.
    /// </summary>
    internal static class MarkdownRichTextRenderer
    {
        public static bool IsSafeExternalUrl(string? url)
        {
            return TryGetSafeExternalUri(url, out _);
        }

        private static bool TryGetSafeExternalUri(string? url, out Uri? uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsed))
            {
                return false;
            }

            bool safe = string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parsed.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase);
            if (!safe)
            {
                return false;
            }

            uri = parsed;
            return true;
        }

        public static bool TryOpenSafeUrl(string? url, out string? error, string? invalidSchemeMessage = null)
        {
            if (!TryGetSafeExternalUri(url, out Uri? uri) || uri == null)
            {
                error = string.IsNullOrWhiteSpace(invalidSchemeMessage)
                    ? "Unsupported or invalid URL scheme."
                    : invalidSchemeMessage;
                return false;
            }

            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                });
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void RenderPlainMessage(RichTextBox rtb, string message, Font baseFont)
        {
            if (rtb == null || rtb.IsDisposed) return;

            rtb.SuspendLayout();
            try
            {
                rtb.Clear();
                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;
                rtb.SelectionColor = SystemColors.ControlText;
                rtb.SelectionFont = baseFont;
                rtb.AppendText(message ?? string.Empty);
                rtb.SelectionStart = 0;
                rtb.SelectionLength = 0;
            }
            finally
            {
                rtb.ResumeLayout();
            }
        }

        public static void RenderSummary(
            RichTextBox rtb,
            string headerLine,
            string? markdown,
            string emptyFallback,
            Font baseFont,
            int maxLines = 18)
        {
            if (rtb == null || rtb.IsDisposed) return;

            bool highContrast = SystemInformation.HighContrast;
            ReleaseNotesDocument doc = MarkdownReleaseNotesParser.Parse(markdown);

            using var headerFont = new Font(baseFont.FontFamily, baseFont.Size + 0.5f, FontStyle.Bold);

            rtb.SuspendLayout();
            try
            {
                rtb.Clear();
                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;
                rtb.SelectionColor = SystemColors.ControlText;
                rtb.SelectionFont = headerFont;
                rtb.AppendText(headerLine);

                if (doc.Blocks.Count == 0)
                {
                    rtb.AppendText(Environment.NewLine);
                    rtb.SelectionFont = baseFont;
                    rtb.SelectionColor = highContrast ? SystemColors.ControlText : SystemColors.GrayText;
                    rtb.AppendText(emptyFallback);
                }
                else
                {
                    // Reserve 1 line for the header so the inline summary stays concise and respects maxLines.
                    int remainingLines = Math.Max(2, maxLines - 1);
                    rtb.AppendText(Environment.NewLine);
                    AppendBlocksCore(rtb, doc, baseFont, highContrast, maxLines: remainingLines, compact: true);
                }

                rtb.SelectionStart = 0;
                rtb.SelectionLength = 0;
            }
            finally
            {
                rtb.ResumeLayout();
            }
        }

        public static void RenderFullReleaseNotes(
            RichTextBox rtb,
            string titleLine,
            string? publishedLine,
            string assetsHeaderLine,
            string[] assetLines,
            ReleaseNotesDocument doc,
            string emptyFallback,
            Font baseFont)
        {
            if (rtb == null || rtb.IsDisposed) return;

            bool highContrast = SystemInformation.HighContrast;
            Color mutedColor = highContrast ? SystemColors.ControlText : SystemColors.GrayText;

            using var titleFont = new Font(baseFont.FontFamily, baseFont.Size + 4.5f, FontStyle.Bold);
            using var metaFont = new Font(baseFont.FontFamily, Math.Max(8.5f, baseFont.Size - 0.5f), FontStyle.Regular);
            using var metaBoldFont = new Font(baseFont.FontFamily, Math.Max(8.5f, baseFont.Size - 0.5f), FontStyle.Bold);

            rtb.SuspendLayout();
            try
            {
                rtb.Clear();
                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;

                rtb.SelectionFont = titleFont;
                rtb.SelectionColor = SystemColors.ControlText;
                rtb.AppendText(titleLine);
                rtb.AppendText(Environment.NewLine);

                if (!string.IsNullOrWhiteSpace(publishedLine))
                {
                    rtb.SelectionFont = metaFont;
                    rtb.SelectionColor = mutedColor;
                    rtb.AppendText(publishedLine!);
                    rtb.AppendText(Environment.NewLine);
                }

                rtb.SelectionFont = metaBoldFont;
                rtb.SelectionColor = mutedColor;
                rtb.AppendText(assetsHeaderLine);
                rtb.AppendText(Environment.NewLine);

                if (assetLines != null && assetLines.Length > 0)
                {
                    rtb.SelectionFont = metaFont;
                    rtb.SelectionColor = mutedColor;
                    for (int i = 0; i < assetLines.Length; i++)
                    {
                        rtb.SelectionIndent = 14;
                        rtb.SelectionHangingIndent = 12;
                        rtb.AppendText("\u2022 " + assetLines[i]);
                        rtb.AppendText(Environment.NewLine);
                    }
                }

                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;
                rtb.AppendText(Environment.NewLine);

                if (doc.Blocks.Count == 0)
                {
                    rtb.SelectionFont = baseFont;
                    rtb.SelectionColor = mutedColor;
                    rtb.AppendText(emptyFallback);
                }
                else
                {
                    AppendBlocksCore(rtb, doc, baseFont, highContrast, maxLines: null, compact: false);
                }

                rtb.SelectionStart = 0;
                rtb.SelectionLength = 0;
            }
            finally
            {
                rtb.ResumeLayout();
            }
        }

        private static void AppendBlocksCore(
            RichTextBox rtb,
            ReleaseNotesDocument doc,
            Font baseFont,
            bool highContrast,
            int? maxLines,
            bool compact)
        {
            float baseSize = baseFont.Size;
            float h1Size = compact ? baseSize + 1.5f : baseSize + 3.5f;
            float h2Size = compact ? baseSize + 1.0f : baseSize + 2.0f;
            float h3Size = compact ? baseSize + 0.25f : baseSize + 0.75f;
            float codeSize = Math.Max(8.5f, baseSize - 0.5f);

            using var h1Font = new Font(baseFont.FontFamily, h1Size, FontStyle.Bold);
            using var h2Font = new Font(baseFont.FontFamily, h2Size, FontStyle.Bold);
            using var h3Font = new Font(baseFont.FontFamily, h3Size, FontStyle.Bold);
            using var boldFont = new Font(baseFont.FontFamily, baseSize, FontStyle.Bold);
            using var italicFont = new Font(baseFont.FontFamily, baseSize, FontStyle.Italic);
            using var boldItalicFont = new Font(baseFont.FontFamily, baseSize, FontStyle.Bold | FontStyle.Italic);
            using var linkFont = new Font(baseFont.FontFamily, baseSize, FontStyle.Underline);
            using var linkBoldFont = new Font(baseFont.FontFamily, baseSize, FontStyle.Bold | FontStyle.Underline);
            using var codeFont = CreateMonospaceFont(codeSize, FontStyle.Regular);
            using var codeBoldFont = CreateMonospaceFont(codeSize, FontStyle.Bold);

            Color normalColor = SystemColors.ControlText;
            Color quoteColor = highContrast ? SystemColors.ControlText : Color.FromArgb(72, 72, 82);
            Color codeColor = highContrast ? SystemColors.ControlText : Color.FromArgb(24, 68, 122);
            Color linkColor = highContrast ? SystemColors.ControlText : SystemColors.HotTrack;

            int linesWritten = 0;
            bool truncated = false;
            bool firstBlock = true;
            ReleaseNotesBlock? prev = null;

            for (int i = 0; i < doc.Blocks.Count; i++)
            {
                var block = doc.Blocks[i];

                if (block.Kind == ReleaseNotesBlockKind.Divider)
                {
                    if (!firstBlock && prev?.Kind != ReleaseNotesBlockKind.Divider)
                    {
                        if (maxLines.HasValue && linesWritten >= maxLines.Value - 1)
                        {
                            truncated = true;
                            break;
                        }
                        rtb.SelectionIndent = 0;
                        rtb.SelectionHangingIndent = 0;
                        rtb.AppendText(Environment.NewLine);
                        linesWritten++;
                    }
                    prev = block;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(block.PlainText))
                {
                    continue;
                }

                if (maxLines.HasValue && linesWritten >= maxLines.Value - 1 && HasMoreContentBlocks(doc.Blocks, i + 1))
                {
                    truncated = true;
                    break;
                }

                if (!firstBlock)
                {
                    rtb.AppendText(Environment.NewLine);
                    bool needBlankLine = ShouldInsertBlankLine(prev, block, compact);
                    if (needBlankLine)
                    {
                        if (!maxLines.HasValue || linesWritten + 2 < maxLines.Value)
                        {
                            rtb.SelectionIndent = 0;
                            rtb.SelectionHangingIndent = 0;
                            rtb.AppendText(Environment.NewLine);
                            linesWritten++;
                        }
                    }
                }

                firstBlock = false;
                linesWritten++;

                switch (block.Kind)
                {
                    case ReleaseNotesBlockKind.Heading1:
                        rtb.SelectionIndent = 0;
                        rtb.SelectionHangingIndent = 0;
                        AppendSpans(rtb, block.Spans, h1Font, h1Font, h1Font, h1Font, linkBoldFont, linkBoldFont, codeBoldFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;

                    case ReleaseNotesBlockKind.Heading2:
                        rtb.SelectionIndent = 0;
                        rtb.SelectionHangingIndent = 0;
                        AppendSpans(rtb, block.Spans, h2Font, h2Font, h2Font, h2Font, linkBoldFont, linkBoldFont, codeBoldFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;

                    case ReleaseNotesBlockKind.Heading3:
                        rtb.SelectionIndent = 0;
                        rtb.SelectionHangingIndent = 0;
                        AppendSpans(rtb, block.Spans, h3Font, h3Font, h3Font, h3Font, linkBoldFont, linkBoldFont, codeBoldFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;

                    case ReleaseNotesBlockKind.BulletItem:
                        rtb.SelectionIndent = 14 + block.IndentLevel * 18;
                        rtb.SelectionHangingIndent = 12;
                        rtb.SelectionFont = baseFont;
                        rtb.SelectionColor = normalColor;
                        rtb.AppendText("\u2022 ");
                        AppendSpans(rtb, block.Spans, baseFont, boldFont, italicFont, boldItalicFont, linkFont, linkBoldFont, codeFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;

                    case ReleaseNotesBlockKind.NumberedItem:
                        rtb.SelectionIndent = 14 + block.IndentLevel * 18;
                        rtb.SelectionHangingIndent = 18;
                        rtb.SelectionFont = boldFont;
                        rtb.SelectionColor = normalColor;
                        rtb.AppendText((block.ListNumber ?? 1).ToString(CultureInfo.InvariantCulture) + ". ");
                        AppendSpans(rtb, block.Spans, baseFont, boldFont, italicFont, boldItalicFont, linkFont, linkBoldFont, codeFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;

                    case ReleaseNotesBlockKind.Quote:
                        rtb.SelectionIndent = 20 + block.IndentLevel * 14;
                        rtb.SelectionHangingIndent = 0;
                        AppendSpans(rtb, block.Spans, italicFont, boldFont, italicFont, boldItalicFont, linkFont, linkBoldFont, codeFont, codeBoldFont, quoteColor, codeColor, linkColor);
                        break;

                    default:
                        rtb.SelectionIndent = IsCodeOnlyBlock(block) ? 16 + block.IndentLevel * 14 : block.IndentLevel * 14;
                        rtb.SelectionHangingIndent = 0;
                        AppendSpans(rtb, block.Spans, baseFont, boldFont, italicFont, boldItalicFont, linkFont, linkBoldFont, codeFont, codeBoldFont, normalColor, codeColor, linkColor);
                        break;
                }

                prev = block;
            }

            if (truncated)
            {
                rtb.SelectionIndent = 0;
                rtb.SelectionHangingIndent = 0;
                rtb.SelectionFont = baseFont;
                rtb.SelectionColor = highContrast ? normalColor : SystemColors.GrayText;
                rtb.AppendText(Environment.NewLine + "...");
            }
        }

        private static void AppendSpans(
            RichTextBox rtb,
            System.Collections.Generic.IReadOnlyList<ReleaseNotesSpan> spans,
            Font regular,
            Font bold,
            Font italic,
            Font boldItalic,
            Font link,
            Font linkBold,
            Font code,
            Font codeBold,
            Color defaultColor,
            Color codeColor,
            Color linkColor)
        {
            for (int s = 0; s < spans.Count; s++)
            {
                var span = spans[s];
                if (string.IsNullOrEmpty(span.Text)) continue;

                if (span.IsCode)
                {
                    rtb.SelectionFont = span.IsBold ? codeBold : code;
                    rtb.SelectionColor = span.LinkUrl != null ? linkColor : codeColor;
                }
                else if (span.LinkUrl != null)
                {
                    rtb.SelectionFont = span.IsBold ? linkBold : link;
                    rtb.SelectionColor = linkColor;
                }
                else if (span.IsBold && span.IsItalic)
                {
                    rtb.SelectionFont = boldItalic;
                    rtb.SelectionColor = defaultColor;
                }
                else if (span.IsBold)
                {
                    rtb.SelectionFont = bold;
                    rtb.SelectionColor = defaultColor;
                }
                else if (span.IsItalic)
                {
                    rtb.SelectionFont = italic;
                    rtb.SelectionColor = defaultColor;
                }
                else
                {
                    rtb.SelectionFont = regular;
                    rtb.SelectionColor = defaultColor;
                }

                rtb.AppendText(span.Text);
            }
        }

        private static bool ShouldInsertBlankLine(ReleaseNotesBlock? prev, ReleaseNotesBlock cur, bool compact)
        {
            if (prev == null || prev.Kind == ReleaseNotesBlockKind.Divider)
            {
                return false;
            }

            bool curHeading = IsHeading(cur.Kind);
            bool prevHeading = IsHeading(prev.Kind);
            if (curHeading)
            {
                return !compact || !prevHeading;
            }
            if (prevHeading)
            {
                return false;
            }

            bool prevList = prev.Kind == ReleaseNotesBlockKind.BulletItem || prev.Kind == ReleaseNotesBlockKind.NumberedItem;
            bool curList = cur.Kind == ReleaseNotesBlockKind.BulletItem || cur.Kind == ReleaseNotesBlockKind.NumberedItem;
            if (prevList && curList) return false;
            if (IsCodeOnlyBlock(prev) && IsCodeOnlyBlock(cur)) return false;
            if (prev.Kind == ReleaseNotesBlockKind.Quote && cur.Kind == ReleaseNotesBlockKind.Quote) return false;

            return !compact;
        }

        private static bool IsHeading(ReleaseNotesBlockKind kind) =>
            kind == ReleaseNotesBlockKind.Heading1 ||
            kind == ReleaseNotesBlockKind.Heading2 ||
            kind == ReleaseNotesBlockKind.Heading3;

        private static bool IsCodeOnlyBlock(ReleaseNotesBlock block) =>
            block.Kind == ReleaseNotesBlockKind.Paragraph &&
            block.Spans.Count == 1 &&
            block.Spans[0].IsCode;

        private static bool HasMoreContentBlocks(System.Collections.Generic.IReadOnlyList<ReleaseNotesBlock> blocks, int startIndex)
        {
            for (int i = startIndex; i < blocks.Count; i++)
            {
                if (blocks[i].Kind != ReleaseNotesBlockKind.Divider && !string.IsNullOrWhiteSpace(blocks[i].PlainText))
                {
                    return true;
                }
            }
            return false;
        }

        private static Font CreateMonospaceFont(float size, FontStyle style)
        {
            try
            {
                return new Font("Consolas", size, style);
            }
            catch
            {
                return new Font(FontFamily.GenericMonospace, size, style);
            }
        }
    }
}
