using System;
using System.Text;
using System.Text.RegularExpressions;

namespace MilkiDeliveryAccess.Core.Text
{
    /// <summary>
    /// Cleans Unity / TextMeshPro rich-text tags, entities, and typographic quirks into clean speech text.
    /// Safely handles DialogueBubble's &lt;color=#0000&gt; typewriter hiding trick.
    /// </summary>
    public static class TextSanitizer
    {
        private static readonly Regex BreakTagRegex = new Regex(
            @"<\s*br\s*/?\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Matches TMP/Unity rich-text tags like <color=#0000>, </color>, <b>, <sprite="foo" index=0>, <size=120%>, etc.
        private static readonly Regex RichTextTagRegex = new Regex(
            @"<(?:/?(?:b|i|u|s|sub|sup|nobr|noparse|lowercase|uppercase|smallcaps|allcaps|color|alpha|size|font|font-weight|align|cspace|mspace|indent|line-height|line-indent|margin|mark|pos|rotate|space|sprite|style|voffset|width|link|gradient|material|page|quad)(?:\s*=[^<>]*|\s+[^<>]*)?|\s*#[0-9a-fA-F]{3,8})\s*/?>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex HiddenTypewriterSplitRegex = new Regex(
            @"<color\s*=\s*#(?:0000|00000000)\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex HorizontalWhitespaceRegex = new Regex(
            @"[ \t\u00A0\u200B\uFEFF]+",
            RegexOptions.Compiled);

        private static readonly Regex MultipleNewlinesRegex = new Regex(
            @"\n{2,}",
            RegexOptions.Compiled);

        /// <summary>
        /// Cleans rich-text markup and normalizes whitespace/punctuation for screen reader output.
        /// Keeps the full dialogue line even when TMP typewriter hiding (&lt;color=#0000&gt;) is active.
        /// </summary>
        public static string Sanitize(string? raw, bool collapseNewlines = false)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            string text = raw!;
            text = text.Replace("\r\n", "\n").Replace("\r", "\n");
            text = BreakTagRegex.Replace(text, "\n");
            text = RichTextTagRegex.Replace(text, string.Empty);
            text = DecodeEntities(text);
            text = NormalizeTypography(text);

            // Clean per-line whitespace
            if (collapseNewlines)
            {
                text = text.Replace('\n', ' ');
                text = HorizontalWhitespaceRegex.Replace(text, " ").Trim();
                return text;
            }

            var lines = text.Split('\n');
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                string cleanedLine = HorizontalWhitespaceRegex.Replace(lines[i], " ").Trim();
                if (cleanedLine.Length == 0)
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
                    {
                        sb.Append('\n');
                    }
                    continue;
                }

                if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
                {
                    sb.Append('\n');
                }
                sb.Append(cleanedLine);
            }

            string result = MultipleNewlinesRegex.Replace(sb.ToString(), "\n").Trim();
            return result;
        }

        /// <summary>
        /// Extracts only the currently visible prefix before DialogueBubble's &lt;color=#0000&gt; hidden tail.
        /// </summary>
        public static string ExtractVisibleTypewriterPrefix(string? raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            var match = HiddenTypewriterSplitRegex.Match(raw!);
            string prefix = match.Success ? raw!.Substring(0, match.Index) : raw!;
            return Sanitize(prefix, collapseNewlines: false);
        }

        /// <summary>
        /// Normalizes a cleaned string into a canonical lookup form for dictionary matching.
        /// </summary>
        public static string NormalizeForLookup(string? raw)
        {
            return Sanitize(raw, collapseNewlines: true);
        }

        private static string DecodeEntities(string text)
        {
            if (text.IndexOf('&') < 0)
            {
                return text;
            }

            return text
                .Replace("&nbsp;", " ")
                .Replace("&amp;", "&")
                .Replace("&lt;", "<")
                .Replace("&gt;", ">")
                .Replace("&quot;", "\"")
                .Replace("&#39;", "'")
                .Replace("&apos;", "'");
        }

        private static string NormalizeTypography(string text)
        {
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\u2018':
                    case '\u2019':
                    case '\u02BC':
                        sb.Append('\'');
                        break;
                    case '\u201C':
                    case '\u201D':
                        sb.Append('"');
                        break;
                    case '\u2026':
                        sb.Append("...");
                        break;
                    case '\u2013':
                    case '\u2014':
                        sb.Append('-');
                        break;
                    case '\u00A0':
                        sb.Append(' ');
                        break;
                    case '\u200B':
                    case '\uFEFF':
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
