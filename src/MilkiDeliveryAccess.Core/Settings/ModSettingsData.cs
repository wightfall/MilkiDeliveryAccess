using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Navigation;

namespace MilkiDeliveryAccess.Core.Settings
{
    /// <summary>
    /// Complete engine-agnostic Mod Settings data contract for MilkiDeliveryAccess v1.4+ (46 stored settings).
    /// Synced with BepInEx config in the Unity mod and edited via the accessible F6 <see cref="ModSettingsMenuModel"/>.
    /// </summary>
    public sealed class ModSettingsData
    {
        public static readonly int[] TravelMilestoneOptions = { 25, 50, 100 };

        public const float VolumeStep = 0.05f;
        public const int VolumeStepPercent = 5;

        // Group 1 — General & Speech (21 stored settings)
        public string Language { get; set; } = "en";
        public bool ShowStartupDemoNotice { get; set; } = true;
        public bool InterruptOnNavigation { get; set; } = true;
        public bool AnnounceSoundCuePreview { get; set; } = true;
        public bool AutoReadTooltips { get; set; } = true;
        public bool AutoReadScreenTransitions { get; set; } = true;
        public bool AnnounceRoles { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;
        public bool AnnounceModDescriptions { get; set; } = true;
        public bool AnnounceModHints { get; set; } = true;
        public bool AnnounceGameDescriptions { get; set; } = true;
        public bool AnnounceQuestRewards { get; set; } = true;
        public bool AnnounceResourceChanges { get; set; } = true;
        public bool AnnounceVisualCues { get; set; } = true;
        public bool AnnounceTravelMilestones { get; set; } = true;
        public int TravelMilestoneMeters { get; set; } = 50;
        public bool AutoEnableAutoClickAnimals { get; set; } = true;
        public bool ConciseSpeech { get; set; } = false;
        public bool EnableShiftTabNavigation { get; set; } = false;
        public bool DebugLogging { get; set; } = false;
        public bool EnableDebugCommands { get; set; } = false;

        /// <summary>
        /// Backward-compatible convenience property reflecting whether both <see cref="AnnounceRoles"/>
        /// and <see cref="AnnouncePositions"/> are enabled. Assigning sets both properties together.
        /// Prefer reading and writing <see cref="AnnounceRoles"/> and <see cref="AnnouncePositions"/> independently.
        /// </summary>
        public bool AnnounceRolesAndPositions
        {
            get => AnnounceRoles && AnnouncePositions;
            set
            {
                AnnounceRoles = value;
                AnnouncePositions = value;
            }
        }

        // Effective speech helpers accounting for the master ConciseSpeech shorthand toggle.
        public bool EffectiveAnnounceRoles => AnnounceRoles && !ConciseSpeech;
        public bool EffectiveAnnouncePositions => AnnouncePositions && !ConciseSpeech;
        public bool EffectiveAnnounceModDescriptions => AnnounceModDescriptions && !ConciseSpeech;
        public bool EffectiveAnnounceModHints => AnnounceModHints && !ConciseSpeech;
        public bool EffectiveAnnounceGameDescriptions => AnnounceGameDescriptions && !ConciseSpeech;

        // Group 2 — Menus, Wrapping, World Scanner & Message Buffer (8 stored settings)
        public bool WrapMenus { get; set; } = true;
        public bool FirstLetterNavigation { get; set; } = true;
        public bool AnnounceFirstLetterNoMatch { get; set; } = false;
        public bool ArrowKeyLineReading { get; set; } = true;
        public bool ScannerEnabled { get; set; } = true;
        public ScannerCategory ScannerCategory { get; set; } = ScannerCategory.All;
        public bool AutoAnnouncePassingObjects { get; set; } = true;
        public bool BufferEnabled { get; set; } = true;

        // Group 3 — Audio & Sound Cue Volumes (17 stored settings)
        public float MasterCueVolume { get; set; } = 0.85f;
        public bool BeaconEnabled { get; set; } = true;
        public bool BeaconTargetEnabled { get; set; } = true;
        public float BeaconTargetVolume { get; set; } = 0.80f;
        public bool BeaconArrivalEnabled { get; set; } = true;
        public float BeaconArrivalVolume { get; set; } = 0.90f;
        public bool UiBoundaryEnabled { get; set; } = true;
        public float UiBoundaryVolume { get; set; } = 0.80f;
        public bool UiWrapEnabled { get; set; } = true;
        public float UiWrapVolume { get; set; } = 0.80f;
        public bool UiActivateEnabled { get; set; } = true;
        public float UiActivateVolume { get; set; } = 0.75f;
        public bool UiCloseEnabled { get; set; } = true;
        public float UiCloseVolume { get; set; } = 0.75f;
        public bool NotificationPingEnabled { get; set; } = true;
        public float NotificationPingVolume { get; set; } = 0.90f;
        public float GameCuePreviewVolume { get; set; } = 0.90f;

        public static ModSettingsData CreateDefaults() => new ModSettingsData();

        public ModSettingsData Clone()
        {
            return new ModSettingsData
            {
                Language = Language,
                ShowStartupDemoNotice = ShowStartupDemoNotice,
                InterruptOnNavigation = InterruptOnNavigation,
                AnnounceSoundCuePreview = AnnounceSoundCuePreview,
                AutoReadTooltips = AutoReadTooltips,
                AutoReadScreenTransitions = AutoReadScreenTransitions,
                AnnounceRoles = AnnounceRoles,
                AnnouncePositions = AnnouncePositions,
                AnnounceModDescriptions = AnnounceModDescriptions,
                AnnounceModHints = AnnounceModHints,
                AnnounceGameDescriptions = AnnounceGameDescriptions,
                AnnounceQuestRewards = AnnounceQuestRewards,
                AnnounceResourceChanges = AnnounceResourceChanges,
                AnnounceVisualCues = AnnounceVisualCues,
                AnnounceTravelMilestones = AnnounceTravelMilestones,
                TravelMilestoneMeters = TravelMilestoneMeters,
                AutoEnableAutoClickAnimals = AutoEnableAutoClickAnimals,
                ConciseSpeech = ConciseSpeech,
                EnableShiftTabNavigation = EnableShiftTabNavigation,
                DebugLogging = DebugLogging,
                EnableDebugCommands = EnableDebugCommands,
                WrapMenus = WrapMenus,
                FirstLetterNavigation = FirstLetterNavigation,
                AnnounceFirstLetterNoMatch = AnnounceFirstLetterNoMatch,
                ArrowKeyLineReading = ArrowKeyLineReading,
                ScannerEnabled = ScannerEnabled,
                ScannerCategory = ScannerCategory,
                AutoAnnouncePassingObjects = AutoAnnouncePassingObjects,
                BufferEnabled = BufferEnabled,
                MasterCueVolume = MasterCueVolume,
                BeaconEnabled = BeaconEnabled,
                BeaconTargetEnabled = BeaconTargetEnabled,
                BeaconTargetVolume = BeaconTargetVolume,
                BeaconArrivalEnabled = BeaconArrivalEnabled,
                BeaconArrivalVolume = BeaconArrivalVolume,
                UiBoundaryEnabled = UiBoundaryEnabled,
                UiBoundaryVolume = UiBoundaryVolume,
                UiWrapEnabled = UiWrapEnabled,
                UiWrapVolume = UiWrapVolume,
                UiActivateEnabled = UiActivateEnabled,
                UiActivateVolume = UiActivateVolume,
                UiCloseEnabled = UiCloseEnabled,
                UiCloseVolume = UiCloseVolume,
                NotificationPingEnabled = NotificationPingEnabled,
                NotificationPingVolume = NotificationPingVolume,
                GameCuePreviewVolume = GameCuePreviewVolume
            };
        }

        public void ResetToDefaults()
        {
            Language = "en";
            ShowStartupDemoNotice = true;
            InterruptOnNavigation = true;
            AnnounceSoundCuePreview = true;
            AutoReadTooltips = true;
            AutoReadScreenTransitions = true;
            AnnounceRoles = true;
            AnnouncePositions = true;
            AnnounceModDescriptions = true;
            AnnounceModHints = true;
            AnnounceGameDescriptions = true;
            AnnounceQuestRewards = true;
            AnnounceResourceChanges = true;
            AnnounceVisualCues = true;
            AnnounceTravelMilestones = true;
            TravelMilestoneMeters = 50;
            AutoEnableAutoClickAnimals = true;
            ConciseSpeech = false;
            EnableShiftTabNavigation = false;
            DebugLogging = false;
            EnableDebugCommands = false;

            WrapMenus = true;
            FirstLetterNavigation = true;
            AnnounceFirstLetterNoMatch = false;
            ArrowKeyLineReading = true;
            ScannerEnabled = true;
            ScannerCategory = ScannerCategory.All;
            AutoAnnouncePassingObjects = true;
            BufferEnabled = true;

            MasterCueVolume = 0.85f;
            BeaconEnabled = true;
            BeaconTargetEnabled = true;
            BeaconTargetVolume = 0.80f;
            BeaconArrivalEnabled = true;
            BeaconArrivalVolume = 0.90f;
            UiBoundaryEnabled = true;
            UiBoundaryVolume = 0.80f;
            UiWrapEnabled = true;
            UiWrapVolume = 0.80f;
            UiActivateEnabled = true;
            UiActivateVolume = 0.75f;
            UiCloseEnabled = true;
            UiCloseVolume = 0.75f;
            NotificationPingEnabled = true;
            NotificationPingVolume = 0.90f;
            GameCuePreviewVolume = 0.90f;
        }

        /// <summary>
        /// Clamps all volume values into [0.0, 1.0], validates discrete choices, and ensures Language is non-empty.
        /// </summary>
        public void Normalize()
        {
            Language = string.IsNullOrWhiteSpace(Language) ? "en" : Language.Trim().ToLowerInvariant();
            TravelMilestoneMeters = NormalizeTravelMilestoneMeters(TravelMilestoneMeters);
            if (!Enum.IsDefined(typeof(ScannerCategory), ScannerCategory))
            {
                ScannerCategory = ScannerCategory.All;
            }

            MasterCueVolume = Clamp01(MasterCueVolume);
            BeaconTargetVolume = Clamp01(BeaconTargetVolume);
            BeaconArrivalVolume = Clamp01(BeaconArrivalVolume);
            UiBoundaryVolume = Clamp01(UiBoundaryVolume);
            UiWrapVolume = Clamp01(UiWrapVolume);
            UiActivateVolume = Clamp01(UiActivateVolume);
            UiCloseVolume = Clamp01(UiCloseVolume);
            NotificationPingVolume = Clamp01(NotificationPingVolume);
            GameCuePreviewVolume = Clamp01(GameCuePreviewVolume);
        }

        /// <summary>
        /// Returns the effective playback volume in [0.0, 1.0] for the specified mod synthesized audio cue:
        /// <c>cueEnabled ? MasterCueVolume * cueVolume : 0f</c>.
        /// Beacon cues also require <see cref="BeaconEnabled"/> to be true.
        /// </summary>
        public float GetEffectiveCueVolume(ModAudioCue cue)
        {
            float master = Clamp01(MasterCueVolume);
            if (master <= 0f)
            {
                return 0f;
            }

            return cue switch
            {
                ModAudioCue.BeaconTarget => (BeaconEnabled && BeaconTargetEnabled) ? master * Clamp01(BeaconTargetVolume) : 0f,
                ModAudioCue.BeaconArrival => (BeaconEnabled && BeaconArrivalEnabled) ? master * Clamp01(BeaconArrivalVolume) : 0f,
                ModAudioCue.UiBoundary => UiBoundaryEnabled ? master * Clamp01(UiBoundaryVolume) : 0f,
                ModAudioCue.UiWrap => UiWrapEnabled ? master * Clamp01(UiWrapVolume) : 0f,
                ModAudioCue.UiActivate => UiActivateEnabled ? master * Clamp01(UiActivateVolume) : 0f,
                ModAudioCue.UiClose => UiCloseEnabled ? master * Clamp01(UiCloseVolume) : 0f,
                ModAudioCue.NotificationPing => NotificationPingEnabled ? master * Clamp01(NotificationPingVolume) : 0f,
                _ => 0f
            };
        }

        /// <summary>
        /// Returns the effective playback volume in [0.0, 1.0] for previewing game sound cues in Shift+F1.
        /// </summary>
        public float GetEffectiveGameCuePreviewVolume()
        {
            return Clamp01(MasterCueVolume) * Clamp01(GameCuePreviewVolume);
        }

        public static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        public static int ToPercent(float volume)
        {
            return (int)Math.Round(Clamp01(volume) * 100f, MidpointRounding.AwayFromZero);
        }

        public static float FromPercent(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            return (float)Math.Round(percent / 100.0, 2, MidpointRounding.AwayFromZero);
        }

        public static int NormalizeTravelMilestoneMeters(int meters)
        {
            if (meters <= 37) return 25;
            if (meters <= 75) return 50;
            return 100;
        }
    }
}
