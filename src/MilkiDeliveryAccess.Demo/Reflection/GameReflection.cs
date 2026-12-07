using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MilkiDeliveryAccess.Demo.Reflection
{
    /// <summary>
    /// Cached, null-safe Harmony AccessTools reflection accessors for verified private fields and methods
    /// in Milki Delivery Demo's Assembly-CSharp.dll.
    /// </summary>
    internal static class GameReflection
    {
        // Singleton accessors
        internal static T? GetSingleton<T>() where T : Component
        {
            var field = AccessTools.Field(typeof(Singleton<T>), "_instance");
            return field?.GetValue(null) as T;
        }

        internal static T? GetMultiSceneSingleton<T>() where T : Component
        {
            var field = AccessTools.Field(typeof(SingletonMultiScene<T>), "_instance");
            return field?.GetValue(null) as T;
        }

        // MenuPanel / MainMenuManager / Settings / SaveReset / TEMP_LettersManager
        internal static readonly FieldInfo? MenuPanel_Selectables = AccessTools.Field(typeof(MenuPanel), "_selectables");
        internal static readonly FieldInfo? MenuPanel_DefaultSelected = AccessTools.Field(typeof(MenuPanel), "_defaultSelected");
        internal static readonly FieldInfo? MenuPanel_IsOpened = AccessTools.Field(typeof(MenuPanel), "_isOpened");

        internal static readonly FieldInfo? MainMenu_PanelMain = AccessTools.Field(typeof(MainMenuManager), "_panelMain");
        internal static readonly FieldInfo? MainMenu_PanelSettings = AccessTools.Field(typeof(MainMenuManager), "_panelSettings");
        internal static readonly FieldInfo? MainMenu_PanelCredit = AccessTools.Field(typeof(MainMenuManager), "_panelCredit");

        internal static readonly FieldInfo? SettingsPanel_VolumeLevels = AccessTools.Field(typeof(MenuPanelSettings), "_volumeLevels");
        internal static readonly FieldInfo? SettingsPanel_ResolutionDropdown = AccessTools.Field(typeof(MenuPanelSettings), "_resolutionDropdown");
        internal static readonly FieldInfo? SettingsPanel_ToggleFullscreen = AccessTools.Field(typeof(MenuPanelSettings), "_toggleFullscreen");
        internal static readonly FieldInfo? SettingsPanel_ToggleAutoClick = AccessTools.Field(typeof(MenuPanelSettings), "_toggleAutoClickAnimals");
        internal static readonly FieldInfo? SettingsPanel_ToggleBigCursor = AccessTools.Field(typeof(MenuPanelSettings), "_toggleBigCursor");
        internal static readonly FieldInfo? SettingsPanel_MusicBars = AccessTools.Field(typeof(MenuPanelSettings), "_musicBars");
        internal static readonly FieldInfo? SettingsPanel_SoundsBars = AccessTools.Field(typeof(MenuPanelSettings), "_soundsBars");

        internal static readonly FieldInfo? SaveReset_Sure = AccessTools.Field(typeof(SaveReset), "_sure");
        internal static readonly FieldInfo? SaveReset_IsSure = AccessTools.Field(typeof(SaveReset), "_isSure");

        internal static readonly FieldInfo? Letters_Canvas = AccessTools.Field(typeof(TEMP_LettersManager), "_canvas");
        internal static readonly FieldInfo? Letters_Letter = AccessTools.Field(typeof(TEMP_LettersManager), "_letter");
        internal static readonly FieldInfo? Letters_Ending = AccessTools.Field(typeof(TEMP_LettersManager), "_ending");
        internal static readonly FieldInfo? Letters_BackToMenu = AccessTools.Field(typeof(TEMP_LettersManager), "_backToMenu");
        internal static readonly FieldInfo? Letters_FirstTimeMenu = AccessTools.Field(typeof(TEMP_LettersManager), "_firstTimeMenu");

        // InputsManager / Clickable / Tooltip
        internal static readonly FieldInfo? Inputs_DefaultSelected = AccessTools.Field(typeof(InputsManager), "_defaultSelectedObject");
        internal static readonly FieldInfo? Inputs_PlayerInput = AccessTools.Field(typeof(InputsManager), "_playerInput");
        internal static readonly FieldInfo? Inputs_SubmitRef = AccessTools.Field(typeof(InputsManager), "_submitReference");

        internal static readonly FieldInfo? Clickable_IsClickable = AccessTools.Field(typeof(Clickable), "_isClickable");
        internal static readonly FieldInfo? TooltipOnHover_DefaultText = AccessTools.Field(typeof(TooltipOnHover), "_defaultText");
        internal static readonly FieldInfo? TooltipOnHover_CurrentText = AccessTools.Field(typeof(TooltipOnHover), "_currentText");

        // Inventory / Shop / Upgrades / Map / Quests / SettingsUI
        internal static readonly FieldInfo? InventoryUI_Bag = AccessTools.Field(typeof(InventoryUI), "_bag");
        internal static readonly FieldInfo? InventoryUI_Description = AccessTools.Field(typeof(InventoryUI), "_description");
        internal static readonly FieldInfo? InventoryUI_Upgrades = AccessTools.Field(typeof(InventoryUI), "_upgrades");
        internal static readonly FieldInfo? InventoryUI_SelectedItemData = AccessTools.Field(typeof(InventoryUI), "_selectedItemData");

        internal static readonly FieldInfo? InventoryBag_ItemDisplays = AccessTools.Field(typeof(InventoryPanelBag), "_itemDisplays");
        internal static readonly FieldInfo? InventoryBag_ButtonLeft = AccessTools.Field(typeof(InventoryPanelBag), "_buttonLeft");
        internal static readonly FieldInfo? InventoryBag_ButtonRight = AccessTools.Field(typeof(InventoryPanelBag), "_buttonRight");

        internal static readonly FieldInfo? ItemDesc_ItemDataObject = AccessTools.Field(typeof(ItemDescriptionPanel), "_itemDataObject");
        internal static readonly FieldInfo? ItemDesc_UseButton = AccessTools.Field(typeof(ItemDescriptionPanel), "_useButton");
        internal static readonly FieldInfo? ItemDesc_DiscardButton = AccessTools.Field(typeof(ItemDescriptionPanel), "_discardButton");
        internal static readonly FieldInfo? ItemDesc_BuyButton = AccessTools.Field(typeof(ItemDescriptionPanel), "_itemBuyButton");

        internal static readonly FieldInfo? InventoryUpgrades_TextStamina = AccessTools.Field(typeof(InventoryPanelUpgrades), "_textStamina");
        internal static readonly FieldInfo? InventoryUpgrades_TextTires = AccessTools.Field(typeof(InventoryPanelUpgrades), "_textTires");
        internal static readonly FieldInfo? InventoryUpgrades_TextResources = AccessTools.Field(typeof(InventoryPanelUpgrades), "_textResources");

        internal static readonly FieldInfo? MapUI_Map = AccessTools.Field(typeof(MapUI), "_map");
        internal static readonly FieldInfo? MapUI_DescriptionPanel = AccessTools.Field(typeof(MapUI), "_descriptionPanel");
        internal static readonly FieldInfo? MapUI_SelectedDestinationId = AccessTools.Field(typeof(MapUI), "_selectedDestinationId");
        internal static readonly FieldInfo? Map_Points = AccessTools.Field(typeof(Map), "_points");
        internal static readonly FieldInfo? MapDesc_ConnectionButton = AccessTools.Field(typeof(MapDescriptionPanel), "_connectionButton");
        internal static readonly FieldInfo? MapDesc_SlowWarning = AccessTools.Field(typeof(MapDescriptionPanel), "_slowWarning");

        internal static readonly FieldInfo? QuestsUI_BookPanel = AccessTools.Field(typeof(QuestsUI), "_bookPanel");
        internal static readonly FieldInfo? QuestsUI_CharactersPanel = AccessTools.Field(typeof(QuestsUI), "_charactersPanel");
        internal static readonly FieldInfo? QuestsBook_CurrentPage = AccessTools.Field(typeof(QuestsBookPanel), "_currentPage");
        internal static readonly FieldInfo? QuestsBook_QuestDisplays = AccessTools.Field(typeof(QuestsBookPanel), "_questDisplays");

        internal static readonly FieldInfo? SettingsUI_InGameSettings = AccessTools.Field(typeof(SettingsUI), "_inGameSettings");
        internal static readonly FieldInfo? SettingsUI_TextSaveTime = AccessTools.Field(typeof(SettingsUI), "_textSaveTime");

        internal static readonly FieldInfo? UpgradesUI_Tree = AccessTools.Field(typeof(UpgradesUI), "_tree");
        internal static readonly FieldInfo? UpgradesUI_Description = AccessTools.Field(typeof(UpgradesUI), "_description");
        internal static readonly FieldInfo? UpgradeTree_Displays = AccessTools.Field(typeof(UpgradeTreePanel), "_upgradeDisplays");
        internal static readonly FieldInfo? UpgradeTree_TreeBike = AccessTools.Field(typeof(UpgradeTreePanel), "_treeBike");
        internal static readonly FieldInfo? UpgradeTree_TreeFarm = AccessTools.Field(typeof(UpgradeTreePanel), "_treeFarm");
        internal static readonly FieldInfo? UpgradeNode_Upgrade = AccessTools.Field(typeof(UpgradeNodeDisplay), "_upgrade");
        internal static readonly FieldInfo? UpgradeDesc_BuyButton = AccessTools.Field(typeof(UpgradeDescriptionPanel), "_upgradeBuyButton");

        internal static readonly FieldInfo? ShopUI_ItemsAvailable = AccessTools.Field(typeof(ShopUI), "_itemsAvailable");
        internal static readonly FieldInfo? ShopUI_DescriptionPanel = AccessTools.Field(typeof(ShopUI), "_descriptionPanel");
        internal static readonly FieldInfo? ShopUI_SelectedItem = AccessTools.Field(typeof(ShopUI), "_selectedItem");

        // Interaction / Dialogue / FarmCow / Delivery / NightPanel
        internal static readonly FieldInfo? InteractionUI_TextDialogue = AccessTools.Field(typeof(InteractionUI), "_textDialogue");
        internal static readonly FieldInfo? InteractionUI_ChoiceButton = AccessTools.Field(typeof(InteractionUI), "_choiceButton");
        internal static readonly FieldInfo? InteractionUI_CancelButton = AccessTools.Field(typeof(InteractionUI), "_cancelButton");
        internal static readonly FieldInfo? InteractionUI_CurrentInteraction = AccessTools.Field(typeof(InteractionUI), "_currentInteraction");
        internal static readonly FieldInfo? InteractionChoiceBtn_Button = AccessTools.Field(typeof(InteractionChoiceButton), "_button");

        internal static readonly FieldInfo? DialogueBubble_CurrentLine = AccessTools.Field(typeof(DialogueBubble), "_currentLine");

        internal static readonly FieldInfo? FarmCowUI_Nook = AccessTools.Field(typeof(FarmCowUI), "_nook");
        internal static readonly FieldInfo? FarmCowUI_Feeder = AccessTools.Field(typeof(FarmCowUI), "_feeder");
        internal static readonly FieldInfo? FarmCowUI_Results = AccessTools.Field(typeof(FarmCowUI), "_results");
        internal static readonly FieldInfo? FarmFeeder_FoodSlots = AccessTools.Field(typeof(FarmPanelFeeder), "_foodSlots");
        internal static readonly FieldInfo? FarmFeeder_Results = AccessTools.Field(typeof(FarmPanelFeeder), "_results");
        internal static readonly FieldInfo? FarmFoodSlot_SlotNumber = AccessTools.Field(typeof(FarmFoodSlot), "_slotNumber");
        internal static readonly FieldInfo? FarmFoodSlot_IsLocked = AccessTools.Field(typeof(FarmFoodSlot), "_isLocked");
        internal static readonly FieldInfo? FarmFoodSlot_SelectionPanel = AccessTools.Field(typeof(FarmFoodSlot), "_foodSelectionPanel");
        internal static readonly FieldInfo? FarmFoodSlot_ButtonMinus = AccessTools.Field(typeof(FarmFoodSlot), "_buttonMinus");
        internal static readonly FieldInfo? FarmFoodSlot_ButtonPlus = AccessTools.Field(typeof(FarmFoodSlot), "_buttonPlus");
        internal static readonly FieldInfo? FarmFeederResults_FeedButton = AccessTools.Field(typeof(FarmFeederResults), "_feedButton");
        internal static readonly MethodInfo? UICow_OnCowClicked = AccessTools.Method(typeof(UICow), "OnCowClicked");

        internal static readonly FieldInfo? DeliveryUI_DeliveryInfo = AccessTools.Field(typeof(DeliveryUI), "_deliveryInfo");

        internal static readonly FieldInfo? DayNight_Panel = AccessTools.Field(typeof(DayNightManager), "_panel");
        internal static readonly FieldInfo? NightPanel_SleepFarmBtn = AccessTools.Field(typeof(NightPanel), "_sleepFarmButton");
        internal static readonly FieldInfo? NightPanel_SleepTentBtn = AccessTools.Field(typeof(NightPanel), "_sleepTentButton");

        // World / Interactables / RoadAnimal / SoundsManager
        internal static readonly FieldInfo? Interactable_IsUnusableAtNight = AccessTools.Field(typeof(Interactable), "_isUnusableAtNight");
        internal static readonly FieldInfo? DailyInteractable_UniqueId = AccessTools.Field(typeof(DailyInteractable), "_uniqueId");
        internal static readonly FieldInfo? VendingMachine_IsBroken = AccessTools.Field(typeof(VendingMachine), "_isBroken");
        internal static readonly FieldInfo? VendingMachine_LocationId = AccessTools.Field(typeof(VendingMachine), "_locationId");
        internal static readonly FieldInfo? RoadAnimal_IsClicked = AccessTools.Field(typeof(RoadAnimal), "_isClicked");
        internal static readonly MethodInfo? RoadAnimal_OnClicked = AccessTools.Method(typeof(RoadAnimal), "OnClicked");

        internal static readonly FieldInfo? SoundsManager_SoundsDict = AccessTools.Field(typeof(SoundsManager), "_soundsDict");
        internal static readonly FieldInfo? SoundsManager_SoundsPlayedThisFrame = AccessTools.Field(typeof(SoundsManager), "_soundsPlayedThisFrame");

        // HUD / Tutorials / Debug Command Helpers
        internal static readonly FieldInfo? SpeedButtons_TutoBubble = AccessTools.Field(typeof(SpeedButtonsController), "_tutoBubble");
        internal static readonly FieldInfo? ActionsManager_CurrentActionData = AccessTools.Field(typeof(ActionsManager), "_currentActionData");
        internal static readonly MethodInfo? RoadEvents_SpawnRandomAnimal = AccessTools.Method(typeof(RoadEventsManager), "SpawnRandomAnimal");
        internal static readonly MethodInfo? RoadEvents_SpawnRandomInteractable = AccessTools.Method(typeof(RoadEventsManager), "SpawnRandomInteractable");
        internal static readonly MethodInfo? RoadEvents_SpawnDog = AccessTools.Method(typeof(RoadEventsManager), "SpawnDog");
        internal static readonly MethodInfo? DayNight_ChangeDayState = AccessTools.Method(typeof(DayNightManager), "ChangeDayState");
        internal static readonly MethodInfo? TripManager_BuildAndTravel = AccessTools.Method(typeof(TripManager), "BuildAndTravel");

        internal static TField? GetField<TField>(FieldInfo? field, object? instance)
        {
            if (field == null) return default;
            if (!field.IsStatic && instance == null) return default;
            try
            {
                object? val = field.GetValue(field.IsStatic ? null : instance);
                if (val is TField typed) return typed;
            }
            catch
            {
                // Ignore reflection read failure
            }
            return default;
        }

        internal static bool GetBool(FieldInfo? field, object? instance, bool defaultValue = false)
        {
            if (field == null) return defaultValue;
            if (!field.IsStatic && instance == null) return defaultValue;
            try
            {
                object? val = field.GetValue(field.IsStatic ? null : instance);
                if (val is bool b) return b;
            }
            catch
            {
            }
            return defaultValue;
        }

        internal static int GetInt(FieldInfo? field, object? instance, int defaultValue = 0)
        {
            if (field == null) return defaultValue;
            if (!field.IsStatic && instance == null) return defaultValue;
            try
            {
                object? val = field.GetValue(field.IsStatic ? null : instance);
                if (val is int i) return i;
            }
            catch
            {
            }
            return defaultValue;
        }

        internal static string GetTooltipText(GameObject? go)
        {
            if (go == null) return string.Empty;
            var hover = go.GetComponent<TooltipOnHover>();
            if (hover == null) return string.Empty;
            string? cur = GetField<string>(TooltipOnHover_CurrentText, hover);
            if (!string.IsNullOrEmpty(cur)) return cur!;
            return GetField<string>(TooltipOnHover_DefaultText, hover) ?? string.Empty;
        }

        internal static bool IsClickableActive(Clickable? clickable)
        {
            if (clickable == null || !clickable.enabled || !clickable.gameObject.activeInHierarchy)
            {
                return false;
            }
            return GetBool(Clickable_IsClickable, clickable, true);
        }

        internal static Dictionary<ESoundName, List<SoundDataObject>>? GetSoundsDict()
        {
            return GetField<Dictionary<ESoundName, List<SoundDataObject>>>(SoundsManager_SoundsDict, null);
        }

        internal static List<ESoundName>? GetSoundsPlayedThisFrame()
        {
            return GetField<List<ESoundName>>(SoundsManager_SoundsPlayedThisFrame, null);
        }
    }
}
