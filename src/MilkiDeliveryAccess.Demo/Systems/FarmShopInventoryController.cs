using System;
using System.Collections.Generic;
using System.Linq;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Patches;
using MilkiDeliveryAccess.Demo.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Full keyboard and controller accessibility for InventoryUI, QuestsUI (including mouse-only QuestNameDisplay
    /// and QuestsCharactersPanel), UpgradesUI, ShopUI, and FarmCowUI (including mouse-only UICow petting,
    /// FarmFoodSlot, FarmFoodSelectionPanel, quantity adjustment, Feed, and FarmPanelResults).
    /// Respects WrapMenus, UiBoundary, ConciseSpeech, AnnounceRolesAndPositions, and language-aware JoinSentences.
    /// </summary>
    internal sealed class FarmShopInventoryController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;

        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private readonly PopupLineAndButtonNavigator _farmResultsNav = new PopupLineAndButtonNavigator();

        private int _inventoryIndex;
        private int _questIndex;
        private bool _questsViewingVillagers;
        private int _villagerIndex;
        private int _upgradeIndex;
        private bool _upgradeCategoryFarm;
        private int _shopIndex;

        // FarmCowUI state
        private int _cowRowIndex; // 0 = Pet Milki, 1..unlockedSlots = Food slots, last = Feed button
        private bool _isSelectingFood;
        private int _activeFoodSlotIndex;
        private int _foodChoiceIndex;

        public bool IsSelectingCowFood =>
            _isSelectingFood
            && Singleton<UIManager>.HasInstance
            && UIManager.FarmCow != null
            && UIManager.FarmCow.State == EMenuState.Opened;

        public void ResetFirstLetter() => _firstLetter.Reset();

        public void ClearFarmCowSelectionState()
        {
            _isSelectingFood = false;
        }

        public void ReannounceCurrentScreen(ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.Inventory:
                    AnnounceInventoryItem(SpeechPriority.Queued);
                    break;
                case ScreenId.Quests:
                    if (_questsViewingVillagers && GameReflection.HasMultiSceneSingleton<Database>() && Database.Characters != null)
                    {
                        AnnounceSelectedVillager(Database.Characters.GetEncounteredCharacterDatas(), SpeechPriority.Queued);
                    }
                    else
                    {
                        AnnounceSelectedQuest(SpeechPriority.Queued);
                    }
                    break;
                case ScreenId.Upgrades:
                    AnnounceSelectedUpgrade(SpeechPriority.Queued);
                    break;
                case ScreenId.Shop:
                    AnnounceSelectedShopItem(SpeechPriority.Queued);
                    break;
                case ScreenId.FarmCow:
                    if (IsSelectingCowFood)
                    {
                        var cowFoods = PlayerData.Inventory.GetCowFoodItems();
                        if (cowFoods.Count > 0) AnnounceFoodChoice(cowFoods, SpeechPriority.Queued);
                    }
                    else
                    {
                        AnnounceCowRow(SpeechPriority.Queued);
                    }
                    break;
            }
        }

        public void SyncSettings()
        {
            _farmResultsNav.SyncSettings(
                arrowKeyLineReading: _settings.ArrowKeyLineReading,
                wrapNavigation: _settings.WrapMenus,
                announceRoles: _settings.EffectiveAnnounceRoles,
                announcePositions: _settings.EffectiveAnnouncePositions);
        }

        public void ClearFarmResultsState()
        {
            _farmResultsNav.Clear();
        }

        public void SetupFarmResults(IReadOnlyList<string> lines, string summaryAnnouncement)
        {
            var results = (Singleton<UIManager>.HasInstance && UIManager.FarmCow != null)
                ? GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow)
                : null;
            var liveButtons = GetFarmResultsButtons(results);
            var buttonItems = BuildFarmResultsButtonItems(liveButtons);

            SyncSettings();
            _farmResultsNav.Configure(lines, buttonItems, _loc.CurrentLanguage, initialButtonIndex: 0);
            SyncFarmResultsEventSystem(liveButtons);

            MilkiDeliveryAccessPlugin.Instance?.SpeakOpening(
                ScreenId.FarmCow,
                _loc.JoinSentences(summaryAnnouncement, _farmResultsNav.FormatCurrentAnnouncement(_loc)));
        }

        public void OnLanguageChanged()
        {
            // The results text is set up once when the panel opens. The button follows the language by itself.
            if (!ScreenDetector.IsFarmResultsOpen || ScreenDetector.IsFarmResultsClosing || !_farmResultsNav.HasContent) return;

            var results = (Singleton<UIManager>.HasInstance && UIManager.FarmCow != null)
                ? GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow)
                : null;
            var liveButtons = GetFarmResultsButtons(results);
            int focusedButton = _farmResultsNav.FocusedButtonIndex;
            _farmResultsNav.Configure(
                DialogueAndPopupPatches.BuildFarmResultLines(_loc, out _),
                BuildFarmResultsButtonItems(liveButtons),
                _loc.CurrentLanguage,
                initialButtonIndex: focusedButton >= 0 ? focusedButton : 0);
            SyncFarmResultsEventSystem(liveButtons);
        }

        public void RestoreFarmResultsAfterOverlayClose(bool announce)
        {
            SyncSettings();
            var results = (Singleton<UIManager>.HasInstance && UIManager.FarmCow != null)
                ? GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow)
                : null;
            var liveButtons = GetFarmResultsButtons(results);
            SyncFarmResultsEventSystem(liveButtons);
            if (announce)
            {
                string msg = _farmResultsNav.FormatCurrentAnnouncement(_loc);
                if (!string.IsNullOrEmpty(msg))
                {
                    _speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
        }

        public FarmShopInventoryController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _settings = settings;
            SyncSettings();
        }

        private SpeechPriority NavPriority() => _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued;

        // ==================== INVENTORY ====================

        public void OnInventoryOpened()
        {
            _firstLetter.Reset();
            _inventoryIndex = 0;
            bool firstItemWasNew = Patches.GameplayPatches.ConsumePendingInventoryFirstItemWasNew();
            SyncInventoryBagPage(0);
            AnnounceInventoryItem(SpeechPriority.Queued, overrideWasNew: firstItemWasNew);
        }

        private static void SyncInventoryBagPage(int itemIndex)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Inventory == null || UIManager.Inventory.Bag == null)
            {
                return;
            }
            var bag = UIManager.Inventory.Bag;
            int perPage = Math.Max(1, bag.ItemsPerPage);
            int targetPage = Math.Max(0, itemIndex / perPage);
            if (bag.CurrentPage != targetPage)
            {
                GameReflection.SetField(GameReflection.InventoryBag_CurrentPage, bag, targetPage);
                bag.Refresh();
            }
        }

        public void UpdateInventory(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Inventory == null) return;
            var bag = UIManager.Inventory.Bag;
            var items = PlayerData.Inventory.Items;

            if (input.PageDown)
            {
                _firstLetter.Reset();
                int beforePage = bag.CurrentPage;
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                bag.OnBagArrowRightClicked();
                if (bag.CurrentPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _inventoryIndex = Mathf.Clamp(bag.CurrentPage * bag.ItemsPerPage, 0, Mathf.Max(0, items.Count - 1));
                AnnounceInventoryPage(bag, items.Count);
                return;
            }
            if (input.PageUp)
            {
                _firstLetter.Reset();
                int beforePage = bag.CurrentPage;
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                bag.OnBagArrowLeftClicked();
                if (bag.CurrentPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _inventoryIndex = Mathf.Clamp(bag.CurrentPage * bag.ItemsPerPage, 0, Mathf.Max(0, items.Count - 1));
                AnnounceInventoryPage(bag, items.Count);
                return;
            }

            if (input.CtrlKeyH || (!_settings.FirstLetterNavigation && input.KeyH) || input.GamepadNorth)
            {
                _firstLetter.Reset();
                AnnounceInventoryUpgradeStats();
                return;
            }

            if (items.Count == 0)
            {
                if (input.Up || input.Down || input.Left || input.Right || input.Confirm)
                {
                    _speech.Enqueue(_loc.T("mod.ui.inventory_empty"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_inventoryIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = 0;
                AnnounceInventoryItem();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = items.Count - 1;
                if (_inventoryIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = last;
                AnnounceInventoryItem();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_inventoryIndex, +1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = next;
                AnnounceInventoryItem();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_inventoryIndex, -1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = prev;
                AnnounceInventoryItem();
                return;
            }

            var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.InventoryUI_Description, UIManager.Inventory);
            if (input.Confirm && desc != null)
            {
                _firstLetter.Reset();
                if (items.Count > 0)
                {
                    _inventoryIndex = Mathf.Clamp(_inventoryIndex, 0, items.Count - 1);
                    var item = items[_inventoryIndex];
                    UIManager.Inventory.SetSelectedItem(item);
                    if (item.DataObject.CanUse)
                    {
                        _audio.RunWithCueFallback(() => desc.OnUseButtonClicked(), ModAudioCue.UiActivate);
                        if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                        {
                            _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                        }
                        // Queue so same-frame ResourceChangeFX (+energy) from BikeFX is never wiped by Interrupt!
                        AnnounceInventoryItem(SpeechPriority.Queued);
                    }
                    else
                    {
                        AnnounceInventoryItem(SpeechPriority.Interrupt);
                    }
                }
                return;
            }

            if ((input.KeyDelete || input.CtrlKeyX || (!_settings.FirstLetterNavigation && input.KeyX) || input.GamepadWest) && desc != null)
            {
                _firstLetter.Reset();
                if (items.Count > 0)
                {
                    _inventoryIndex = Mathf.Clamp(_inventoryIndex, 0, items.Count - 1);
                    var item = items[_inventoryIndex];
                    if (item.DataObject.CanDiscard)
                    {
                        string discardedName = _loc.TranslateGameText(item.DataObject.DisplayName);
                        UIManager.Inventory.SetSelectedItem(item);
                        _audio.RunWithCueFallback(() => desc.OnDiscardButtonClicked(), ModAudioCue.UiActivate);
                        _speech.Enqueue(_loc.T("mod.ui.discarded_item", discardedName), SpeechPriority.Interrupt);
                        if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                        {
                            _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                        }
                        AnnounceInventoryItem(SpeechPriority.Queued);
                    }
                    else
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        _speech.Enqueue(_loc.T("mod.ui.cannot_discard"), SpeechPriority.Interrupt);
                    }
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    var dobj = items[i]?.DataObject;
                    labels.Add(dobj != null ? _loc.TranslateGameText(dobj.DisplayName) : string.Empty);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _inventoryIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _inventoryIndex = matched;
                    AnnounceInventoryItem();
                }
            }
        }

        private void AnnounceInventoryPage(InventoryPanelBag bag, int itemCount)
        {
            if (_settings.EffectiveAnnouncePositions)
            {
                int maxPages = Mathf.Max(1, (itemCount - 1) / Mathf.Max(1, bag.ItemsPerPage) + 1);
                _speech.Enqueue(_loc.T("mod.ui.page", bag.CurrentPage + 1, maxPages), SpeechPriority.Interrupt);
                AnnounceInventoryItem(SpeechPriority.Queued);
            }
            else
            {
                AnnounceInventoryItem(SpeechPriority.Interrupt);
            }
        }

        private void AnnounceInventoryItem(SpeechPriority? priorityOverride = null, bool overrideWasNew = false)
        {
            var items = PlayerData.Inventory.Items;
            if (items.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.ui.inventory_empty"), priorityOverride ?? NavPriority());
                return;
            }

            _inventoryIndex = Mathf.Clamp(_inventoryIndex, 0, items.Count - 1);
            SyncInventoryBagPage(_inventoryIndex);
            var item = items[_inventoryIndex];
            // Capture IsNew BEFORE SetSelectedItem clears it!
            bool wasNew = overrideWasNew || item.IsNew;
            UIManager.Inventory.SetSelectedItem(item);

            var dobj = item.DataObject;
            string header = $"{_loc.TranslateGameText(dobj.DisplayName)}, {_loc.T("pattern.quantity", item.Amount)}";
            if (wasNew && _settings.AnnounceVisualCues)
            {
                header = $"{header}, {_loc.T("mod.visual.new_item_badge")}";
            }
            var parts = new List<string>(8) { header };

            if (!_settings.ConciseSpeech && dobj.Tags != null && dobj.Tags.Length > 0)
            {
                var tagParts = new List<string>(dobj.Tags.Length);
                for (int t = 0; t < dobj.Tags.Length; t++)
                {
                    if (!string.IsNullOrWhiteSpace(dobj.Tags[t]))
                    {
                        tagParts.Add(_loc.TranslateGameText(dobj.Tags[t]));
                    }
                }
                if (tagParts.Count > 0) parts.Add(string.Join(", ", tagParts));
            }
            if (dobj.CanUse && dobj.Effect.Type != EResourceChangeType.None && dobj.Effect.Amount != 0)
            {
                string effectStr = FormatEffectSummary(dobj.Effect);
                if (!string.IsNullOrEmpty(effectStr)) parts.Add(effectStr);
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(dobj.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(dobj.DescriptionEffect));
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(dobj.DescriptionFlavor))
            {
                parts.Add(_loc.TranslateGameText(dobj.DescriptionFlavor));
            }
            if (dobj.CanUse)
            {
                parts.Add(_loc.TranslateGameText("Use"));
            }
            if (dobj.CanDiscard && !_settings.ConciseSpeech)
            {
                parts.Add(_loc.TranslateGameText("Discard item"));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _inventoryIndex + 1, items.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        private string FormatEffectSummary(ResourceChangeEffect eff)
        {
            int abs = Math.Abs(eff.Amount);
            switch (eff.Type)
            {
                case EResourceChangeType.Energy:
                    return eff.Amount > 0 ? _loc.T("mod.fx.energy_gain", abs) : _loc.T("mod.fx.energy_loss", abs);
                case EResourceChangeType.Money:
                    return eff.Amount > 0 ? _loc.T("mod.fx.money_gain", abs) : _loc.T("mod.fx.money_loss", abs);
                case EResourceChangeType.Time:
                {
                    string dur = MilkiDeliveryAccessPlugin.Instance != null
                        ? MilkiDeliveryAccessPlugin.Instance.FormatGameDuration(abs)
                        : _loc.FormatDurationMinutes(abs * 5);
                    return eff.Amount > 0 ? _loc.T("mod.fx.time_gain", dur) : _loc.T("mod.fx.time_loss", dur);
                }
                default:
                    return string.Empty;
            }
        }

        private void AnnounceInventoryUpgradeStats()
        {
            string tires = PlayerData.Upgrades.HasUpgrade(EUpgradeId.BikeTires1)
                ? _loc.TranslateGameText("Dirt Tires")
                : _loc.TranslateGameText("Basic Tires");
            int bonus = 1 + PlayerData.Upgrades.GetPickResourcesBonus();
            string baseStats = _loc.T("mod.ui.inventory_stats", PlayerData.MaxEnergy, tires, bonus, PlayerData.Money);

            var specials = new List<string>();
            if (Singleton<UIManager>.HasInstance && UIManager.Inventory != null && GameReflection.HasMultiSceneSingleton<Database>() && Database.Upgrades != null)
            {
                var upgPanel = GameReflection.GetField<InventoryPanelUpgrades>(GameReflection.InventoryUI_Upgrades, UIManager.Inventory);
                var displays = GameReflection.GetField<InventoryUpgradeDisplay[]>(GameReflection.InventoryUpgrades_Displays, upgPanel);
                if (displays != null)
                {
                    for (int i = 0; i < displays.Length; i++)
                    {
                        if (displays[i] == null) continue;
                        var uid = GameReflection.GetField<EUpgradeId>(GameReflection.InventoryUpgradeDisplay_UpgradeId, displays[i]);
                        if (uid != EUpgradeId.None && PlayerData.Upgrades.HasUpgrade(uid))
                        {
                            var upgObj = Database.Upgrades.GetUpgradeDataObject(uid);
                            if (upgObj != null && !string.IsNullOrWhiteSpace(upgObj.DisplayName))
                            {
                                specials.Add(_loc.TranslateGameText(upgObj.DisplayName));
                            }
                        }
                    }
                }
            }

            string msg = specials.Count > 0
                ? _loc.JoinSentences(baseStats, string.Join(", ", specials))
                : baseStats;
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
        }

        // ==================== QUESTS ====================

        public void OnQuestsOpened()
        {
            _firstLetter.Reset();
            _questIndex = 0;
            _questsViewingVillagers = false;
            _villagerIndex = 0;
            // Clear QuestsUI's default unsorted _selectedQuestId BEFORE selecting sorted[0],
            // so SetSelectedQuest() doesn't silently clear IsUnread on an unviewed quest!
            if (Singleton<UIManager>.HasInstance && UIManager.Quests != null)
            {
                GameReflection.SetField(GameReflection.QuestsUI_SelectedQuestId, UIManager.Quests, EQuestId.None);
            }
            SyncQuestBookPage(0);
            AnnounceSelectedQuest(SpeechPriority.Queued);
        }

        private static void SyncQuestBookPage(int questIndex)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Quests == null) return;
            var book = GameReflection.GetField<QuestsBookPanel>(GameReflection.QuestsUI_BookPanel, UIManager.Quests);
            if (book == null) return;
            var displays = GameReflection.GetField<QuestNameDisplay[]>(GameReflection.QuestsBook_QuestDisplays, book);
            int perPage = (displays != null && displays.Length > 0) ? displays.Length : 1;
            int targetPage = Math.Max(0, questIndex / perPage);
            int curPage = GameReflection.GetInt(GameReflection.QuestsBook_CurrentPage, book, 0);
            if (curPage != targetPage)
            {
                GameReflection.SetField(GameReflection.QuestsBook_CurrentPage, book, targetPage);
                book.Refresh();
            }
        }

        public void UpdateQuests(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Quests == null) return;

            if (!_settings.FirstLetterNavigation && input.KeyQ)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => UIManager.CloseMainMenus(shouldCloseWoodPanel: true), ModAudioCue.UiClose);
                return;
            }

            if (input.CtrlKeyC || (!_settings.FirstLetterNavigation && input.KeyC) || input.GamepadNorth)
            {
                _firstLetter.Reset();
                var chars = Database.Characters.GetEncounteredCharacterDatas();
                if (!_questsViewingVillagers)
                {
                    if (chars.Count == 0)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        return;
                    }
                    _questsViewingVillagers = true;
                    _villagerIndex = Mathf.Clamp(_villagerIndex, 0, chars.Count - 1);
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                    AnnounceSelectedVillager(chars, SpeechPriority.Interrupt);
                }
                else
                {
                    _questsViewingVillagers = false;
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                    AnnounceSelectedQuest(SpeechPriority.Interrupt);
                }
                return;
            }

            if (_questsViewingVillagers)
            {
                UpdateQuestsVillagerList(input);
                return;
            }

            var quests = GetSortedVisibleQuests();
            var book = GameReflection.GetField<QuestsBookPanel>(GameReflection.QuestsUI_BookPanel, UIManager.Quests);
            if ((input.PageDown || input.PageUp) && book != null)
            {
                _firstLetter.Reset();
                if (quests.Count == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                var displays = GameReflection.GetField<QuestNameDisplay[]>(GameReflection.QuestsBook_QuestDisplays, book);
                int perPage = (displays != null && displays.Length > 0) ? displays.Length : 1;
                int maxPages = Mathf.Max(1, (quests.Count - 1) / perPage + 1);
                int beforePage = GameReflection.GetInt(GameReflection.QuestsBook_CurrentPage, book, 0);
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                if (input.PageDown) book.OnRightPageButtonClicked();
                else book.OnLeftPageButtonClicked();
                int afterPage = GameReflection.GetInt(GameReflection.QuestsBook_CurrentPage, book, 0);
                if (afterPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _questIndex = Mathf.Clamp(afterPage * perPage, 0, quests.Count - 1);
                if (_settings.EffectiveAnnouncePositions)
                {
                    _speech.Enqueue(_loc.T("mod.ui.page", afterPage + 1, maxPages), SpeechPriority.Interrupt);
                    AnnounceSelectedQuest(SpeechPriority.Queued);
                }
                else
                {
                    AnnounceSelectedQuest(SpeechPriority.Interrupt);
                }
                return;
            }

            if (quests.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_questIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _questIndex = 0;
                AnnounceSelectedQuest();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = quests.Count - 1;
                if (_questIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _questIndex = last;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_questIndex, +1, quests.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _questIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _questIndex = next;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_questIndex, -1, quests.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _questIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _questIndex = prev;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                AnnounceSelectedQuest(SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(quests.Count);
                for (int i = 0; i < quests.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(quests[i].DisplayedName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _questIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _questIndex = matched;
                    AnnounceSelectedQuest();
                }
            }
        }

        private void UpdateQuestsVillagerList(ModInput input)
        {
            var chars = Database.Characters.GetEncounteredCharacterDatas();
            if (chars.Count == 0)
            {
                _questsViewingVillagers = false;
                return;
            }

            if (input.PageUp || input.PageDown)
            {
                _firstLetter.Reset();
                _questsViewingVillagers = false;
                _audio.PlayModCue(ModAudioCue.UiActivate);
                AnnounceSelectedQuest(SpeechPriority.Interrupt);
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_villagerIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _villagerIndex = 0;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = chars.Count - 1;
                if (_villagerIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _villagerIndex = last;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_villagerIndex, +1, chars.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _villagerIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _villagerIndex = next;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_villagerIndex, -1, chars.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _villagerIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _villagerIndex = prev;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                AnnounceSelectedVillager(chars, SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(chars.Count);
                for (int i = 0; i < chars.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(chars[i].DataObject.DisplayName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _villagerIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _villagerIndex = matched;
                    AnnounceSelectedVillager(chars);
                }
            }
        }

        private void AnnounceSelectedVillager(List<CharacterData> chars, SpeechPriority? priorityOverride = null)
        {
            if (chars.Count == 0) return;
            _villagerIndex = Mathf.Clamp(_villagerIndex, 0, chars.Count - 1);
            var c = chars[_villagerIndex];
            int pct = c.LoveMax > 0 ? Mathf.RoundToInt(c.LoveRatio * 100f) : 0;
            var parts = new List<string>(6)
            {
                $"{_loc.TranslateGameText(c.DataObject.DisplayName)} {pct}%"
            };

            ELocationId locId = Database.World.GetCharacterLocationId(c.CharacterId);
            if (locId != ELocationId.None && DeliveriesManager.HasDelivery(locId) && DayNightManager.DayState != EDayState.Night)
            {
                var deliv = DeliveriesManager.GetDeliveryInfo(locId);
                string delivText = _loc.T("mod.delivery.request", deliv.MilkCount);
                bool hasEnoughMilk = PlayerData.Inventory != null && PlayerData.Inventory.GetMilkCount() >= deliv.MilkCount;
                parts.Add(_settings.AnnounceVisualCues && hasEnoughMilk
                    ? $"{_loc.T("mod.visual.delivery_ready")}, {delivText}"
                    : delivText);
            }

            if (c.DataObject.QuestId != EQuestId.None && GameReflection.HasMultiSceneSingleton<QuestsManager>())
            {
                var q = QuestsManager.GetQuest(c.DataObject.QuestId);
                if (q != null)
                {
                    if (q.Status == EQuestStatus.Available)
                    {
                        parts.Add(_loc.T("mod.visual.quest_available"));
                    }
                    else if (q.Status == EQuestStatus.Ongoing)
                    {
                        if (_settings.AnnounceVisualCues && q.IsQuestActionOnCharacter(c.CharacterId))
                        {
                            parts.Add(_loc.T(WorldNavigationController.IsQuestLikelyAtTurnInStep(q, c.CharacterId)
                                ? "mod.visual.quest_complete_ready"
                                : "mod.visual.quest_objective"));
                        }
                        else
                        {
                            parts.Add(_loc.TranslateGameText("Has an ongoing quest"));
                        }
                    }
                    else if (q.Status == EQuestStatus.Completed)
                    {
                        parts.Add(_loc.T("mod.quest.completed"));
                    }
                }
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _villagerIndex + 1, chars.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        private static List<Quest> GetSortedVisibleQuests()
        {
            var list = QuestsManager.GetVisibleQuests().OrderByDescending(x => x.Status).ToList();
            list.Reverse();
            return list;
        }

        private void AnnounceSelectedQuest(SpeechPriority? priorityOverride = null)
        {
            var quests = GetSortedVisibleQuests();
            if (quests.Count == 0) return;

            _questIndex = Mathf.Clamp(_questIndex, 0, quests.Count - 1);
            SyncQuestBookPage(_questIndex);
            var q = quests[_questIndex];
            // Capture IsUnread BEFORE SetSelectedQuest clears it!
            bool wasUnread = q.IsUnread;
            UIManager.Quests.SetSelectedQuest(q.QuestId);

            string statusLabel = q.Status == EQuestStatus.Completed
                ? _loc.T("mod.quest.completed")
                : _loc.TranslateGameText("Has an ongoing quest");
            string questHeader = $"{_loc.TranslateGameText(q.DisplayedName)}, {statusLabel}";
            if (wasUnread && q.Status != EQuestStatus.Completed && _settings.AnnounceVisualCues)
            {
                questHeader = $"{questHeader}, {_loc.T("mod.visual.new_quest_badge")}";
            }
            var parts = new List<string>(8) { questHeader };

            string villagerName = string.Empty;
            if (q.AssociatedCharacter != ECharacterId.None && GameReflection.HasMultiSceneSingleton<Database>() && Database.Characters != null)
            {
                var chObj = Database.Characters.GetCharacterDataObject(q.AssociatedCharacter);
                if (chObj != null && !string.IsNullOrWhiteSpace(chObj.DisplayName))
                {
                    villagerName = _loc.TranslateGameText(chObj.DisplayName);
                    parts.Add(_loc.T("mod.quest.villager", villagerName));
                }
            }

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(q.QuestDescription))
            {
                parts.Add(_loc.TranslateGameText(q.QuestDescription));
            }

            var objectives = q.GetQuestObjectives();
            for (int i = 0; i < objectives.Count; i++)
            {
                string status = objectives[i].IsCompleted ? _loc.T("mod.quest.completed") : _loc.T("mod.quest.incomplete");
                parts.Add($"{_loc.TranslateGameText(objectives[i].Text)} ({status})");
            }

            var rewardParts = new List<string>(2);
            if (q.Rewards.ResourceChanges != null && q.Rewards.ResourceChanges.Length > 0)
            {
                string rewardText = FormatCosts(q.Rewards.ResourceChanges, includeOwned: false, loveCharacterName: villagerName);
                if (!string.IsNullOrEmpty(rewardText))
                {
                    rewardParts.Add(rewardText);
                }
            }
            if (!string.IsNullOrWhiteSpace(q.Rewards.ExtraInfo))
            {
                rewardParts.Add(_loc.TranslateGameText(q.Rewards.ExtraInfo));
            }
            if (rewardParts.Count > 0)
            {
                parts.Add(_loc.T("mod.quest.reward", string.Join(", ", rewardParts)));
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _questIndex + 1, quests.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== UPGRADES ====================

        public void OnUpgradesOpened()
        {
            _firstLetter.Reset();
            var tree = (Singleton<UIManager>.HasInstance && UIManager.Upgrades != null)
                ? GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades)
                : null;
            _upgradeCategoryFarm = IsUpgradeTreeOnFarm(tree, fallback: false);
            _upgradeIndex = 0;
            AnnounceSelectedUpgrade(SpeechPriority.Queued);
        }

        private static bool IsUpgradeTreeOnFarm(UpgradeTreePanel? tree, bool fallback)
        {
            if (tree == null) return fallback;
            var treeFarm = GameReflection.GetField<GameObject>(GameReflection.UpgradeTree_TreeFarm, tree);
            var treeBike = GameReflection.GetField<GameObject>(GameReflection.UpgradeTree_TreeBike, tree);
            if (treeFarm != null && treeBike != null && treeFarm.activeSelf != treeBike.activeSelf)
            {
                return treeFarm.activeSelf;
            }
            if (treeFarm != null)
            {
                return treeFarm.activeSelf;
            }
            return fallback;
        }

        public void UpdateUpgrades(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Upgrades == null) return;

            var tree = GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades);

            if (input.CtrlKeyH || (!_settings.FirstLetterNavigation && input.KeyH) || input.GamepadNorth)
            {
                _firstLetter.Reset();
                _speech.Enqueue(_loc.T("mod.ui.wallet_coins", PlayerData.Money), SpeechPriority.Interrupt);
                return;
            }

            if ((input.TabNext || input.TabPrev) && tree != null)
            {
                _firstLetter.Reset();
                _upgradeCategoryFarm = IsUpgradeTreeOnFarm(tree, _upgradeCategoryFarm);
                int curCat = _upgradeCategoryFarm ? 1 : 0;
                int nextCat = NavigationHelper.StepIndex(curCat, input.TabNext ? +1 : -1, 2, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && nextCat == curCat)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }

                _upgradeCategoryFarm = nextCat == 1;
                if (wrapped)
                {
                    _audio.PlayModCue(ModAudioCue.UiWrap);
                    if (_upgradeCategoryFarm) tree.OnToggleCategoryFarm(true);
                    else tree.OnToggleCategoryBike(true);
                }
                else
                {
                    _audio.RunWithCueFallback(() =>
                    {
                        if (_upgradeCategoryFarm) tree.OnToggleCategoryFarm(true);
                        else tree.OnToggleCategoryBike(true);
                    }, ModAudioCue.UiActivate);
                }
                _upgradeIndex = 0;
                string catName = _upgradeCategoryFarm ? _loc.TranslateGameText("Farm") : _loc.TranslateGameText("Bike");
                string catMsg = _settings.EffectiveAnnounceRoles ? _loc.T("mod.ui.tab_switched", catName) : catName;
                _speech.Enqueue(catMsg, SpeechPriority.Interrupt);
                AnnounceSelectedUpgrade(SpeechPriority.Queued);
                return;
            }

            var nodes = GetVisibleUpgradeNodes(tree);
            if (nodes.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_upgradeIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _upgradeIndex = 0;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = nodes.Count - 1;
                if (_upgradeIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _upgradeIndex = last;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_upgradeIndex, +1, nodes.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _upgradeIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _upgradeIndex = next;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_upgradeIndex, -1, nodes.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _upgradeIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _upgradeIndex = prev;
                AnnounceSelectedUpgrade();
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                _upgradeIndex = Mathf.Clamp(_upgradeIndex, 0, nodes.Count - 1);
                var desc = GameReflection.GetField<UpgradeDescriptionPanel>(GameReflection.UpgradesUI_Description, UIManager.Upgrades);
                var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[_upgradeIndex]);
                if (upg != null && desc != null)
                {
                    if (!upg.HasRequiredUpgrade)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        _speech.Enqueue(_loc.T("mod.ui.upgrade_locked_action"), SpeechPriority.Interrupt);
                    }
                    else if (upg.IsMaxLevel)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        _speech.Enqueue(_loc.T("mod.ui.upgrade_maxed_action"), SpeechPriority.Interrupt);
                    }
                    else if (upg.CanPayCosts())
                    {
                        EUpgradeId boughtId = upg.UpgradeId;
                        string boughtName = _loc.TranslateGameText(upg.DisplayName);
                        string costText = (upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
                            ? FormatCosts(upg.CurrentLevelCosts)
                            : string.Empty;
                        UIManager.Upgrades.SetSelectedUpgrade(boughtId);
                        _audio.RunWithCueFallback(() => desc.OnUpgradeBuyButtonClicked(), ModAudioCue.UiActivate);
                        string recordMsg = !string.IsNullOrEmpty(costText) ? $"{boughtName} ({costText})" : boughtName;
                        MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Deliveries, recordMsg);

                        var refreshedNodes = GetVisibleUpgradeNodes(tree);
                        for (int n = 0; n < refreshedNodes.Count; n++)
                        {
                            var nodeUpg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, refreshedNodes[n]);
                            if (nodeUpg != null && nodeUpg.UpgradeId == boughtId)
                            {
                                _upgradeIndex = n;
                                break;
                            }
                        }

                        AnnounceSelectedUpgrade(SpeechPriority.Queued);
                    }
                    else
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                    }
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(nodes.Count);
                for (int i = 0; i < nodes.Count; i++)
                {
                    var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[i]);
                    labels.Add(upg != null ? _loc.TranslateGameText(upg.DisplayName) : string.Empty);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _upgradeIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _upgradeIndex = matched;
                    AnnounceSelectedUpgrade();
                }
            }
        }

        private static List<UpgradeNodeDisplay> GetVisibleUpgradeNodes(UpgradeTreePanel? tree)
        {
            var list = new List<UpgradeNodeDisplay>();
            if (tree == null) return list;
            var all = GameReflection.GetField<UpgradeNodeDisplay[]>(GameReflection.UpgradeTree_Displays, tree);
            if (all == null) return list;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].gameObject.activeInHierarchy)
                {
                    list.Add(all[i]);
                }
            }
            return list;
        }

        private void AnnounceSelectedUpgrade(SpeechPriority? priorityOverride = null)
        {
            var tree = GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades);
            var nodes = GetVisibleUpgradeNodes(tree);
            if (nodes.Count == 0) return;

            _upgradeIndex = Mathf.Clamp(_upgradeIndex, 0, nodes.Count - 1);
            var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[_upgradeIndex]);
            if (upg == null) return;

            UIManager.Upgrades.SetSelectedUpgrade(upg.UpgradeId);
            var header = new List<string>(3) { _loc.TranslateGameText(upg.DisplayName) };
            if (upg.MaxLevel > 1)
            {
                header.Add(_loc.T("mod.ui.upgrade_level", upg.Level, upg.MaxLevel));
            }
            if (!upg.HasRequiredUpgrade)
            {
                header.Add(_loc.T(_settings.AnnounceVisualCues ? "mod.visual.locked" : "mod.ui.disabled"));
            }
            else if (upg.IsMaxLevel)
            {
                header.Add(_loc.T("mod.visual.maxed"));
            }
            else if (_settings.AnnounceVisualCues)
            {
                header.Add(_loc.T(upg.CanPayCosts() ? "mod.visual.can_afford" : "mod.visual.cannot_afford"));
            }

            var parts = new List<string>(6) { string.Join(", ", header) };
            if (!upg.HasRequiredUpgrade && upg.RequiredUpgrade != EUpgradeId.None && GameReflection.HasMultiSceneSingleton<Database>() && Database.Upgrades != null)
            {
                var reqObj = Database.Upgrades.GetUpgradeDataObject(upg.RequiredUpgrade);
                if (reqObj != null && !string.IsNullOrWhiteSpace(reqObj.DisplayName))
                {
                    parts.Add(_loc.T("mod.ui.upgrade_requires", _loc.TranslateGameText(reqObj.DisplayName)));
                }
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(upg.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(upg.DescriptionEffect));
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !_settings.ConciseSpeech && !MapNavigator.IsPlaceholderName(upg.DescriptionFlavor))
            {
                parts.Add(_loc.TranslateGameText(upg.DescriptionFlavor));
            }
            if (!upg.IsMaxLevel && upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
            {
                parts.Add(FormatCosts(upg.CurrentLevelCosts, includeOwned: true));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _upgradeIndex + 1, nodes.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== SHOP ====================

        public void OnShopOpened()
        {
            _firstLetter.Reset();
            _shopIndex = 0;
            _speech.Enqueue(_loc.T("mod.ui.wallet_coins", PlayerData.Money), SpeechPriority.Queued);
            AnnounceSelectedShopItem(SpeechPriority.Queued);
        }

        private static List<InventoryItemDataObject> GetValidShopItems()
        {
            var list = new List<InventoryItemDataObject>();
            if (!Singleton<UIManager>.HasInstance || UIManager.Shop == null) return list;
            var raw = GameReflection.GetField<InventoryItemDataObject[]>(GameReflection.ShopUI_ItemsAvailable, UIManager.Shop);
            if (raw == null) return list;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] != null) list.Add(raw[i]);
            }
            return list;
        }

        public void UpdateShop(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Shop == null) return;

            if (input.CtrlKeyH || (!_settings.FirstLetterNavigation && input.KeyH) || input.GamepadNorth)
            {
                _firstLetter.Reset();
                _speech.Enqueue(_loc.T("mod.ui.wallet_coins", PlayerData.Money), SpeechPriority.Interrupt);
                return;
            }

            var items = GetValidShopItems();
            if (items.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_shopIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _shopIndex = 0;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = items.Count - 1;
                if (_shopIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _shopIndex = last;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_shopIndex, +1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _shopIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _shopIndex = next;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_shopIndex, -1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _shopIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _shopIndex = prev;
                AnnounceSelectedShopItem();
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                _shopIndex = Mathf.Clamp(_shopIndex, 0, items.Count - 1);
                var item = items[_shopIndex];
                var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.ShopUI_DescriptionPanel, UIManager.Shop);
                if (item != null && desc != null && item.Cost <= PlayerData.Money)
                {
                    UIManager.Shop.SetSelectedItem(item);
                    _audio.RunWithCueFallback(() => desc.OnShopItemBuyButtonClicked(), ModAudioCue.UiActivate);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(
                        BufferCategory.Deliveries,
                        $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}");
                    _speech.Enqueue(_loc.T("mod.ui.wallet_coins", PlayerData.Money), SpeechPriority.Queued);
                    AnnounceSelectedShopItem(SpeechPriority.Queued);
                }
                else
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(items[i].DisplayName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _shopIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _shopIndex = matched;
                    AnnounceSelectedShopItem();
                }
            }
        }

        private void AnnounceSelectedShopItem(SpeechPriority? priorityOverride = null)
        {
            var items = GetValidShopItems();
            if (items.Count == 0) return;

            _shopIndex = Mathf.Clamp(_shopIndex, 0, items.Count - 1);
            var item = items[_shopIndex];

            UIManager.Shop.SetSelectedItem(item);
            int owned = PlayerData.Inventory.HasInventoryItem(item.ItemId, 1)
                ? PlayerData.Inventory.GetInventoryItem(item.ItemId).Amount
                : 0;

            var parts = new List<string>(7)
            {
                $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}, {_loc.TranslateGameText("Owned")}: {owned}"
            };

            if (item.CanUse && item.Effect.Type != EResourceChangeType.None && item.Effect.Amount != 0)
            {
                string effectStr = FormatEffectSummary(item.Effect);
                if (!string.IsNullOrEmpty(effectStr)) parts.Add(effectStr);
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(item.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(item.DescriptionEffect));
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !_settings.ConciseSpeech && !MapNavigator.IsPlaceholderName(item.DescriptionFlavor))
            {
                parts.Add(_loc.TranslateGameText(item.DescriptionFlavor));
            }
            if (_settings.AnnounceVisualCues)
            {
                parts.Add(_loc.T(item.Cost <= PlayerData.Money ? "mod.visual.can_afford" : "mod.visual.cannot_afford"));
            }
            else if (item.Cost > PlayerData.Money)
            {
                parts.Add(_loc.T("mod.ui.disabled"));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _shopIndex + 1, items.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== FARM COW (MILKI) ====================

        public void OnFarmCowOpened()
        {
            _firstLetter.Reset();
            _cowRowIndex = 0;
            _isSelectingFood = false;
            _activeFoodSlotIndex = 0;
            _foodChoiceIndex = 0;
            AnnounceCowRow(SpeechPriority.Queued);
        }

        public void UpdateFarmCow(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.FarmCow == null) return;

            // Milk Results sub-panel takes top priority; guard against repeated Enter/Esc during close animation
            if (ScreenDetector.IsFarmResultsOpen)
            {
                if (ScreenDetector.IsFarmResultsClosing)
                {
                    return;
                }

                var results = GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow);
                if (input.Cancel)
                {
                    _firstLetter.Reset();
                    CloseFarmResults(results);
                    return;
                }

                var liveButtons = GetFarmResultsButtons(results);
                SyncSettings();
                if (!_farmResultsNav.HasContent)
                {
                    _farmResultsNav.Configure(Array.Empty<string>(), BuildFarmResultsButtonItems(liveButtons), _loc.CurrentLanguage, initialButtonIndex: 0);
                }
                else
                {
                    _farmResultsNav.UpdateButtons(BuildFarmResultsButtonItems(liveButtons), _loc.CurrentLanguage, focusFirstButtonIfNoneSelected: true);
                }

                if (input.Home || input.End || input.Up || input.Down)
                {
                    _firstLetter.Reset();
                    PopupNavResult res = input.Home ? _farmResultsNav.First(_loc)
                        : input.End ? _farmResultsNav.Last(_loc)
                        : input.Up ? _farmResultsNav.MovePrevious(_loc)
                        : _farmResultsNav.MoveNext(_loc);
                    SyncFarmResultsEventSystem(liveButtons);
                    EmitFarmResultsNavResult(res);
                    return;
                }

                if (input.Tab || input.Right || input.ShiftTab || input.Left)
                {
                    _firstLetter.Reset();
                    PopupNavResult res = (input.Tab || input.Right)
                        ? _farmResultsNav.CycleNextButton(_loc)
                        : _farmResultsNav.CyclePreviousButton(_loc);
                    SyncFarmResultsEventSystem(liveButtons);
                    EmitFarmResultsNavResult(res);
                    return;
                }

                if (input.Confirm)
                {
                    _firstLetter.Reset();
                    PopupActivateResult act = _farmResultsNav.Activate(_loc);
                    if (act.Kind == PopupActivateKind.RepeatLine)
                    {
                        if (act.HasSpeech)
                        {
                            _speech.Enqueue(act.Announcement, NavPriority(), langCode: null, allowDuplicate: true);
                        }
                    }
                    else if (act.Kind == PopupActivateKind.ButtonDisabled)
                    {
                        if (act.HasSpeech)
                        {
                            _speech.Enqueue(act.Announcement, SpeechPriority.Interrupt);
                        }
                    }
                    else if (act.Kind == PopupActivateKind.ActivateButton)
                    {
                        CloseFarmResults(results);
                    }
                    return;
                }

                if (_settings.FirstLetterNavigation && input.HasTypedText && _farmResultsNav.ButtonCount > 0)
                {
                    var labels = new List<string>(_farmResultsNav.ButtonCount);
                    for (int i = 0; i < _farmResultsNav.ButtonCount; i++)
                    {
                        labels.Add(_farmResultsNav.Buttons[i].Label);
                    }
                    int curIdx = _farmResultsNav.IsOnButton ? _farmResultsNav.FocusedButtonIndex : -1;
                    if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, curIdx, _settings, _loc, _audio, _speech, out int matched))
                    {
                        _farmResultsNav.SelectButton(matched);
                        SyncFarmResultsEventSystem(liveButtons);
                        string msg = _farmResultsNav.FormatCurrentAnnouncement(_loc);
                        if (!string.IsNullOrEmpty(msg))
                        {
                            _speech.Enqueue(msg, NavPriority());
                        }
                    }
                    return;
                }

                SyncFarmResultsEventSystem(liveButtons);
                return;
            }

            // Global Pet Milki shortcut (Ctrl+P always, Controller Y, or bare P when FirstLetterNavigation is off;
            // when FirstLetterNavigation is on, bare ASCII 'p' also pets Milki if no row starts with 'p'.)
            // Lock all Cow Nook input while the post-Feed happiness bar animation is running so repeated Enter,
            // food slot edits, or petting cannot restart the animation or corrupt the day's milk output!
            if (PlayerData.CowWasFedToday || GameReflection.IsCowHappinessBarAnimating())
            {
                return;
            }

            if (!_isSelectingFood && (input.CtrlKeyP || (!_settings.FirstLetterNavigation && input.KeyP) || input.GamepadNorth))
            {
                _firstLetter.Reset();
                PetMilki();
                return;
            }

            var feeder = GameReflection.GetField<FarmPanelFeeder>(GameReflection.FarmCowUI_Feeder, UIManager.FarmCow);
            var slots = GameReflection.GetField<FarmFoodSlot[]>(GameReflection.FarmFeeder_FoodSlots, feeder);
            int unlockedSlots = PlayerData.Upgrades.GetFoodSlotsNumber();
            if (slots != null) unlockedSlots = Mathf.Min(unlockedSlots, slots.Length);

            // Food Selection Sub-Panel mode
            if (_isSelectingFood && slots != null && _activeFoodSlotIndex < slots.Length)
            {
                HandleFoodSelectionSubpanel(input, slots[_activeFoodSlotIndex]);
                return;
            }

            // Main Cow Nook rows: [0] Pet Milki, [1..unlockedSlots] Food Slots, [unlockedSlots + 1] Feed button
            int totalRows = unlockedSlots + 2;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_cowRowIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _cowRowIndex = 0;
                AnnounceCowRow();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = totalRows - 1;
                if (_cowRowIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _cowRowIndex = last;
                AnnounceCowRow();
                return;
            }
            if (input.Down || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_cowRowIndex, +1, totalRows, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _cowRowIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _cowRowIndex = next;
                AnnounceCowRow();
                return;
            }
            if (input.Up || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_cowRowIndex, -1, totalRows, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _cowRowIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _cowRowIndex = prev;
                AnnounceCowRow();
                return;
            }

            if (_cowRowIndex == 0 && input.Confirm)
            {
                _firstLetter.Reset();
                PetMilki();
                return;
            }

            if (_cowRowIndex >= 1 && _cowRowIndex <= unlockedSlots && slots != null)
            {
                int slotIdx = _cowRowIndex - 1;
                var slot = slots[slotIdx];
                var curItem = FarmCowManager.FoodItems[slotIdx];

                if ((input.Right || input.KeyPlus) && curItem != null)
                {
                    _firstLetter.Reset();
                    int beforeAmt = curItem.Amount;
                    int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                    slot.OnButtonFoodPlusClicked();
                    var afterItem = FarmCowManager.FoodItems[slotIdx];
                    if (afterItem != null && afterItem.Amount == beforeAmt)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                    }
                    else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                    {
                        _audio.PlayModCue(ModAudioCue.UiActivate);
                    }
                    AnnounceCowRow(SpeechPriority.Interrupt);
                    return;
                }
                if ((input.Left || input.KeyMinus) && curItem != null)
                {
                    _firstLetter.Reset();
                    int beforeAmt = curItem.Amount;
                    int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                    slot.OnButtonFoodMinusClicked();
                    var afterItem = FarmCowManager.FoodItems[slotIdx];
                    if (afterItem != null && afterItem.Amount == beforeAmt)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                    }
                    else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                    {
                        _audio.PlayModCue(ModAudioCue.UiActivate);
                    }
                    AnnounceCowRow(SpeechPriority.Interrupt);
                    return;
                }
                if (input.Confirm)
                {
                    _firstLetter.Reset();
                    OpenFoodSelector(slotIdx, slot);
                    return;
                }
            }

            // Feed button row
            if (_cowRowIndex == totalRows - 1 && input.Confirm)
            {
                _firstLetter.Reset();
                var feederResults = GameReflection.GetField<FarmFeederResults>(GameReflection.FarmFeeder_Results, feeder);
                if (feederResults != null && FarmCowManager.ComputedResults.Count > 0)
                {
                    bool wasFedBefore = PlayerData.CowWasFedToday;
                    _audio.RunWithCueFallback(() => feederResults.OnFeedButtonClicked(), ModAudioCue.UiActivate);
                    if (!wasFedBefore && PlayerData.CowWasFedToday)
                    {
                        _speech.Enqueue(_loc.T("mod.ui.cow_feeding_started"), SpeechPriority.Interrupt);
                    }
                }
                else
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    _speech.Enqueue(_loc.T("mod.ui.cow_add_food_first"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(totalRows)
                {
                    _loc.TranslateGameText("Milki")
                };
                for (int s = 0; s < unlockedSlots; s++)
                {
                    var slotItem = FarmCowManager.FoodItems[s];
                    labels.Add(slotItem != null
                        ? _loc.TranslateGameText(slotItem.DataObject.DisplayName)
                        : _loc.T("mod.ui.cow_feed_empty", s + 1));
                }
                labels.Add(_loc.TranslateGameText("Feed"));

                // Preserve intuitive bare ASCII 'P' to pet Milki when no row matches 'p' (never misfires on Thai layout).
                if (input.TypedChars.Count == 1
                    && input.ContainsAsciiChar('p')
                    && !FirstLetterNavigator.FindMatch(labels, _cowRowIndex, "p", cycleFromNext: true, wrap: true).Matched)
                {
                    _firstLetter.Reset();
                    PetMilki();
                    return;
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _cowRowIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _cowRowIndex = matched;
                    AnnounceCowRow();
                }
            }
        }

        private static int GetHappinessReqForLevel(int levelIndex)
        {
            var levels = CowParams.AscendingHappinessLevels;
            if (levels != null && levels.Length > 0)
            {
                int clamped = Mathf.Clamp(levelIndex, 0, levels.Length - 1);
                return levels[clamped].HappinessToNextLevel;
            }
            return FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
        }

        private void PetMilki()
        {
            bool wasAlreadyPet = PlayerData.CowWasPetToday;
            var uiCow = UIManager.FarmCow.GetComponentInChildren<UICow>(includeInactive: false);
            _audio.RunWithCueFallback(() =>
            {
                if (uiCow != null && GameReflection.UICow_OnCowClicked != null)
                {
                    GameReflection.UICow_OnCowClicked.Invoke(uiCow, null);
                }
                else
                {
                    FarmCowManager.PetCow();
                    SoundsManager.PlaySound(ESoundName.Cow);
                    UIManager.FarmCow.Refresh();
                }
            }, ModAudioCue.UiActivate);

            int projLvl = FarmCowManager.HappinessLevelResult + 1;
            int projReq = GetHappinessReqForLevel(FarmCowManager.HappinessLevelResult);
            string actionLine = _loc.T(wasAlreadyPet ? "mod.ui.cow_already_petted" : "mod.ui.cow_petted");
            string projectedLine = _loc.T("mod.ui.cow_projected_happiness", projLvl, FarmCowManager.HappinessValueResult, projReq);
            _speech.Enqueue(_loc.JoinSentences(actionLine, projectedLine), SpeechPriority.Interrupt);
        }

        private void OpenFoodSelector(int slotIdx, FarmFoodSlot slot)
        {
            var cowFoods = PlayerData.Inventory.GetCowFoodItems();
            if (cowFoods.Count == 0)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                _speech.Enqueue(_loc.T("mod.ui.cow_no_food_in_bag"), SpeechPriority.Interrupt);
                return;
            }

            _firstLetter.Reset();
            MilkiDeliveryAccessPlugin.Instance?.DiscardTypedText(swallowNextNativeFrame: true);
            _isSelectingFood = true;
            _activeFoodSlotIndex = slotIdx;
            _foodChoiceIndex = 0;

            var panel = GameReflection.GetField<FarmFoodSelectionPanel>(GameReflection.FarmFoodSlot_SelectionPanel, slot);
            _audio.RunWithCueFallback(() => panel?.Open(), ModAudioCue.UiActivate);
            AnnounceFoodChoice(cowFoods, SpeechPriority.Interrupt);
        }

        private void HandleFoodSelectionSubpanel(ModInput input, FarmFoodSlot slot)
        {
            var panel = GameReflection.GetField<FarmFoodSelectionPanel>(GameReflection.FarmFoodSlot_SelectionPanel, slot);
            var cowFoods = PlayerData.Inventory.GetCowFoodItems();

            if (input.Cancel || cowFoods.Count == 0)
            {
                _firstLetter.Reset();
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => panel?.Close(), ModAudioCue.UiClose);
                AnnounceCowRow(SpeechPriority.Interrupt);
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_foodChoiceIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _foodChoiceIndex = 0;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = cowFoods.Count - 1;
                if (_foodChoiceIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _foodChoiceIndex = last;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_foodChoiceIndex, +1, cowFoods.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _foodChoiceIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _foodChoiceIndex = next;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_foodChoiceIndex, -1, cowFoods.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _foodChoiceIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _foodChoiceIndex = prev;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                _foodChoiceIndex = Mathf.Clamp(_foodChoiceIndex, 0, cowFoods.Count - 1);
                var chosen = cowFoods[_foodChoiceIndex];
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => slot.SelectItem(chosen.ItemId), ModAudioCue.UiActivate);
                AnnounceCowRow(SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(cowFoods.Count);
                for (int i = 0; i < cowFoods.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(cowFoods[i].DataObject.DisplayName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _foodChoiceIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _foodChoiceIndex = matched;
                    AnnounceFoodChoice(cowFoods);
                }
            }
        }

        private void AnnounceFoodChoice(List<InventoryItemData> cowFoods, SpeechPriority? priorityOverride = null)
        {
            _foodChoiceIndex = Mathf.Clamp(_foodChoiceIndex, 0, cowFoods.Count - 1);
            var item = cowFoods[_foodChoiceIndex];
            string name = _loc.TranslateGameText(item.DataObject.DisplayName);
            bool inOtherSlot = false;
            var foodItems = FarmCowManager.FoodItems;
            if (foodItems != null)
            {
                for (int s = 0; s < foodItems.Length; s++)
                {
                    if (s != _activeFoodSlotIndex && foodItems[s] != null && foodItems[s].ItemId == item.ItemId)
                    {
                        inOtherSlot = true;
                        break;
                    }
                }
            }
            string otherSlotTag = inOtherSlot ? _loc.T("mod.ui.cow_food_in_other_slot") : string.Empty;
            string desc = (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(item.DataObject.DescriptionFood))
                ? _loc.TranslateGameText(item.DataObject.DescriptionFood)
                : string.Empty;
            string pos = _settings.EffectiveAnnouncePositions
                ? _loc.T("pattern.ratio", _foodChoiceIndex + 1, cowFoods.Count)
                : string.Empty;

            string msg = _loc.JoinSentences($"{name}, {_loc.T("pattern.quantity", item.Amount)}", otherSlotTag, desc, pos);
            _speech.Enqueue(msg, priorityOverride ?? NavPriority());
        }

        private void AnnounceCowRow(SpeechPriority? priorityOverride = null)
        {
            int unlockedSlots = PlayerData.Upgrades.GetFoodSlotsNumber();
            int totalRows = unlockedSlots + 2;
            _cowRowIndex = Mathf.Clamp(_cowRowIndex, 0, totalRows - 1);
            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;

            var parts = new List<string>(6);
            if (_cowRowIndex == 0)
            {
                int lvl = PlayerData.CowHappinessLevel + 1;
                int nextReq = GetHappinessReqForLevel(PlayerData.CowHappinessLevel);
                string milkiLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Milki")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Milki");
                parts.Add(milkiLabel);
                parts.Add(_loc.T("mod.ui.cow_happiness", lvl, PlayerData.CowHappinessValue, nextReq));
                string bonusText = FarmCowManager.GetHappinessMultiplierText();
                if (!string.IsNullOrWhiteSpace(bonusText))
                {
                    parts.Add(_loc.T("mod.ui.cow_milk_bonus", bonusText.Trim()));
                }
                if (FarmCowManager.HappinessLevelResult != PlayerData.CowHappinessLevel
                    || FarmCowManager.HappinessValueResult != PlayerData.CowHappinessValue)
                {
                    int projReq = GetHappinessReqForLevel(FarmCowManager.HappinessLevelResult);
                    parts.Add(_loc.T("mod.ui.cow_projected_happiness", FarmCowManager.HappinessLevelResult + 1, FarmCowManager.HappinessValueResult, projReq));
                }
                if (_settings.AnnounceVisualCues)
                {
                    if (PlayerData.CowWasPetToday) parts.Add(_loc.T("mod.visual.cow_petted"));
                    if (PlayerData.CowWasFedToday) parts.Add(_loc.T("mod.visual.cow_fed"));
                }
            }
            else if (_cowRowIndex <= unlockedSlots)
            {
                int slotIdx = _cowRowIndex - 1;
                var item = FarmCowManager.FoodItems[slotIdx];
                if (item != null && item.DataObject != null)
                {
                    parts.Add(_loc.T("mod.ui.cow_feed_slot", slotIdx + 1, _loc.TranslateGameText(item.DataObject.DisplayName), item.Amount));
                    int owned = PlayerData.Inventory.HasInventoryItem(item.ItemId, 1)
                        ? PlayerData.Inventory.GetInventoryItem(item.ItemId).Amount
                        : 0;
                    if (owned > 0)
                    {
                        parts.Add(_loc.T("mod.ui.cow_food_owned", owned));
                    }
                    if (_settings.EffectiveAnnounceGameDescriptions && !MapNavigator.IsPlaceholderName(item.DataObject.DescriptionFood))
                    {
                        parts.Add(_loc.TranslateGameText(item.DataObject.DescriptionFood));
                    }
                }
                else
                {
                    parts.Add(_loc.T("mod.ui.cow_feed_empty", slotIdx + 1));
                }
            }
            else
            {
                var res = FarmCowManager.ComputedResults;
                var milkParts = new List<string>(res.Count);
                for (int i = 0; i < res.Count; i++)
                {
                    var r = res[i];
                    if (r != null && r.DataObject != null && r.Amount > 0)
                    {
                        milkParts.Add($"{r.Amount} {_loc.TranslateGameText(r.DataObject.DisplayName)}");
                    }
                }
                string feedLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Feed")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Feed");
                string state = milkParts.Count > 0 ? string.Join(", ", milkParts) : _loc.T("mod.ui.disabled");
                parts.Add(feedLabel);
                parts.Add(state);
                if (milkParts.Count > 0 &&
                    (FarmCowManager.HappinessLevelResult != PlayerData.CowHappinessLevel
                     || FarmCowManager.HappinessValueResult != PlayerData.CowHappinessValue))
                {
                    int projReq = GetHappinessReqForLevel(FarmCowManager.HappinessLevelResult);
                    parts.Add(_loc.T("mod.ui.cow_projected_happiness", FarmCowManager.HappinessLevelResult + 1, FarmCowManager.HappinessValueResult, projReq));
                }
            }

            if (includePos)
            {
                parts.Add(_loc.T("pattern.ratio", _cowRowIndex + 1, totalRows));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== HELPERS ====================

        private void CloseFarmResults(FarmPanelResults? results)
        {
            ScreenDetector.IsFarmResultsClosing = true;
            _farmResultsNav.Clear();
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
                EventSystem.current.SetSelectedGameObject(null);
            }
            if (results != null)
            {
                _audio.RunWithCueFallback(() => results.OnCloseButtonClicked(), ModAudioCue.UiClose);
            }
        }

        private static List<Button> GetFarmResultsButtons(FarmPanelResults? results)
        {
            var list = new List<Button>(1);
            if (results == null) return list;
            var btns = results.GetComponentsInChildren<Button>(includeInactive: false);
            for (int i = 0; i < btns.Length; i++)
            {
                if (btns[i] != null && btns[i].gameObject.activeInHierarchy)
                {
                    list.Add(btns[i]);
                }
            }
            return list;
        }

        private List<PopupButtonItem> BuildFarmResultsButtonItems(List<Button> liveButtons)
        {
            string fallback = _loc.T("installer.btn.close");
            if (liveButtons.Count == 0)
            {
                return new List<PopupButtonItem> { new PopupButtonItem(fallback, isInteractable: true) };
            }

            var items = new List<PopupButtonItem>(liveButtons.Count);
            for (int i = 0; i < liveButtons.Count; i++)
            {
                var btn = liveButtons[i];
                string label = ExtractButtonLabel(btn.gameObject, fallback);
                items.Add(new PopupButtonItem(label, btn.interactable));
            }
            return items;
        }

        private string ExtractButtonLabel(GameObject go, string fallback)
        {
            var tmps = go.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var parts = new List<string>();
            for (int i = 0; i < tmps.Length; i++)
            {
                string cleaned = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(cleaned) && cleaned != "n" && !parts.Contains(cleaned))
                {
                    parts.Add(cleaned);
                }
            }
            if (parts.Count > 0)
            {
                return _loc.TranslateGameText(string.Join(" ", parts));
            }

            var txts = go.GetComponentsInChildren<Text>(includeInactive: false);
            for (int i = 0; i < txts.Length; i++)
            {
                string cleaned = TextSanitizer.Sanitize(txts[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(cleaned))
                {
                    return _loc.TranslateGameText(cleaned);
                }
            }

            return fallback;
        }

        private void SyncFarmResultsEventSystem(List<Button> liveButtons)
        {
            if (EventSystem.current == null) return;
            EventSystem.current.sendNavigationEvents = false;
            if (_farmResultsNav.IsOnButton && _farmResultsNav.FocusedButtonIndex >= 0 && _farmResultsNav.FocusedButtonIndex < liveButtons.Count)
            {
                var target = liveButtons[_farmResultsNav.FocusedButtonIndex]?.gameObject;
                if (target != null && target.activeInHierarchy && EventSystem.current.currentSelectedGameObject != target)
                {
                    EventSystem.current.SetSelectedGameObject(target);
                }
            }
            else if (!_farmResultsNav.IsOnButton && EventSystem.current.currentSelectedGameObject != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private void EmitFarmResultsNavResult(PopupNavResult res)
        {
            if (res.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (res.HitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return;
            }

            if (res.HasSpeech)
            {
                _speech.Enqueue(res.Announcement, NavPriority(), langCode: null, allowDuplicate: res.Repeated);
            }
        }

        public string FormatCosts(ResourceChangeEffect[] costs, bool includeOwned = false, string? loveCharacterName = null)
        {
            if (costs == null || costs.Length == 0) return string.Empty;
            var parts = new List<string>(costs.Length);
            for (int i = 0; i < costs.Length; i++)
            {
                var c = costs[i];
                switch (c.Type)
                {
                    case EResourceChangeType.Money:
                    {
                        string moneyStr = _loc.T("mod.ui.cost_money", c.Amount);
                        if (includeOwned && (!_settings.ConciseSpeech || !EffectsHelper.IsCostPossible(c)))
                        {
                            moneyStr = $"{moneyStr} ({_loc.T("mod.ui.have_amount", PlayerData.Money)})";
                        }
                        parts.Add(moneyStr);
                        break;
                    }
                    case EResourceChangeType.Energy:
                        parts.Add(_loc.T("mod.ui.cost_energy", c.Amount));
                        break;
                    case EResourceChangeType.Time:
                    {
                        string dur = MilkiDeliveryAccessPlugin.Instance != null
                            ? MilkiDeliveryAccessPlugin.Instance.FormatGameDuration(c.Amount)
                            : _loc.FormatDurationMinutes(Mathf.RoundToInt(Mathf.Abs(c.Amount) * 5f));
                        parts.Add(dur);
                        break;
                    }
                    case EResourceChangeType.Item:
                    {
                        var itemObj = Database.Items.GetItemDataObject(c.ItemId);
                        string itemName = itemObj != null ? _loc.TranslateGameText(itemObj.DisplayName) : c.ItemId.ToString();
                        string itemStr = _loc.T("mod.ui.cost_item", c.Amount, itemName);
                        if (includeOwned && PlayerData.Inventory != null && (!_settings.ConciseSpeech || !EffectsHelper.IsCostPossible(c)))
                        {
                            int owned = PlayerData.Inventory.HasInventoryItem(c.ItemId, 1)
                                ? PlayerData.Inventory.GetInventoryItem(c.ItemId).Amount
                                : 0;
                            itemStr = $"{itemStr} ({_loc.T("mod.ui.have_amount", owned)})";
                        }
                        parts.Add(itemStr);
                        break;
                    }
                    case EResourceChangeType.Love:
                    {
                        int absLove = Math.Abs(c.Amount);
                        parts.Add(!string.IsNullOrEmpty(loveCharacterName)
                            ? _loc.T("mod.fx.love_gain", loveCharacterName!, absLove)
                            : _loc.T("mod.ui.love_gain"));
                        break;
                    }
                }
            }
            return string.Join(", ", parts);
        }
    }
}
