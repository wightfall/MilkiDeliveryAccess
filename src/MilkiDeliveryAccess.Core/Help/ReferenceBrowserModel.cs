using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Help
{
    /// <summary>
    /// Navigation result returned by <see cref="ReferenceBrowserModel"/> movement operations.
    /// </summary>
    public readonly struct BrowserMoveResult
    {
        public string Announcement { get; }
        public bool Moved { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }
        public bool ChangedGroup { get; }

        public BrowserMoveResult(
            string announcement,
            bool moved,
            bool hitBoundary,
            bool changedGroup = false,
            bool wrapped = false)
        {
            Announcement = announcement ?? string.Empty;
            Moved = moved;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
            ChangedGroup = changedGroup;
        }
    }

    /// <summary>
    /// Pure, testable state machine for the Shift+F1 Key List &amp; Sound Cues Reference Browser.
    /// Uses Group-Heading tree navigation:
    /// - Each group starts with a Group Heading node (<see cref="CurrentEntryIndex"/> == -1, <see cref="IsOnGroupHeading"/> == true).
    /// - Page Down / Page Up jumps directly to the next / previous Group Heading (announcing ONLY group heading + item count).
    /// - Down Arrow enters item 0 from a Group Heading, advances through items, and moves from the last item to the next Group Heading.
    /// - Up Arrow steps back through items, moves from item 0 back onto the Group Heading, and from a Group Heading moves to the last item of the previous group.
    /// - Respects <see cref="WrapNavigation"/> (default true) and exposes <see cref="LastHitBoundary"/> / <see cref="BrowserMoveResult"/>.
    /// </summary>
    public sealed class ReferenceBrowserModel
    {
        private readonly List<ReferenceGroup> _groups;
        private int _groupIndex;
        private int _entryIndex = -1;

        public bool IsOpen { get; private set; }
        public bool WrapNavigation { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;
        public bool AnnounceDescriptions { get; set; } = true;
        public bool AnnounceHints { get; set; } = true;
        public bool AnnounceFirstLetterNoMatch { get; set; } = false;
        public bool LastHitBoundary { get; private set; }
        public bool LastWrapped { get; private set; }

        public IReadOnlyList<ReferenceGroup> Groups => _groups;
        public int GroupIndex => _groupIndex;
        public int CurrentGroupIndex => _groupIndex;
        public int EntryIndex => _entryIndex;
        public int CurrentEntryIndex => _entryIndex;
        public bool IsOnGroupHeading => _entryIndex < 0;
        public ReferenceGroup CurrentGroup => _groups[_groupIndex];
        public ReferenceEntry? CurrentEntry =>
            _entryIndex >= 0 && _entryIndex < _groups[_groupIndex].Entries.Count
                ? _groups[_groupIndex].Entries[_entryIndex]
                : null;

        public ReferenceBrowserModel()
            : this(BuildDefaultGroups())
        {
        }

        public ReferenceBrowserModel(IEnumerable<ReferenceGroup> groups)
        {
            if (groups == null) throw new ArgumentNullException(nameof(groups));
            _groups = new List<ReferenceGroup>();
            foreach (var g in groups)
            {
                if (g.Entries.Count > 0)
                {
                    _groups.Add(g);
                }
            }

            if (_groups.Count == 0)
            {
                throw new ArgumentException("Reference browser requires at least one non-empty group.", nameof(groups));
            }
        }

        /// <summary>
        /// Opens the browser landed on Group 0 Heading (<see cref="CurrentGroupIndex"/> = 0, <see cref="CurrentEntryIndex"/> = -1).
        /// </summary>
        public string Open(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = true;
            _groupIndex = 0;
            _entryIndex = -1;
            LastHitBoundary = false;
            LastWrapped = false;
            string opener = AnnounceHints
                ? loc.T("help.browser.opened")
                : loc.T("help.browser.opened_short");
            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                opener,
                FormatCurrentGroupAnnouncement(loc));
        }

        public string Close(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = false;
            LastHitBoundary = false;
            LastWrapped = false;
            return TextSanitizer.NormalizeForSpeech(loc.T("help.browser.closed"), loc.CurrentLanguage);
        }

        /// <summary>
        /// Down Arrow:
        /// - From Group Heading (-1) -&gt; item 0.
        /// - From item i (i + 1 &lt; count) -&gt; item i + 1.
        /// - From last item of group -&gt; next Group Heading (group + 1, -1), wrapping to (0, -1) if <see cref="WrapNavigation"/> is true,
        ///   or staying with <see cref="LastHitBoundary"/> = true if <see cref="WrapNavigation"/> is false.
        /// Returns true if the cursor moved.
        /// </summary>
        public bool MoveNext()
        {
            return MoveNextCore(out _);
        }

        public BrowserMoveResult MoveNext(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            bool moved = MoveNextCore(out bool changedGroup);
            return new BrowserMoveResult(
                FormatCurrentAnnouncement(loc),
                moved: moved,
                hitBoundary: LastHitBoundary,
                changedGroup: changedGroup,
                wrapped: LastWrapped);
        }

        /// <summary>
        /// Up Arrow:
        /// - From item 0 -&gt; back onto current Group Heading (-1).
        /// - From item i &gt; 0 -&gt; item i - 1.
        /// - From Group Heading (-1) -&gt; last item of previous group, wrapping to last item of last group if <see cref="WrapNavigation"/> is true,
        ///   or staying with <see cref="LastHitBoundary"/> = true if <see cref="WrapNavigation"/> is false.
        /// Returns true if the cursor moved.
        /// </summary>
        public bool MovePrevious()
        {
            return MovePreviousCore(out _);
        }

        public BrowserMoveResult MovePrevious(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            bool moved = MovePreviousCore(out bool changedGroup);
            return new BrowserMoveResult(
                FormatCurrentAnnouncement(loc),
                moved: moved,
                hitBoundary: LastHitBoundary,
                changedGroup: changedGroup,
                wrapped: LastWrapped);
        }

        /// <summary>
        /// Page Down: jumps directly to the next Group Heading (<see cref="CurrentEntryIndex"/> = -1).
        /// Respects <see cref="WrapNavigation"/>.
        /// </summary>
        public bool NextGroup()
        {
            if (_groupIndex + 1 < _groups.Count)
            {
                _groupIndex++;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = false;
                return true;
            }

            if (WrapNavigation)
            {
                _groupIndex = 0;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                return true;
            }

            LastHitBoundary = true;
            LastWrapped = false;
            return false;
        }

        public BrowserMoveResult NextGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            bool moved = NextGroup();
            string announcement = moved ? FormatCurrentGroupAnnouncement(loc) : FormatCurrentAnnouncement(loc);
            return new BrowserMoveResult(
                announcement,
                moved: moved,
                hitBoundary: LastHitBoundary,
                changedGroup: moved,
                wrapped: LastWrapped);
        }

        /// <summary>
        /// Page Up: jumps directly to the previous Group Heading (<see cref="CurrentEntryIndex"/> = -1).
        /// Respects <see cref="WrapNavigation"/>.
        /// </summary>
        public bool PreviousGroup()
        {
            if (_groupIndex > 0)
            {
                _groupIndex--;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = false;
                return true;
            }

            if (WrapNavigation)
            {
                _groupIndex = _groups.Count - 1;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                return true;
            }

            LastHitBoundary = true;
            LastWrapped = false;
            return false;
        }

        public BrowserMoveResult PreviousGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            bool moved = PreviousGroup();
            string announcement = moved ? FormatCurrentGroupAnnouncement(loc) : FormatCurrentAnnouncement(loc);
            return new BrowserMoveResult(
                announcement,
                moved: moved,
                hitBoundary: LastHitBoundary,
                changedGroup: moved,
                wrapped: LastWrapped);
        }

        /// <summary>
        /// Home: jumps to Group 0 Heading (0, -1).
        /// </summary>
        public bool First()
        {
            bool changed = _groupIndex != 0 || _entryIndex != -1;
            _groupIndex = 0;
            _entryIndex = -1;
            LastHitBoundary = false;
            LastWrapped = false;
            return changed;
        }

        public BrowserMoveResult First(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            int prevGroup = _groupIndex;
            bool moved = First();
            return new BrowserMoveResult(
                FormatCurrentAnnouncement(loc),
                moved: moved,
                hitBoundary: false,
                changedGroup: _groupIndex != prevGroup);
        }

        /// <summary>
        /// End: jumps to the last item of the last group.
        /// </summary>
        public bool Last()
        {
            int targetGroup = _groups.Count - 1;
            int targetEntry = _groups[targetGroup].Entries.Count - 1;
            bool changed = _groupIndex != targetGroup || _entryIndex != targetEntry;
            _groupIndex = targetGroup;
            _entryIndex = targetEntry;
            LastHitBoundary = false;
            LastWrapped = false;
            return changed;
        }

        public BrowserMoveResult Last(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            int prevGroup = _groupIndex;
            bool moved = Last();
            return new BrowserMoveResult(
                FormatCurrentAnnouncement(loc),
                moved: moved,
                hitBoundary: false,
                changedGroup: _groupIndex != prevGroup);
        }

        /// <summary>
        /// Jumps to the next matching group heading or entry whose localized title/label starts with
        /// <paramref name="query"/> using <see cref="FirstLetterNavigator"/>. Respects <see cref="WrapNavigation"/>
        /// and updates <see cref="LastWrapped"/> and <see cref="LastHitBoundary"/>.
        /// </summary>
        public BrowserMoveResult FindFirstLetter(string query, LocalizationManager loc, bool cycleFromNext = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            var labels = new List<string>();
            var nodeGroups = new List<int>();
            var nodeEntries = new List<int>();
            int currentFlatIndex = -1;

            for (int g = 0; g < _groups.Count; g++)
            {
                if (g == _groupIndex && _entryIndex == -1)
                {
                    currentFlatIndex = labels.Count;
                }
                labels.Add(loc.T(_groups[g].TitleKey));
                nodeGroups.Add(g);
                nodeEntries.Add(-1);

                var entries = _groups[g].Entries;
                for (int e = 0; e < entries.Count; e++)
                {
                    if (g == _groupIndex && e == _entryIndex)
                    {
                        currentFlatIndex = labels.Count;
                    }
                    labels.Add(loc.T(entries[e].LabelKey));
                    nodeGroups.Add(g);
                    nodeEntries.Add(e);
                }
            }

            FirstLetterMatchResult match = FirstLetterNavigator.FindMatch(
                labels,
                currentFlatIndex,
                query,
                cycleFromNext,
                WrapNavigation);

            if (match.Matched)
            {
                int prevGroup = _groupIndex;
                int prevEntry = _entryIndex;
                _groupIndex = nodeGroups[match.Index];
                _entryIndex = nodeEntries[match.Index];
                LastWrapped = match.Wrapped;
                LastHitBoundary = false;

                bool moved = _groupIndex != prevGroup || _entryIndex != prevEntry;
                bool changedGroup = _groupIndex != prevGroup;
                return new BrowserMoveResult(
                    FormatCurrentAnnouncement(loc),
                    moved: moved,
                    hitBoundary: false,
                    changedGroup: changedGroup,
                    wrapped: match.Wrapped);
            }

            if (match.HitBoundary)
            {
                LastWrapped = false;
                LastHitBoundary = true;
                return new BrowserMoveResult(
                    FormatCurrentAnnouncement(loc),
                    moved: false,
                    hitBoundary: true,
                    changedGroup: false,
                    wrapped: false);
            }

            LastWrapped = false;
            LastHitBoundary = false;
            string noMatchAnnouncement = (AnnounceFirstLetterNoMatch && match.Query.Length > 0)
                ? TextSanitizer.NormalizeForSpeech(loc.T("mod.first_letter.no_match", match.Query), loc.CurrentLanguage)
                : string.Empty;
            return new BrowserMoveResult(
                noMatchAnnouncement,
                moved: false,
                hitBoundary: false,
                changedGroup: false,
                wrapped: false);
        }

        /// <summary>
        /// Enter:
        /// - On a Group Heading: re-announces the group heading plus a hint to press Down arrow.
        /// - On a sound cue item: invokes <paramref name="onPlayCue"/>; returns localized "Playing &lt;cue&gt;" when
        ///   <paramref name="announceCuePreview"/> is true, or <see cref="string.Empty"/> when false so the player
        ///   hears only the pure sound cue with no speech talking over it.
        /// - On a key item: announces the item cleanly with zero double periods.
        /// </summary>
        public string Activate(LocalizationManager loc, Action<SoundCueInfo>? onPlayCue = null, bool announceCuePreview = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            if (IsOnGroupHeading)
            {
                string heading = FormatCurrentGroupAnnouncement(loc);
                if (!AnnounceHints)
                {
                    return heading;
                }

                return TextSanitizer.JoinSentences(
                    loc.CurrentLanguage,
                    heading,
                    loc.T("help.browser.group_heading_hint"));
            }

            var entry = CurrentEntry!;
            if (entry.SoundCue != null)
            {
                onPlayCue?.Invoke(entry.SoundCue);
                if (!announceCuePreview)
                {
                    return string.Empty;
                }

                return TextSanitizer.NormalizeForSpeech(
                    loc.T("help.browser.playing_cue", loc.T(entry.LabelKey)),
                    loc.CurrentLanguage);
            }

            return FormatCurrentEntryAnnouncement(loc);
        }

        public string FormatCurrentAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return IsOnGroupHeading
                ? FormatCurrentGroupAnnouncement(loc)
                : FormatCurrentEntryAnnouncement(loc);
        }

        public string FormatCurrentGroupAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            string title = loc.T(CurrentGroup.TitleKey);
            int count = CurrentGroup.Entries.Count;

            string raw;
            if (AnnouncePositions)
            {
                raw = count == 1
                    ? loc.T("help.browser.group_header_single", title, _groupIndex + 1, _groups.Count)
                    : loc.T("help.browser.group_header", title, _groupIndex + 1, _groups.Count, count);
            }
            else
            {
                raw = count == 1
                    ? loc.T("help.browser.group_header_single_no_pos", title)
                    : loc.T("help.browser.group_header_no_pos", title, count);
            }

            return TextSanitizer.NormalizeForSpeech(raw, loc.CurrentLanguage);
        }

        public string FormatCurrentEntryAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (IsOnGroupHeading)
            {
                return FormatCurrentGroupAnnouncement(loc);
            }

            var entry = CurrentEntry!;
            string label = loc.T(entry.LabelKey);
            string mainPart = AnnounceDescriptions
                ? loc.T("help.browser.entry_with_desc", label, loc.T(entry.DescriptionKey))
                : label;
            string hintPart = (entry.IsSoundCue && AnnounceHints)
                ? loc.T("help.browser.cue_hint")
                : string.Empty;
            string posPart = AnnouncePositions
                ? loc.T("help.browser.item_position", _entryIndex + 1, CurrentGroup.Entries.Count)
                : string.Empty;

            return TextSanitizer.JoinSentences(loc.CurrentLanguage, mainPart, hintPart, posPart);
        }

        private bool MoveNextCore(out bool changedGroup)
        {
            changedGroup = false;
            LastWrapped = false;

            if (_entryIndex < 0)
            {
                // From Group Heading -> first item of that group
                _entryIndex = 0;
                LastHitBoundary = false;
                return true;
            }

            if (_entryIndex + 1 < CurrentGroup.Entries.Count)
            {
                _entryIndex++;
                LastHitBoundary = false;
                return true;
            }

            // From last item of group -> next Group Heading
            if (_groupIndex + 1 < _groups.Count)
            {
                _groupIndex++;
                _entryIndex = -1;
                LastHitBoundary = false;
                changedGroup = true;
                return true;
            }

            if (WrapNavigation)
            {
                _groupIndex = 0;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                changedGroup = true;
                return true;
            }

            LastHitBoundary = true;
            return false;
        }

        private bool MovePreviousCore(out bool changedGroup)
        {
            changedGroup = false;
            LastWrapped = false;

            if (_entryIndex > 0)
            {
                _entryIndex--;
                LastHitBoundary = false;
                return true;
            }

            if (_entryIndex == 0)
            {
                // From item 0 -> back onto current Group Heading
                _entryIndex = -1;
                LastHitBoundary = false;
                return true;
            }

            // From Group Heading (-1) -> last item of previous group
            if (_groupIndex > 0)
            {
                _groupIndex--;
                _entryIndex = CurrentGroup.Entries.Count - 1;
                LastHitBoundary = false;
                changedGroup = true;
                return true;
            }

            if (WrapNavigation)
            {
                _groupIndex = _groups.Count - 1;
                _entryIndex = CurrentGroup.Entries.Count - 1;
                LastHitBoundary = false;
                LastWrapped = true;
                changedGroup = true;
                return true;
            }

            LastHitBoundary = true;
            return false;
        }

        public static List<ReferenceGroup> BuildDefaultGroups()
        {
            var groups = new List<ReferenceGroup>
            {
                new ReferenceGroup(
                    "global",
                    "help.group.global",
                    new[]
                    {
                        new ReferenceEntry("key.f1", "key.f1.label", "key.f1.desc"),
                        new ReferenceEntry("key.shift_f1", "key.shift_f1.label", "key.shift_f1.desc"),
                        new ReferenceEntry("key.f2", "key.f2.label", "key.f2.desc"),
                        new ReferenceEntry("key.f4", "key.f4.label", "key.f4.desc"),
                        new ReferenceEntry("key.f5", "key.f5.label", "key.f5.desc"),
                        new ReferenceEntry("key.f6", "key.f6.label", "key.f6.desc"),
                        new ReferenceEntry("key.f7", "key.f7.label", "key.f7.desc"),
                        new ReferenceEntry("key.f8", "key.f8.label", "key.f8.desc"),
                        new ReferenceEntry("key.ctrl", "key.ctrl.label", "key.ctrl.desc")
                    }),
                new ReferenceGroup(
                    "world",
                    "help.group.world",
                    new[]
                    {
                        new ReferenceEntry("key.world_cycle", "key.world_cycle.label", "key.world_cycle.desc"),
                        new ReferenceEntry("key.ride", "key.ride.label", "key.ride.desc"),
                        new ReferenceEntry("key.world_interact", "key.world_interact.label", "key.world_interact.desc"),
                        new ReferenceEntry("key.scanner_category", "key.scanner_category.label", "key.scanner_category.desc"),
                        new ReferenceEntry("key.scanner_cycle", "key.scanner_cycle.label", "key.scanner_cycle.desc"),
                        new ReferenceEntry("key.buffer_messages", "key.buffer_messages.label", "key.buffer_messages.desc"),
                        new ReferenceEntry("key.buffer_categories", "key.buffer_categories.label", "key.buffer_categories.desc"),
                        new ReferenceEntry("key.buffer_first_last", "key.buffer_first_last.label", "key.buffer_first_last.desc"),
                        new ReferenceEntry("key.beacon", "key.beacon.label", "key.beacon.desc"),
                        new ReferenceEntry("key.hud", "key.hud.label", "key.hud.desc"),
                        new ReferenceEntry("key.location", "key.location.label", "key.location.desc"),
                        new ReferenceEntry("key.signpost", "key.signpost.label", "key.signpost.desc"),
                        new ReferenceEntry("key.inventory", "key.inventory.label", "key.inventory.desc"),
                        new ReferenceEntry("key.map", "key.map.label", "key.map.desc"),
                        new ReferenceEntry("key.quests", "key.quests.label", "key.quests.desc"),
                        new ReferenceEntry("key.tent", "key.tent.label", "key.tent.desc")
                    }),
                new ReferenceGroup(
                    "travel",
                    "help.group.travel",
                    new[]
                    {
                        new ReferenceEntry("key.speed_pause", "key.speed_pause.label", "key.speed_pause.desc"),
                        new ReferenceEntry("key.speed_normal", "key.speed_normal.label", "key.speed_normal.desc"),
                        new ReferenceEntry("key.speed_fast", "key.speed_fast.label", "key.speed_fast.desc"),
                        new ReferenceEntry("key.catch_animal", "key.catch_animal.label", "key.catch_animal.desc"),
                        new ReferenceEntry("key.travel_status", "key.travel_status.label", "key.travel_status.desc"),
                        new ReferenceEntry("key.travel_summary", "key.travel_summary.label", "key.travel_summary.desc")
                    }),
                new ReferenceGroup(
                    "menus",
                    "help.group.menus",
                    new[]
                    {
                        new ReferenceEntry("key.menu_nav", "key.menu_nav.label", "key.menu_nav.desc"),
                        new ReferenceEntry("key.line_reading", "key.line_reading.label", "key.line_reading.desc"),
                        new ReferenceEntry("key.first_letter", "key.first_letter.label", "key.first_letter.desc"),
                        new ReferenceEntry("key.menu_activate", "key.menu_activate.label", "key.menu_activate.desc"),
                        new ReferenceEntry("key.menu_tabs", "key.menu_tabs.label", "key.menu_tabs.desc"),
                        new ReferenceEntry("key.menu_pages", "key.menu_pages.label", "key.menu_pages.desc"),
                        new ReferenceEntry("key.menu_close", "key.menu_close.label", "key.menu_close.desc"),
                        new ReferenceEntry("key.cow_pet", "key.cow_pet.label", "key.cow_pet.desc"),
                        new ReferenceEntry("key.cow_food", "key.cow_food.label", "key.cow_food.desc"),
                        new ReferenceEntry("key.dialogue_advance", "key.dialogue_advance.label", "key.dialogue_advance.desc")
                    })
            };

            // Add sound cue groups dynamically from SoundCueInfo.AllCues
            var uiCues = new List<ReferenceEntry>();
            var gameplayCues = new List<ReferenceEntry>();
            var modCues = new List<ReferenceEntry>();

            foreach (var cue in SoundCueInfo.AllCues)
            {
                var entry = new ReferenceEntry($"cue.{cue.Id}", cue.NameKey, cue.DescriptionKey, cue);
                switch (cue.GroupKey)
                {
                    case "help.group.cues_ui":
                        uiCues.Add(entry);
                        break;
                    case "help.group.cues_gameplay":
                        gameplayCues.Add(entry);
                        break;
                    case "help.group.cues_mod":
                        modCues.Add(entry);
                        break;
                }
            }

            if (uiCues.Count > 0)
            {
                groups.Add(new ReferenceGroup("cues_ui", "help.group.cues_ui", uiCues));
            }
            if (gameplayCues.Count > 0)
            {
                groups.Add(new ReferenceGroup("cues_gameplay", "help.group.cues_gameplay", gameplayCues));
            }
            if (modCues.Count > 0)
            {
                groups.Add(new ReferenceGroup("cues_mod", "help.group.cues_mod", modCues));
            }

            return groups;
        }
    }
}
