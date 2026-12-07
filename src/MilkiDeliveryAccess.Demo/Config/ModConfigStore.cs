using System;
using BepInEx.Configuration;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;

namespace MilkiDeliveryAccess.Demo.Config
{
    /// <summary>
    /// Shared index stepping helper honoring global WrapMenus setting and reporting boundary hits.
    /// </summary>
    internal static class NavigationHelper
    {
        public static int StepIndex(int current, int delta, int count, bool wrap, out bool hitBoundary)
        {
            hitBoundary = false;
            if (count <= 0)
            {
                hitBoundary = true;
                return -1;
            }

            if (current < 0 || current >= count)
            {
                return delta >= 0 ? 0 : count - 1;
            }

            if (count == 1)
            {
                hitBoundary = true;
                return 0;
            }

            int next = current + delta;
            if (next < 0)
            {
                hitBoundary = true;
                return wrap ? count - 1 : 0;
            }

            if (next >= count)
            {
                hitBoundary = true;
                return wrap ? 0 : count - 1;
            }

            return next;
        }
    }

    /// <summary>
    /// Binds all 27 <see cref="ModSettingsData"/> properties to BepInEx <see cref="ConfigFile"/>
    /// with instant persistence on any change or reset-to-defaults.
    /// </summary>
    internal sealed class ModConfigStore
    {
        private readonly ConfigFile _config;

        // Group 1 — General & Speech
        private readonly ConfigEntry<string> _language;
        private readonly ConfigEntry<bool> _interruptOnNavigation;
        private readonly ConfigEntry<bool> _announceSoundCuePreview;
        private readonly ConfigEntry<bool> _autoReadTooltips;
        private readonly ConfigEntry<bool> _autoReadScreenTransitions;
        private readonly ConfigEntry<bool> _announceRolesAndPositions;
        private readonly ConfigEntry<bool> _announceTravelMilestones;
        private readonly ConfigEntry<int> _travelMilestoneMeters;
        private readonly ConfigEntry<bool> _autoEnableAutoClickAnimals;
        private readonly ConfigEntry<bool> _conciseSpeech;
        private readonly ConfigEntry<bool> _enableShiftTabNavigation;
        private readonly ConfigEntry<bool> _debugLogging;

        // Group 2 — Menus, Wrapping & World Scanner
        private readonly ConfigEntry<bool> _wrapMenus;
        private readonly ConfigEntry<bool> _scannerEnabled;
        private readonly ConfigEntry<string> _scannerCategory;
        private readonly ConfigEntry<bool> _autoAnnouncePassingObjects;

        // Group 3 — Audio & Sound Cue Volumes
        private readonly ConfigEntry<float> _masterCueVolume;
        private readonly ConfigEntry<bool> _beaconEnabled;
        private readonly ConfigEntry<bool> _beaconTargetEnabled;
        private readonly ConfigEntry<float> _beaconTargetVolume;
        private readonly ConfigEntry<bool> _beaconArrivalEnabled;
        private readonly ConfigEntry<float> _beaconArrivalVolume;
        private readonly ConfigEntry<bool> _uiBoundaryEnabled;
        private readonly ConfigEntry<float> _uiBoundaryVolume;
        private readonly ConfigEntry<bool> _notificationPingEnabled;
        private readonly ConfigEntry<float> _notificationPingVolume;
        private readonly ConfigEntry<float> _gameCuePreviewVolume;

        public ModConfigStore(ConfigFile config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            var defaults = ModSettingsData.CreateDefaults();
            var volRange = new AcceptableValueRange<float>(0f, 1f);

            // Group 1 — General & Speech
            _language = config.Bind("General", "Language", defaults.Language, "Mod and screen reader language code (en, th, or external locale code).");
            _interruptOnNavigation = config.Bind("Speech", "InterruptOnNavigation", defaults.InterruptOnNavigation, "Interrupt previous speech immediately when navigating menus or targets.");
            _announceSoundCuePreview = config.Bind("Speech", "AnnounceSoundCuePreview", defaults.AnnounceSoundCuePreview, "Announce 'Playing sound cue' when previewing cues in Shift+F1 (turn off to hear only the sound).");
            _autoReadTooltips = config.Bind("Speech", "AutoReadTooltips", defaults.AutoReadTooltips, "Automatically speak hover tooltips when activated.");
            _autoReadScreenTransitions = config.Bind("Speech", "AutoReadScreenTransitions", defaults.AutoReadScreenTransitions, "Automatically announce screen titles on screen transitions.");
            _announceRolesAndPositions = config.Bind("Speech", "AnnounceRolesAndPositions", defaults.AnnounceRolesAndPositions, "Include control roles and list positions (e.g. '1 of 5') in announcements.");
            _announceTravelMilestones = config.Bind("Gameplay", "AnnounceTravelMilestones", defaults.AnnounceTravelMilestones, "Announce remaining distance periodically while biking.");
            _travelMilestoneMeters = config.Bind("Gameplay", "TravelMilestoneMeters", defaults.TravelMilestoneMeters, new ConfigDescription("Distance interval in meters for travel progress announcements (25, 50, or 100).", new AcceptableValueList<int>(25, 50, 100)));
            _autoEnableAutoClickAnimals = config.Bind("Gameplay", "AutoEnableAutoClickAnimals", defaults.AutoEnableAutoClickAnimals, "Automatically enable the game's built-in Auto Click Animals accessibility toggle if off.");
            _conciseSpeech = config.Bind("Speech", "ConciseSpeech", defaults.ConciseSpeech, "Shorten menu announcements by omitting extra descriptions and hints.");
            _enableShiftTabNavigation = config.Bind("Input", "EnableShiftTabNavigation", defaults.EnableShiftTabNavigation, "Allow Shift+Tab for backward focus cycling. Off by default to avoid conflicting with Steam Overlay.");
            _debugLogging = config.Bind("Diagnostics", "DebugLogging", defaults.DebugLogging, "Write verbose runtime tracing into BepInEx/LogOutput.log for troubleshooting.");

            // Group 2 — Menus, Wrapping & World Scanner
            _wrapMenus = config.Bind("Navigation", "WrapMenus", defaults.WrapMenus, "Wrap from the end back to the start in menus, lists, tabs, Help Browser, Mod Settings, and World Scanner.");
            _scannerEnabled = config.Bind("Scanner", "ScannerEnabled", defaults.ScannerEnabled, "Enable the F7 World Scanner and quick target cycling.");
            _scannerCategory = config.Bind("Scanner", "ScannerCategory", defaults.ScannerCategory.ToString(), "Default category filter for the World Scanner (All, NpcAndDelivery, Resources, ShopAndStations, TravelAndExits).");
            _autoAnnouncePassingObjects = config.Bind("Scanner", "AutoAnnouncePassingObjects", defaults.AutoAnnouncePassingObjects, "Automatically announce passing objects while riding manually.");

            // Group 3 — Audio & Sound Cue Volumes
            _masterCueVolume = config.Bind("AudioBeacon", "MasterCueVolume", defaults.MasterCueVolume, new ConfigDescription("Master volume multiplier for all mod sound cues (0.0 to 1.0).", volRange));
            _beaconEnabled = config.Bind("AudioBeacon", "BeaconEnabled", defaults.BeaconEnabled, "Enable procedural stereo audio beacon pulses and arrival chimes.");
            _beaconTargetEnabled = config.Bind("AudioBeacon", "BeaconTargetEnabled", defaults.BeaconTargetEnabled, "Enable directional stereo audio beacon pulses.");
            _beaconTargetVolume = config.Bind("AudioBeacon", "BeaconTargetVolume", defaults.BeaconTargetVolume, new ConfigDescription("Volume for directional stereo audio beacon pulses (0.0 to 1.0).", volRange));
            _beaconArrivalEnabled = config.Bind("AudioBeacon", "BeaconArrivalEnabled", defaults.BeaconArrivalEnabled, "Enable arrival chime when reaching the selected target.");
            _beaconArrivalVolume = config.Bind("AudioBeacon", "BeaconArrivalVolume", defaults.BeaconArrivalVolume, new ConfigDescription("Volume for target arrival chime (0.0 to 1.0).", volRange));
            _uiBoundaryEnabled = config.Bind("AudioBeacon", "UiBoundaryEnabled", defaults.UiBoundaryEnabled, "Enable subtle tick sound when hitting the start or end of a list.");
            _uiBoundaryVolume = config.Bind("AudioBeacon", "UiBoundaryVolume", defaults.UiBoundaryVolume, new ConfigDescription("Volume for list boundary tick cue (0.0 to 1.0).", volRange));
            _notificationPingEnabled = config.Bind("AudioBeacon", "NotificationPingEnabled", defaults.NotificationPingEnabled, "Enable gentle notification ping for quests and alerts.");
            _notificationPingVolume = config.Bind("AudioBeacon", "NotificationPingVolume", defaults.NotificationPingVolume, new ConfigDescription("Volume for notification ping cue (0.0 to 1.0).", volRange));
            _gameCuePreviewVolume = config.Bind("AudioBeacon", "GameCuePreviewVolume", defaults.GameCuePreviewVolume, new ConfigDescription("Volume for previewing game sound cues in Shift+F1 (0.0 to 1.0).", volRange));
        }

        public ModSettingsData Load()
        {
            var data = ModSettingsData.CreateDefaults();
            data.Language = _language.Value;
            data.InterruptOnNavigation = _interruptOnNavigation.Value;
            data.AnnounceSoundCuePreview = _announceSoundCuePreview.Value;
            data.AutoReadTooltips = _autoReadTooltips.Value;
            data.AutoReadScreenTransitions = _autoReadScreenTransitions.Value;
            data.AnnounceRolesAndPositions = _announceRolesAndPositions.Value;
            data.AnnounceTravelMilestones = _announceTravelMilestones.Value;
            data.TravelMilestoneMeters = _travelMilestoneMeters.Value;
            data.AutoEnableAutoClickAnimals = _autoEnableAutoClickAnimals.Value;
            data.ConciseSpeech = _conciseSpeech.Value;
            data.EnableShiftTabNavigation = _enableShiftTabNavigation.Value;
            data.DebugLogging = _debugLogging.Value;

            data.WrapMenus = _wrapMenus.Value;
            data.ScannerEnabled = _scannerEnabled.Value;
            if (Enum.TryParse(_scannerCategory.Value, ignoreCase: true, out ScannerCategory parsedCat))
            {
                data.ScannerCategory = parsedCat;
            }
            data.AutoAnnouncePassingObjects = _autoAnnouncePassingObjects.Value;

            data.MasterCueVolume = _masterCueVolume.Value;
            data.BeaconEnabled = _beaconEnabled.Value;
            data.BeaconTargetEnabled = _beaconTargetEnabled.Value;
            data.BeaconTargetVolume = _beaconTargetVolume.Value;
            data.BeaconArrivalEnabled = _beaconArrivalEnabled.Value;
            data.BeaconArrivalVolume = _beaconArrivalVolume.Value;
            data.UiBoundaryEnabled = _uiBoundaryEnabled.Value;
            data.UiBoundaryVolume = _uiBoundaryVolume.Value;
            data.NotificationPingEnabled = _notificationPingEnabled.Value;
            data.NotificationPingVolume = _notificationPingVolume.Value;
            data.GameCuePreviewVolume = _gameCuePreviewVolume.Value;

            data.Normalize();
            return data;
        }

        public void Save(ModSettingsData data)
        {
            if (data == null) return;
            data.Normalize();

            _language.Value = data.Language;
            _interruptOnNavigation.Value = data.InterruptOnNavigation;
            _announceSoundCuePreview.Value = data.AnnounceSoundCuePreview;
            _autoReadTooltips.Value = data.AutoReadTooltips;
            _autoReadScreenTransitions.Value = data.AutoReadScreenTransitions;
            _announceRolesAndPositions.Value = data.AnnounceRolesAndPositions;
            _announceTravelMilestones.Value = data.AnnounceTravelMilestones;
            _travelMilestoneMeters.Value = data.TravelMilestoneMeters;
            _autoEnableAutoClickAnimals.Value = data.AutoEnableAutoClickAnimals;
            _conciseSpeech.Value = data.ConciseSpeech;
            _enableShiftTabNavigation.Value = data.EnableShiftTabNavigation;
            _debugLogging.Value = data.DebugLogging;

            _wrapMenus.Value = data.WrapMenus;
            _scannerEnabled.Value = data.ScannerEnabled;
            _scannerCategory.Value = data.ScannerCategory.ToString();
            _autoAnnouncePassingObjects.Value = data.AutoAnnouncePassingObjects;

            _masterCueVolume.Value = data.MasterCueVolume;
            _beaconEnabled.Value = data.BeaconEnabled;
            _beaconTargetEnabled.Value = data.BeaconTargetEnabled;
            _beaconTargetVolume.Value = data.BeaconTargetVolume;
            _beaconArrivalEnabled.Value = data.BeaconArrivalEnabled;
            _beaconArrivalVolume.Value = data.BeaconArrivalVolume;
            _uiBoundaryEnabled.Value = data.UiBoundaryEnabled;
            _uiBoundaryVolume.Value = data.UiBoundaryVolume;
            _notificationPingEnabled.Value = data.NotificationPingEnabled;
            _notificationPingVolume.Value = data.NotificationPingVolume;
            _gameCuePreviewVolume.Value = data.GameCuePreviewVolume;

            _config.Save();
        }
    }
}
