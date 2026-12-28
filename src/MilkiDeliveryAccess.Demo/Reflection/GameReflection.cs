using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Reflection
{
    /// <summary>
    /// Cached, fault-tolerant Harmony AccessTools reflection accessors for verified private fields and methods
    /// in Milki Delivery Demo's Assembly-CSharp.dll.
    /// Every type, field, and method lookup resolves by string name inside try/catch so missing or renamed
    /// game types in future Demo or Full-version updates NEVER throw <see cref="TypeInitializationException"/>.
    /// </summary>
    internal static class GameReflection
    {
        private static readonly Dictionary<string, Type?> _typeCache = new Dictionary<string, Type?>(StringComparer.Ordinal);

        private static class SingletonFieldCache<T> where T : Component
        {
            internal static readonly FieldInfo? InstanceField = ResolveInstanceField(typeof(Singleton<T>));
        }

        private static class MultiSceneSingletonFieldCache<T> where T : Component
        {
            internal static readonly FieldInfo? InstanceField = ResolveInstanceField(typeof(SingletonMultiScene<T>));
        }

        private static FieldInfo? ResolveInstanceField(Type singletonType)
        {
            try
            {
                return AccessTools.Field(singletonType, "_instance");
            }
            catch
            {
                return null;
            }
        }

        internal static Type? SafeType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            lock (_typeCache)
            {
                if (_typeCache.TryGetValue(typeName, out Type? cached))
                {
                    return cached;
                }

                Type? resolved = null;
                try
                {
                    resolved = AccessTools.TypeByName(typeName);
                }
                catch
                {
                    resolved = null;
                }

                _typeCache[typeName] = resolved;
                return resolved;
            }
        }

        internal static FieldInfo? SafeField(string typeName, string fieldName)
        {
            try
            {
                Type? t = SafeType(typeName);
                return t != null ? AccessTools.Field(t, fieldName) : null;
            }
            catch
            {
                return null;
            }
        }

        internal static MethodInfo? SafeMethod(string typeName, string methodName, Type[]? parameters = null)
        {
            try
            {
                Type? t = SafeType(typeName);
                return t != null ? AccessTools.Method(t, methodName, parameters) : null;
            }
            catch
            {
                return null;
            }
        }

        // Singleton accessors (cached per generic type argument, normalizing destroyed Unity fake-null objects)
        internal static T? GetSingleton<T>() where T : Component
        {
            try
            {
                var field = SingletonFieldCache<T>.InstanceField;
                var val = field?.GetValue(null) as T;
                return val != null ? val : null;
            }
            catch
            {
                return null;
            }
        }

        internal static T? GetMultiSceneSingleton<T>() where T : Component
        {
            try
            {
                var field = MultiSceneSingletonFieldCache<T>.InstanceField;
                var val = field?.GetValue(null) as T;
                return val != null ? val : null;
            }
            catch
            {
                return null;
            }
        }

        internal static bool HasMultiSceneSingleton<T>() where T : Component
        {
            return GetMultiSceneSingleton<T>() != null;
        }

        // MenuPanel / MainMenuManager / Settings / SaveReset / TEMP_LettersManager
        internal static readonly FieldInfo? MenuPanel_Selectables = SafeField("MenuPanel", "_selectables");
        internal static readonly FieldInfo? MenuPanel_DefaultSelected = SafeField("MenuPanel", "_defaultSelected");
        internal static readonly FieldInfo? MenuPanel_IsOpened = SafeField("MenuPanel", "_isOpened");

        internal static readonly FieldInfo? MainMenu_PanelMain = SafeField("MainMenuManager", "_panelMain");
        internal static readonly FieldInfo? MainMenu_PanelSettings = SafeField("MainMenuManager", "_panelSettings");
        internal static readonly FieldInfo? MainMenu_PanelCredit = SafeField("MainMenuManager", "_panelCredit");

        internal static readonly FieldInfo? SettingsPanel_VolumeLevels = SafeField("MenuPanelSettings", "_volumeLevels");
        internal static readonly FieldInfo? SettingsPanel_ResolutionDropdown = SafeField("MenuPanelSettings", "_resolutionDropdown");
        internal static readonly FieldInfo? SettingsPanel_ToggleFullscreen = SafeField("MenuPanelSettings", "_toggleFullscreen");
        internal static readonly FieldInfo? SettingsPanel_ToggleAutoClick = SafeField("MenuPanelSettings", "_toggleAutoClickAnimals");
        internal static readonly FieldInfo? SettingsPanel_ToggleBigCursor = SafeField("MenuPanelSettings", "_toggleBigCursor");
        internal static readonly FieldInfo? SettingsPanel_MusicBars = SafeField("MenuPanelSettings", "_musicBars");
        internal static readonly FieldInfo? SettingsPanel_SoundsBars = SafeField("MenuPanelSettings", "_soundsBars");

        internal static readonly FieldInfo? SaveReset_Sure = SafeField("SaveReset", "_sure");
        internal static readonly FieldInfo? SaveReset_IsSure = SafeField("SaveReset", "_isSure");

        internal static readonly FieldInfo? Letters_Canvas = SafeField("TEMP_LettersManager", "_canvas");
        internal static readonly FieldInfo? Letters_Letter = SafeField("TEMP_LettersManager", "_letter");
        internal static readonly FieldInfo? Letters_Ending = SafeField("TEMP_LettersManager", "_ending");
        internal static readonly FieldInfo? Letters_BackToMenu = SafeField("TEMP_LettersManager", "_backToMenu");
        internal static readonly FieldInfo? Letters_FirstTimeMenu = SafeField("TEMP_LettersManager", "_firstTimeMenu");

        // InputsManager / Clickable / Tooltip
        internal static readonly FieldInfo? Inputs_DefaultSelected = SafeField("InputsManager", "_defaultSelectedObject");
        internal static readonly FieldInfo? Inputs_PlayerInput = SafeField("InputsManager", "_playerInput");
        internal static readonly FieldInfo? Inputs_SubmitRef = SafeField("InputsManager", "_submitReference");

        internal static readonly FieldInfo? Clickable_IsClickable = SafeField("Clickable", "_isClickable");
        internal static readonly FieldInfo? TooltipOnHover_DefaultText = SafeField("TooltipOnHover", "_defaultText");
        internal static readonly FieldInfo? TooltipOnHover_CurrentText = SafeField("TooltipOnHover", "_currentText");

        // Inventory / Shop / Upgrades / Map / Quests / SettingsUI
        internal static readonly FieldInfo? InventoryUI_Bag = SafeField("InventoryUI", "_bag");
        internal static readonly FieldInfo? InventoryUI_Description = SafeField("InventoryUI", "_description");
        internal static readonly FieldInfo? InventoryUI_Upgrades = SafeField("InventoryUI", "_upgrades");
        internal static readonly FieldInfo? InventoryUI_SelectedItemData = SafeField("InventoryUI", "_selectedItemData");

        internal static readonly FieldInfo? InventoryBag_ItemDisplays = SafeField("InventoryPanelBag", "_itemDisplays");
        internal static readonly FieldInfo? InventoryBag_ButtonLeft = SafeField("InventoryPanelBag", "_buttonLeft");
        internal static readonly FieldInfo? InventoryBag_ButtonRight = SafeField("InventoryPanelBag", "_buttonRight");
        internal static readonly FieldInfo? InventoryBag_CurrentPage = SafeField("InventoryPanelBag", "_currentPage");

        internal static readonly FieldInfo? ItemDesc_ItemDataObject = SafeField("ItemDescriptionPanel", "_itemDataObject");
        internal static readonly FieldInfo? ItemDesc_UseButton = SafeField("ItemDescriptionPanel", "_useButton");
        internal static readonly FieldInfo? ItemDesc_DiscardButton = SafeField("ItemDescriptionPanel", "_discardButton");
        internal static readonly FieldInfo? ItemDesc_BuyButton = SafeField("ItemDescriptionPanel", "_itemBuyButton");

        internal static readonly FieldInfo? InventoryUpgrades_Displays = SafeField("InventoryPanelUpgrades", "_upgradeDisplays");
        internal static readonly FieldInfo? InventoryUpgrades_TextStamina = SafeField("InventoryPanelUpgrades", "_textStamina");
        internal static readonly FieldInfo? InventoryUpgrades_TextTires = SafeField("InventoryPanelUpgrades", "_textTires");
        internal static readonly FieldInfo? InventoryUpgrades_TextResources = SafeField("InventoryPanelUpgrades", "_textResources");
        internal static readonly FieldInfo? InventoryUpgradeDisplay_UpgradeId = SafeField("InventoryUpgradeDisplay", "_upgradeId");

        internal static readonly FieldInfo? MapUI_Map = SafeField("MapUI", "_map");
        internal static readonly FieldInfo? MapUI_DescriptionPanel = SafeField("MapUI", "_descriptionPanel");
        internal static readonly FieldInfo? MapUI_SelectedDestinationId = SafeField("MapUI", "_selectedDestinationId");
        internal static readonly FieldInfo? Map_Points = SafeField("Map", "_points");
        internal static readonly FieldInfo? Map_Paths = SafeField("Map", "_paths");
        internal static readonly FieldInfo? Quest_ObjectivesTexts = SafeField("Quest", "_questObjectivesTexts");
        internal static readonly FieldInfo? Character_ActionPrompt = SafeField("Character", "_actionPrompt");
        internal static readonly FieldInfo? Character_IsDefaultDialogueDone = SafeField("Character", "_isDefaultDialogueDone");
        internal static readonly FieldInfo? MapDesc_ConnectionButton = SafeField("MapDescriptionPanel", "_connectionButton");
        internal static readonly FieldInfo? MapDesc_SlowWarning = SafeField("MapDescriptionPanel", "_slowWarning");

        internal static readonly FieldInfo? QuestsUI_BookPanel = SafeField("QuestsUI", "_bookPanel");
        internal static readonly FieldInfo? QuestsUI_CharactersPanel = SafeField("QuestsUI", "_charactersPanel");
        internal static readonly FieldInfo? QuestsUI_SelectedQuestId = SafeField("QuestsUI", "_selectedQuestId");
        internal static readonly FieldInfo? QuestsBook_CurrentPage = SafeField("QuestsBookPanel", "_currentPage");
        internal static readonly FieldInfo? QuestsBook_QuestDisplays = SafeField("QuestsBookPanel", "_questDisplays");
        internal static readonly FieldInfo? QuestsManager_Quests = SafeField("QuestsManager", "_quests");

        internal static readonly FieldInfo? SettingsUI_InGameSettings = SafeField("SettingsUI", "_inGameSettings");
        internal static readonly FieldInfo? SettingsUI_TextSaveTime = SafeField("SettingsUI", "_textSaveTime");

        internal static readonly FieldInfo? UpgradesUI_Tree = SafeField("UpgradesUI", "_tree");
        internal static readonly FieldInfo? UpgradesUI_Description = SafeField("UpgradesUI", "_description");
        internal static readonly FieldInfo? UpgradeTree_Displays = SafeField("UpgradeTreePanel", "_upgradeDisplays");
        internal static readonly FieldInfo? UpgradeTree_TreeBike = SafeField("UpgradeTreePanel", "_treeBike");
        internal static readonly FieldInfo? UpgradeTree_TreeFarm = SafeField("UpgradeTreePanel", "_treeFarm");
        internal static readonly FieldInfo? UpgradeNode_Upgrade = SafeField("UpgradeNodeDisplay", "_upgrade");
        internal static readonly FieldInfo? UpgradeDesc_BuyButton = SafeField("UpgradeDescriptionPanel", "_upgradeBuyButton");

        internal static readonly FieldInfo? ShopUI_ItemsAvailable = SafeField("ShopUI", "_itemsAvailable");
        internal static readonly FieldInfo? ShopUI_DescriptionPanel = SafeField("ShopUI", "_descriptionPanel");
        internal static readonly FieldInfo? ShopUI_SelectedItem = SafeField("ShopUI", "_selectedItem");

        // Interaction / Dialogue / FarmCow / Delivery / NightPanel
        internal static readonly FieldInfo? InteractionUI_TextDialogue = SafeField("InteractionUI", "_textDialogue");
        internal static readonly FieldInfo? InteractionUI_ChoiceButton = SafeField("InteractionUI", "_choiceButton");
        internal static readonly FieldInfo? InteractionUI_CancelButton = SafeField("InteractionUI", "_cancelButton");
        internal static readonly FieldInfo? InteractionUI_CurrentInteraction = SafeField("InteractionUI", "_currentInteraction");
        internal static readonly FieldInfo? InteractionChoiceBtn_Button = SafeField("InteractionChoiceButton", "_button");

        internal static readonly FieldInfo? DialogueBubble_CurrentLine = SafeField("DialogueBubble", "_currentLine");

        internal static readonly FieldInfo? FarmCowUI_Nook = SafeField("FarmCowUI", "_nook");
        internal static readonly FieldInfo? FarmCowUI_Feeder = SafeField("FarmCowUI", "_feeder");
        internal static readonly FieldInfo? FarmCowUI_Results = SafeField("FarmCowUI", "_results");
        internal static readonly FieldInfo? FarmNook_HappinessBar = SafeField("FarmPanelCowNook", "_happinessBar");
        internal static readonly FieldInfo? FarmHappinessBar_IsAnimating = SafeField("FarmCowHappinessBar", "_isAnimating");
        internal static readonly FieldInfo? FarmHappinessBar_CurrentAnimationLevel = SafeField("FarmCowHappinessBar", "_currentAnimationLevel");
        internal static readonly FieldInfo? FarmFeeder_FoodSlots = SafeField("FarmPanelFeeder", "_foodSlots");
        internal static readonly FieldInfo? FarmFeeder_Results = SafeField("FarmPanelFeeder", "_results");
        internal static readonly FieldInfo? FarmFoodSlot_SlotNumber = SafeField("FarmFoodSlot", "_slotNumber");
        internal static readonly FieldInfo? FarmFoodSlot_IsLocked = SafeField("FarmFoodSlot", "_isLocked");
        internal static readonly FieldInfo? FarmFoodSlot_SelectionPanel = SafeField("FarmFoodSlot", "_foodSelectionPanel");
        internal static readonly FieldInfo? FarmFoodSlot_ButtonMinus = SafeField("FarmFoodSlot", "_buttonMinus");
        internal static readonly FieldInfo? FarmFoodSlot_ButtonPlus = SafeField("FarmFoodSlot", "_buttonPlus");
        internal static readonly FieldInfo? FarmFeederResults_FeedButton = SafeField("FarmFeederResults", "_feedButton");
        internal static readonly MethodInfo? UICow_OnCowClicked = SafeMethod("UICow", "OnCowClicked");

        internal static readonly FieldInfo? DeliveryUI_DeliveryInfo = SafeField("DeliveryUI", "_deliveryInfo");

        internal static readonly FieldInfo? DayNight_Panel = SafeField("DayNightManager", "_panel");
        internal static readonly FieldInfo? NightPanel_SleepFarmBtn = SafeField("NightPanel", "_sleepFarmButton");
        internal static readonly FieldInfo? NightPanel_SleepTentBtn = SafeField("NightPanel", "_sleepTentButton");

        // World / Interactables / RoadAnimal / SoundsManager / SaveManager / Databases
        internal static readonly FieldInfo? BikeMover_TargetInteractable = SafeField("BikeMover", "_targetInteractable");
        internal static readonly FieldInfo? BikeMover_ShouldStickToTarget = SafeField("BikeMover", "_shouldStickToTarget");
        internal static readonly FieldInfo? Interactable_IsUnusableAtNight = SafeField("Interactable", "_isUnusableAtNight");
        internal static readonly FieldInfo? DailyInteractable_UniqueId = SafeField("DailyInteractable", "_uniqueId");
        internal static readonly FieldInfo? VendingMachine_IsBroken = SafeField("VendingMachine", "_isBroken");
        internal static readonly FieldInfo? VendingMachine_LocationId = SafeField("VendingMachine", "_locationId");
        internal static readonly FieldInfo? PathRepairBox_PathStart = SafeField("PathRepairBox", "_pathStart");
        internal static readonly FieldInfo? PathRepairBox_PathEnd = SafeField("PathRepairBox", "_pathEnd");
        internal static readonly FieldInfo? RoadAnimal_IsClicked = SafeField("RoadAnimal", "_isClicked");
        internal static readonly MethodInfo? RoadAnimal_OnClicked = SafeMethod("RoadAnimal", "OnClicked");
        internal static readonly FieldInfo? SaveManager_SettingsSaveData = SafeField("SaveManager", "_settingsSaveData");
        internal static readonly FieldInfo? CharactersDb_DataObjects = SafeField("CharactersDatabase", "_characterDataObjects");
        internal static readonly FieldInfo? CharactersDb_Datas = SafeField("CharactersDatabase", "_characterDatas");
        internal static readonly FieldInfo? WorldDb_PathDatas = SafeField("WorldDatabase", "_pathDatas");

        internal static readonly FieldInfo? SoundsManager_SoundsDict = SafeField("SoundsManager", "_soundsDict");
        internal static readonly FieldInfo? SoundsManager_SoundsPlayedThisFrame = SafeField("SoundsManager", "_soundsPlayedThisFrame");

        // HUD / Tutorials / Debug Command Helpers
        internal static readonly FieldInfo? SpeedButtons_TutoBubble = SafeField("SpeedButtonsController", "_tutoBubble");
        internal static readonly FieldInfo? ActionsManager_CurrentActionData = SafeField("ActionsManager", "_currentActionData");
        internal static readonly MethodInfo? RoadEvents_SpawnRandomAnimal = SafeMethod("RoadEventsManager", "SpawnRandomAnimal");
        internal static readonly MethodInfo? RoadEvents_SpawnRandomInteractable = SafeMethod("RoadEventsManager", "SpawnRandomInteractable");
        internal static readonly MethodInfo? RoadEvents_SpawnDog = SafeMethod("RoadEventsManager", "SpawnDog");
        internal static readonly MethodInfo? DayNight_ChangeDayState = SafeMethod("DayNightManager", "ChangeDayState");
        internal static readonly MethodInfo? TripManager_BuildAndTravel = SafeMethod("TripManager", "BuildAndTravel");

        internal static TField? GetField<TField>(FieldInfo? field, object? instance)
        {
            if (field == null) return default;
            if (!field.IsStatic && instance == null) return default;
            try
            {
                object? val = field.GetValue(field.IsStatic ? null : instance);
                if (val is UnityEngine.Object uo && uo == null) return default;
                if (val is TField typed) return typed;
            }
            catch
            {
                // Ignore reflection read failure
            }
            return default;
        }

        internal static bool SetField(FieldInfo? field, object? instance, object? value)
        {
            if (field == null) return false;
            if (!field.IsStatic && instance == null) return false;
            try
            {
                field.SetValue(field.IsStatic ? null : instance, value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsBikeStickingToTarget()
        {
            try
            {
                if (!Singleton<Bike>.HasInstance || Bike.Mover == null) return false;
                var target = GetField<Interactable>(BikeMover_TargetInteractable, Bike.Mover);
                if (target == null) return false;
                return GetBool(BikeMover_ShouldStickToTarget, Bike.Mover, false);
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsCowHappinessBarAnimating()
        {
            try
            {
                if (!Singleton<UIManager>.HasInstance || UIManager.FarmCow == null || UIManager.FarmCow.State != EMenuState.Opened)
                {
                    return false;
                }
                var nook = GetField<FarmPanelCowNook>(FarmCowUI_Nook, UIManager.FarmCow);
                if (nook == null) return false;
                var bar = GetField<FarmCowHappinessBar>(FarmNook_HappinessBar, nook);
                return bar != null && GetBool(FarmHappinessBar_IsAnimating, bar, false);
            }
            catch
            {
                return false;
            }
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
            try
            {
                var hover = go.GetComponent<TooltipOnHover>() ?? go.GetComponentInChildren<TooltipOnHover>(false);
                if (hover == null) return string.Empty;
                string? cur = GetField<string>(TooltipOnHover_CurrentText, hover);
                string candidate = cur != null ? cur : (GetField<string>(TooltipOnHover_DefaultText, hover) ?? string.Empty);
                if (string.IsNullOrWhiteSpace(candidate) ||
                    string.Equals(candidate.Trim(), "<MISSING TEXT>", StringComparison.OrdinalIgnoreCase))
                {
                    return string.Empty;
                }
                return candidate;
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static bool IsClickableActive(Clickable? clickable)
        {
            try
            {
                if (clickable == null || !clickable.enabled || !clickable.gameObject.activeInHierarchy)
                {
                    return false;
                }
                return GetBool(Clickable_IsClickable, clickable, true);
            }
            catch
            {
                return false;
            }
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
