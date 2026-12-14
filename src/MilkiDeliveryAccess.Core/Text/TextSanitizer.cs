using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace MilkiDeliveryAccess.Core.Text
{
    /// <summary>
    /// Cleans Unity / TextMeshPro rich-text tags, entities, and typographic quirks into clean speech text.
    /// Safely handles DialogueBubble's &lt;color=#0000&gt; typewriter hiding trick and provides
    /// language-aware sentence joining and punctuation normalization.
    /// </summary>
    public static class TextSanitizer
    {
        private static readonly HashSet<string> NonAsciiPeriodLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "th", // Thai
            "lo", // Lao
            "km", // Khmer
            "my", // Burmese / Myanmar
            "ja", // Japanese
            "zh", // Chinese
            "bo", // Tibetan
            "dz", // Dzongkha
            "hi", // Hindi
            "mr", // Marathi
            "ne", // Nepali
            "sa", // Sanskrit
            "bn", // Bengali
            "as", // Assamese
            "pa", // Punjabi
            "gu", // Gujarati
            "or", // Odia
            "am", // Amharic
            "ti"  // Tigrinya
        };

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

        // Collapses accidental double dots (..) into a single dot (.) while preserving intentional ellipses (...).
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(
            @"(?<!\.)\.\.(?!\.)",
            RegexOptions.Compiled);

        // Removes a redundant trailing single period after !, ?, :, ;, or , (e.g. "!.", "?.", ":.", ";.", ",.").
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(
            @"([!?:;,])\s*\.(?!\.)",
            RegexOptions.Compiled);

        // Removes stray sentence-boundary ASCII periods in languages that do not use '.' (e.g. Thai),
        // while preserving ellipses (...), decimal numbers (12.5), version numbers (v1.1.0), filenames (.exe),
        // and the standard Thai o'clock abbreviation "น.".
        private static readonly Regex StrayNonAsciiLangPeriodRegex = new Regex(
            @"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)",
            RegexOptions.Compiled);

        /// <summary>
        /// Returns true if the given language uses ASCII '.' as a sentence terminator (e.g. English, French, Russian),
        /// or false for languages that do not (e.g. Thai, Lao, Khmer, Burmese, Japanese, Chinese).
        /// </summary>
        public static bool UsesAsciiPeriod(string? langCode)
        {
            if (string.IsNullOrWhiteSpace(langCode))
            {
                return true;
            }

            string trimmed = langCode!.Trim();
            int sepIdx = trimmed.IndexOfAny(new[] { '-', '_' });
            string primary = sepIdx > 0 ? trimmed.Substring(0, sepIdx) : trimmed;
            return !NonAsciiPeriodLanguages.Contains(primary);
        }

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
        /// Sanitizes and normalizes speech text according to the active language:
        /// collapses accidental double periods (..) while preserving ellipses (...),
        /// eliminates redundant punctuation combos (!., ?., :., ;., ,.),
        /// and strips stray sentence-ending ASCII periods in languages that do not use ASCII periods (such as Thai).
        /// </summary>
        public static string NormalizeForSpeech(string? text, string? langCode = null)
        {
            string cleaned = Sanitize(text, collapseNewlines: true);
            if (cleaned.Length == 0)
            {
                return string.Empty;
            }

            // First fix accidental double periods and punctuation+period combos iteratively.
            cleaned = AccidentalDoublePeriodRegex.Replace(cleaned, ".");
            cleaned = RedundantPeriodAfterPunctRegex.Replace(cleaned, "$1");
            cleaned = AccidentalDoublePeriodRegex.Replace(cleaned, ".");

            if (!UsesAsciiPeriod(langCode))
            {
                cleaned = StrayNonAsciiLangPeriodRegex.Replace(cleaned, string.Empty);
                cleaned = HorizontalWhitespaceRegex.Replace(cleaned, " ").Trim();
            }

            return cleaned;
        }

        /// <summary>
        /// Joins multiple speech fragments into a clean, natural announcement for the target language.
        /// Never produces double periods (..) or redundant punctuation (!., ?., :.).
        /// For languages that do not use ASCII periods (such as Thai), joins parts with spaces and never appends '.'.
        /// </summary>
        public static string JoinSentences(string? langCode, params string?[]? parts)
        {
            if (parts == null || parts.Length == 0)
            {
                return string.Empty;
            }

            var normalizedParts = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = NormalizeForSpeech(parts[i], langCode);
                if (part.Length > 0)
                {
                    normalizedParts.Add(part);
                }
            }

            if (normalizedParts.Count == 0)
            {
                return string.Empty;
            }

            if (normalizedParts.Count == 1)
            {
                return normalizedParts[0];
            }

            bool usePeriod = UsesAsciiPeriod(langCode);
            var sb = new StringBuilder();
            for (int i = 0; i < normalizedParts.Count; i++)
            {
                string part = normalizedParts[i];
                sb.Append(part);

                if (i < normalizedParts.Count - 1)
                {
                    if (!usePeriod)
                    {
                        sb.Append(' ');
                    }
                    else
                    {
                        char lastChar = part[part.Length - 1];
                        if (HasTrailingClausePunctuation(lastChar))
                        {
                            sb.Append(' ');
                        }
                        else
                        {
                            sb.Append(". ");
                        }
                    }
                }
            }

            return NormalizeForSpeech(sb.ToString(), langCode);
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

        private static bool HasTrailingClausePunctuation(char c)
        {
            return c == '.' ||
                   c == '!' ||
                   c == '?' ||
                   c == ':' ||
                   c == ';' ||
                   c == ',' ||
                   c == '\u2026' || // ellipsis
                   c == '\u3002' || // CJK full stop
                   c == '\uFF01' || // fullwidth !
                   c == '\uFF1F';   // fullwidth ?
        }

        private static string DecodeEntities(string text)
        {
            if (text.IndexOf('&') < 0)
            {
                return text;
            }

            return text
                .Replace("&nbsp;", " ")
                .Replace("&lt;", "<")
                .Replace("&gt;", ">")
                .Replace("&quot;", "\"")
                .Replace("&#39;", "'")
                .Replace("&apos;", "'")
                .Replace("&amp;", "&");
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
