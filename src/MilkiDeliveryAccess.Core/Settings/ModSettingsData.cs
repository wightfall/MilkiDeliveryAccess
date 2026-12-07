using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Navigation;

namespace MilkiDeliveryAccess.Core.Settings
{
    /// <summary>
    /// Complete engine-agnostic Mod Settings data contract for MilkiDeliveryAccess v1.1+.
    /// Synced with BepInEx config in the Unity mod and edited via the accessible F6 <see cref="ModSettingsMenuModel"/>.
    /// </summary>
    public sealed class ModSettingsData
    {
        public static readonly int[] TravelMilestoneOptions = { 25, 50, 100 };

        public const float VolumeStep = 0.05f;
        public const int VolumeStepPercent = 5;

        // Group 1 — General & Speech
        public string Language { get; set; } = "en";
        public bool InterruptOnNavigation { get; set; } = true;
        public bool AnnounceSoundCuePreview { get; set; } = true;
        public bool AutoReadTooltips { get; set; } = true;
        public bool AutoReadScreenTransitions { get; set; } = true;
        public bool AnnounceRolesAndPositions { get; set; } = true;
        public bool AnnounceTravelMilestones { get; set; } = true;
        public int TravelMilestoneMeters { get; set; } = 50;
        public bool AutoEnableAutoClickAnimals { get; set; } = true;
        public bool ConciseSpeech { get; set; } = false;
        public bool EnableShiftTabNavigation { get; set; } = false;
        public bool DebugLogging { get; set; } = false;

        // Group 2 — Menus, Wrapping & World Scanner
        public bool WrapMenus { get; set; } = true;
        public bool ScannerEnabled { get; set; } = true;
        public ScannerCategory ScannerCategory { get; set; } = ScannerCategory.All;
        public bool AutoAnnouncePassingObjects { get; set; } = true;

        // Group 3 — Audio & Sound Cue Volumes
        public float MasterCueVolume { get; set; } = 0.70f;
        public bool BeaconEnabled { get; set; } = true;
        public bool BeaconTargetEnabled { get; set; } = true;
        public float BeaconTargetVolume { get; set; } = 0.60f;
        public bool BeaconArrivalEnabled { get; set; } = true;
        public float BeaconArrivalVolume { get; set; } = 0.80f;
        public bool UiBoundaryEnabled { get; set; } = true;
        public float UiBoundaryVolume { get; set; } = 0.60f;
        public bool NotificationPingEnabled { get; set; } = true;
        public float NotificationPingVolume { get; set; } = 0.80f;
        public float GameCuePreviewVolume { get; set; } = 0.80f;

        public static ModSettingsData CreateDefaults() => new ModSettingsData();

        public ModSettingsData Clone()
        {
            return new ModSettingsData
            {
                Language = Language,
                InterruptOnNavigation = InterruptOnNavigation,
                AnnounceSoundCuePreview = AnnounceSoundCuePreview,
                AutoReadTooltips = AutoReadTooltips,
                AutoReadScreenTransitions = AutoReadScreenTransitions,
                AnnounceRolesAndPositions = AnnounceRolesAndPositions,
                AnnounceTravelMilestones = AnnounceTravelMilestones,
                TravelMilestoneMeters = TravelMilestoneMeters,
                AutoEnableAutoClickAnimals = AutoEnableAutoClickAnimals,
                ConciseSpeech = ConciseSpeech,
                EnableShiftTabNavigation = EnableShiftTabNavigation,
                DebugLogging = DebugLogging,
                WrapMenus = WrapMenus,
                ScannerEnabled = ScannerEnabled,
                ScannerCategory = ScannerCategory,
                AutoAnnouncePassingObjects = AutoAnnouncePassingObjects,
                MasterCueVolume = MasterCueVolume,
                BeaconEnabled = BeaconEnabled,
                BeaconTargetEnabled = BeaconTargetEnabled,
                BeaconTargetVolume = BeaconTargetVolume,
                BeaconArrivalEnabled = BeaconArrivalEnabled,
                BeaconArrivalVolume = BeaconArrivalVolume,
                UiBoundaryEnabled = UiBoundaryEnabled,
                UiBoundaryVolume = UiBoundaryVolume,
                NotificationPingEnabled = NotificationPingEnabled,
                NotificationPingVolume = NotificationPingVolume,
                GameCuePreviewVolume = GameCuePreviewVolume
            };
        }

        public void ResetToDefaults()
        {
            Language = "en";
            InterruptOnNavigation = true;
            AnnounceSoundCuePreview = true;
            AutoReadTooltips = true;
            AutoReadScreenTransitions = true;
            AnnounceRolesAndPositions = true;
            AnnounceTravelMilestones = true;
            TravelMilestoneMeters = 50;
            AutoEnableAutoClickAnimals = true;
            ConciseSpeech = false;
            EnableShiftTabNavigation = false;
            DebugLogging = false;

            WrapMenus = true;
            ScannerEnabled = true;
            ScannerCategory = ScannerCategory.All;
            AutoAnnouncePassingObjects = true;

            MasterCueVolume = 0.70f;
            BeaconEnabled = true;
            BeaconTargetEnabled = true;
            BeaconTargetVolume = 0.60f;
            BeaconArrivalEnabled = true;
            BeaconArrivalVolume = 0.80f;
            UiBoundaryEnabled = true;
            UiBoundaryVolume = 0.60f;
            NotificationPingEnabled = true;
            NotificationPingVolume = 0.80f;
            GameCuePreviewVolume = 0.80f;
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
