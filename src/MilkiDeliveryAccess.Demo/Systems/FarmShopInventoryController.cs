using System.Collections.Generic;
using System.Linq;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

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

        private int _inventoryIndex;
        private int _questIndex;
        private int _upgradeIndex;
        private bool _upgradeCategoryFarm;
        private int _shopIndex;

        // FarmCowUI state
        private int _cowRowIndex; // 0 = Pet Milki, 1..unlockedSlots = Food slots, last = Feed button
        private bool _isSelectingFood;
        private int _activeFoodSlotIndex;
        private int _foodChoiceIndex;

        public bool IsSelectingCowFood => _isSelectingFood;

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
        }

        private SpeechPriority NavPriority() => _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued;

        // ==================== INVENTORY ====================

        public void OnInventoryOpened()
        {
            _inventoryIndex = 0;
            AnnounceInventoryItem(SpeechPriority.Queued);
        }

        public void UpdateInventory(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Inventory == null) return;
            var bag = UIManager.Inventory.Bag;
            var items = PlayerData.Inventory.Items;

            if (input.PageDown)
            {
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

            if (input.KeyH)
            {
                AnnounceInventoryUpgradeStats();
                return;
            }

            if (items.Count == 0)
            {
                if (input.Up || input.Down || input.Left || input.Right || input.Confirm)
                {
                    _speech.Enqueue(_loc.TranslateGameText("Select an item to learn more about it."), SpeechPriority.Interrupt);
                }
                return;
            }

            if (input.Home)
            {
                if (_inventoryIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = 0;
                SyncInventorySelection();
                AnnounceInventoryItem();
                return;
            }
            if (input.End)
            {
                int last = items.Count - 1;
                if (_inventoryIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = last;
                SyncInventorySelection();
                AnnounceInventoryItem();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                int next = NavigationHelper.StepIndex(_inventoryIndex, +1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = next;
                SyncInventorySelection();
                AnnounceInventoryItem();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                int prev = NavigationHelper.StepIndex(_inventoryIndex, -1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = prev;
                SyncInventorySelection();
                AnnounceInventoryItem();
                return;
            }

            var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.InventoryUI_Description, UIManager.Inventory);
            if (input.Confirm && desc != null)
            {
                if (_inventoryIndex >= 0 && _inventoryIndex < items.Count)
                {
                    var item = items[_inventoryIndex];
                    if (item.DataObject.CanUse)
                    {
                        _audio.RunWithCueFallback(() => desc.OnUseButtonClicked(), ModAudioCue.UiActivate);
                        if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                        {
                            _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                        }
                        AnnounceInventoryItem(SpeechPriority.Interrupt);
                    }
                    else
                    {
                        AnnounceInventoryItem(SpeechPriority.Interrupt);
                    }
                }
                return;
            }

            if ((input.KeyDelete || input.KeyX) && desc != null)
            {
                if (_inventoryIndex >= 0 && _inventoryIndex < items.Count && items[_inventoryIndex].DataObject.CanDiscard)
                {
                    _audio.RunWithCueFallback(() => desc.OnDiscardButtonClicked(), ModAudioCue.UiActivate);
                    if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                    {
                        _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                    }
                    AnnounceInventoryItem(SpeechPriority.Interrupt);
                }
            }
        }

        private void SyncInventorySelection()
        {
            var items = PlayerData.Inventory.Items;
            if (_inventoryIndex < 0 || _inventoryIndex >= items.Count) return;
            UIManager.Inventory.SetSelectedItem(items[_inventoryIndex]);
        }

        private void AnnounceInventoryPage(InventoryPanelBag bag, int itemCount)
        {
            if (_settings.EffectiveAnnouncePositions)
            {
                int maxPages = Mathf.Max(1, (itemCount - 1) / Mathf.Max(1, bag.ItemsPerPage) + 1);
                _speech.Enqueue(_loc.T("mod.ui.page", bag.CurrentPage + 1, maxPages), SpeechPriority.Interrupt);
            }
            else
            {
                AnnounceInventoryItem(SpeechPriority.Interrupt);
            }
        }

        private void AnnounceInventoryItem(SpeechPriority? priorityOverride = null)
        {
            var items = PlayerData.Inventory.Items;
            if (items.Count == 0)
            {
                _speech.Enqueue(_loc.TranslateGameText("Select an item to learn more about it."), priorityOverride ?? NavPriority());
                return;
            }

            _inventoryIndex = Mathf.Clamp(_inventoryIndex, 0, items.Count - 1);
            var item = items[_inventoryIndex];
            UIManager.Inventory.SetSelectedItem(item);

            var dobj = item.DataObject;
            var parts = new List<string>(6)
            {
                $"{_loc.TranslateGameText(dobj.DisplayName)}, {_loc.T("pattern.quantity", item.Amount)}"
            };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(dobj.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(dobj.DescriptionEffect));
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(dobj.DescriptionFlavor))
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

        private void AnnounceInventoryUpgradeStats()
        {
            string tires = PlayerData.Upgrades.HasUpgrade(EUpgradeId.BikeTires1) ? _loc.TranslateGameText("Dirt") : _loc.TranslateGameText("Basic");
            int bonus = 1 + PlayerData.Upgrades.GetPickResourcesBonus();
            _speech.Enqueue(
                $"{_loc.T("mod.ui.cost_energy", PlayerData.MaxEnergy)}, {tires}, {_loc.T("pattern.quantity", bonus)}, {_loc.T("mod.ui.cost_money", PlayerData.Money)}",
                SpeechPriority.Interrupt);
        }

        // ==================== QUESTS ====================

        public void OnQuestsOpened()
        {
            _questIndex = 0;
            AnnounceSelectedQuest(SpeechPriority.Queued);
        }

        public void UpdateQuests(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Quests == null) return;

            if (input.KeyQ)
            {
                _audio.RunWithCueFallback(() => UIManager.CloseMainMenus(shouldCloseWoodPanel: true), ModAudioCue.UiClose);
                return;
            }

            if (input.KeyC)
            {
                AnnounceVillagerRelationships();
                return;
            }

            var quests = GetSortedVisibleQuests();
            var book = GameReflection.GetField<QuestsBookPanel>(GameReflection.QuestsUI_BookPanel, UIManager.Quests);
            if ((input.PageDown || input.PageUp) && book != null)
            {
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
                AnnounceSelectedQuest(SpeechPriority.Interrupt);
            }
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
            var q = quests[_questIndex];
            UIManager.Quests.SetSelectedQuest(q.QuestId);

            var parts = new List<string>(6)
            {
                $"{_loc.TranslateGameText(q.DisplayedName)}, {(q.Status == EQuestStatus.Completed ? _loc.T("mod.ui.toggle_on") : _loc.TranslateGameText("Has an ongoing quest"))}"
            };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(q.QuestDescription))
            {
                parts.Add(_loc.TranslateGameText(q.QuestDescription));
            }

            var objectives = q.GetQuestObjectives();
            for (int i = 0; i < objectives.Count; i++)
            {
                string status = objectives[i].IsCompleted ? _loc.T("mod.ui.toggle_on") : _loc.T("mod.ui.toggle_off");
                parts.Add($"{_loc.TranslateGameText(objectives[i].Text)} ({status})");
            }

            if (q.Rewards.ResourceChanges != null && q.Rewards.ResourceChanges.Length > 0)
            {
                string rewardText = FormatCosts(q.Rewards.ResourceChanges);
                if (!string.IsNullOrEmpty(rewardText))
                {
                    parts.Add(_loc.T("mod.quest.reward", rewardText));
                }
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _questIndex + 1, quests.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        private void AnnounceVillagerRelationships()
        {
            var chars = Database.Characters.GetEncounteredCharacterDatas();
            if (chars.Count == 0) return;

            var parts = new List<string>(chars.Count);
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                int pct = Mathf.RoundToInt(c.LoveRatio * 100f);
                string entry = $"{_loc.TranslateGameText(c.DataObject.DisplayName)} {pct}%";
                ELocationId locId = Database.World.GetCharacterLocationId(c.CharacterId);
                if (DeliveriesManager.HasDelivery(locId))
                {
                    entry = $"{entry}, {_loc.TranslateGameText("Has a delivery request")}";
                }
                parts.Add(entry);
            }
            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), SpeechPriority.Interrupt);
        }

        // ==================== UPGRADES ====================

        public void OnUpgradesOpened()
        {
            _upgradeCategoryFarm = false;
            _upgradeIndex = 0;
            AnnounceSelectedUpgrade(SpeechPriority.Queued);
        }

        public void UpdateUpgrades(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Upgrades == null) return;

            var tree = GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades);
            if ((input.TabNext || input.TabPrev) && tree != null)
            {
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
                var desc = GameReflection.GetField<UpgradeDescriptionPanel>(GameReflection.UpgradesUI_Description, UIManager.Upgrades);
                var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[_upgradeIndex]);
                if (upg != null && desc != null && upg.CanPayCosts() && !upg.IsMaxLevel && upg.HasRequiredUpgrade)
                {
                    string boughtName = _loc.TranslateGameText(upg.DisplayName);
                    string costText = (upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
                        ? FormatCosts(upg.CurrentLevelCosts)
                        : string.Empty;
                    _audio.RunWithCueFallback(() => desc.OnUpgradeBuyButtonClicked(), ModAudioCue.UiActivate);
                    string recordMsg = !string.IsNullOrEmpty(costText) ? $"{boughtName} ({costText})" : boughtName;
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Deliveries, recordMsg);
                    AnnounceSelectedUpgrade(SpeechPriority.Interrupt);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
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
                header.Add(_loc.T("pattern.ratio", upg.Level, upg.MaxLevel));
            }
            if (!upg.HasRequiredUpgrade)
            {
                header.Add(_loc.T("mod.ui.disabled"));
            }
            else if (upg.IsMaxLevel)
            {
                header.Add(_loc.T("mod.ui.toggle_on"));
            }

            var parts = new List<string>(4) { string.Join(", ", header) };
            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(upg.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(upg.DescriptionEffect));
            }
            if (!upg.IsMaxLevel && upg.HasRequiredUpgrade && upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
            {
                parts.Add(FormatCosts(upg.CurrentLevelCosts));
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
            _shopIndex = 0;
            AnnounceSelectedShopItem(SpeechPriority.Queued);
        }

        public void UpdateShop(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Shop == null) return;

            var items = GameReflection.GetField<InventoryItemDataObject[]>(GameReflection.ShopUI_ItemsAvailable, UIManager.Shop);
            if (items == null || items.Length == 0) return;

            if (input.Home)
            {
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
                int last = items.Length - 1;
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
                int next = NavigationHelper.StepIndex(_shopIndex, +1, items.Length, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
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
                int prev = NavigationHelper.StepIndex(_shopIndex, -1, items.Length, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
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
                var item = items[_shopIndex];
                var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.ShopUI_DescriptionPanel, UIManager.Shop);
                if (item != null && desc != null && item.Cost <= PlayerData.Money)
                {
                    _audio.RunWithCueFallback(() => desc.OnShopItemBuyButtonClicked(), ModAudioCue.UiActivate);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(
                        BufferCategory.Deliveries,
                        $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}");
                    AnnounceSelectedShopItem(SpeechPriority.Queued);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
            }
        }

        private void AnnounceSelectedShopItem(SpeechPriority? priorityOverride = null)
        {
            var items = GameReflection.GetField<InventoryItemDataObject[]>(GameReflection.ShopUI_ItemsAvailable, UIManager.Shop);
            if (items == null || items.Length == 0) return;

            _shopIndex = Mathf.Clamp(_shopIndex, 0, items.Length - 1);
            var item = items[_shopIndex];
            if (item == null) return;

            UIManager.Shop.SetSelectedItem(item);
            int owned = PlayerData.Inventory.HasInventoryItem(item.ItemId, 1)
                ? PlayerData.Inventory.GetInventoryItem(item.ItemId).Amount
                : 0;

            var parts = new List<string>(5)
            {
                $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}, {_loc.TranslateGameText("Owned")}: {owned}"
            };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(item.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(item.DescriptionEffect));
            }
            if (item.Cost > PlayerData.Money)
            {
                parts.Add(_loc.T("mod.ui.disabled"));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _shopIndex + 1, items.Length));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== FARM COW (MILKI) ====================

        public void OnFarmCowOpened()
        {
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
                if (!ScreenDetector.IsFarmResultsClosing && (input.Confirm || input.Cancel))
                {
                    ScreenDetector.IsFarmResultsClosing = true;
                    var results = GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow);
                    if (results != null)
                    {
                        _audio.RunWithCueFallback(() => results.OnCloseButtonClicked(), ModAudioCue.UiClose);
                    }
                }
                return;
            }

            // Global Pet Milki shortcut (P)
            if (input.KeyP && !_isSelectingFood)
            {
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

            if (_cowRowIndex == 0)
            {
                if (input.Confirm) PetMilki();
                return;
            }

            if (_cowRowIndex >= 1 && _cowRowIndex <= unlockedSlots && slots != null)
            {
                int slotIdx = _cowRowIndex - 1;
                var slot = slots[slotIdx];
                var curItem = FarmCowManager.FoodItems[slotIdx];

                if ((input.Right || input.KeyPlus) && curItem != null)
                {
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
                    OpenFoodSelector(slotIdx, slot);
                }
                return;
            }

            // Feed button row
            if (_cowRowIndex == totalRows - 1 && input.Confirm)
            {
                var feederResults = GameReflection.GetField<FarmFeederResults>(GameReflection.FarmFeeder_Results, feeder);
                if (feederResults != null && FarmCowManager.ComputedResults.Count > 0)
                {
                    _audio.RunWithCueFallback(() => feederResults.OnFeedButtonClicked(), ModAudioCue.UiActivate);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
            }
        }

        private void PetMilki()
        {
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

            int lvl = PlayerData.CowHappinessLevel + 1;
            int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
            string msg = _loc.JoinSentences(
                _loc.T("mod.ui.cow_petted"),
                _loc.T("mod.ui.cow_happiness", lvl, PlayerData.CowHappinessValue, nextReq));
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
        }

        private void OpenFoodSelector(int slotIdx, FarmFoodSlot slot)
        {
            var cowFoods = PlayerData.Inventory.GetCowFoodItems();
            if (cowFoods.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                return;
            }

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
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => panel?.Close(), ModAudioCue.UiClose);
                AnnounceCowRow(SpeechPriority.Interrupt);
                return;
            }

            if (input.Home)
            {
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
                var chosen = cowFoods[_foodChoiceIndex];
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => slot.SelectItem(chosen.ItemId), ModAudioCue.UiActivate);
                AnnounceCowRow(SpeechPriority.Interrupt);
            }
        }

        private void AnnounceFoodChoice(List<InventoryItemData> cowFoods, SpeechPriority? priorityOverride = null)
        {
            _foodChoiceIndex = Mathf.Clamp(_foodChoiceIndex, 0, cowFoods.Count - 1);
            var item = cowFoods[_foodChoiceIndex];
            string name = _loc.TranslateGameText(item.DataObject.DisplayName);
            string desc = _settings.EffectiveAnnounceGameDescriptions ? _loc.TranslateGameText(item.DataObject.DescriptionFood) : string.Empty;
            string pos = _settings.EffectiveAnnouncePositions
                ? _loc.T("pattern.ratio", _foodChoiceIndex + 1, cowFoods.Count)
                : string.Empty;

            string msg = _loc.JoinSentences($"{name}, {_loc.T("pattern.quantity", item.Amount)}", desc, pos);
            _speech.Enqueue(msg, priorityOverride ?? NavPriority());
        }

        private void AnnounceCowRow(SpeechPriority? priorityOverride = null)
        {
            int unlockedSlots = PlayerData.Upgrades.GetFoodSlotsNumber();
            int totalRows = unlockedSlots + 2;
            _cowRowIndex = Mathf.Clamp(_cowRowIndex, 0, totalRows - 1);
            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;

            var parts = new List<string>(4);
            if (_cowRowIndex == 0)
            {
                int lvl = PlayerData.CowHappinessLevel + 1;
                int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
                string milkiLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Milki")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Milki");
                parts.Add(milkiLabel);
                parts.Add(_loc.T("mod.ui.cow_happiness", lvl, PlayerData.CowHappinessValue, nextReq));
            }
            else if (_cowRowIndex <= unlockedSlots)
            {
                int slotIdx = _cowRowIndex - 1;
                var item = FarmCowManager.FoodItems[slotIdx];
                parts.Add(item != null
                    ? _loc.T("mod.ui.cow_feed_slot", slotIdx + 1, _loc.TranslateGameText(item.DataObject.DisplayName), item.Amount)
                    : _loc.T("mod.ui.cow_feed_empty", slotIdx + 1));
            }
            else
            {
                int totalMilk = 0;
                var res = FarmCowManager.ComputedResults;
                for (int i = 0; i < res.Count; i++) totalMilk += res[i].Amount;
                string feedLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Feed")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Feed");
                string state = totalMilk > 0 ? $"{totalMilk} {_loc.TranslateGameText("Fresh Milk")}" : _loc.T("mod.ui.disabled");
                parts.Add(feedLabel);
                parts.Add(state);
            }

            if (includePos)
            {
                parts.Add(_loc.T("pattern.ratio", _cowRowIndex + 1, totalRows));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== HELPERS ====================

        public string FormatCosts(ResourceChangeEffect[] costs)
        {
            if (costs == null || costs.Length == 0) return string.Empty;
            var parts = new List<string>(costs.Length);
            for (int i = 0; i < costs.Length; i++)
            {
                var c = costs[i];
                switch (c.Type)
                {
                    case EResourceChangeType.Money:
                        parts.Add(_loc.T("mod.ui.cost_money", c.Amount));
                        break;
                    case EResourceChangeType.Energy:
                        parts.Add(_loc.T("mod.ui.cost_energy", c.Amount));
                        break;
                    case EResourceChangeType.Time:
                        parts.Add(_loc.T("mod.ui.cost_time", TextFormattingHelper.GetDisplayedTime(c.Amount)));
                        break;
                    case EResourceChangeType.Item:
                    {
                        var itemObj = Database.Items.GetItemDataObject(c.ItemId);
                        string itemName = itemObj != null ? _loc.TranslateGameText(itemObj.DisplayName) : c.ItemId.ToString();
                        parts.Add(_loc.T("mod.ui.cost_item", c.Amount, itemName));
                        break;
                    }
                }
            }
            return string.Join(", ", parts);
        }
    }
}
