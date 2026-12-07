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
        public bool ChangedGroup { get; }
        public ModAudioCue? PreviewCue { get; }
        public bool WasReset { get; }

        public SettingsActionResult(
            string announcement,
            bool moved = false,
            bool changed = false,
            bool hitBoundary = false,
            bool changedGroup = false,
            ModAudioCue? previewCue = null,
            bool wasReset = false)
        {
            Announcement = announcement ?? string.Empty;
            Moved = moved;
            Changed = changed;
            HitBoundary = hitBoundary;
            ChangedGroup = changedGroup;
            PreviewCue = previewCue;
            WasReset = wasReset;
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
    /// - Always respects <see cref="ModSettingsData.WrapMenus"/> and exposes <see cref="LastHitBoundary"/>.
    /// </summary>
    public sealed class ModSettingsMenuModel
    {
        private readonly List<SettingsMenuGroup> _groups;
        private int _groupIndex;
        private int _entryIndex = -1;

        public ModSettingsData Settings { get; }
        public bool IsOpen { get; private set; }
        public bool LastHitBoundary { get; private set; }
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
            IsResetConfirmationPending = false;
            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                loc.T("settings.menu.opened"),
                FormatCurrentGroupAnnouncement(loc));
        }

        public string Close(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsOpen = false;
            LastHitBoundary = false;
            IsResetConfirmationPending = false;
            return TextSanitizer.NormalizeForSpeech(loc.T("settings.menu.closed"), loc.CurrentLanguage);
        }

        public SettingsActionResult MoveNext(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;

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
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult MovePrevious(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;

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
                return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: true, changedGroup: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult NextGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;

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
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult PreviousGroup(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;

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
                return new SettingsActionResult(FormatCurrentGroupAnnouncement(loc), moved: true, changedGroup: true);
            }

            LastHitBoundary = true;
            return new SettingsActionResult(FormatCurrentAnnouncement(loc), moved: false, hitBoundary: true);
        }

        public SettingsActionResult First(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            IsResetConfirmationPending = false;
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

        public SettingsActionResult AdjustLeft(LocalizationManager loc) => AdjustValue(loc, -1);

        public SettingsActionResult AdjustRight(LocalizationManager loc) => AdjustValue(loc, 1);

        /// <summary>
        /// Left / Right arrow adjustment on the focused setting item.
        /// Adjusts volumes by +/- 5%, toggles booleans, or cycles choices.
        /// </summary>
        public SettingsActionResult AdjustValue(LocalizationManager loc, int delta)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            int direction = delta < 0 ? -1 : 1;

            if (IsOnGroupHeading)
            {
                LastHitBoundary = false;
                return new SettingsActionResult(
                    TextSanitizer.JoinSentences(
                        loc.CurrentLanguage,
                        FormatCurrentGroupAnnouncement(loc),
                        loc.T("settings.menu.group_heading_hint")));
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
                    return new SettingsActionResult(FormatCurrentItemAnnouncement(loc, includePosition: false));

                default:
                    LastHitBoundary = false;
                    return new SettingsActionResult(FormatCurrentAnnouncement(loc));
            }
        }

        /// <summary>
        /// Enter / Space activation on the focused node:
        /// - Group Heading: re-announces heading + hint to press Down arrow.
        /// - Toggle: flips boolean value and previews cue if enabled.
        /// - Choice: advances to the next option.
        /// - Volume: previews the sound cue live at the current volume.
        /// - Reset: 2-step confirmation (first Enter prompts; second Enter resets all settings to defaults).
        /// </summary>
        public SettingsActionResult Activate(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            if (IsOnGroupHeading)
            {
                LastHitBoundary = false;
                return new SettingsActionResult(
                    TextSanitizer.JoinSentences(
                        loc.CurrentLanguage,
                        FormatCurrentGroupAnnouncement(loc),
                        loc.T("settings.menu.group_heading_hint")));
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
                    return new SettingsActionResult(FormatCurrentAnnouncement(loc));
            }
        }

        public string FormatCurrentAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return IsOnGroupHeading
                ? FormatCurrentGroupAnnouncement(loc)
                : FormatCurrentItemAnnouncement(loc, includePosition: Settings.AnnounceRolesAndPositions && !Settings.ConciseSpeech);
        }

        public string FormatCurrentGroupAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            string title = loc.T(CurrentGroup.TitleKey);
            return TextSanitizer.NormalizeForSpeech(
                loc.T("settings.menu.group_header", title, _groupIndex + 1, _groups.Count, CurrentGroup.Items.Count),
                loc.CurrentLanguage);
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
            string desc = Settings.ConciseSpeech ? string.Empty : loc.T(item.DescriptionKey);
            string pos = includePosition
                ? loc.T("settings.menu.item_position", _entryIndex + 1, CurrentGroup.Items.Count)
                : string.Empty;

            return TextSanitizer.JoinSentences(loc.CurrentLanguage, valueLine, desc, pos);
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

        private SettingsActionResult ToggleItem(SettingsMenuItem item, LocalizationManager loc)
        {
            bool newValue = !GetBoolValue(item.Id);
            SetBoolValue(item.Id, newValue);
            LastHitBoundary = false;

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
                previewCue: preview);
        }

        private SettingsActionResult AdjustVolumeItem(SettingsMenuItem item, int deltaPercent, LocalizationManager loc)
        {
            int currentPercent = ModSettingsData.ToPercent(GetVolumeValue(item.Id));
            // Snap to nearest 5% step before applying delta if value came from manual config edit.
            int targetPercent = currentPercent + deltaPercent;
            if (targetPercent < 0) targetPercent = 0;
            if (targetPercent > 100) targetPercent = 100;

            bool changed = targetPercent != currentPercent;
            LastHitBoundary = !changed;

            if (changed)
            {
                SetVolumeValue(item.Id, ModSettingsData.FromPercent(targetPercent));
                SettingsChanged?.Invoke(Settings);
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
                previewCue: preview);
        }

        private SettingsActionResult AdjustChoiceItem(SettingsMenuItem item, int delta, LocalizationManager loc)
        {
            LastHitBoundary = false;
            switch (item.Id)
            {
                case "language":
                {
                    var langs = loc.AvailableLanguages;
                    if (langs.Count <= 1)
                    {
                        return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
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

                    int nextIdx = ((idx + delta) % langs.Count + langs.Count) % langs.Count;
                    string nextCode = langs[nextIdx].Code;
                    loc.SetLanguage(nextCode);
                    Settings.Language = loc.CurrentLanguage;
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: true);
                }

                case "travel_milestone_meters":
                {
                    var opts = ModSettingsData.TravelMilestoneOptions;
                    int normalized = ModSettingsData.NormalizeTravelMilestoneMeters(Settings.TravelMilestoneMeters);
                    int idx = Array.IndexOf(opts, normalized);
                    if (idx < 0) idx = 1;
                    int nextIdx = ((idx + delta) % opts.Length + opts.Length) % opts.Length;
                    Settings.TravelMilestoneMeters = opts[nextIdx];
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: true);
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

                    int nextIdx = ((idx + delta) % cats.Count + cats.Count) % cats.Count;
                    Settings.ScannerCategory = cats[nextIdx];
                    SettingsChanged?.Invoke(Settings);
                    return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: true);
                }

                default:
                    return new SettingsActionResult(FormatItemValueAnnouncement(item, loc), changed: false);
            }
        }

        private SettingsActionResult ActivateActionItem(SettingsMenuItem item, LocalizationManager loc)
        {
            if (item.Id == "reset_defaults")
            {
                LastHitBoundary = false;
                if (!IsResetConfirmationPending)
                {
                    IsResetConfirmationPending = true;
                    return new SettingsActionResult(
                        TextSanitizer.NormalizeForSpeech(loc.T("settings.reset.confirm_prompt"), loc.CurrentLanguage),
                        changed: false);
                }

                IsResetConfirmationPending = false;
                Settings.ResetToDefaults();
                loc.SetLanguage(Settings.Language);
                SettingsChanged?.Invoke(Settings);

                ModAudioCue cue = ModAudioCue.NotificationPing;
                PreviewCueRequested?.Invoke(cue);

                return new SettingsActionResult(
                    TextSanitizer.NormalizeForSpeech(loc.T("settings.reset.done"), loc.CurrentLanguage),
                    changed: true,
                    previewCue: cue,
                    wasReset: true);
            }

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
            "interrupt_on_navigation" => Settings.InterruptOnNavigation,
            "announce_sound_cue_preview" => Settings.AnnounceSoundCuePreview,
            "auto_read_tooltips" => Settings.AutoReadTooltips,
            "auto_read_screen_transitions" => Settings.AutoReadScreenTransitions,
            "announce_roles_and_positions" => Settings.AnnounceRolesAndPositions,
            "announce_travel_milestones" => Settings.AnnounceTravelMilestones,
            "auto_click_animals" => Settings.AutoEnableAutoClickAnimals,
            "concise_speech" => Settings.ConciseSpeech,
            "enable_shift_tab_navigation" => Settings.EnableShiftTabNavigation,
            "debug_logging" => Settings.DebugLogging,
            "wrap_menus" => Settings.WrapMenus,
            "scanner_enabled" => Settings.ScannerEnabled,
            "auto_announce_passing" => Settings.AutoAnnouncePassingObjects,
            "beacon_enabled" => Settings.BeaconEnabled,
            "beacon_target_enabled" => Settings.BeaconTargetEnabled,
            "beacon_arrival_enabled" => Settings.BeaconArrivalEnabled,
            "ui_boundary_enabled" => Settings.UiBoundaryEnabled,
            "notification_ping_enabled" => Settings.NotificationPingEnabled,
            _ => false
        };

        private void SetBoolValue(string id, bool value)
        {
            switch (id)
            {
                case "interrupt_on_navigation": Settings.InterruptOnNavigation = value; break;
                case "announce_sound_cue_preview": Settings.AnnounceSoundCuePreview = value; break;
                case "auto_read_tooltips": Settings.AutoReadTooltips = value; break;
                case "auto_read_screen_transitions": Settings.AutoReadScreenTransitions = value; break;
                case "announce_roles_and_positions": Settings.AnnounceRolesAndPositions = value; break;
                case "announce_travel_milestones": Settings.AnnounceTravelMilestones = value; break;
                case "auto_click_animals": Settings.AutoEnableAutoClickAnimals = value; break;
                case "concise_speech": Settings.ConciseSpeech = value; break;
                case "enable_shift_tab_navigation": Settings.EnableShiftTabNavigation = value; break;
                case "debug_logging": Settings.DebugLogging = value; break;
                case "wrap_menus": Settings.WrapMenus = value; break;
                case "scanner_enabled": Settings.ScannerEnabled = value; break;
                case "auto_announce_passing": Settings.AutoAnnouncePassingObjects = value; break;
                case "beacon_enabled": Settings.BeaconEnabled = value; break;
                case "beacon_target_enabled": Settings.BeaconTargetEnabled = value; break;
                case "beacon_arrival_enabled": Settings.BeaconArrivalEnabled = value; break;
                case "ui_boundary_enabled": Settings.UiBoundaryEnabled = value; break;
                case "notification_ping_enabled": Settings.NotificationPingEnabled = value; break;
            }
        }

        private float GetVolumeValue(string id) => id switch
        {
            "master_cue_volume" => Settings.MasterCueVolume,
            "beacon_target_volume" => Settings.BeaconTargetVolume,
            "beacon_arrival_volume" => Settings.BeaconArrivalVolume,
            "ui_boundary_volume" => Settings.UiBoundaryVolume,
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
                        new SettingsMenuItem("interrupt_on_navigation", "settings.item.interrupt_on_navigation.label", "settings.item.interrupt_on_navigation.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_sound_cue_preview", "settings.item.announce_sound_cue_preview.label", "settings.item.announce_sound_cue_preview.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("auto_read_tooltips", "settings.item.auto_read_tooltips.label", "settings.item.auto_read_tooltips.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("auto_read_screen_transitions", "settings.item.auto_read_screen_transitions.label", "settings.item.auto_read_screen_transitions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_roles_and_positions", "settings.item.announce_roles_and_positions.label", "settings.item.announce_roles_and_positions.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("announce_travel_milestones", "settings.item.announce_travel_milestones.label", "settings.item.announce_travel_milestones.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("travel_milestone_meters", "settings.item.travel_milestone_meters.label", "settings.item.travel_milestone_meters.desc", SettingsItemKind.Choice),
                        new SettingsMenuItem("auto_click_animals", "settings.item.auto_click_animals.label", "settings.item.auto_click_animals.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("concise_speech", "settings.item.concise_speech.label", "settings.item.concise_speech.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("enable_shift_tab_navigation", "settings.item.enable_shift_tab_navigation.label", "settings.item.enable_shift_tab_navigation.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("debug_logging", "settings.item.debug_logging.label", "settings.item.debug_logging.desc", SettingsItemKind.Toggle)
                    }),
                new SettingsMenuGroup(
                    "navigation",
                    "settings.group.navigation",
                    new[]
                    {
                        new SettingsMenuItem("wrap_menus", "settings.item.wrap_menus.label", "settings.item.wrap_menus.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("scanner_enabled", "settings.item.scanner_enabled.label", "settings.item.scanner_enabled.desc", SettingsItemKind.Toggle),
                        new SettingsMenuItem("scanner_category", "settings.item.scanner_category.label", "settings.item.scanner_category.desc", SettingsItemKind.Choice),
                        new SettingsMenuItem("auto_announce_passing", "settings.item.auto_announce_passing.label", "settings.item.auto_announce_passing.desc", SettingsItemKind.Toggle)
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
