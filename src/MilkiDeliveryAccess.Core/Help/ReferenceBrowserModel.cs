using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;

namespace MilkiDeliveryAccess.Core.Help
{
    /// <summary>
    /// Pure, testable state machine for the Shift+F1 Key List &amp; Sound Cues Reference Browser.
    /// Supports Up/Down (entries), Page Down/Page Up (groups), Home/End, and Enter (play cue or re-announce).
    /// </summary>
    public sealed class ReferenceBrowserModel
    {
        private readonly List<ReferenceGroup> _groups;
        private int _groupIndex;
        private int _entryIndex;

        public bool IsOpen { get; private set; }
        public IReadOnlyList<ReferenceGroup> Groups => _groups;
        public int GroupIndex => _groupIndex;
        public int EntryIndex => _entryIndex;
        public ReferenceGroup CurrentGroup => _groups[_groupIndex];
        public ReferenceEntry CurrentEntry => _groups[_groupIndex].Entries[_entryIndex];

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

        public string Open(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = true;
            _groupIndex = 0;
            _entryIndex = 0;
            return $"{loc.T("help.browser.opened")} {FormatCurrentGroupAnnouncement(loc)} {FormatCurrentEntryAnnouncement(loc)}";
        }

        public string Close(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = false;
            return loc.T("help.browser.closed");
        }

        /// <summary>
        /// Moves to next entry in the current group; wraps across groups if at the end of a group.
        /// Returns true if the group changed.
        /// </summary>
        public bool MoveNext()
        {
            if (_entryIndex + 1 < CurrentGroup.Entries.Count)
            {
                _entryIndex++;
                return false;
            }

            _groupIndex = (_groupIndex + 1) % _groups.Count;
            _entryIndex = 0;
            return true;
        }

        /// <summary>
        /// Moves to previous entry in the current group; wraps across groups if at the start of a group.
        /// Returns true if the group changed.
        /// </summary>
        public bool MovePrevious()
        {
            if (_entryIndex > 0)
            {
                _entryIndex--;
                return false;
            }

            _groupIndex = (_groupIndex - 1 + _groups.Count) % _groups.Count;
            _entryIndex = CurrentGroup.Entries.Count - 1;
            return true;
        }

        /// <summary>
        /// Page Down: jumps to the first entry of the next group (wraps around).
        /// </summary>
        public void NextGroup()
        {
            _groupIndex = (_groupIndex + 1) % _groups.Count;
            _entryIndex = 0;
        }

        /// <summary>
        /// Page Up: jumps to the first entry of the previous group (wraps around).
        /// </summary>
        public void PreviousGroup()
        {
            _groupIndex = (_groupIndex - 1 + _groups.Count) % _groups.Count;
            _entryIndex = 0;
        }

        /// <summary>
        /// Home: jumps to the first entry in the current group.
        /// </summary>
        public void First()
        {
            _entryIndex = 0;
        }

        /// <summary>
        /// End: jumps to the last entry in the current group.
        /// </summary>
        public void Last()
        {
            _entryIndex = CurrentGroup.Entries.Count - 1;
        }

        /// <summary>
        /// Enter: plays the active sound cue via callback (if the entry is a sound cue) and returns the announcement string.
        /// </summary>
        public string Activate(LocalizationManager loc, Action<SoundCueInfo>? onPlayCue = null)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            var entry = CurrentEntry;
            if (entry.SoundCue != null)
            {
                onPlayCue?.Invoke(entry.SoundCue);
                return loc.T("help.browser.playing_cue", loc.T(entry.LabelKey));
            }

            return FormatCurrentEntryAnnouncement(loc);
        }

        public string FormatCurrentGroupAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            string title = loc.T(CurrentGroup.TitleKey);
            return loc.T("help.browser.group_header", title, _groupIndex + 1, _groups.Count, CurrentGroup.Entries.Count);
        }

        public string FormatCurrentEntryAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            var entry = CurrentEntry;
            string label = loc.T(entry.LabelKey);
            string desc = loc.T(entry.DescriptionKey);
            if (entry.IsSoundCue)
            {
                return loc.T("help.browser.cue_entry", label, desc, _entryIndex + 1, CurrentGroup.Entries.Count);
            }
            return loc.T("help.browser.key_entry", label, desc, _entryIndex + 1, CurrentGroup.Entries.Count);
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
                        new ReferenceEntry("key.f3", "key.f3.label", "key.f3.desc"),
                        new ReferenceEntry("key.f4", "key.f4.label", "key.f4.desc"),
                        new ReferenceEntry("key.f5", "key.f5.label", "key.f5.desc"),
                        new ReferenceEntry("key.ctrl", "key.ctrl.label", "key.ctrl.desc")
                    }),
                new ReferenceGroup(
                    "world",
                    "help.group.world",
                    new[]
                    {
                        new ReferenceEntry("key.world_cycle", "key.world_cycle.label", "key.world_cycle.desc"),
                        new ReferenceEntry("key.world_interact", "key.world_interact.label", "key.world_interact.desc"),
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
                        new ReferenceEntry("key.travel_status", "key.travel_status.label", "key.travel_status.desc")
                    }),
                new ReferenceGroup(
                    "menus",
                    "help.group.menus",
                    new[]
                    {
                        new ReferenceEntry("key.menu_nav", "key.menu_nav.label", "key.menu_nav.desc"),
                        new ReferenceEntry("key.menu_activate", "key.menu_activate.label", "key.menu_activate.desc"),
                        new ReferenceEntry("key.menu_tabs", "key.menu_tabs.label", "key.menu_tabs.desc"),
                        new ReferenceEntry("key.menu_pages", "key.menu_pages.label", "key.menu_pages.desc"),
                        new ReferenceEntry("key.menu_close", "key.menu_close.label", "key.menu_close.desc"),
                        new ReferenceEntry("key.cow_pet", "key.cow_pet.label", "key.cow_pet.desc"),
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
