using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// Categories for the gameplay-only categorized Message Buffer.
    /// </summary>
    public enum BufferCategory
    {
        All = 0,
        Dialogue = 1,
        Quests = 2,
        Deliveries = 3,
        Travel = 4,
        TimeAndStatus = 5
    }

    /// <summary>
    /// Immutable entry recorded inside <see cref="MessageBufferModel"/>.
    /// </summary>
    public sealed class BufferEntry
    {
        public string Text { get; }
        public BufferCategory Category { get; }
        public DateTime TimestampUtc { get; }

        public BufferEntry(string text, BufferCategory category, DateTime? timestampUtc = null)
        {
            Text = text ?? string.Empty;
            Category = category;
            TimestampUtc = timestampUtc.HasValue
                ? (timestampUtc.Value.Kind == DateTimeKind.Utc ? timestampUtc.Value : timestampUtc.Value.ToUniversalTime())
                : DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Result returned by <see cref="MessageBufferModel"/> message and category navigation operations.
    /// </summary>
    public readonly struct BufferMoveResult
    {
        public string Announcement { get; }
        public bool Moved { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }
        public bool IsEmpty { get; }
        public BufferCategory Category { get; }
        public BufferEntry? Entry { get; }

        public BufferMoveResult(
            string announcement,
            bool moved,
            bool hitBoundary,
            bool wrapped,
            bool isEmpty,
            BufferCategory category = BufferCategory.All,
            BufferEntry? entry = null)
        {
            Announcement = announcement ?? string.Empty;
            Moved = moved;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
            IsEmpty = isEmpty;
            Category = category;
            Entry = entry;
        }
    }

    /// <summary>
    /// Pure, testable state machine for the gameplay-only categorized Message Buffer.
    /// Maintains independent capped lists and review cursors per <see cref="BufferCategory"/>,
    /// recording each added gameplay event into both its own category and <see cref="BufferCategory.All"/>.
    /// Keyboard bindings (in Demo): <c>,</c>/<c>.</c> (prev/next message), <c>Shift+,</c>/<c>Shift+.</c> (first/last message),
    /// <c>[</c>/<c>]</c> (prev/next category), <c>Shift+[</c>/<c>Shift+]</c> (first/last category).
    /// Controller bindings (in Demo): Right Stick Up/Down (prev/next message), Right Stick Left/Right (prev/next category),
    /// <c>LT + Right Stick</c> (first/last).
    /// </summary>
    public sealed class MessageBufferModel
    {
        public const int DefaultCapacityPerCategory = 200;

        public static readonly IReadOnlyList<BufferCategory> AllCategories = new[]
        {
            BufferCategory.All,
            BufferCategory.Dialogue,
            BufferCategory.Quests,
            BufferCategory.Deliveries,
            BufferCategory.Travel,
            BufferCategory.TimeAndStatus
        };

        private readonly Dictionary<BufferCategory, List<BufferEntry>> _buckets;
        private readonly Dictionary<BufferCategory, int> _cursors;

        public int CapacityPerCategory { get; }
        public BufferCategory ActiveCategory { get; private set; } = BufferCategory.All;
        public bool WrapNavigation { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;
        public bool LastHitBoundary { get; private set; }
        public bool LastWrapped { get; private set; }

        public int CurrentIndex => _cursors[ActiveCategory];
        public int CurrentCount => _buckets[ActiveCategory].Count;
        public BufferEntry? CurrentEntry
        {
            get
            {
                var list = _buckets[ActiveCategory];
                int idx = _cursors[ActiveCategory];
                return idx >= 0 && idx < list.Count ? list[idx] : null;
            }
        }

        public MessageBufferModel(
            int capacityPerCategory = DefaultCapacityPerCategory,
            bool wrapNavigation = true,
            bool announcePositions = true)
        {
            if (capacityPerCategory <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacityPerCategory), "Capacity must be greater than zero.");
            }

            CapacityPerCategory = capacityPerCategory;
            WrapNavigation = wrapNavigation;
            AnnouncePositions = announcePositions;

            _buckets = new Dictionary<BufferCategory, List<BufferEntry>>(AllCategories.Count);
            _cursors = new Dictionary<BufferCategory, int>(AllCategories.Count);
            for (int i = 0; i < AllCategories.Count; i++)
            {
                var cat = AllCategories[i];
                _buckets[cat] = new List<BufferEntry>();
                _cursors[cat] = -1;
            }
        }

        /// <summary>
        /// Appends a gameplay message into <paramref name="category"/> and also into <see cref="BufferCategory.All"/>
        /// (when <paramref name="category"/> is not <see cref="BufferCategory.All"/>).
        /// Trims/normalizes text, ignores null/whitespace, skips consecutive duplicates in the same category,
        /// enforces <see cref="CapacityPerCategory"/>, and preserves active review cursors safely.
        /// Returns true if recorded in at least one bucket.
        /// </summary>
        public bool Add(
            BufferCategory category,
            string? text,
            DateTime? timestampUtc = null,
            string? langCode = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            BufferCategory normalizedCat = NormalizeCategory(category);
            string cleaned = langCode != null
                ? TextSanitizer.NormalizeForSpeech(text, langCode)
                : TextSanitizer.Sanitize(text, collapseNewlines: true);
            if (cleaned.Length == 0)
            {
                return false;
            }

            var entry = new BufferEntry(cleaned, normalizedCat, timestampUtc ?? DateTime.UtcNow);

            if (normalizedCat == BufferCategory.All)
            {
                return AppendToBucket(BufferCategory.All, entry);
            }

            bool addedToCat = AppendToBucket(normalizedCat, entry);
            if (!addedToCat)
            {
                return false;
            }

            // Record into All as well, avoiding consecutive duplicate entries in All.
            AppendToBucket(BufferCategory.All, entry);
            return true;
        }

        /// <summary>
        /// Clears all category buffers and resets every per-category cursor to <c>-1</c>.
        /// </summary>
        public void Clear(bool resetActiveCategory = false)
        {
            for (int i = 0; i < AllCategories.Count; i++)
            {
                var cat = AllCategories[i];
                _buckets[cat].Clear();
                _cursors[cat] = -1;
            }

            if (resetActiveCategory)
            {
                ActiveCategory = BufferCategory.All;
            }

            LastHitBoundary = false;
            LastWrapped = false;
        }

        public void SetCategory(BufferCategory category)
        {
            ActiveCategory = NormalizeCategory(category);
            LastHitBoundary = false;
            LastWrapped = false;
        }

        public IReadOnlyList<BufferEntry> GetEntries(BufferCategory category) =>
            _buckets[NormalizeCategory(category)];

        public int GetCount(BufferCategory category) =>
            _buckets[NormalizeCategory(category)].Count;

        public int GetCursor(BufferCategory category) =>
            _cursors[NormalizeCategory(category)];

        public BufferMoveResult PreviousMessage(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepMessage(-1, loc);
        }

        public BufferMoveResult NextMessage(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepMessage(1, loc);
        }

        public BufferMoveResult FirstMessage(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var list = _buckets[ActiveCategory];
            if (list.Count == 0)
            {
                LastHitBoundary = true;
                LastWrapped = false;
                return new BufferMoveResult(
                    FormatEmptyMessageAnnouncement(loc),
                    moved: false,
                    hitBoundary: true,
                    wrapped: false,
                    isEmpty: true,
                    category: ActiveCategory);
            }

            int prev = _cursors[ActiveCategory];
            bool moved = prev != 0;
            _cursors[ActiveCategory] = 0;
            LastHitBoundary = !moved;
            LastWrapped = false;

            return new BufferMoveResult(
                FormatCurrentMessageAnnouncement(loc),
                moved: moved,
                hitBoundary: LastHitBoundary,
                wrapped: false,
                isEmpty: false,
                category: ActiveCategory,
                entry: list[0]);
        }

        public BufferMoveResult LastMessage(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var list = _buckets[ActiveCategory];
            if (list.Count == 0)
            {
                LastHitBoundary = true;
                LastWrapped = false;
                return new BufferMoveResult(
                    FormatEmptyMessageAnnouncement(loc),
                    moved: false,
                    hitBoundary: true,
                    wrapped: false,
                    isEmpty: true,
                    category: ActiveCategory);
            }

            int lastIdx = list.Count - 1;
            int prev = _cursors[ActiveCategory];
            bool moved = prev != lastIdx;
            _cursors[ActiveCategory] = lastIdx;
            LastHitBoundary = !moved;
            LastWrapped = false;

            return new BufferMoveResult(
                FormatCurrentMessageAnnouncement(loc),
                moved: moved,
                hitBoundary: LastHitBoundary,
                wrapped: false,
                isEmpty: false,
                category: ActiveCategory,
                entry: list[lastIdx]);
        }

        public BufferMoveResult PreviousCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepCategory(-1, loc);
        }

        public BufferMoveResult NextCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepCategory(1, loc);
        }

        public BufferMoveResult FirstCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return JumpCategory(0, loc);
        }

        public BufferMoveResult LastCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return JumpCategory(AllCategories.Count - 1, loc);
        }

        public string FormatCategoryAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            string catName = GetCategoryName(ActiveCategory, loc);
            int catIdx = GetCategoryIndex(ActiveCategory);
            int catTotal = AllCategories.Count;
            int count = _buckets[ActiveCategory].Count;

            string raw;
            if (count == 0)
            {
                raw = AnnouncePositions
                    ? loc.T("buffer.category_empty", catName, catIdx + 1, catTotal)
                    : loc.T("buffer.category_empty_no_pos", catName);
            }
            else if (count == 1)
            {
                raw = AnnouncePositions
                    ? loc.T("buffer.category_header_single", catName, catIdx + 1, catTotal)
                    : loc.T("buffer.category_header_single_no_pos", catName);
            }
            else
            {
                raw = AnnouncePositions
                    ? loc.T("buffer.category_header", catName, catIdx + 1, catTotal, count)
                    : loc.T("buffer.category_header_no_pos", catName, count);
            }

            return TextSanitizer.NormalizeForSpeech(raw, loc.CurrentLanguage);
        }

        public string FormatCurrentMessageAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            var list = _buckets[ActiveCategory];
            int idx = _cursors[ActiveCategory];
            if (list.Count == 0 || idx < 0 || idx >= list.Count)
            {
                return FormatEmptyMessageAnnouncement(loc);
            }

            string text = TextSanitizer.NormalizeForSpeech(list[idx].Text, loc.CurrentLanguage);
            if (!AnnouncePositions)
            {
                return text;
            }

            string pos = loc.T("buffer.message_position", idx + 1, list.Count);
            return TextSanitizer.JoinSentences(loc.CurrentLanguage, text, pos);
        }

        public static string GetCategoryNameKey(BufferCategory category) => category switch
        {
            BufferCategory.All => "buffer.cat.All",
            BufferCategory.Dialogue => "buffer.cat.Dialogue",
            BufferCategory.Quests => "buffer.cat.Quests",
            BufferCategory.Deliveries => "buffer.cat.Deliveries",
            BufferCategory.Travel => "buffer.cat.Travel",
            BufferCategory.TimeAndStatus => "buffer.cat.TimeAndStatus",
            _ => "buffer.cat.All"
        };

        public static string GetCategoryName(BufferCategory category, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return TextSanitizer.NormalizeForSpeech(loc.T(GetCategoryNameKey(category)), loc.CurrentLanguage);
        }

        private bool AppendToBucket(BufferCategory bucket, BufferEntry entry)
        {
            var list = _buckets[bucket];
            if (list.Count > 0 && string.Equals(list[list.Count - 1].Text, entry.Text, StringComparison.Ordinal))
            {
                return false;
            }

            int cursor = _cursors[bucket];
            bool wasEmpty = list.Count == 0;
            bool wasUnset = cursor < 0;
            bool wasAtNewest = !wasEmpty && cursor == list.Count - 1;

            list.Add(entry);

            if (list.Count > CapacityPerCategory)
            {
                list.RemoveAt(0);
                if (!wasAtNewest && cursor > 0)
                {
                    cursor--;
                }
                else if (!wasAtNewest && cursor == 0)
                {
                    cursor = 0;
                }
            }

            if (wasEmpty || wasUnset || wasAtNewest)
            {
                cursor = list.Count - 1;
            }
            else if (cursor >= list.Count)
            {
                cursor = list.Count - 1;
            }

            _cursors[bucket] = cursor;
            return true;
        }

        private BufferMoveResult StepMessage(int delta, LocalizationManager loc)
        {
            var list = _buckets[ActiveCategory];
            int count = list.Count;
            if (count == 0)
            {
                LastHitBoundary = true;
                LastWrapped = false;
                return new BufferMoveResult(
                    FormatEmptyMessageAnnouncement(loc),
                    moved: false,
                    hitBoundary: true,
                    wrapped: false,
                    isEmpty: true,
                    category: ActiveCategory);
            }

            int cur = _cursors[ActiveCategory];
            if (cur < 0 || cur >= count)
            {
                cur = delta < 0 ? count - 1 : 0;
                _cursors[ActiveCategory] = cur;
                LastHitBoundary = false;
                LastWrapped = false;
                return new BufferMoveResult(
                    FormatCurrentMessageAnnouncement(loc),
                    moved: true,
                    hitBoundary: false,
                    wrapped: false,
                    isEmpty: false,
                    category: ActiveCategory,
                    entry: list[cur]);
            }

            int next = cur + delta;
            if (next < 0 || next >= count)
            {
                if (count == 1)
                {
                    LastHitBoundary = !WrapNavigation;
                    LastWrapped = false;
                    return new BufferMoveResult(
                        FormatCurrentMessageAnnouncement(loc),
                        moved: false,
                        hitBoundary: LastHitBoundary,
                        wrapped: false,
                        isEmpty: false,
                        category: ActiveCategory,
                        entry: list[0]);
                }

                if (!WrapNavigation)
                {
                    LastHitBoundary = true;
                    LastWrapped = false;
                    return new BufferMoveResult(
                        FormatCurrentMessageAnnouncement(loc),
                        moved: false,
                        hitBoundary: true,
                        wrapped: false,
                        isEmpty: false,
                        category: ActiveCategory,
                        entry: list[cur]);
                }

                next = ((next % count) + count) % count;
                _cursors[ActiveCategory] = next;
                LastHitBoundary = false;
                LastWrapped = true;
                return new BufferMoveResult(
                    FormatCurrentMessageAnnouncement(loc),
                    moved: true,
                    hitBoundary: false,
                    wrapped: true,
                    isEmpty: false,
                    category: ActiveCategory,
                    entry: list[next]);
            }

            _cursors[ActiveCategory] = next;
            LastHitBoundary = false;
            LastWrapped = false;
            return new BufferMoveResult(
                FormatCurrentMessageAnnouncement(loc),
                moved: true,
                hitBoundary: false,
                wrapped: false,
                isEmpty: false,
                category: ActiveCategory,
                entry: list[next]);
        }

        private BufferMoveResult StepCategory(int delta, LocalizationManager loc)
        {
            int count = AllCategories.Count;
            int curIdx = GetCategoryIndex(ActiveCategory);
            int nextIdx = curIdx + delta;
            bool wrapped = false;

            if (nextIdx < 0 || nextIdx >= count)
            {
                if (!WrapNavigation)
                {
                    LastHitBoundary = true;
                    LastWrapped = false;
                    return new BufferMoveResult(
                        FormatCategoryAnnouncement(loc),
                        moved: false,
                        hitBoundary: true,
                        wrapped: false,
                        isEmpty: CurrentCount == 0,
                        category: ActiveCategory,
                        entry: CurrentEntry);
                }

                nextIdx = ((nextIdx % count) + count) % count;
                wrapped = true;
            }

            ActiveCategory = AllCategories[nextIdx];
            LastHitBoundary = false;
            LastWrapped = wrapped;
            return new BufferMoveResult(
                FormatCategoryAnnouncement(loc),
                moved: true,
                hitBoundary: false,
                wrapped: wrapped,
                isEmpty: CurrentCount == 0,
                category: ActiveCategory,
                entry: CurrentEntry);
        }

        private BufferMoveResult JumpCategory(int targetIdx, LocalizationManager loc)
        {
            int curIdx = GetCategoryIndex(ActiveCategory);
            bool moved = curIdx != targetIdx;
            ActiveCategory = AllCategories[targetIdx];
            LastHitBoundary = !moved;
            LastWrapped = false;
            return new BufferMoveResult(
                FormatCategoryAnnouncement(loc),
                moved: moved,
                hitBoundary: LastHitBoundary,
                wrapped: false,
                isEmpty: CurrentCount == 0,
                category: ActiveCategory,
                entry: CurrentEntry);
        }

        private string FormatEmptyMessageAnnouncement(LocalizationManager loc)
        {
            string catName = GetCategoryName(ActiveCategory, loc);
            return TextSanitizer.NormalizeForSpeech(
                loc.T("buffer.message_empty", catName),
                loc.CurrentLanguage);
        }

        private static BufferCategory NormalizeCategory(BufferCategory category) =>
            Enum.IsDefined(typeof(BufferCategory), category) ? category : BufferCategory.All;

        private static int GetCategoryIndex(BufferCategory category)
        {
            for (int i = 0; i < AllCategories.Count; i++)
            {
                if (AllCategories[i] == category) return i;
            }
            return 0;
        }
    }
}
