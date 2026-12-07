using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Navigation
{
    /// <summary>
    /// Immutable match outcome produced by <see cref="FirstLetterNavigator"/>.
    /// </summary>
    public readonly struct FirstLetterMatchResult
    {
        public bool Matched { get; }
        public int Index { get; }
        public bool Wrapped { get; }
        public bool HitBoundary { get; }
        public string Query { get; }

        public FirstLetterMatchResult(
            bool matched,
            int index,
            bool wrapped,
            bool hitBoundary,
            string query)
        {
            Matched = matched;
            Index = index;
            Wrapped = wrapped;
            HitBoundary = hitBoundary;
            Query = query ?? string.Empty;
        }
    }

    /// <summary>
    /// Pure, engine-agnostic first-letter and short prefix type-ahead navigator supporting
    /// English (<c>A-Z</c>, <c>0-9</c>), Thai (including leading vowels in natural keyboard input order
    /// and combining vowel/tone marks in multi-character prefixes), and any other Unicode script.
    /// </summary>
    public sealed class FirstLetterNavigator
    {
        public const int DefaultBufferTimeoutMs = 550;
        public const int MaxBufferLength = 32;

        private string _buffer = string.Empty;
        private long _lastInputTimestampMs;
        private bool _hasLastInputTime;

        private int _bufferTimeoutMs = DefaultBufferTimeoutMs;

        /// <summary>
        /// Maximum delay in milliseconds between consecutive keystrokes before the type-ahead prefix resets.
        /// Defaults to <see cref="DefaultBufferTimeoutMs"/> (550 ms).
        /// </summary>
        public int BufferTimeoutMs
        {
            get => _bufferTimeoutMs;
            set => _bufferTimeoutMs = value < 0 ? DefaultBufferTimeoutMs : value;
        }

        /// <summary>
        /// Current accumulated prefix query buffer (empty after <see cref="Reset"/> or initial construction).
        /// </summary>
        public string CurrentBuffer => _buffer;

        /// <summary>
        /// Whether a non-empty prefix buffer is currently stored.
        /// </summary>
        public bool HasActiveBuffer => _buffer.Length > 0;

        public FirstLetterNavigator(int bufferTimeoutMs = DefaultBufferTimeoutMs)
        {
            BufferTimeoutMs = bufferTimeoutMs;
        }

        /// <summary>
        /// Clears any buffered prefix and timestamp. Call on screen transitions or manual arrow navigation
        /// so stale input never interferes with subsequent typing.
        /// </summary>
        public void Reset()
        {
            _buffer = string.Empty;
            _lastInputTimestampMs = 0;
            _hasLastInputTime = false;
        }

        /// <summary>
        /// Feeds a typed character into the prefix buffer and determines the effective search query and
        /// whether matching should cycle strictly after <c>currentIndex</c>.
        /// - Starting a fresh query or repeating the same single character within <see cref="BufferTimeoutMs"/>
        ///   uses single-character cycling (<paramref name="cycleFromNext"/> = <c>true</c>).
        /// - Typing a different character within <see cref="BufferTimeoutMs"/> appends to the prefix buffer
        ///   for multi-character type-ahead starting at <c>currentIndex</c> (<paramref name="cycleFromNext"/> = <c>false</c>).
        /// </summary>
        public bool TryProcessCharacter(
            char ch,
            out string query,
            out bool cycleFromNext,
            long? timestampMs = null)
        {
            long nowMs = timestampMs ?? GetCurrentTimestampMs();
            bool withinTimeout =
                _hasLastInputTime &&
                _buffer.Length > 0 &&
                nowMs >= _lastInputTimestampMs &&
                (nowMs - _lastInputTimestampMs) <= _bufferTimeoutMs;

            if (!withinTimeout)
            {
                if (!IsNavigableCharacter(ch, allowCombiningMarks: false))
                {
                    query = string.Empty;
                    cycleFromNext = true;
                    return false;
                }

                _buffer = ch.ToString();
                _lastInputTimestampMs = nowMs;
                _hasLastInputTime = true;
                query = _buffer;
                cycleFromNext = true;
                return true;
            }

            if (!IsNavigableCharacter(ch, allowCombiningMarks: true))
            {
                query = string.Empty;
                cycleFromNext = true;
                return false;
            }

            string chStr = ch.ToString();
            if (_buffer.Length == 1 && string.Equals(_buffer, chStr, StringComparison.OrdinalIgnoreCase))
            {
                // Repeated single character (e.g. 's' then 's'): cycle to the next item starting with 's'.
                _lastInputTimestampMs = nowMs;
                query = _buffer;
                cycleFromNext = true;
                return true;
            }

            if (_buffer.Length < MaxBufferLength)
            {
                _buffer += chStr;
            }

            _lastInputTimestampMs = nowMs;
            query = _buffer;
            cycleFromNext = false;
            return true;
        }

        /// <summary>
        /// Processes a typed character against the stateful type-ahead buffer and finds the matching label index.
        /// Non-navigable characters (whitespace, punctuation, control keys) return an unmatched result with an empty query.
        /// </summary>
        public FirstLetterMatchResult HandleCharacter(
            IReadOnlyList<string> labels,
            int currentIndex,
            char ch,
            bool wrap = true,
            long? timestampMs = null)
        {
            if (!TryProcessCharacter(ch, out string query, out bool cycleFromNext, timestampMs))
            {
                return new FirstLetterMatchResult(false, -1, false, false, string.Empty);
            }

            return FindMatch(labels, currentIndex, query, cycleFromNext, wrap);
        }

        /// <summary>
        /// Stateless prefix matcher using <see cref="StringComparison.OrdinalIgnoreCase"/> after stripping
        /// rich-text tags and leading whitespace/punctuation/symbols/bullets from each label.
        /// </summary>
        /// <remarks>
        /// Using <see cref="StringComparison.OrdinalIgnoreCase"/> preserves logical keyboard input order
        /// for Thai leading vowels (e.g. <c>เ</c>, <c>แ</c>, <c>โ</c>, <c>ใ</c>, <c>ไ</c>).
        /// When <paramref name="wrap"/> is <c>false</c> and no match exists at/after the search start,
        /// if an earlier match exists in <c>0..currentIndex-1</c>, returns <c>Matched = false</c>,
        /// <c>Index = currentIndex</c>, and <c>HitBoundary = true</c> so callers can play the boundary cue
        /// without falsely announcing that no item starts with the query.
        /// </remarks>
        public static FirstLetterMatchResult FindMatch(
            IReadOnlyList<string> labels,
            int currentIndex,
            string query,
            bool cycleFromNext,
            bool wrap)
        {
            string normalizedQuery = NormalizeQuery(query);
            if (labels == null || labels.Count == 0 || normalizedQuery.Length == 0)
            {
                return new FirstLetterMatchResult(false, -1, false, false, normalizedQuery);
            }

            int count = labels.Count;
            bool hasValidCurrent = currentIndex >= 0 && currentIndex < count;

            if (!hasValidCurrent)
            {
                for (int i = 0; i < count; i++)
                {
                    if (LabelMatchesQuery(labels[i], normalizedQuery))
                    {
                        return new FirstLetterMatchResult(true, i, false, false, normalizedQuery);
                    }
                }

                return new FirstLetterMatchResult(false, -1, false, false, normalizedQuery);
            }

            int forwardStart = cycleFromNext ? currentIndex + 1 : currentIndex;
            for (int i = forwardStart; i < count; i++)
            {
                if (LabelMatchesQuery(labels[i], normalizedQuery))
                {
                    return new FirstLetterMatchResult(true, i, false, false, normalizedQuery);
                }
            }

            int firstEarlier = -1;
            for (int i = 0; i < currentIndex; i++)
            {
                if (LabelMatchesQuery(labels[i], normalizedQuery))
                {
                    firstEarlier = i;
                    break;
                }
            }

            if (firstEarlier >= 0)
            {
                if (wrap)
                {
                    return new FirstLetterMatchResult(true, firstEarlier, true, false, normalizedQuery);
                }

                return new FirstLetterMatchResult(false, currentIndex, false, true, normalizedQuery);
            }

            // When cycling forward from currentIndex and no other item matches, keep the sole match at currentIndex.
            if (cycleFromNext && LabelMatchesQuery(labels[currentIndex], normalizedQuery))
            {
                return new FirstLetterMatchResult(true, currentIndex, false, false, normalizedQuery);
            }

            return new FirstLetterMatchResult(false, -1, false, false, normalizedQuery);
        }

        /// <summary>
        /// Returns <c>true</c> for Unicode letters and digits, plus combining marks (such as Thai
        /// above/below vowels and tone marks) when <paramref name="allowCombiningMarks"/> is <c>true</c>.
        /// </summary>
        public static bool IsNavigableCharacter(char ch, bool allowCombiningMarks = false)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return true;
            }

            if (allowCombiningMarks)
            {
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                return cat == UnicodeCategory.NonSpacingMark ||
                       cat == UnicodeCategory.SpacingCombiningMark;
            }

            return false;
        }

        /// <summary>
        /// Sanitizes a UI label (removing rich-text tags/invisible characters) and strips leading
        /// whitespace, punctuation, symbols, and bullets (e.g. <c>[</c>, <c>(</c>, <c>•</c>, <c>-</c>).
        /// </summary>
        public static string NormalizeLabel(string? label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return string.Empty;
            }

            string cleaned = TextSanitizer.Sanitize(label, collapseNewlines: true);
            return StripLeadingNonLetterOrDigit(cleaned);
        }

        /// <summary>
        /// Trims whitespace and strips leading non-letter/digit characters from a search query.
        /// Preserves internal combining marks (such as Thai vowels and tone marks).
        /// </summary>
        public static string NormalizeQuery(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return string.Empty;
            }

            return StripLeadingNonLetterOrDigit(query!.Trim());
        }

        private static bool LabelMatchesQuery(string? rawLabel, string normalizedQuery)
        {
            string normalizedLabel = NormalizeLabel(rawLabel);
            return normalizedLabel.Length >= normalizedQuery.Length &&
                   normalizedLabel.StartsWith(normalizedQuery, StringComparison.OrdinalIgnoreCase);
        }

        private static string StripLeadingNonLetterOrDigit(string text)
        {
            int start = 0;
            while (start < text.Length && !char.IsLetterOrDigit(text[start]))
            {
                start++;
            }

            if (start == 0)
            {
                return text;
            }

            return start >= text.Length ? string.Empty : text.Substring(start);
        }

        private static long GetCurrentTimestampMs()
        {
            return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        }
    }
}
