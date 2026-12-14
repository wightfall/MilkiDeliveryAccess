using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Navigation
{
    /// <summary>
    /// Filter categories for the F7 World Scanner.
    /// </summary>
    public enum ScannerCategory
    {
        All = 0,
        NpcAndDelivery = 1,
        Resources = 2,
        ShopAndStations = 3,
        TravelAndExits = 4
    }

    /// <summary>
    /// Immutable snapshot of a world object discovered by the World Scanner.
    /// </summary>
    public sealed class ScannerEntry
    {
        public string Id { get; }
        public string Name { get; }
        public string TypeLabel { get; }
        public ScannerCategory Category { get; }
        public float WorldX { get; }
        public float DistanceMeters { get; }
        public RelativeDirection Direction { get; }
        public bool HasQuest { get; }
        public bool HasDelivery { get; }

        public int RoundedMeters => (int)Math.Round(Math.Max(0f, DistanceMeters), MidpointRounding.AwayFromZero);

        public ScannerEntry(
            string id,
            string name,
            string typeLabel,
            ScannerCategory category,
            float worldX,
            float distanceMeters,
            RelativeDirection direction,
            bool hasQuest = false,
            bool hasDelivery = false)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Name = name ?? string.Empty;
            TypeLabel = typeLabel ?? string.Empty;
            Category = category;
            WorldX = worldX;
            DistanceMeters = distanceMeters < 0f ? 0f : distanceMeters;
            Direction = direction;
            HasQuest = hasQuest;
            HasDelivery = hasDelivery;
        }
    }

    /// <summary>
    /// Result returned by <see cref="WorldScannerModel"/> movement and category-switching operations.
    /// </summary>
    public readonly struct ScannerMoveResult
    {
        public string Announcement { get; }
        public ScannerEntry? Entry { get; }
        public ScannerCategory Category { get; }
        public bool Moved { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }

        public ScannerMoveResult(
            string announcement,
            ScannerEntry? entry,
            ScannerCategory category,
            bool moved,
            bool hitBoundary,
            bool wrapped = false)
        {
            Announcement = announcement ?? string.Empty;
            Entry = entry;
            Category = category;
            Moved = moved;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
        }
    }

    /// <summary>
    /// Pure, testable state machine for the F7 World Scanner.
    /// Supports category filtering, cycling categories and targets with optional wrapping
    /// (wired to Mod Settings WrapMenus), boundary detection, and localized Thai-safe announcements.
    /// </summary>
    public sealed class WorldScannerModel
    {
        public static readonly IReadOnlyList<ScannerCategory> AllCategories = new[]
        {
            ScannerCategory.All,
            ScannerCategory.NpcAndDelivery,
            ScannerCategory.Resources,
            ScannerCategory.ShopAndStations,
            ScannerCategory.TravelAndExits
        };

        private readonly List<ScannerEntry> _allEntries = new List<ScannerEntry>();
        private readonly List<ScannerEntry> _filteredEntries = new List<ScannerEntry>();
        private int _currentIndex = -1;

        public ScannerCategory ActiveCategory { get; private set; } = ScannerCategory.All;
        public bool WrapNavigation { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;
        public bool AnnounceFirstLetterNoMatch { get; set; } = false;
        public bool LastHitBoundary { get; private set; }
        public bool LastWrapped { get; private set; }
        public int CurrentIndex => _currentIndex;
        public IReadOnlyList<ScannerEntry> AllEntries => _allEntries;
        public IReadOnlyList<ScannerEntry> FilteredEntries => _filteredEntries;
        public ScannerEntry? CurrentEntry =>
            _currentIndex >= 0 && _currentIndex < _filteredEntries.Count
                ? _filteredEntries[_currentIndex]
                : null;

        public WorldScannerModel(
            ScannerCategory initialCategory = ScannerCategory.All,
            bool wrapNavigation = true,
            bool announcePositions = true)
        {
            ActiveCategory = Enum.IsDefined(typeof(ScannerCategory), initialCategory)
                ? initialCategory
                : ScannerCategory.All;
            WrapNavigation = wrapNavigation;
            AnnouncePositions = announcePositions;
        }

        /// <summary>
        /// Replaces the scanned world object list, preserving the currently selected object by <see cref="ScannerEntry.Id"/>
        /// when still present in the active category filter.
        /// </summary>
        public void UpdateEntries(IEnumerable<ScannerEntry>? entries, bool sortLeftToRight = true)
        {
            string? previousId = CurrentEntry?.Id;

            _allEntries.Clear();
            if (entries != null)
            {
                if (sortLeftToRight)
                {
                    _allEntries.AddRange(NavigationMath.SortLeftToRight(entries, e => e.WorldX, e => e.Id));
                }
                else
                {
                    _allEntries.AddRange(entries);
                }
            }

            RebuildFilteredList(previousId);
        }

        public void SetCategory(ScannerCategory category)
        {
            ActiveCategory = Enum.IsDefined(typeof(ScannerCategory), category)
                ? category
                : ScannerCategory.All;
            LastHitBoundary = false;
            LastWrapped = false;
            RebuildFilteredList(preferredId: null);
        }

        public ScannerMoveResult SetCategory(ScannerCategory category, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            ScannerCategory normalized = Enum.IsDefined(typeof(ScannerCategory), category)
                ? category
                : ScannerCategory.All;
            bool changed = ActiveCategory != normalized;
            ActiveCategory = normalized;
            LastHitBoundary = false;
            LastWrapped = false;
            RebuildFilteredList(preferredId: null);

            return new ScannerMoveResult(
                FormatCategorySwitchedAnnouncement(loc),
                CurrentEntry,
                ActiveCategory,
                moved: changed,
                hitBoundary: false);
        }

        public ScannerMoveResult NextCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepCategory(delta: 1, loc);
        }

        public ScannerMoveResult PreviousCategory(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepCategory(delta: -1, loc);
        }

        public ScannerMoveResult NextItem(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepItem(delta: 1, loc);
        }

        public ScannerMoveResult PreviousItem(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepItem(delta: -1, loc);
        }

        public ScannerMoveResult FirstItem(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            LastWrapped = false;
            if (_filteredEntries.Count == 0)
            {
                LastHitBoundary = true;
                return new ScannerMoveResult(
                    FormatEmptyCategory(loc),
                    null,
                    ActiveCategory,
                    moved: false,
                    hitBoundary: true);
            }

            bool moved = _currentIndex != 0;
            _currentIndex = 0;
            LastHitBoundary = false;
            return new ScannerMoveResult(
                FormatCurrentAnnouncement(loc),
                CurrentEntry,
                ActiveCategory,
                moved: moved,
                hitBoundary: false);
        }

        public ScannerMoveResult LastItem(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            LastWrapped = false;
            if (_filteredEntries.Count == 0)
            {
                LastHitBoundary = true;
                return new ScannerMoveResult(
                    FormatEmptyCategory(loc),
                    null,
                    ActiveCategory,
                    moved: false,
                    hitBoundary: true);
            }

            int lastIdx = _filteredEntries.Count - 1;
            bool moved = _currentIndex != lastIdx;
            _currentIndex = lastIdx;
            LastHitBoundary = false;
            return new ScannerMoveResult(
                FormatCurrentAnnouncement(loc),
                CurrentEntry,
                ActiveCategory,
                moved: moved,
                hitBoundary: false);
        }

        /// <summary>
        /// Jumps to the next matching filtered target whose displayed name (or type fallback) starts with
        /// <paramref name="query"/> using <see cref="FirstLetterNavigator"/>. Respects <see cref="WrapNavigation"/>
        /// and updates <see cref="LastWrapped"/> and <see cref="LastHitBoundary"/>.
        /// </summary>
        public ScannerMoveResult FindFirstLetter(string query, LocalizationManager loc, bool cycleFromNext = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            if (_filteredEntries.Count == 0)
            {
                LastWrapped = false;
                LastHitBoundary = true;
                return new ScannerMoveResult(
                    FormatEmptyCategory(loc),
                    null,
                    ActiveCategory,
                    moved: false,
                    hitBoundary: true);
            }

            var labels = new List<string>(_filteredEntries.Count);
            for (int i = 0; i < _filteredEntries.Count; i++)
            {
                ScannerEntry entry = _filteredEntries[i];
                string cleanName = TextSanitizer.NormalizeForSpeech(entry.Name, loc.CurrentLanguage);
                if (cleanName.Length > 0)
                {
                    labels.Add(cleanName);
                }
                else
                {
                    labels.Add(TextSanitizer.NormalizeForSpeech(entry.TypeLabel, loc.CurrentLanguage));
                }
            }

            FirstLetterMatchResult match = FirstLetterNavigator.FindMatch(
                labels,
                _currentIndex,
                query,
                cycleFromNext,
                WrapNavigation);

            if (match.Matched)
            {
                bool moved = _currentIndex != match.Index;
                _currentIndex = match.Index;
                LastWrapped = match.Wrapped;
                LastHitBoundary = false;
                return new ScannerMoveResult(
                    FormatCurrentAnnouncement(loc),
                    CurrentEntry,
                    ActiveCategory,
                    moved: moved,
                    hitBoundary: false,
                    wrapped: match.Wrapped);
            }

            if (match.HitBoundary)
            {
                LastWrapped = false;
                LastHitBoundary = true;
                return new ScannerMoveResult(
                    FormatCurrentAnnouncement(loc),
                    CurrentEntry,
                    ActiveCategory,
                    moved: false,
                    hitBoundary: true,
                    wrapped: false);
            }

            LastWrapped = false;
            LastHitBoundary = false;
            string noMatchAnnouncement = (AnnounceFirstLetterNoMatch && match.Query.Length > 0)
                ? TextSanitizer.NormalizeForSpeech(loc.T("mod.first_letter.no_match", match.Query), loc.CurrentLanguage)
                : string.Empty;
            return new ScannerMoveResult(
                noMatchAnnouncement,
                CurrentEntry,
                ActiveCategory,
                moved: false,
                hitBoundary: false,
                wrapped: false);
        }

        /// <summary>
        /// Produces a concise localized summary of all objects in the active category.
        /// Uses singular phrasing for 1 object without a redundant "Nearest:" prefix,
        /// and highlights the nearest object when multiple objects are present.
        /// </summary>
        public string FormatAreaSummary(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            string categoryName = GetCategoryName(ActiveCategory, loc);
            int count = _filteredEntries.Count;
            if (count == 0)
            {
                return FormatEmptyCategory(loc);
            }

            if (count == 1)
            {
                string singleHeader = loc.T("scanner.summary_header_single", categoryName);
                string singleDetail = FormatEntryAnnouncement(_filteredEntries[0], loc, includePosition: false);
                return TextSanitizer.JoinSentences(loc.CurrentLanguage, singleHeader, singleDetail);
            }

            ScannerEntry nearest = FindNearestEntry(_filteredEntries);
            string header = loc.T("scanner.summary_header", categoryName, count);
            string nearestDetail = loc.T("scanner.summary_nearest", FormatEntryAnnouncement(nearest, loc, includePosition: false));
            return TextSanitizer.JoinSentences(loc.CurrentLanguage, header, nearestDetail);
        }

        /// <summary>
        /// Produces the full announcement when opening the F7 World Scanner without ever repeating
        /// a single object (or a current item that is already the nearest object) twice.
        /// Respects <see cref="AnnouncePositions"/>.
        /// </summary>
        public string FormatOpenAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            int count = _filteredEntries.Count;
            if (count == 0)
            {
                return FormatEmptyCategory(loc);
            }

            string categoryName = GetCategoryName(ActiveCategory, loc);
            if (count == 1)
            {
                string singleHeader = loc.T("scanner.summary_header_single", categoryName);
                string current = FormatCurrentAnnouncement(loc, includePosition: AnnouncePositions);
                return TextSanitizer.JoinSentences(loc.CurrentLanguage, singleHeader, current);
            }

            ScannerEntry nearest = FindNearestEntry(_filteredEntries);
            ScannerEntry? selected = CurrentEntry;
            if (selected != null && string.Equals(nearest.Id, selected.Id, StringComparison.Ordinal))
            {
                string header = loc.T("scanner.summary_header", categoryName, count);
                string nearestCurrent = loc.T(
                    "scanner.summary_nearest",
                    FormatEntryAnnouncement(selected, loc, _currentIndex, count, includePosition: AnnouncePositions));
                return TextSanitizer.JoinSentences(loc.CurrentLanguage, header, nearestCurrent);
            }

            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                FormatAreaSummary(loc),
                FormatCurrentAnnouncement(loc, includePosition: AnnouncePositions));
        }

        public string FormatCurrentAnnouncement(LocalizationManager loc, bool includePosition = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (_filteredEntries.Count == 0 || _currentIndex < 0 || _currentIndex >= _filteredEntries.Count)
            {
                return FormatEmptyCategory(loc);
            }

            return FormatEntryAnnouncement(
                _filteredEntries[_currentIndex],
                loc,
                _currentIndex,
                _filteredEntries.Count,
                includePosition && AnnouncePositions);
        }

        public string FormatEntryAnnouncement(
            ScannerEntry entry,
            LocalizationManager loc,
            int index = -1,
            int total = -1,
            bool includePosition = true)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            var parts = new List<string>(6);

            string cleanName = TextSanitizer.NormalizeForSpeech(entry.Name, loc.CurrentLanguage);
            string cleanType = TextSanitizer.NormalizeForSpeech(entry.TypeLabel, loc.CurrentLanguage);

            if (cleanName.Length > 0 && cleanType.Length > 0 &&
                !string.Equals(cleanName, cleanType, StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(loc.T("scanner.name_and_type", cleanName, cleanType));
            }
            else if (cleanName.Length > 0)
            {
                parts.Add(cleanName);
            }
            else if (cleanType.Length > 0)
            {
                parts.Add(cleanType);
            }

            string dirText = entry.Direction switch
            {
                RelativeDirection.Here => loc.T("mod.dir.here"),
                RelativeDirection.Left => loc.T("mod.dir.left", entry.RoundedMeters),
                RelativeDirection.Right => loc.T("mod.dir.right", entry.RoundedMeters),
                _ => loc.T("mod.dir.here")
            };
            parts.Add(dirText);

            if (entry.HasDelivery)
            {
                string deliveryTag = loc.T("scanner.tag.delivery");
                if (cleanName.IndexOf(deliveryTag, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    parts.Add(deliveryTag);
                }
            }

            if (entry.HasQuest)
            {
                string questTag = loc.T("scanner.tag.quest");
                string questReadyTag = loc.T("mod.visual.quest_complete_ready");
                string questObjTag = loc.T("mod.visual.quest_objective");
                string ongoingGameTag = loc.TranslateGameText("Has an ongoing quest");
                bool alreadyHasQuestCue =
                    cleanName.IndexOf(questTag, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!string.IsNullOrEmpty(questReadyTag) && cleanName.IndexOf(questReadyTag, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(questObjTag) && cleanName.IndexOf(questObjTag, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(ongoingGameTag) && cleanName.IndexOf(ongoingGameTag, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!alreadyHasQuestCue)
                {
                    parts.Add(questTag);
                }
            }

            if (includePosition && AnnouncePositions && index >= 0 && total > 0)
            {
                parts.Add(loc.T("scanner.item_position", index + 1, total));
            }

            return TextSanitizer.JoinSentences(loc.CurrentLanguage, parts.ToArray());
        }

        public static string GetCategoryNameKey(ScannerCategory category) => category switch
        {
            ScannerCategory.All => "scanner.cat.All",
            ScannerCategory.NpcAndDelivery => "scanner.cat.NpcAndDelivery",
            ScannerCategory.Resources => "scanner.cat.Resources",
            ScannerCategory.ShopAndStations => "scanner.cat.ShopAndStations",
            ScannerCategory.TravelAndExits => "scanner.cat.TravelAndExits",
            _ => "scanner.cat.All"
        };

        public static string GetCategoryName(ScannerCategory category, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return TextSanitizer.NormalizeForSpeech(loc.T(GetCategoryNameKey(category)), loc.CurrentLanguage);
        }

        private ScannerMoveResult StepCategory(int delta, LocalizationManager loc)
        {
            int count = AllCategories.Count;
            int idx = 0;
            for (int i = 0; i < count; i++)
            {
                if (AllCategories[i] == ActiveCategory)
                {
                    idx = i;
                    break;
                }
            }

            int nextIdx = idx + delta;
            bool wrapped = false;
            if (nextIdx < 0 || nextIdx >= count)
            {
                if (!WrapNavigation)
                {
                    LastHitBoundary = true;
                    LastWrapped = false;
                    return new ScannerMoveResult(
                        FormatCategorySwitchedAnnouncement(loc),
                        CurrentEntry,
                        ActiveCategory,
                        moved: false,
                        hitBoundary: true);
                }

                nextIdx = ((nextIdx % count) + count) % count;
                wrapped = count > 1;
            }

            ActiveCategory = AllCategories[nextIdx];
            LastHitBoundary = false;
            LastWrapped = wrapped;
            RebuildFilteredList(preferredId: null);

            return new ScannerMoveResult(
                FormatCategorySwitchedAnnouncement(loc),
                CurrentEntry,
                ActiveCategory,
                moved: true,
                hitBoundary: false,
                wrapped: wrapped);
        }

        private ScannerMoveResult StepItem(int delta, LocalizationManager loc)
        {
            int count = _filteredEntries.Count;
            if (count == 0)
            {
                LastHitBoundary = true;
                LastWrapped = false;
                return new ScannerMoveResult(
                    FormatEmptyCategory(loc),
                    null,
                    ActiveCategory,
                    moved: false,
                    hitBoundary: true);
            }

            if (_currentIndex < 0 || _currentIndex >= count)
            {
                _currentIndex = delta >= 0 ? 0 : count - 1;
                LastHitBoundary = false;
                LastWrapped = false;
                return new ScannerMoveResult(
                    FormatCurrentAnnouncement(loc),
                    CurrentEntry,
                    ActiveCategory,
                    moved: true,
                    hitBoundary: false);
            }

            int nextIdx = _currentIndex + delta;
            bool wrapped = false;
            if (nextIdx < 0 || nextIdx >= count)
            {
                if (!WrapNavigation)
                {
                    LastHitBoundary = true;
                    LastWrapped = false;
                    return new ScannerMoveResult(
                        FormatCurrentAnnouncement(loc),
                        CurrentEntry,
                        ActiveCategory,
                        moved: false,
                        hitBoundary: true);
                }

                nextIdx = ((nextIdx % count) + count) % count;
                wrapped = count > 1;
            }

            _currentIndex = nextIdx;
            LastHitBoundary = false;
            LastWrapped = wrapped;
            return new ScannerMoveResult(
                FormatCurrentAnnouncement(loc),
                CurrentEntry,
                ActiveCategory,
                moved: true,
                hitBoundary: false,
                wrapped: wrapped);
        }

        private void RebuildFilteredList(string? preferredId)
        {
            _filteredEntries.Clear();
            for (int i = 0; i < _allEntries.Count; i++)
            {
                var entry = _allEntries[i];
                if (ActiveCategory == ScannerCategory.All || entry.Category == ActiveCategory)
                {
                    _filteredEntries.Add(entry);
                }
            }

            if (_filteredEntries.Count == 0)
            {
                _currentIndex = -1;
                return;
            }

            if (!string.IsNullOrEmpty(preferredId))
            {
                for (int i = 0; i < _filteredEntries.Count; i++)
                {
                    if (string.Equals(_filteredEntries[i].Id, preferredId, StringComparison.Ordinal))
                    {
                        _currentIndex = i;
                        return;
                    }
                }
            }

            _currentIndex = 0;
        }

        private string FormatCategorySwitchedAnnouncement(LocalizationManager loc)
        {
            string categoryName = GetCategoryName(ActiveCategory, loc);
            int count = _filteredEntries.Count;
            if (count == 0)
            {
                return FormatEmptyCategory(loc);
            }

            string header = count == 1
                ? loc.T("scanner.category_header_single", categoryName)
                : loc.T("scanner.category_header", categoryName, count);
            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                header,
                FormatCurrentAnnouncement(loc, includePosition: AnnouncePositions));
        }

        private string FormatEmptyCategory(LocalizationManager loc)
        {
            string categoryName = GetCategoryName(ActiveCategory, loc);
            return TextSanitizer.NormalizeForSpeech(
                loc.T("scanner.empty_category", categoryName),
                loc.CurrentLanguage);
        }

        private static ScannerEntry FindNearestEntry(IReadOnlyList<ScannerEntry> entries)
        {
            ScannerEntry best = entries[0];
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].DistanceMeters < best.DistanceMeters)
                {
                    best = entries[i];
                }
            }
            return best;
        }
    }
}
