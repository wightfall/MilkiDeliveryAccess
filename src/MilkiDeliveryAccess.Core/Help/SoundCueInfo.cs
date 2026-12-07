using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Help
{
    public enum ModAudioCue
    {
        None = 0,
        BeaconTarget = 1,
        BeaconArrival = 2,
        UiBoundary = 3,
        NotificationPing = 4,
        UiWrap = 5,
        UiActivate = 6,
        UiClose = 7
    }

    /// <summary>
    /// Metadata for a playable sound cue in the Shift+F1 Key List &amp; Sound Cues Browser.
    /// Matches ESoundName int values in Assembly-CSharp (or -1 for mod synthesized cues).
    /// </summary>
    public sealed class SoundCueInfo
    {
        public string Id { get; }
        public int SoundNameId { get; }
        public ModAudioCue ModCue { get; }
        public string NameKey { get; }
        public string DescriptionKey { get; }
        public string GroupKey { get; }
        public string ClipNames { get; }

        public bool IsModCue => ModCue != ModAudioCue.None;

        public SoundCueInfo(
            string id,
            int soundNameId,
            ModAudioCue modCue,
            string nameKey,
            string descriptionKey,
            string groupKey,
            string clipNames)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            SoundNameId = soundNameId;
            ModCue = modCue;
            NameKey = nameKey ?? throw new ArgumentNullException(nameof(nameKey));
            DescriptionKey = descriptionKey ?? throw new ArgumentNullException(nameof(descriptionKey));
            GroupKey = groupKey ?? throw new ArgumentNullException(nameof(groupKey));
            ClipNames = clipNames ?? string.Empty;
        }

        /// <summary>
        /// Complete verified catalog of all 25 playable ESoundName cues in Milki Delivery Demo plus 7 mod audio cues (32 total).
        /// </summary>
        public static IReadOnlyList<SoundCueInfo> AllCues { get; } = new[]
        {
            // UI & Menu Cues (11)
            new SoundCueInfo("ClicLow", 13, ModAudioCue.None, "cue.ClicLow.name", "cue.ClicLow.desc", "help.group.cues_ui", "Clic_Low"),
            new SoundCueInfo("ClicMid", 14, ModAudioCue.None, "cue.ClicMid.name", "cue.ClicMid.desc", "help.group.cues_ui", "Clic_Mid"),
            new SoundCueInfo("ClicHigh", 15, ModAudioCue.None, "cue.ClicHigh.name", "cue.ClicHigh.desc", "help.group.cues_ui", "Clic_High"),
            new SoundCueInfo("UIGeneric", 4, ModAudioCue.None, "cue.UIGeneric.name", "cue.UIGeneric.desc", "help.group.cues_ui", "UI_Generic_1"),
            new SoundCueInfo("DialogueOpen", 5, ModAudioCue.None, "cue.DialogueOpen.name", "cue.DialogueOpen.desc", "help.group.cues_ui", "UI_Dialogue_Open"),
            new SoundCueInfo("InventoryOpen", 6, ModAudioCue.None, "cue.InventoryOpen.name", "cue.InventoryOpen.desc", "help.group.cues_ui", "UI_Inventory_Open"),
            new SoundCueInfo("InventoryClose", 7, ModAudioCue.None, "cue.InventoryClose.name", "cue.InventoryClose.desc", "help.group.cues_ui", "UI_Inventory_Close"),
            new SoundCueInfo("MapOpen", 8, ModAudioCue.None, "cue.MapOpen.name", "cue.MapOpen.desc", "help.group.cues_ui", "UI_Map_Open"),
            new SoundCueInfo("MapClose", 9, ModAudioCue.None, "cue.MapClose.name", "cue.MapClose.desc", "help.group.cues_ui", "UI_Map_Close"),
            new SoundCueInfo("ShopOpen", 11, ModAudioCue.None, "cue.ShopOpen.name", "cue.ShopOpen.desc", "help.group.cues_ui", "UI_RepairShop_Open"),
            new SoundCueInfo("ShopClose", 12, ModAudioCue.None, "cue.ShopClose.name", "cue.ShopClose.desc", "help.group.cues_ui", "UI_RepairShop_Close"),

            // Gameplay, Farm, Deliveries & World Cues (14)
            new SoundCueInfo("CowOpen", 3, ModAudioCue.None, "cue.CowOpen.name", "cue.CowOpen.desc", "help.group.cues_gameplay", "UI_Vache"),
            new SoundCueInfo("Cow", 50, ModAudioCue.None, "cue.Cow.name", "cue.Cow.desc", "help.group.cues_gameplay", "UI_Vache_Solo, UI_Vache_Solo_2"),
            new SoundCueInfo("GetMilk", 1, ModAudioCue.None, "cue.GetMilk.name", "cue.GetMilk.desc", "help.group.cues_gameplay", "UI_GetMilkFromCow"),
            new SoundCueInfo("CowLevelUp", 51, ModAudioCue.None, "cue.CowLevelUp.name", "cue.CowLevelUp.desc", "help.group.cues_gameplay", "UI_LevelUpCow"),
            new SoundCueInfo("SellMilk", 2, ModAudioCue.None, "cue.SellMilk.name", "cue.SellMilk.desc", "help.group.cues_gameplay", "UI_SellingMilk"),
            new SoundCueInfo("Stamp", 20, ModAudioCue.None, "cue.Stamp.name", "cue.Stamp.desc", "help.group.cues_gameplay", "UI_Stamp"),
            new SoundCueInfo("Ring", 100, ModAudioCue.None, "cue.Ring.name", "cue.Ring.desc", "help.group.cues_gameplay", "Velo_Bell_Generic"),
            new SoundCueInfo("MapLetsGo", 10, ModAudioCue.None, "cue.MapLetsGo.name", "cue.MapLetsGo.desc", "help.group.cues_gameplay", "UI_Map_LetsGo"),
            new SoundCueInfo("CatchBird", 101, ModAudioCue.None, "cue.CatchBird.name", "cue.CatchBird.desc", "help.group.cues_gameplay", "UI_CatchBird"),
            new SoundCueInfo("GetResources", 102, ModAudioCue.None, "cue.GetResources.name", "cue.GetResources.desc", "help.group.cues_gameplay", "UI_GetRessource_Generic"),
            new SoundCueInfo("Dog", 60, ModAudioCue.None, "cue.Dog.name", "cue.Dog.desc", "help.group.cues_gameplay", "Doggo_Bark_1, Doggo_Bark_2"),
            new SoundCueInfo("NewDay", 200, ModAudioCue.None, "cue.NewDay.name", "cue.NewDay.desc", "help.group.cues_gameplay", "ATTRIBUTE__inspectorj__rooster-calling-close-a"),
            new SoundCueInfo("EndOfDay", 201, ModAudioCue.None, "cue.EndOfDay.name", "cue.EndOfDay.desc", "help.group.cues_gameplay", "EndOfDay_Jingle"),
            new SoundCueInfo("SceneTransition", 202, ModAudioCue.None, "cue.SceneTransition.name", "cue.SceneTransition.desc", "help.group.cues_gameplay", "TransitionScreens"),

            // Mod Audio Beacon & UI Feedback Cues (7)
            new SoundCueInfo("ModBeaconTarget", -1, ModAudioCue.BeaconTarget, "cue.ModBeaconTarget.name", "cue.ModBeaconTarget.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModBeaconArrival", -1, ModAudioCue.BeaconArrival, "cue.ModBeaconArrival.name", "cue.ModBeaconArrival.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModUiBoundary", -1, ModAudioCue.UiBoundary, "cue.ModUiBoundary.name", "cue.ModUiBoundary.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModNotificationPing", -1, ModAudioCue.NotificationPing, "cue.ModNotificationPing.name", "cue.ModNotificationPing.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModUiWrap", -1, ModAudioCue.UiWrap, "cue.ModUiWrap.name", "cue.ModUiWrap.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModUiActivate", -1, ModAudioCue.UiActivate, "cue.ModUiActivate.name", "cue.ModUiActivate.desc", "help.group.cues_mod", "Synthesized"),
            new SoundCueInfo("ModUiClose", -1, ModAudioCue.UiClose, "cue.ModUiClose.name", "cue.ModUiClose.desc", "help.group.cues_mod", "Synthesized")
        };
    }
}
