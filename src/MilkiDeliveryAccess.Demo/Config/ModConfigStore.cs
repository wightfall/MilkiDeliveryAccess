using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Config
{
    /// <summary>
    /// Shared index stepping helper honoring global WrapMenus setting and reporting boundary hits.
    /// </summary>
    internal static class NavigationHelper
    {
        public static int StepIndex(int current, int delta, int count, bool wrap, out bool hitBoundary)
        {
            return StepIndex(current, delta, count, wrap, out hitBoundary, out _);
        }

        public static int StepIndex(int current, int delta, int count, bool wrap, out bool hitBoundary, out bool wrapped)
        {
            hitBoundary = false;
            wrapped = false;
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
                if (wrap)
                {
                    wrapped = true;
                    return count - 1;
                }
                hitBoundary = true;
                return 0;
            }

            if (next >= count)
            {
                if (wrap)
                {
                    wrapped = true;
                    return 0;
                }
                hitBoundary = true;
                return count - 1;
            }

            return next;
        }
    }

    /// <summary>
    /// Binds all 46 <see cref="ModSettingsData"/> properties to BepInEx <see cref="ConfigFile"/>
    /// with single-write dirty-checked persistence and automatic legacy key migration.
    /// </summary>
    internal sealed class ModConfigStore
    {
        private readonly ConfigFile _config;
        private bool _writePending;

        /// <summary>Raised when changed settings could not be written, so they are lost when the game closes.</summary>
        public event Action? WriteFailed;

        // Group 1 — General & Speech (21 entries)
        private readonly ConfigEntry<string> _language;
        private readonly ConfigEntry<bool> _showStartupDemoNotice;
        private readonly ConfigEntry<bool> _interruptOnNavigation;
        private readonly ConfigEntry<bool> _announceSoundCuePreview;
        private readonly ConfigEntry<bool> _autoReadTooltips;
        private readonly ConfigEntry<bool> _autoReadScreenTransitions;
        private readonly ConfigEntry<bool> _announceRoles;
        private readonly ConfigEntry<bool> _announcePositions;
        private readonly ConfigEntry<bool> _announceModDescriptions;
        private readonly ConfigEntry<bool> _announceModHints;
        private readonly ConfigEntry<bool> _announceGameDescriptions;
        private readonly ConfigEntry<bool> _announceQuestRewards;
        private readonly ConfigEntry<bool> _announceResourceChanges;
        private readonly ConfigEntry<bool> _announceVisualCues;
        private readonly ConfigEntry<bool> _announceTravelMilestones;
        private readonly ConfigEntry<int> _travelMilestoneMeters;
        private readonly ConfigEntry<bool> _autoEnableAutoClickAnimals;
        private readonly ConfigEntry<bool> _conciseSpeech;
        private readonly ConfigEntry<bool> _enableShiftTabNavigation;
        private readonly ConfigEntry<bool> _debugLogging;
        private readonly ConfigEntry<bool> _enableDebugCommands;

        // Group 2 — Menus, Wrapping, World Scanner & Message Buffer (8 entries)
        private readonly ConfigEntry<bool> _wrapMenus;
        private readonly ConfigEntry<bool> _firstLetterNavigation;
        private readonly ConfigEntry<bool> _announceFirstLetterNoMatch;
        private readonly ConfigEntry<bool> _arrowKeyLineReading;
        private readonly ConfigEntry<bool> _scannerEnabled;
        private readonly ConfigEntry<string> _scannerCategory;
        private readonly ConfigEntry<bool> _autoAnnouncePassingObjects;
        private readonly ConfigEntry<bool> _bufferEnabled;

        // Group 3 — Audio & Sound Cue Volumes (17 entries)
        private readonly ConfigEntry<float> _masterCueVolume;
        private readonly ConfigEntry<bool> _beaconEnabled;
        private readonly ConfigEntry<bool> _beaconTargetEnabled;
        private readonly ConfigEntry<float> _beaconTargetVolume;
        private readonly ConfigEntry<bool> _beaconArrivalEnabled;
        private readonly ConfigEntry<float> _beaconArrivalVolume;
        private readonly ConfigEntry<bool> _uiBoundaryEnabled;
        private readonly ConfigEntry<float> _uiBoundaryVolume;
        private readonly ConfigEntry<bool> _uiWrapEnabled;
        private readonly ConfigEntry<float> _uiWrapVolume;
        private readonly ConfigEntry<bool> _uiActivateEnabled;
        private readonly ConfigEntry<float> _uiActivateVolume;
        private readonly ConfigEntry<bool> _uiCloseEnabled;
        private readonly ConfigEntry<float> _uiCloseVolume;
        private readonly ConfigEntry<bool> _notificationPingEnabled;
        private readonly ConfigEntry<float> _notificationPingVolume;
        private readonly ConfigEntry<float> _gameCuePreviewVolume;

        public ModConfigStore(ConfigFile config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            var defaults = ModSettingsData.CreateDefaults();
            var volRange = new AcceptableValueRange<float>(0f, 1f);

            bool? legacyRolesAndPos = TryReadLegacyRolesAndPositions(
                config.ConfigFilePath,
                out bool hasRolesKey,
                out bool hasPositionsKey);

            bool prevSaveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                // Group 1 — General & Speech (21 entries)
                _language = config.Bind("General", "Language", defaults.Language, "Mod and screen reader language code (en, th, or external locale code).");
                _showStartupDemoNotice = config.Bind("General", "ShowStartupDemoNotice", defaults.ShowStartupDemoNotice, "Show the Demo welcome notice dialog each time the game starts. Turn off to go straight to the Main Menu on launch.");
                _interruptOnNavigation = config.Bind("Speech", "InterruptOnNavigation", defaults.InterruptOnNavigation, "Interrupt previous speech immediately when navigating menus or targets.");
                _announceSoundCuePreview = config.Bind("Speech", "AnnounceSoundCuePreview", defaults.AnnounceSoundCuePreview, "Announce 'Playing sound cue' when previewing cues in Shift+F1 (turn off to hear only the sound).");
                _autoReadTooltips = config.Bind("Speech", "AutoReadTooltips", defaults.AutoReadTooltips, "Automatically speak hover tooltips when activated.");
                _autoReadScreenTransitions = config.Bind("Speech", "AutoReadScreenTransitions", defaults.AutoReadScreenTransitions, "Automatically announce screen titles on screen transitions.");
                _announceRoles = config.Bind("Speech", "AnnounceRoles", defaults.AnnounceRoles, "Include control role words (e.g. 'button', 'toggle', 'dropdown', 'tab') in announcements.");
                _announcePositions = config.Bind("Speech", "AnnouncePositions", defaults.AnnouncePositions, "Include list positions and counts (e.g. '1 of 5', 'Target 1 of 4') in announcements.");
                _announceModDescriptions = config.Bind("Speech", "AnnounceModDescriptions", defaults.AnnounceModDescriptions, "Include mod setting and key/cue descriptions inside F6 Mod Settings and Shift+F1 Help Browser.");
                _announceModHints = config.Bind("Speech", "AnnounceModHints", defaults.AnnounceModHints, "Include extra navigation and usage hints inside F6 Mod Settings and Shift+F1 Help Browser.");
                _announceGameDescriptions = config.Bind("Speech", "AnnounceGameDescriptions", defaults.AnnounceGameDescriptions, "Include in-game item, upgrade, shop, quest, cow food, and interaction descriptions.");
                _announceQuestRewards = config.Bind("Speech", "AnnounceQuestRewards", defaults.AnnounceQuestRewards, "Announce exact quest rewards when completing a quest.");
                _announceResourceChanges = config.Bind("Speech", "AnnounceResourceChanges", defaults.AnnounceResourceChanges, "Announce floating coin, energy, item, and villager trust changes during gameplay.");
                _announceVisualCues = config.Bind("Speech", "AnnounceVisualCues", defaults.AnnounceVisualCues, "Announce visual-only cues such as autosaves, approaching destination, affordability, and NPC/cow/mailbox status badges.");
                _announceTravelMilestones = config.Bind("Gameplay", "AnnounceTravelMilestones", defaults.AnnounceTravelMilestones, "Announce remaining distance periodically while biking.");
                _travelMilestoneMeters = config.Bind("Gameplay", "TravelMilestoneMeters", defaults.TravelMilestoneMeters, new ConfigDescription("Distance interval in meters for travel progress announcements (25, 50, or 100).", new AcceptableValueList<int>(25, 50, 100)));
                _autoEnableAutoClickAnimals = config.Bind("Gameplay", "AutoEnableAutoClickAnimals", defaults.AutoEnableAutoClickAnimals, "Turn on the game's auto click on animals. Turning it off in the game's Settings turns this off too.");
                _conciseSpeech = config.Bind("Speech", "ConciseSpeech", defaults.ConciseSpeech, "Shorten menu announcements by omitting extra descriptions and hints.");
                _enableShiftTabNavigation = config.Bind("Input", "EnableShiftTabNavigation", defaults.EnableShiftTabNavigation, "Allow Shift+Tab for backward focus cycling. Off by default to avoid conflicting with Steam Overlay.");
                _debugLogging = config.Bind("Diagnostics", "DebugLogging", defaults.DebugLogging, "Write verbose runtime tracing into BepInEx/LogOutput.log for troubleshooting.");
                _enableDebugCommands = config.Bind("Diagnostics", "EnableDebugCommands", defaults.EnableDebugCommands, "Enable opt-in debug test commands (F9 status, Shift+F9 cue audit, and debug_commands.txt runner).");

                // Group 2 — Menus, Wrapping, World Scanner & Message Buffer (8 entries)
                _wrapMenus = config.Bind("Navigation", "WrapMenus", defaults.WrapMenus, "Wrap from the end back to the start in menus, lists, tabs, Help Browser, Mod Settings, and World Scanner.");
                _firstLetterNavigation = config.Bind("Navigation", "FirstLetterNavigation", defaults.FirstLetterNavigation, "Type letters or digits inside menus, lists, and overlays to jump directly to matching items (supports English and Thai).");
                _announceFirstLetterNoMatch = config.Bind("Navigation", "AnnounceFirstLetterNoMatch", defaults.AnnounceFirstLetterNoMatch, "Speak 'No item starting with X' when first-letter navigation finds no match (when off, plays only the subtle boundary tick).");
                _arrowKeyLineReading = config.Bind("Navigation", "ArrowKeyLineReading", defaults.ArrowKeyLineReading, "Use Up and Down arrows (and Home/End) to read dialogue, letters, receipts, summaries, milk results, and interaction popups line by line, or repeat a single-line message.");
                _scannerEnabled = config.Bind("Scanner", "ScannerEnabled", defaults.ScannerEnabled, "Enable the F7 World Scanner and quick target cycling.");
                _scannerCategory = config.Bind("Scanner", "ScannerCategory", defaults.ScannerCategory.ToString(), "Default category filter for the World Scanner (All, NpcAndDelivery, Resources, ShopAndStations, TravelAndExits).");
                _autoAnnouncePassingObjects = config.Bind("Scanner", "AutoAnnouncePassingObjects", defaults.AutoAnnouncePassingObjects, "Automatically announce passing objects while riding manually.");
                _bufferEnabled = config.Bind("Buffer", "BufferEnabled", defaults.BufferEnabled, "Enable the gameplay-only categorized Message Buffer and its review hotkeys.");

                // Group 3 — Audio & Sound Cue Volumes (17 entries)
                _masterCueVolume = config.Bind("AudioBeacon", "MasterCueVolume", defaults.MasterCueVolume, new ConfigDescription("Master volume multiplier for all mod sound cues (0.0 to 1.0).", volRange));
                _beaconEnabled = config.Bind("AudioBeacon", "BeaconEnabled", defaults.BeaconEnabled, "Enable procedural stereo audio beacon pulses and arrival chimes.");
                _beaconTargetEnabled = config.Bind("AudioBeacon", "BeaconTargetEnabled", defaults.BeaconTargetEnabled, "Enable directional stereo audio beacon pulses.");
                _beaconTargetVolume = config.Bind("AudioBeacon", "BeaconTargetVolume", defaults.BeaconTargetVolume, new ConfigDescription("Volume for directional stereo audio beacon pulses (0.0 to 1.0).", volRange));
                _beaconArrivalEnabled = config.Bind("AudioBeacon", "BeaconArrivalEnabled", defaults.BeaconArrivalEnabled, "Enable arrival chime when reaching the selected target.");
                _beaconArrivalVolume = config.Bind("AudioBeacon", "BeaconArrivalVolume", defaults.BeaconArrivalVolume, new ConfigDescription("Volume for target arrival chime (0.0 to 1.0).", volRange));
                _uiBoundaryEnabled = config.Bind("AudioBeacon", "UiBoundaryEnabled", defaults.UiBoundaryEnabled, "Enable tick sound when hitting the start or end of a non-wrapping list.");
                _uiBoundaryVolume = config.Bind("AudioBeacon", "UiBoundaryVolume", defaults.UiBoundaryVolume, new ConfigDescription("Volume for list boundary tick cue (0.0 to 1.0).", volRange));
                _uiWrapEnabled = config.Bind("AudioBeacon", "UiWrapEnabled", defaults.UiWrapEnabled, "Enable loop chime when wrapping from end to start or start to end of a list.");
                _uiWrapVolume = config.Bind("AudioBeacon", "UiWrapVolume", defaults.UiWrapVolume, new ConfigDescription("Volume for list wrap chime cue (0.0 to 1.0).", volRange));
                _uiActivateEnabled = config.Bind("AudioBeacon", "UiActivateEnabled", defaults.UiActivateEnabled, "Enable fallback confirmation chirp when activating a control with no game SFX.");
                _uiActivateVolume = config.Bind("AudioBeacon", "UiActivateVolume", defaults.UiActivateVolume, new ConfigDescription("Volume for UI activate chirp cue (0.0 to 1.0).", volRange));
                _uiCloseEnabled = config.Bind("AudioBeacon", "UiCloseEnabled", defaults.UiCloseEnabled, "Enable fallback close chime when closing a menu or overlay with no game SFX.");
                _uiCloseVolume = config.Bind("AudioBeacon", "UiCloseVolume", defaults.UiCloseVolume, new ConfigDescription("Volume for UI close chime cue (0.0 to 1.0).", volRange));
                _notificationPingEnabled = config.Bind("AudioBeacon", "NotificationPingEnabled", defaults.NotificationPingEnabled, "Enable gentle notification ping for quests and alerts.");
                _notificationPingVolume = config.Bind("AudioBeacon", "NotificationPingVolume", defaults.NotificationPingVolume, new ConfigDescription("Volume for notification ping cue (0.0 to 1.0).", volRange));
                _gameCuePreviewVolume = config.Bind("AudioBeacon", "GameCuePreviewVolume", defaults.GameCuePreviewVolume, new ConfigDescription("Volume for previewing game sound cues in Shift+F1 (0.0 to 1.0).", volRange));

                // Migrate legacy v1.1 AnnounceRolesAndPositions setting if present on disk and new split keys were absent.
                if (legacyRolesAndPos.HasValue)
                {
                    if (!hasRolesKey)
                    {
                        _announceRoles.Value = legacyRolesAndPos.Value;
                    }
                    if (!hasPositionsKey)
                    {
                        _announcePositions.Value = legacyRolesAndPos.Value;
                    }
                }

                TryWriteFile();
            }
            finally
            {
                config.SaveOnConfigSet = prevSaveOnSet;
            }
        }

        public ModSettingsData Load()
        {
            var data = ModSettingsData.CreateDefaults();
            data.Language = _language.Value;
            data.ShowStartupDemoNotice = _showStartupDemoNotice.Value;
            data.InterruptOnNavigation = _interruptOnNavigation.Value;
            data.AnnounceSoundCuePreview = _announceSoundCuePreview.Value;
            data.AutoReadTooltips = _autoReadTooltips.Value;
            data.AutoReadScreenTransitions = _autoReadScreenTransitions.Value;
            data.AnnounceRoles = _announceRoles.Value;
            data.AnnouncePositions = _announcePositions.Value;
            data.AnnounceModDescriptions = _announceModDescriptions.Value;
            data.AnnounceModHints = _announceModHints.Value;
            data.AnnounceGameDescriptions = _announceGameDescriptions.Value;
            data.AnnounceQuestRewards = _announceQuestRewards.Value;
            data.AnnounceResourceChanges = _announceResourceChanges.Value;
            data.AnnounceVisualCues = _announceVisualCues.Value;
            data.AnnounceTravelMilestones = _announceTravelMilestones.Value;
            data.TravelMilestoneMeters = _travelMilestoneMeters.Value;
            data.AutoEnableAutoClickAnimals = _autoEnableAutoClickAnimals.Value;
            data.ConciseSpeech = _conciseSpeech.Value;
            data.EnableShiftTabNavigation = _enableShiftTabNavigation.Value;
            data.DebugLogging = _debugLogging.Value;
            data.EnableDebugCommands = _enableDebugCommands.Value;

            data.WrapMenus = _wrapMenus.Value;
            data.FirstLetterNavigation = _firstLetterNavigation.Value;
            data.AnnounceFirstLetterNoMatch = _announceFirstLetterNoMatch.Value;
            data.ArrowKeyLineReading = _arrowKeyLineReading.Value;
            data.ScannerEnabled = _scannerEnabled.Value;
            if (Enum.TryParse(_scannerCategory.Value, ignoreCase: true, out ScannerCategory parsedCat))
            {
                data.ScannerCategory = parsedCat;
            }
            data.AutoAnnouncePassingObjects = _autoAnnouncePassingObjects.Value;
            data.BufferEnabled = _bufferEnabled.Value;

            data.MasterCueVolume = _masterCueVolume.Value;
            data.BeaconEnabled = _beaconEnabled.Value;
            data.BeaconTargetEnabled = _beaconTargetEnabled.Value;
            data.BeaconTargetVolume = _beaconTargetVolume.Value;
            data.BeaconArrivalEnabled = _beaconArrivalEnabled.Value;
            data.BeaconArrivalVolume = _beaconArrivalVolume.Value;
            data.UiBoundaryEnabled = _uiBoundaryEnabled.Value;
            data.UiBoundaryVolume = _uiBoundaryVolume.Value;
            data.UiWrapEnabled = _uiWrapEnabled.Value;
            data.UiWrapVolume = _uiWrapVolume.Value;
            data.UiActivateEnabled = _uiActivateEnabled.Value;
            data.UiActivateVolume = _uiActivateVolume.Value;
            data.UiCloseEnabled = _uiCloseEnabled.Value;
            data.UiCloseVolume = _uiCloseVolume.Value;
            data.NotificationPingEnabled = _notificationPingEnabled.Value;
            data.NotificationPingVolume = _notificationPingVolume.Value;
            data.GameCuePreviewVolume = _gameCuePreviewVolume.Value;

            data.Normalize();
            return data;
        }

        /// <summary>
        /// Persists changed settings in a single disk write by temporarily disabling BepInEx's per-entry SaveOnConfigSet.
        /// Returns true if the settings file was written. A file that cannot be written is logged and tried again on
        /// the next save; until then the settings apply to this session only.
        /// </summary>
        public bool Save(ModSettingsData data)
        {
            if (data == null) return false;
            data.Normalize();

            bool dirty = false;
            bool prevSaveOnSet = _config.SaveOnConfigSet;
            _config.SaveOnConfigSet = false;
            try
            {
                SetStringIfChanged(_language, data.Language, ref dirty);
                SetIfChanged(_showStartupDemoNotice, data.ShowStartupDemoNotice, ref dirty);
                SetIfChanged(_interruptOnNavigation, data.InterruptOnNavigation, ref dirty);
                SetIfChanged(_announceSoundCuePreview, data.AnnounceSoundCuePreview, ref dirty);
                SetIfChanged(_autoReadTooltips, data.AutoReadTooltips, ref dirty);
                SetIfChanged(_autoReadScreenTransitions, data.AutoReadScreenTransitions, ref dirty);
                SetIfChanged(_announceRoles, data.AnnounceRoles, ref dirty);
                SetIfChanged(_announcePositions, data.AnnouncePositions, ref dirty);
                SetIfChanged(_announceModDescriptions, data.AnnounceModDescriptions, ref dirty);
                SetIfChanged(_announceModHints, data.AnnounceModHints, ref dirty);
                SetIfChanged(_announceGameDescriptions, data.AnnounceGameDescriptions, ref dirty);
                SetIfChanged(_announceQuestRewards, data.AnnounceQuestRewards, ref dirty);
                SetIfChanged(_announceResourceChanges, data.AnnounceResourceChanges, ref dirty);
                SetIfChanged(_announceVisualCues, data.AnnounceVisualCues, ref dirty);
                SetIfChanged(_announceTravelMilestones, data.AnnounceTravelMilestones, ref dirty);
                SetIfChanged(_travelMilestoneMeters, data.TravelMilestoneMeters, ref dirty);
                SetIfChanged(_autoEnableAutoClickAnimals, data.AutoEnableAutoClickAnimals, ref dirty);
                SetIfChanged(_conciseSpeech, data.ConciseSpeech, ref dirty);
                SetIfChanged(_enableShiftTabNavigation, data.EnableShiftTabNavigation, ref dirty);
                SetIfChanged(_debugLogging, data.DebugLogging, ref dirty);
                SetIfChanged(_enableDebugCommands, data.EnableDebugCommands, ref dirty);

                SetIfChanged(_wrapMenus, data.WrapMenus, ref dirty);
                SetIfChanged(_firstLetterNavigation, data.FirstLetterNavigation, ref dirty);
                SetIfChanged(_announceFirstLetterNoMatch, data.AnnounceFirstLetterNoMatch, ref dirty);
                SetIfChanged(_arrowKeyLineReading, data.ArrowKeyLineReading, ref dirty);
                SetIfChanged(_scannerEnabled, data.ScannerEnabled, ref dirty);
                SetStringIfChanged(_scannerCategory, data.ScannerCategory.ToString(), ref dirty);
                SetIfChanged(_autoAnnouncePassingObjects, data.AutoAnnouncePassingObjects, ref dirty);
                SetIfChanged(_bufferEnabled, data.BufferEnabled, ref dirty);

                SetFloatIfChanged(_masterCueVolume, data.MasterCueVolume, ref dirty);
                SetIfChanged(_beaconEnabled, data.BeaconEnabled, ref dirty);
                SetIfChanged(_beaconTargetEnabled, data.BeaconTargetEnabled, ref dirty);
                SetFloatIfChanged(_beaconTargetVolume, data.BeaconTargetVolume, ref dirty);
                SetIfChanged(_beaconArrivalEnabled, data.BeaconArrivalEnabled, ref dirty);
                SetFloatIfChanged(_beaconArrivalVolume, data.BeaconArrivalVolume, ref dirty);
                SetIfChanged(_uiBoundaryEnabled, data.UiBoundaryEnabled, ref dirty);
                SetFloatIfChanged(_uiBoundaryVolume, data.UiBoundaryVolume, ref dirty);
                SetIfChanged(_uiWrapEnabled, data.UiWrapEnabled, ref dirty);
                SetFloatIfChanged(_uiWrapVolume, data.UiWrapVolume, ref dirty);
                SetIfChanged(_uiActivateEnabled, data.UiActivateEnabled, ref dirty);
                SetFloatIfChanged(_uiActivateVolume, data.UiActivateVolume, ref dirty);
                SetIfChanged(_uiCloseEnabled, data.UiCloseEnabled, ref dirty);
                SetFloatIfChanged(_uiCloseVolume, data.UiCloseVolume, ref dirty);
                SetIfChanged(_notificationPingEnabled, data.NotificationPingEnabled, ref dirty);
                SetFloatIfChanged(_notificationPingVolume, data.NotificationPingVolume, ref dirty);
                SetFloatIfChanged(_gameCuePreviewVolume, data.GameCuePreviewVolume, ref dirty);

                if (dirty || _writePending)
                {
                    dirty = TryWriteFile();
                }
            }
            finally
            {
                _config.SaveOnConfigSet = prevSaveOnSet;
            }

            return dirty;
        }

        /// <summary>
        /// Writes the settings file. A read-only or locked file must never stop the mod from starting or speaking.
        /// </summary>
        private bool TryWriteFile()
        {
            try
            {
                _config.Save();
                _writePending = false;
                return true;
            }
            catch (Exception ex)
            {
                _writePending = true;
                MilkiDeliveryAccessPlugin.Log?.LogWarning(
                    $"Could not write the settings file '{_config.ConfigFilePath}': {ex.Message} Settings apply to this session only.");
                WriteFailed?.Invoke();
                return false;
            }
        }

        private static void SetIfChanged<T>(ConfigEntry<T> entry, T value, ref bool dirty)
        {
            if (!EqualityComparer<T>.Default.Equals(entry.Value, value))
            {
                entry.Value = value;
                dirty = true;
            }
        }

        private static void SetStringIfChanged(ConfigEntry<string> entry, string value, ref bool dirty)
        {
            if (!string.Equals(entry.Value, value, StringComparison.Ordinal))
            {
                entry.Value = value;
                dirty = true;
            }
        }

        private static void SetFloatIfChanged(ConfigEntry<float> entry, float value, ref bool dirty)
        {
            if (Mathf.Abs(entry.Value - value) > 0.0001f)
            {
                entry.Value = value;
                dirty = true;
            }
        }

        private static bool? TryReadLegacyRolesAndPositions(string? configPath, out bool hasRolesKey, out bool hasPositionsKey)
        {
            hasRolesKey = false;
            hasPositionsKey = false;
            if (string.IsNullOrWhiteSpace(configPath))
            {
                return null;
            }

            bool? legacyVal = null;
            try
            {
                if (!File.Exists(configPath))
                {
                    return null;
                }

                string section = string.Empty;
                foreach (string rawLine in File.ReadLines(configPath))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                    {
                        continue;
                    }

                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }

                    if (!string.Equals(section, "Speech", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "AnnounceRoles", StringComparison.OrdinalIgnoreCase))
                    {
                        hasRolesKey = true;
                    }
                    else if (string.Equals(key, "AnnouncePositions", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPositionsKey = true;
                    }
                    else if (string.Equals(key, "AnnounceRolesAndPositions", StringComparison.OrdinalIgnoreCase)
                             && bool.TryParse(val, out bool parsed))
                    {
                        legacyVal = parsed;
                    }
                }
            }
            catch
            {
                // Ignore read issues during optional legacy migration
            }

            return legacyVal;
        }
    }
}
