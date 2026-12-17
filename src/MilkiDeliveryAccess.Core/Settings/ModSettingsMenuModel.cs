using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Settings
{
    public enum SettingsItemKind
    {
        Toggle = 0,
        Volume = 1,
        Choice = 2,
        Action = 3
    }

    public sealed class SettingsMenuItem
    {
        public string Id { get; }
        public string LabelKey { get; }
        public string DescriptionKey { get; }
        public SettingsItemKind Kind { get; }
        public ModAudioCue PreviewCue { get; }

        public SettingsMenuItem(
            string id,
            string labelKey,
            string descriptionKey,
            SettingsItemKind kind,
            ModAudioCue previewCue = ModAudioCue.None)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            LabelKey = labelKey ?? throw new ArgumentNullException(nameof(labelKey));
            DescriptionKey = descriptionKey ?? throw new ArgumentNullException(nameof(descriptionKey));
            Kind = kind;
            PreviewCue = previewCue;
        }
    }

    public sealed class SettingsMenuGroup
    {
        public string Id { get; }
        public string TitleKey { get; }
        public IReadOnlyList<SettingsMenuItem> Items { get; }

        public SettingsMenuGroup(string id, string titleKey, IReadOnlyList<SettingsMenuItem> items)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            TitleKey = titleKey ?? throw new ArgumentNullException(nameof(titleKey));
            Items = items ?? throw new ArgumentNullException(nameof(items));
        }
    }

    public readonly struct SettingsActionResult
    {
        public string Announcement { get; }
        public bool Moved { get; }
        public bool Changed { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }
        public bool ChangedGroup { get; }
        public ModAudioCue? PreviewCue { get; }
        public bool WasReset { get; }
        public string? ChangedSettingId { get; }
        public string? ChangedSettingName { get; }
        public string? ChangedSettingValue { get; }

        public SettingsActionResult(
            string announcement,
            bool moved = false,
            bool changed = false,
            bool hitBoundary = false,
            bool changedGroup = false,
            ModAudioCue? previewCue = null,
            bool wasReset = false,
            string? changedSettingId = null,
            string? changedSettingName = null,
            string? changedSettingValue = null,
            bool wrapped = false)
        {
            Announcement = announcement ?? string.Empty;
            Moved = moved;
            Changed = changed;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
            ChangedGroup = changedGroup;
            PreviewCue = previewCue;
            WasReset = wasReset;
            ChangedSettingId = changed ? changedSettingId : null;
            ChangedSettingName = changed ? changedSettingName : null;
            ChangedSettingValue = changed ? changedSettingValue : null;
        }
    }

    /// <summary>
    /// Pure, testable grouped accessible menu model for F6 Mod Settings.
    /// Uses the EXACT same Group-Heading tree navigation as <see cref="ReferenceBrowserModel"/>:
    /// - Opens on Group 0 Heading (<see cref="CurrentEntryIndex"/> == -1, <see cref="IsOnGroupHeading"/> == true).
    /// - Page Down / Page Up always lands on the next / previous Group Heading (reading ONLY group title + item count).
    /// - Down Arrow enters item 0 from a heading, steps forward, and lands on the next Group Heading after the last item.
    /// - Up Arrow steps back, returns from item 0 to the current Group Heading, and moves from a heading to the last item of the previous group.
    /// - Left / Right adjusts volumes by 5%, toggles booleans, or cycles choices, requesting live cue previews for audio items.
    /// - Enter toggles/activates/previews, with a 2-step confirmation for Reset All Settings to Default.
    /// - Respects <see cref="ModSettingsData.WrapMenus"/>, <see cref="ModSettingsData.AnnouncePositions"/>,
    ///   <see cref="ModSettingsData.AnnounceModDescriptions"/>, <see cref="ModSettingsData.AnnounceModHints"/>,
    ///   and <see cref="ModSettingsData.ConciseSpeech"/>.
    /// - Exposes <see cref="LastHitBoundary"/>, <see cref="LastValueChanged"/>, and metadata about the last changed setting
    ///   so callers persist &amp; log only when a value actually changed.
    /// </summary>
    public sealed class ModSettingsMenuModel
    {
        private readonly List<SettingsMenuGroup> _groups;
        private int _groupIndex;
        private int _entryIndex = -1;

        public ModSettingsData Settings { get; }
        public bool IsOpen { get; private set; }
        public bool LastHitBoundary { get; private set; }
        public bool LastWrapped { get; private set; }
        public bool LastValueChanged { get; private set; }
        public string? LastChangedSettingId { get; private set; }
        public string? LastChangedSettingName { get; private set; }
        public string? LastChangedSettingValue { get; private set; }
        public bool IsResetConfirmationPending { get; private set; }

        public IReadOnlyList<SettingsMenuGroup> Groups => _groups;
        public int GroupIndex => _groupIndex;
        public int CurrentGroupIndex => _groupIndex;
        public int EntryIndex => _entryIndex;
        public int CurrentEntryIndex => _entryIndex;
        public bool IsOnGroupHeading => _entryIndex < 0;
        public SettingsMenuGroup CurrentGroup => _groups[_groupIndex];
        public SettingsMenuItem? CurrentItem =>
            _entryIndex >= 0 && _entryIndex < _groups[_groupIndex].Items.Count
                ? _groups[_groupIndex].Items[_entryIndex]
                : null;

        public event Action<ModAudioCue>? PreviewCueRequested;
        public event Action<ModSettingsData>? SettingsChanged;

        public ModSettingsMenuModel(ModSettingsData? settings = null)
        {
            Settings = settings ?? ModSettingsData.CreateDefaults();
            Settings.Normalize();
            _groups = BuildDefaultGroups();
        }

        public string Open(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = true;
            _groupIndex = 0;
            _entryIndex = -1;
            LastHitBoundary = false;
            LastWrapped = false;
            ClearLastChange();
            IsResetConfirmationPending = false;
            string opener = Settings.EffectiveAnnounceModHints
                ? loc.T("settings.menu.opened")
                : loc.T("settings.menu.opened_short");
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
            ClearLastChange();
            IsResetConfirmationPending = false;
            return TextSanitizer.NormalizeForSpeech(loc.T("settings.menu.closed"), loc.CurrentLanguage);
        }

        public SettingsActionResult MoveNext(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();

            if (_entryIndex < 0)
            {
                _entryIndex = 0;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true);
            }

            if (_entryIndex + 1 < CurrentGroup.Items.Count)
            {
                _entryIndex++;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true);
            }

            if (_groupIndex + 1 < _groups.Count)
            {
                _groupIndex++;
                _entryIndex = -1;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            if (Settings.WrapMenus)
            {
                _groupIndex = 0;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true, wrapped: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult MovePrevious(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();

            if (_entryIndex > 0)
            {
                _entryIndex--;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true);
            }

            if (_entryIndex == 0)
            {
                _entryIndex = -1;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true);
            }

            if (_groupIndex > 0)
            {
                _groupIndex--;
                _entryIndex = CurrentGroup.Items.Count - 1;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true, changedGroup: true);
            }

            if (Settings.WrapMenus)
            {
                _groupIndex = _groups.Count - 1;
                _entryIndex = CurrentGroup.Items.Count - 1;
                LastHitBoundary = false;
                LastWrapped = true;
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true, changedGroup: true, wrapped: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult NextGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();

            if (_groupIndex + 1 < _groups.Count)
            {
                _groupIndex++;
                _entryIndex = -1;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            if (Settings.WrapMenus)
            {
                _groupIndex = 0;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true, wrapped: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult PreviousGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();

            if (_groupIndex > 0)
            {
                _groupIndex--;
                _entryIndex = -1;
                LastHitBoundary = false;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            if (Settings.WrapMenus)
            {
                _groupIndex = _groups.Count - 1;
                _entryIndex = -1;
                LastHitBoundary = false;
                LastWrapped = true;
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true, wrapped: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult First(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();
            int prevGroup = _groupIndex;
            bool moved = _groupIndex != 0 || _entryIndex != -1;
            _groupIndex = 0;
            _entryIndex = -1;
            LastHitBoundary = false;
            return new SettingsActionResult(
                FormatCurrentGroupAnnouncement(loc),
                moved: moved,
                changedGroup: _groupIndex != prevGroup);
        }

        public SettingsActionResult Last(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
            LastWrapped = false;
            ClearLastChange();
            int prevGroup = _groupIndex;
            int lastGroup = _groups.Count - 1;
            int lastEntry = _groups[lastGroup].Items.Count - 1;
            bool moved = _groupIndex != lastGroup || _entryIndex != lastEntry;
            _groupIndex = lastGroup;
            _entryIndex = lastEntry;
            LastHitBoundary = false;
            return new SettingsActionResult(
                FormatCurrentAnnouncement(loc),
                moved: moved,
                changedGroup: _groupIndex != prevGroup);
        }

        /// <summary>
        /// Jumps to the next matching group heading or setting whose localized title/label starts with
        /// <paramref name="query"/> using <see cref="FirstLetterNavigator"/>. Respects <see cref="ModSettingsData.WrapMenus"/>
        /// and updates <see cref="LastWrapped"/> and <see cref="LastHitBoundary"/>.
        /// </summary>
        public SettingsActionResult FindFirstLetter(string query, LocalizationManager loc, bool cycleFromNext = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            ClearLastChange();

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

                var items = _groups[g].Items;
                for (int i = 0; i < items.Count; i++)
                {
                    if (g == _groupIndex && i == _entryIndex)
                    {
                        currentFlatIndex = labels.Count;
                    }
                    labels.Add(loc.T(items[i].LabelKey));
                    nodeGroups.Add(g);
                    nodeEntries.Add(i);
                }
            }

            FirstLetterMatchResult match = FirstLetterNavigator.FindMatch(
                labels,
                currentFlatIndex,
                query,
                cycleFromNext,
                Settings.WrapMenus);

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
                if (moved)
                {
                    IsResetConfirmationPending = false;
                }

                return new SettingsActionResult(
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
                return new SettingsActionResult(
                    FormatCurrentAnnouncement(loc),
                    moved: false,
                    hitBoundary: true,
                    changedGroup: false,
                    wrapped: false);
            }

            LastWrapped = false;
            LastHitBoundary = false;
            string noMatchAnnouncement = (Settings.AnnounceFirstLetterNoMatch && match.Query.Length > 0)
                ? TextSanitizer.NormalizeForSpeech(loc.T("mod.first_letter.no_match", match.Query), loc.CurrentLanguage)
                : string.Empty;
            return new SettingsActionResult(
                noMatchAnnouncement,
                moved: false,
                hitBoundary: false,
                changedGroup: false,
                wrapped: false);
        }

        public SettingsActionResult AdjustLeft(LocalizationManager loc) => AdjustValue(loc, -1);

        public SettingsActionResult AdjustRight(LocalizationManager loc) => AdjustValue(loc, 1);

        /// <summary>
        /// Left / Right arrow adjustment on the focused setting item.
        /// Adjusts volumes by +/- 5%, toggles booleans, or cycles choices.
        /// </summary>
        public SettingsActionResult AdjustValue(LocalizationManager loc, int delta)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            LastWrapped = false;
            int direction = delta < 0 ? -1 : 1;

            if (IsOnGroupHeading)
            {
                LastHitBoundary = false;
                ClearLastChange();
                return new SettingsActionResult(FormatGroupHeadingWithOptionalHint(loc));
            }

            var item = CurrentItem!;
            if (item.Id != "reset_defaults")
            {
                IsResetConfirmationPending = false;
            }

            switch (item.Kind)
            {
                case SettingsItemKind.Toggle:
                    return ToggleItem(item, loc);

                case SettingsItemKind.Volume:
                    return AdjustVolumeItem(item, direction * ModSettingsData.VolumeStepPercent, loc);

                case SettingsItemKind.Choice:
                    return AdjustChoiceItem(item, direction, loc);

                case SettingsItemKind.Action:
                    LastHitBoundary = false;
                    ClearLastChange();
                    return new SettingsActionResult(FormatCurrentItemAnnouncement(loc, includePosition: false));

                default:
                    LastHitBoundary = false;
                    ClearLastChange();
                    return new SettingsActionResult(FormatCurrentAnnouncement(loc));
            }
        }

        /// <summary>
        /// Enter / Space activation on the focused node:
        /// - Group Heading: re-announces heading (plus Down arrow hint when <see cref="ModSettingsData.EffectiveAnnounceModHints"/> is true).
        /// - Toggle: flips boolean value and previews cue if enabled.
        /// - Choice: advances to the next option.
        /// - Volume: previews the sound cue live at the current volume.
        /// - Reset: 2-step confirmation (first Enter prompts; second Enter resets all settings to defaults).
        /// </summary>
        public SettingsActionResult Activate(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            LastWrapped = false;

            if (IsOnGroupHeading)
            {
                LastHitBoundary = false;
                ClearLastChange();
                return new SettingsActionResult(FormatGroupHeadingWithOptionalHint(loc));
            }

            var item = CurrentItem!;
            switch (item.Kind)
            {
                case SettingsItemKind.Toggle:
                    return ToggleItem(item, loc);

                case SettingsItemKind.Choice:
                    return AdjustChoiceItem(item, 1, loc);

                case SettingsItemKind.Volume:
                {
                    LastHitBoundary = false;
                    ClearLastChange();
                    ModAudioCue? preview = item.PreviewCue != ModAudioCue.None ? item.PreviewCue : (ModAudioCue?)null;
                    if (preview.HasValue)
                    {
                        PreviewCueRequested?.Invoke(preview.Value);
                    }
                    return new SettingsActionResult(
                        FormatItemValueAnnouncement(item, loc),
                        changed: false,
                        previewCue: preview);
                }

                case SettingsItemKind.Action:
                    return ActivateActionItem(item, loc);

                default:
                    ClearLastChange();
                    return new SettingsActionResult(FormatCurrentAnnouncement(loc));
            }
        }

        public string FormatCurrentAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return IsOnGroupHeading
                ? FormatCurrentGroupAnnouncement(loc)
                : FormatCurrentItemAnnouncement(loc, includePosition: Settings.EffectiveAnnouncePositions);
        }

        public string FormatCurrentGroupAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            string title = loc.T(CurrentGroup.TitleKey);
            int count = CurrentGroup.Items.Count;

            string raw;
            if (Settings.EffectiveAnnouncePositions)
            {
                raw = count == 1
                    ? loc.T("settings.menu.group_header_single", title, _groupIndex + 1, _groups.Count)
                    : loc.T("settings.menu.group_header", title, _groupIndex + 1, _groups.Count, count);
            }
            else
            {
                raw = count == 1
                    ? loc.T("settings.menu.group_header_single_no_pos", title)
                    : loc.T("settings.menu.group_header_no_pos", title, count);
            }

            return TextSanitizer.NormalizeForSpeech(raw, loc.CurrentLanguage);
        }

        public string FormatCurrentItemAnnouncement(LocalizationManager loc, bool includePosition = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (IsOnGroupHeading)
            {
                return FormatCurrentGroupAnnouncement(loc);
            }

            var item = CurrentItem!;
            string valueLine = FormatItemValueAnnouncement(item, loc);
            string desc = Settings.EffectiveAnnounceModDescriptions ? loc.T(item.DescriptionKey) : string.Empty;
            string hint = Settings.EffectiveAnnounceModHints ? GetItemHint(item, loc) : string.Empty;
            bool showPos = includePosition && Settings.EffectiveAnnouncePositions;
            string pos = showPos
                ? loc.T("settings.menu.item_position", _entryIndex + 1, CurrentGroup.Items.Count)
                : string.Empty;

            return TextSanitizer.JoinSentences(loc.CurrentLanguage, valueLine, desc, hint, pos);
        }

        public string FormatItemValueAnnouncement(SettingsMenuItem item, LocalizationManager loc)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            string label = loc.T(item.LabelKey);
            if (item.Kind == SettingsItemKind.Action)
            {
                return TextSanitizer.NormalizeForSpeech(label, loc.CurrentLanguage);
            }

            string value = GetFormattedValue(item, loc);
            return TextSanitizer.NormalizeForSpeech(
                loc.T("settings.menu.item_value", label, value),
                loc.CurrentLanguage);
        }

        private string FormatGroupHeadingWithOptionalHint(LocalizationManager loc)
        {
            string heading = FormatCurrentGroupAnnouncement(loc);
            if (!Settings.EffectiveAnnounceModHints)
            {
                return heading;
            }

            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                heading,
                loc.T("settings.menu.group_heading_hint"));
        }

        private static string GetItemHint(SettingsMenuItem item, LocalizationManager loc)
        {
            if (item.Kind == SettingsItemKind.Volume)
            {
                return loc.T("settings.hint.volume");
            }

            if (item.Id == "reset_defaults")
            {
                return loc.T("settings.hint.reset");
            }

            return string.Empty;
        }

        private void ClearLastChange()
        {
            LastValueChanged = false;
            LastChangedSettingId = null;
            LastChangedSettingName = null;
            LastChangedSettingValue = null;
        }

        private void RecordLastChange(string id, string name, string value)
        {
            LastValueChanged = true;
            LastChangedSettingId = id;
            LastChangedSettingName = name;
            LastChangedSettingValue = value;
        }

        private SettingsActionResult ToggleItem(SettingsMenuItem item, LocalizationManager loc)
        {
            bool newValue = !GetBoolValue(item.Id);
            SetBoolValue(item.Id, newValue);
            LastHitBoundary = false;

            string label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
            string valueText = TextSanitizer.NormalizeForSpeech(GetFormattedValue(item, loc), loc.CurrentLanguage);
            RecordLastChange(item.Id, label, valueText);

            SettingsChanged?.Invoke(Settings);

            ModAudioCue? preview = null;
            if (item.PreviewCue != ModAudioCue.None && newValue)
            {
                preview = item.PreviewCue;
                PreviewCueRequested?.Invoke(preview.Value);
            }

            return new SettingsActionResult(
                FormatItemValueAnnouncement(item, loc),
                changed: true,
                previewCue: preview,
                changedSettingId: item.Id,
                changedSettingName: label,
                changedSettingValue: valueText);
        }

        private SettingsActionResult AdjustVolumeItem(SettingsMenuItem item, int deltaPercent, LocalizationManager loc)
        {
            int currentPercent = ModSettingsData.ToPercent(GetVolumeValue(item.Id));
            int targetPercent = currentPercent + deltaPercent;
            if (targetPercent < 0) targetPercent = 0;
            if (targetPercent > 100) targetPercent = 100;

            bool changed = targetPercent != currentPercent;
            LastHitBoundary = !changed;

            string? label = null;
            string? valueText = null;
            if (changed)
            {
                SetVolumeValue(item.Id, ModSettingsData.FromPercent(targetPercent));
                label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
                valueText = TextSanitizer.NormalizeForSpeech(GetFormattedValue(item, loc), loc.CurrentLanguage);
                RecordLastChange(item.Id, label, valueText);
                SettingsChanged?.Invoke(Settings);
            }
            else
            {
                ClearLastChange();
            }

            ModAudioCue? preview = null;
            if (item.PreviewCue != ModAudioCue.None && changed)
            {
                preview = item.PreviewCue;
                PreviewCueRequested?.Invoke(preview.Value);
            }

            return new SettingsActionResult(
                FormatItemValueAnnouncement(item, loc),
                changed: changed,
                hitBoundary: LastHitBoundary,
                previewCue: preview,
                changedSettingId: label != null ? item.Id : null,
                changedSettingName: label,
                changedSettingValue: valueText);
        }

        private SettingsActionResult AdjustChoiceItem(SettingsMenuItem item, int delta, LocalizationManager loc)
        {
            LastHitBoundary = false;
            LastWrapped = false;
            switch (item.Id)
            {
                case "language":
                {
                    var langs = loc.AvailableLanguages;
                    if (langs.Count <= 1)
                    {
                        LastHitBoundary = true;
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false, hitBoundary: true);
                    }

                    int idx = 0;
                    for (int i = 0; i < langs.Count; i++)
                    {
                        if (string.Equals(langs[i].Code, loc.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }

                    if (!TryStepChoiceIndex(idx, delta, langs.Count, out int nextIdx, out bool wrapped))
                    {
                        LastHitBoundary = true;
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false, hitBoundary: true);
                    }

                    string nextCode = langs[nextIdx].Code;
                    if (string.Equals(nextCode, loc.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                    {
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
                    }

                    LastWrapped = wrapped;
                    loc.SetLanguage(nextCode);
                    Settings.Language = loc.CurrentLanguage;
                    string label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
                    string valueText = TextSanitizer.NormalizeForSpeech(GetFormattedValue(item, loc), loc.CurrentLanguage);
                    RecordLastChange(item.Id, label, valueText);
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(
                        FormatItemValueAnnouncement(item, loc),
                        changed: true,
                        changedSettingId: item.Id,
                        changedSettingName: label,
                        changedSettingValue: valueText,
                        wrapped: wrapped);
                }

                case "travel_milestone_meters":
                {
                    var opts = ModSettingsData.TravelMilestoneOptions;
                    int normalized = ModSettingsData.NormalizeTravelMilestoneMeters(Settings.TravelMilestoneMeters);
                    int idx = Array.IndexOf(opts, normalized);
                    if (idx < 0) idx = 1;
                    if (!TryStepChoiceIndex(idx, delta, opts.Length, out int nextIdx, out bool wrapped))
                    {
                        LastHitBoundary = true;
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false, hitBoundary: true);
                    }

                    int nextMeters = opts[nextIdx];
                    if (nextMeters == Settings.TravelMilestoneMeters)
                    {
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
                    }

                    LastWrapped = wrapped;
                    Settings.TravelMilestoneMeters = nextMeters;
                    string label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
                    string valueText = TextSanitizer.NormalizeForSpeech(GetFormattedValue(item, loc), loc.CurrentLanguage);
                    RecordLastChange(item.Id, label, valueText);
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(
                        FormatItemValueAnnouncement(item, loc),
                        changed: true,
                        changedSettingId: item.Id,
                        changedSettingName: label,
                        changedSettingValue: valueText,
                        wrapped: wrapped);
                }

                case "scanner_category":
                {
                    var cats = WorldScannerModel.AllCategories;
                    int idx = 0;
                    for (int i = 0; i < cats.Count; i++)
                    {
                        if (cats[i] == Settings.ScannerCategory)
                        {
                            idx = i;
                            break;
                        }
                    }

                    if (!TryStepChoiceIndex(idx, delta, cats.Count, out int nextIdx, out bool wrapped))
                    {
                        LastHitBoundary = true;
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false, hitBoundary: true);
                    }

                    ScannerCategory nextCat = cats[nextIdx];
                    if (nextCat == Settings.ScannerCategory)
                    {
                        ClearLastChange();
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
                    }

                    LastWrapped = wrapped;
                    Settings.ScannerCategory = nextCat;
                    string label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
                    string valueText = TextSanitizer.NormalizeForSpeech(GetFormattedValue(item, loc), loc.CurrentLanguage);
                    RecordLastChange(item.Id, label, valueText);
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(
                        FormatItemValueAnnouncement(item, loc),
                        changed: true,
                        changedSettingId: item.Id,
                        changedSettingName: label,
                        changedSettingValue: valueText,
                        wrapped: wrapped);
                }

                default:
                    ClearLastChange();
                    return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
            }
        }

        private bool TryStepChoiceIndex(int currentIndex, int delta, int count, out int nextIndex, out bool wrapped)
        {
            wrapped = false;
            nextIndex = currentIndex;
            if (count <= 1 || delta == 0)
            {
                return false;
            }

            int raw = currentIndex + delta;
            if (raw < 0)
            {
                if (!Settings.WrapMenus)
                {
                    return false;
                }
                nextIndex = ((raw % count) + count) % count;
                wrapped = true;
                return true;
            }
            if (raw >= count)
            {
                if (!Settings.WrapMenus)
                {
                    return false;
                }
                nextIndex = raw % count;
                wrapped = true;
                return true;
            }

            nextIndex = raw;
            return true;
        }

        private SettingsActionResult ActivateActionItem(SettingsMenuItem item, LocalizationManager loc)
        {
            if (item.Id == "reset_defaults")
            {
                LastHitBoundary = false;
                if (!IsResetConfirmationPending)
                {
                    IsResetConfirmationPending = true;
                    ClearLastChange();
                    string promptKey = Settings.EffectiveAnnounceModHints
                        ? "settings.reset.confirm_prompt"
                        : "settings.reset.confirm_prompt_short";
                    return new SettingsActionResult(
                        TextSanitizer.NormalizeForSpeech(loc.T(promptKey), loc.CurrentLanguage),
                        changed: false);
                }

                IsResetConfirmationPending = false;
                Settings.ResetToDefaults();
                loc.SetLanguage(Settings.Language);

                string label = TextSanitizer.NormalizeForSpeech(loc.T(item.LabelKey), loc.CurrentLanguage);
                string valueText = TextSanitizer.NormalizeForSpeech(loc.T("settings.value.defaults"), loc.CurrentLanguage);
                RecordLastChange(item.Id, label, valueText);
                SettingsChanged?.Invoke(Settings);

                ModAudioCue cue = ModAudioCue.NotificationPing;
                PreviewCueRequested?.Invoke(cue);

                return new SettingsActionResult(
                    TextSanitizer.NormalizeForSpeech(loc.T("settings.reset.done"), loc.CurrentLanguage),
                    changed: true,
                    previewCue: cue,
                    wasReset: true,
                    changedSettingId: item.Id,
                    changedSettingName: label,
                    changedSettingValue: valueText);
            }

            ClearLastChange();
            return new SettingsActionResult(FormatCurrentAnnouncement(loc));
        }

        private string GetFormattedValue(SettingsMenuItem item, LocalizationManager loc)
        {
            switch (item.Kind)
            {
                case SettingsItemKind.Toggle:
                    return loc.T(GetBoolValue(item.Id) ? "settings.value.on" : "settings.value.off");

                case SettingsItemKind.Volume:
                    return loc.T("settings.value.percent", ModSettingsData.ToPercent(GetVolumeValue(item.Id)));

                case SettingsItemKind.Choice:
                    return item.Id switch
                    {
                        "language" => loc.CurrentLanguageInfo.NativeName,
                        "travel_milestone_meters" => loc.T("pattern.meters", ModSettingsData.NormalizeTravelMilestoneMeters(Settings.TravelMilestoneMeters)),
                        "scanner_category" => WorldScannerModel.GetCategoryName(Settings.ScannerCategory, loc),
                        _ => string.Empty
                    };

                default:
                    return string.Empty;
            }
        }

        private bool GetBoolValue(string id) => id switch
        {
            "show_startup_demo_notice" => Settings.ShowStartupDemoNotice,
            "interrupt_on_navigation" => Settings.InterruptOnNavigation,
            "announce_sound_cue_preview" => Settings.AnnounceSoundCuePreview,
            "auto_read_tooltips" => Settings.AutoReadTooltips,
            "auto_read_screen_transitions" => Settings.AutoReadScreenTransitions,
            "announce_roles" => Settings.AnnounceRoles,
            "announce_positions" => Settings.AnnouncePositions,
            "announce_mod_descriptions" => Settings.AnnounceModDescriptions,
            "announce_mod_hints" => Settings.AnnounceModHints,
            "announce_game_descriptions" => Settings.AnnounceGameDescriptions,
            "announce_quest_rewards" => Settings.AnnounceQuestRewards,
            "announce_resource_changes" => Settings.AnnounceResourceChanges,
            "announce_visual_cues" => Settings.AnnounceVisualCues,
            "announce_travel_milestones" => Settings.AnnounceTravelMilestones,
            "auto_click_animals" => Settings.AutoEnableAutoClickAnimals,
            "concise_speech" => Settings.ConciseSpeech,
            "enable_shift_tab_navigation" => Settings.EnableShiftTabNavigation,
            "debug_logging" => Settings.DebugLogging,
            "enable_debug_commands" => Settings.EnableDebugCommands,
            "wrap_menus" => Settings.WrapMenus,
            "first_letter_navigation" => Settings.FirstLetterNavigation,
            "announce_first_letter_no_match" => Settings.AnnounceFirstLetterNoMatch,
            "arrow_key_line_reading" => Settings.ArrowKeyLineReading,
            "scanner_enabled" => Settings.ScannerEnabled,
            "auto_announce_passing" => Settings.AutoAnnouncePassingObjects,
            "buffer_enabled" => Settings.BufferEnabled,
            "beacon_enabled" => Settings.BeaconEnabled,
            "beacon_target_enabled" => Settings.BeaconTargetEnabled,
            "beacon_arrival_enabled" => Settings.BeaconArrivalEnabled,
            "ui_boundary_enabled" => Settings.UiBoundaryEnabled,
            "ui_wrap_enabled" => Settings.UiWrapEnabled,
            "ui_activate_enabled" => Settings.UiActivateEnabled,
            "ui_close_enabled" => Settings.UiCloseEnabled,
            "notification_ping_enabled" => Settings.NotificationPingEnabled,
            _ => false
        };

        private void SetBoolValue(string id, bool value)
        {
            switch (id)
            {
                case "show_startup_demo_notice": Settings.ShowStartupDemoNotice = value; break;
                case "interrupt_on_navigation": Settings.InterruptOnNavigation = value; break;
                case "announce_sound_cue_preview": Settings.AnnounceSoundCuePreview = value; break;
                case "auto_read_tooltips": Settings.AutoReadTooltips = value; break;
                case "auto_read_screen_transitions": Settings.AutoReadScreenTransitions = value; break;
                case "announce_roles": Settings.AnnounceRoles = value; break;
                case "announce_positions": Settings.AnnouncePositions = value; break;
                case "announce_mod_descriptions": Settings.AnnounceModDescriptions = value; break;
                case "announce_mod_hints": Settings.AnnounceModHints = value; break;
                case "announce_game_descriptions": Settings.AnnounceGameDescriptions = value; break;
                case "announce_quest_rewards": Settings.AnnounceQuestRewards = value; break;
                case "announce_resource_changes": Settings.AnnounceResourceChanges = value; break;
                case "announce_visual_cues": Settings.AnnounceVisualCues = value; break;
                case "announce_travel_milestones": Settings.AnnounceTravelMilestones = value; break;
                case "auto_click_animals": Settings.AutoEnableAutoClickAnimals = value; break;
                case "concise_speech": Settings.ConciseSpeech = value; break;
                case "enable_shift_tab_navigation": Settings.EnableShiftTabNavigation = value; break;
                case "debug_logging": Settings.DebugLogging = value; break;
                case "enable_debug_commands": Settings.EnableDebugCommands = value; break;
                case "wrap_menus": Settings.WrapMenus = value; break;
                case "first_letter_navigation": Settings.FirstLetterNavigation = value; break;
                case "announce_first_letter_no_match": Settings.AnnounceFirstLetterNoMatch = value; break;
                case "arrow_key_line_reading": Settings.ArrowKeyLineReading = value; break;
                case "scanner_enabled": Settings.ScannerEnabled = value; break;
                case "auto_announce_passing": Settings.AutoAnnouncePassingObjects = value; break;
                case "buffer_enabled": Settings.BufferEnabled = value; break;
                case "beacon_enabled": Settings.BeaconEnabled = value; break;
                case "beacon_target_enabled": Settings.BeaconTargetEnabled = value; break;
                case "beacon_arrival_enabled": Settings.BeaconArrivalEnabled = value; break;
                case "ui_boundary_enabled": Settings.UiBoundaryEnabled = value; break;
                case "ui_wrap_enabled": Settings.UiWrapEnabled = value; break;
                case "ui_activate_enabled": Settings.UiActivateEnabled = value; break;
                case "ui_close_enabled": Settings.UiCloseEnabled = value; break;
                case "notification_ping_enabled": Settings.NotificationPingEnabled = value; break;
            }
        }

        private float GetVolumeValue(string id) => id switch
        {
            "master_cue_volume" => Settings.MasterCueVolume,
            "beacon_target_volume" => Settings.BeaconTargetVolume,
            "beacon_arrival_volume" => Settings.BeaconArrivalVolume,
            "ui_boundary_volume" => Settings.UiBoundaryVolume,
            "ui_wrap_volume" => Settings.UiWrapVolume,
            "ui_activate_volume" => Settings.UiActivateVolume,
            "ui_close_volume" => Settings.UiCloseVolume,
            "notification_ping_volume" => Settings.NotificationPingVolume,
            "game_cue_preview_volume" => Settings.GameCuePreviewVolume,
            _ => 0f
        };

        private void SetVolumeValue(string id, float value)
        {
            float clamped = ModSettingsData.Clamp01(value);
            switch (id)
            {
                case "master_cue_volume": Settings.MasterCueVolume = clamped; break;
                case "beacon_target_volume": Settings.BeaconTargetVolume = clamped; break;
                case "beacon_arrival_volume": Settings.BeaconArrivalVolume = clamped; break;
                case "ui_boundary_volume": Settings.UiBoundaryVolume = clamped; break;
                case "ui_wrap_volume": Settings.UiWrapVolume = clamped; break;
                case "ui_activate_volume": Settings.UiActivateVolume = clamped; break;
                case "ui_close_volume": Settings.UiCloseVolume = clamped; break;
                case "notification_ping_volume": Settings.NotificationPingVolume = clamped; break;
                case "game_cue_preview_volume": Settings.GameCuePreviewVolume = clamped; break;
            }
        }

        public static List<SettingsMenuGroup> BuildDefaultGroups()
        {
            return new List<SettingsMenuGroup>
            {
                new SettingsMenuGroup(
                    "general",
                    "settings.group.general",
                    new[]
                    {
                        new SettingsMenuItem("language", "settings.item.language.label", "settings.item.language.desc", SettingsItemKind.Choice),
                        new SettingsMenuItem("show_startup_demo_notice", "settings.item.show_startup_demo_notice.label", "settings.item.show_startup_demo_notice.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("interrupt_on_navigation", "settings.item.interrupt_on_navigation.label", "settings.item.interrupt_on_navigation.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_sound_cue_preview", "settings.item.announce_sound_cue_preview.label", "settings.item.announce_sound_cue_preview.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("auto_read_tooltips", "settings.item.auto_read_tooltips.label", "settings.item.auto_read_tooltips.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("auto_read_screen_transitions", "settings.item.auto_read_screen_transitions.label", "settings.item.auto_read_screen_transitions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_roles", "settings.item.announce_roles.label", "settings.item.announce_roles.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_positions", "settings.item.announce_positions.label", "settings.item.announce_positions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_mod_descriptions", "settings.item.announce_mod_descriptions.label", "settings.item.announce_mod_descriptions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_mod_hints", "settings.item.announce_mod_hints.label", "settings.item.announce_mod_hints.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_game_descriptions", "settings.item.announce_game_descriptions.label", "settings.item.announce_game_descriptions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_quest_rewards", "settings.item.announce_quest_rewards.label", "settings.item.announce_quest_rewards.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_resource_changes", "settings.item.announce_resource_changes.label", "settings.item.announce_resource_changes.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_visual_cues", "settings.item.announce_visual_cues.label", "settings.item.announce_visual_cues.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_travel_milestones", "settings.item.announce_travel_milestones.label", "settings.item.announce_travel_milestones.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("travel_milestone_meters", "settings.item.travel_milestone_meters.label", "settings.item.travel_milestone_meters.desc", SettingsItemKind.Choice),
                        new SettingsMenuItem("auto_click_animals", "settings.item.auto_click_animals.label", "settings.item.auto_click_animals.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("concise_speech", "settings.item.concise_speech.label", "settings.item.concise_speech.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("enable_shift_tab_navigation", "settings.item.enable_shift_tab_navigation.label", "settings.item.enable_shift_tab_navigation.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("debug_logging", "settings.item.debug_logging.label", "settings.item.debug_logging.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("enable_debug_commands", "settings.item.enable_debug_commands.label", "settings.item.enable_debug_commands.desc", SettingsItemKind.Toggle)
                    }),
                new SettingsMenuGroup(
                    "navigation",
                    "settings.group.navigation",
                    new[]
                    {
                        new SettingsMenuItem("wrap_menus", "settings.item.wrap_menus.label", "settings.item.wrap_menus.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("first_letter_navigation", "settings.item.first_letter_navigation.label", "settings.item.first_letter_navigation.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_first_letter_no_match", "settings.item.announce_first_letter_no_match.label", "settings.item.announce_first_letter_no_match.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("arrow_key_line_reading", "settings.item.arrow_key_line_reading.label", "settings.item.arrow_key_line_reading.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("scanner_enabled", "settings.item.scanner_enabled.label", "settings.item.scanner_enabled.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("scanner_category", "settings.item.scanner_category.label", "settings.item.scanner_category.desc", SettingsItemKind.Choice),
                        new SettingsMenuItem("auto_announce_passing", "settings.item.auto_announce_passing.label", "settings.item.auto_announce_passing.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("buffer_enabled", "settings.item.buffer_enabled.label", "settings.item.buffer_enabled.desc", SettingsItemKind.Toggle)
                    }),
                new SettingsMenuGroup(
                    "audio",
                    "settings.group.audio",
                    new[]
                    {
                        new SettingsMenuItem("master_cue_volume", "settings.item.master_cue_volume.label", "settings.item.master_cue_volume.desc", SettingsItemKind.Volume, ModAudioCue.NotificationPing),
                        new SettingsMenuItem("beacon_enabled", "settings.item.beacon_enabled.label", "settings.item.beacon_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.BeaconTarget),
                        new SettingsMenuItem("beacon_target_enabled", "settings.item.beacon_target_enabled.label", "settings.item.beacon_target_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.BeaconTarget),
                        new SettingsMenuItem("beacon_target_volume", "settings.item.beacon_target_volume.label", "settings.item.beacon_target_volume.desc", SettingsItemKind.Volume, ModAudioCue.BeaconTarget),
                        new SettingsMenuItem("beacon_arrival_enabled", "settings.item.beacon_arrival_enabled.label", "settings.item.beacon_arrival_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.BeaconArrival),
                        new SettingsMenuItem("beacon_arrival_volume", "settings.item.beacon_arrival_volume.label", "settings.item.beacon_arrival_volume.desc", SettingsItemKind.Volume, ModAudioCue.BeaconArrival),
                        new SettingsMenuItem("ui_boundary_enabled", "settings.item.ui_boundary_enabled.label", "settings.item.ui_boundary_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.UiBoundary),
                        new SettingsMenuItem("ui_boundary_volume", "settings.item.ui_boundary_volume.label", "settings.item.ui_boundary_volume.desc", SettingsItemKind.Volume, ModAudioCue.UiBoundary),
                        new SettingsMenuItem("ui_wrap_enabled", "settings.item.ui_wrap_enabled.label", "settings.item.ui_wrap_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.UiWrap),
                        new SettingsMenuItem("ui_wrap_volume", "settings.item.ui_wrap_volume.label", "settings.item.ui_wrap_volume.desc", SettingsItemKind.Volume, ModAudioCue.UiWrap),
                        new SettingsMenuItem("ui_activate_enabled", "settings.item.ui_activate_enabled.label", "settings.item.ui_activate_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.UiActivate),
                        new SettingsMenuItem("ui_activate_volume", "settings.item.ui_activate_volume.label", "settings.item.ui_activate_volume.desc", SettingsItemKind.Volume, ModAudioCue.UiActivate),
                        new SettingsMenuItem("ui_close_enabled", "settings.item.ui_close_enabled.label", "settings.item.ui_close_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.UiClose),
                        new SettingsMenuItem("ui_close_volume", "settings.item.ui_close_volume.label", "settings.item.ui_close_volume.desc", SettingsItemKind.Volume, ModAudioCue.UiClose),
                        new SettingsMenuItem("notification_ping_enabled", "settings.item.notification_ping_enabled.label", "settings.item.notification_ping_enabled.desc", SettingsItemKind.Toggle, ModAudioCue.NotificationPing),
                        new SettingsMenuItem("notification_ping_volume", "settings.item.notification_ping_volume.label", "settings.item.notification_ping_volume.desc", SettingsItemKind.Volume, ModAudioCue.NotificationPing),
                        new SettingsMenuItem("game_cue_preview_volume", "settings.item.game_cue_preview_volume.label", "settings.item.game_cue_preview_volume.desc", SettingsItemKind.Volume, ModAudioCue.NotificationPing)
                    }),
                new SettingsMenuGroup(
                    "reset",
                    "settings.group.reset",
                    new[]
                    {
                        new SettingsMenuItem("reset_defaults", "settings.item.reset_defaults.label", "settings.item.reset_defaults.desc", SettingsItemKind.Action)
                    })
            };
        }
    }
}
