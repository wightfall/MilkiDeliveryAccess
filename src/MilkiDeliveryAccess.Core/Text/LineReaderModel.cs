using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;

namespace MilkiDeliveryAccess.Core.Text
{
    /// <summary>
    /// Result returned by <see cref="LineReaderModel"/> line navigation operations.
    /// </summary>
    public readonly struct LineReadResult
    {
        public string Announcement { get; }
        public string LineText { get; }
        public int Index { get; }
        public int Count { get; }
        public bool Moved { get; }
        public bool Repeated { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }

        public bool HasSpeech => !string.IsNullOrEmpty(Announcement);

        public LineReadResult(
            string announcement,
            string lineText,
            int index,
            int count,
            bool moved = false,
            bool repeated = false,
            bool hitBoundary = false,
            bool wrapped = false)
        {
            Announcement = announcement ?? string.Empty;
            LineText = lineText ?? string.Empty;
            Index = index;
            Count = count;
            Moved = moved;
            Repeated = repeated;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
        }

        public static LineReadResult Empty => new LineReadResult(string.Empty, string.Empty, -1, 0);
    }

    /// <summary>
    /// Pure, engine-agnostic line-by-line text reader model for reading dialogue, letters,
    /// receipts, summaries, milk results, and interaction popups with Up/Down/Home/End keys.
    /// - When <see cref="Count"/> is 1, <see cref="MoveNext"/>, <see cref="MovePrevious"/>,
    ///   <see cref="First"/>, and <see cref="Last"/> always repeat that single line cleanly
    ///   (<see cref="LineReadResult.Repeated"/> = true) without a position suffix or boundary error.
    /// - When <see cref="Count"/> is greater than 1, steps line by line respecting
    ///   <see cref="WrapNavigation"/> and <see cref="AnnouncePositions"/> (appending localized
    ///   <c>mod.line_reader.position</c> such as "Line 2 of 5").
    /// </summary>
    public sealed class LineReaderModel
    {
        // Splits sentences ending in . ! ? when followed by whitespace (avoids splitting decimals like 1.5).
        private static readonly Regex SentenceSplitRegex = new Regex(
            @"(?<=[.!?])(?<!\b\d\.)\s+(?=\S)",
            RegexOptions.Compiled);

        // Splits inline dash bullet items like "expect: - Bus stops - New recipes" into separate lines.
        private static readonly Regex InlineBulletSplitRegex = new Regex(
            @"\s+-\s+(?=\S)",
            RegexOptions.Compiled);

        private readonly List<string> _lines = new List<string>();
        private int _index = -1;

        public IReadOnlyList<string> Lines => _lines;
        public int CurrentIndex => _index;
        public int Count => _lines.Count;
        public bool HasLines => _lines.Count > 0;
        public bool WrapNavigation { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;

        public LineReaderModel(bool wrapNavigation = true, bool announcePositions = true)
        {
            WrapNavigation = wrapNavigation;
            AnnouncePositions = announcePositions;
        }

        public void Clear()
        {
            _lines.Clear();
            _index = -1;
        }

        /// <summary>
        /// Replaces stored lines by splitting each raw item on line breaks, normalizing for the
        /// active language via <see cref="TextSanitizer"/>, and discarding empty lines.
        /// </summary>
        /// <param name="keepPosition">True when the same text is only set again in another language.</param>
        public void SetLines(
            IEnumerable<string>? rawLines,
            string langCode = "en",
            bool splitInlineBullets = false,
            bool keepPosition = false)
        {
            int previous = _index;
            _lines.Clear();
            _index = -1;
            ParseNormalizedLines(rawLines, _lines, langCode, splitInlineBullets, splitSingleLineSentences: false);

            if (_lines.Count > 0)
            {
                _index = keepPosition && previous > 0 ? Math.Min(previous, _lines.Count - 1) : 0;
            }
        }

        /// <summary>
        /// Replaces stored lines from a single text block. Preserves explicit newlines and <c>&lt;br&gt;</c>
        /// tags; when <paramref name="splitSingleLineSentences"/> is true and only one line exists,
        /// splits multi-sentence paragraphs and inline bullet points into separate readable lines.
        /// </summary>
        public void SetText(string? rawText, string langCode = "en", bool splitSingleLineSentences = false)
        {
            _lines.Clear();
            _index = -1;
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }

            ParseNormalizedLines(
                new[] { rawText! },
                _lines,
                langCode,
                splitInlineBullets: splitSingleLineSentences,
                splitSingleLineSentences: splitSingleLineSentences);

            if (_lines.Count > 0)
            {
                _index = 0;
            }
        }

        internal static void ParseNormalizedLines(
            IEnumerable<string>? rawLines,
            List<string> destination,
            string langCode,
            bool splitInlineBullets,
            bool splitSingleLineSentences)
        {
            destination.Clear();
            if (rawLines == null)
            {
                return;
            }

            foreach (string raw in rawLines)
            {
                AddNormalizedSegments(raw, destination, langCode, splitInlineBullets);
            }

            if (splitSingleLineSentences && destination.Count == 1)
            {
                string single = destination[0];
                string[] sentences = SentenceSplitRegex.Split(single);
                if (sentences.Length > 1)
                {
                    destination.Clear();
                    for (int i = 0; i < sentences.Length; i++)
                    {
                        string cleaned = TextSanitizer.NormalizeForSpeech(sentences[i], langCode);
                        if (cleaned.Length > 0)
                        {
                            destination.Add(cleaned);
                        }
                    }
                    if (destination.Count == 0 && single.Length > 0)
                    {
                        destination.Add(single);
                    }
                }
            }
        }

        public LineReadResult MoveNext(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_lines.Count == 0)
            {
                return LineReadResult.Empty;
            }

            if (_lines.Count == 1)
            {
                _index = 0;
                return new LineReadResult(
                    announcement: _lines[0],
                    lineText: _lines[0],
                    index: 0,
                    count: 1,
                    moved: false,
                    repeated: true);
            }

            if (_index < 0 || _index >= _lines.Count)
            {
                _index = 0;
                return BuildMultiLineResult(loc, moved: true);
            }

            if (_index + 1 < _lines.Count)
            {
                _index++;
                return BuildMultiLineResult(loc, moved: true);
            }

            if (WrapNavigation)
            {
                _index = 0;
                return BuildMultiLineResult(loc, moved: true, wrapped: true);
            }

            return BuildMultiLineResult(loc, moved: false, hitBoundary: true);
        }

        public LineReadResult MovePrevious(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_lines.Count == 0)
            {
                return LineReadResult.Empty;
            }

            if (_lines.Count == 1)
            {
                _index = 0;
                return new LineReadResult(
                    announcement: _lines[0],
                    lineText: _lines[0],
                    index: 0,
                    count: 1,
                    moved: false,
                    repeated: true);
            }

            if (_index < 0 || _index >= _lines.Count)
            {
                _index = _lines.Count - 1;
                return BuildMultiLineResult(loc, moved: true);
            }

            if (_index > 0)
            {
                _index--;
                return BuildMultiLineResult(loc, moved: true);
            }

            if (WrapNavigation)
            {
                _index = _lines.Count - 1;
                return BuildMultiLineResult(loc, moved: true, wrapped: true);
            }

            return BuildMultiLineResult(loc, moved: false, hitBoundary: true);
        }

        public LineReadResult First(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_lines.Count == 0)
            {
                return LineReadResult.Empty;
            }

            if (_lines.Count == 1)
            {
                _index = 0;
                return new LineReadResult(
                    announcement: _lines[0],
                    lineText: _lines[0],
                    index: 0,
                    count: 1,
                    moved: false,
                    repeated: true);
            }

            bool alreadyFirst = _index == 0;
            _index = 0;
            return BuildMultiLineResult(loc, moved: !alreadyFirst, hitBoundary: alreadyFirst);
        }

        public LineReadResult Last(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_lines.Count == 0)
            {
                return LineReadResult.Empty;
            }

            if (_lines.Count == 1)
            {
                _index = 0;
                return new LineReadResult(
                    announcement: _lines[0],
                    lineText: _lines[0],
                    index: 0,
                    count: 1,
                    moved: false,
                    repeated: true);
            }

            int last = _lines.Count - 1;
            bool alreadyLast = _index == last;
            _index = last;
            return BuildMultiLineResult(loc, moved: !alreadyLast, hitBoundary: alreadyLast);
        }

        public LineReadResult Current(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_lines.Count == 0)
            {
                return LineReadResult.Empty;
            }

            if (_index < 0 || _index >= _lines.Count)
            {
                _index = 0;
            }

            if (_lines.Count == 1)
            {
                return new LineReadResult(
                    announcement: _lines[0],
                    lineText: _lines[0],
                    index: 0,
                    count: 1,
                    moved: false,
                    repeated: true);
            }

            return BuildMultiLineResult(loc, moved: false, repeated: true);
        }

        private LineReadResult BuildMultiLineResult(
            LocalizationManager loc,
            bool moved,
            bool repeated = false,
            bool hitBoundary = false,
            bool wrapped = false)
        {
            string line = _lines[_index];
            string announcement = AnnouncePositions
                ? TextSanitizer.JoinSentences(
                    loc.CurrentLanguage,
                    line,
                    loc.T("mod.line_reader.position", _index + 1, _lines.Count))
                : line;

            return new LineReadResult(
                announcement: announcement,
                lineText: line,
                index: _index,
                count: _lines.Count,
                moved: moved,
                repeated: repeated,
                hitBoundary: hitBoundary,
                wrapped: wrapped);
        }

        private static void AddNormalizedSegments(string? raw, List<string> destination, string langCode, bool splitInlineBullets)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string sanitized = TextSanitizer.Sanitize(raw, collapseNewlines: false);
            if (sanitized.Length == 0)
            {
                return;
            }

            string[] parts = sanitized.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0)
                {
                    continue;
                }

                if (splitInlineBullets && InlineBulletSplitRegex.IsMatch(part))
                {
                    string[] bullets = InlineBulletSplitRegex.Split(part);
                    for (int b = 0; b < bullets.Length; b++)
                    {
                        string cleanedBullet = TextSanitizer.NormalizeForSpeech(bullets[b], langCode);
                        if (cleanedBullet.Length > 0)
                        {
                            destination.Add(cleanedBullet);
                        }
                    }
                    continue;
                }

                string cleaned = TextSanitizer.NormalizeForSpeech(part, langCode);
                if (cleaned.Length > 0)
                {
                    destination.Add(cleaned);
                }
            }
        }
    }
}
