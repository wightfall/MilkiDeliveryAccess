using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Guarantees rock-solid keyboard and gamepad focus across all standard UI screens:
    /// MainMenu (working around empty Panel - Main._selectables + Steam Wishlist button),
    /// Settings (incl. SettingBars, TMP_Dropdown without double-apply, Toggles),
    /// Credits (including icon-only Back &amp; developer profile links),
    /// SaveResetModal (scoped to Panel child with Animator-deferred focus),
    /// DemoLetters (deduplicated single announcement, stale selection cleared on close),
    /// InGamePauseSettings (scoped to Canvas/Panel/Buttons excluding _inGameSettings),
    /// InteractionPopup, DeliveryReceipt, and NightSummary.
    /// </summary>
    internal sealed class FocusManager
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly Dictionary<int, string> _labelOverrides = new Dictionary<int, string>();
        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private readonly LineReaderModel _dialogueLines = new LineReaderModel();
        private Func<List<string>>? _buildDialogueLines;
        private readonly PopupLineAndButtonNavigator _letterNav = new PopupLineAndButtonNavigator();
        private readonly PopupLineAndButtonNavigator _interactionNav = new PopupLineAndButtonNavigator();
        private readonly PopupLineAndButtonNavigator _deliveryNav = new PopupLineAndButtonNavigator();
        private readonly PopupLineAndButtonNavigator _nightNav = new PopupLineAndButtonNavigator();

        private GameObject? _lastSelected;
        private GameObject? _lastValidSelectable;
        private string? _lastDropdownOption;
        private GameObject? _lastAnnouncedLetterPanel;
        private bool _interactionConfigured;
        private bool _deliveryConfigured;
        private bool _nightConfigured;
        private bool _nightPassedOut;
        private bool _saveResetPendingFocus;
        private bool _dialogueLineNavStarted;
        private int _creditsIndex;
        private int _settingsIndex;
        private ScreenId _lastScreen;

        public bool SuppressNextFocusAnnouncement { get; set; }
        public bool SuppressNextPauseHeader { get; set; }

        public FocusManager(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            SyncSettings();
        }

        public void SyncSettings()
        {
            SyncLineReader(_dialogueLines);
            SyncPopupNavigator(_letterNav);
            SyncPopupNavigator(_interactionNav);
            SyncPopupNavigator(_deliveryNav);
            SyncPopupNavigator(_nightNav);
        }

        public void ClearDemoLetterState()
        {
            _lastAnnouncedLetterPanel = null;
            _letterNav.Clear();
        }

        public void SetDialogueLines(Func<List<string>> buildLines)
        {
            _buildDialogueLines = buildLines;
            SyncLineReader(_dialogueLines);
            _dialogueLines.SetLines(buildLines(), _loc.CurrentLanguage);
            _dialogueLineNavStarted = false;
        }

        private void SyncLineReader(LineReaderModel reader)
        {
            reader.WrapNavigation = _settings.WrapMenus;
            reader.AnnouncePositions = _settings.EffectiveAnnouncePositions;
        }

        private void SyncPopupNavigator(PopupLineAndButtonNavigator nav)
        {
            nav.SyncSettings(
                arrowKeyLineReading: _settings.ArrowKeyLineReading,
                wrapNavigation: _settings.WrapMenus,
                announceRoles: _settings.EffectiveAnnounceRoles,
                announcePositions: _settings.EffectiveAnnouncePositions);
        }

        private bool TryHandleLineReading(ModInput input, LineReaderModel reader)
        {
            if (!_settings.ArrowKeyLineReading || !reader.HasLines)
            {
                return false;
            }

            if (!input.Down && !input.Up && !input.Home && !input.End)
            {
                return false;
            }

            SyncLineReader(reader);
            LineReadResult res;
            if (reader == _dialogueLines && !_dialogueLineNavStarted && reader.Count > 1)
            {
                _dialogueLineNavStarted = true;
                if (input.Down || input.Home)
                {
                    res = reader.Current(_loc);
                }
                else if (input.Up)
                {
                    res = reader.MovePrevious(_loc);
                }
                else
                {
                    res = reader.Last(_loc);
                }
            }
            else if (input.Down)
            {
                res = reader.MoveNext(_loc);
            }
            else if (input.Up)
            {
                res = reader.MovePrevious(_loc);
            }
            else if (input.Home)
            {
                res = reader.First(_loc);
            }
            else
            {
                res = reader.Last(_loc);
            }

            if (res.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (res.HitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return true;
            }

            if (res.HasSpeech)
            {
                _speech.Enqueue(res.Announcement, NavPriority(), langCode: null, allowDuplicate: res.Repeated);
                MilkiDeliveryAccessPlugin.LogDebug($"LineReader ({res.Index + 1}/{res.Count}, repeat={res.Repeated}): {res.Announcement}");
            }
            return true;
        }

        public void ResetFirstLetter()
        {
            _firstLetter.Reset();
        }

        public void OnLanguageChanged()
        {
            // Force active popup line-readers to rebuild lines in the newly selected language
            // so pressing Up/Down after switching language via F4 never mixes old/new languages.
            _interactionConfigured = false;
            _deliveryConfigured = false;
            _nightConfigured = false;

            if (_dialogueLines.HasLines && _buildDialogueLines != null)
            {
                SyncLineReader(_dialogueLines);
                _dialogueLines.SetLines(_buildDialogueLines(), _loc.CurrentLanguage, keepPosition: true);
            }

            // Letters are set up once per panel. The buttons follow the language by themselves; the text does not.
            if (_letterNav.HasContent && _lastAnnouncedLetterPanel != null && _lastAnnouncedLetterPanel.activeInHierarchy)
            {
                CollectLetterText(_lastAnnouncedLetterPanel, out var lines, out _);
                ConfigureLetterNav(lines, GetDemoLetterButtons(_lastAnnouncedLetterPanel), keepFocus: true);
            }
        }

        public void OnSceneReset()
        {
            _lastSelected = null;
            _lastValidSelectable = null;
            _lastDropdownOption = null;
            _lastAnnouncedLetterPanel = null;
            _interactionConfigured = false;
            _deliveryConfigured = false;
            _nightConfigured = false;
            _saveResetPendingFocus = false;
            _dialogueLineNavStarted = false;
            SuppressNextFocusAnnouncement = false;
            SuppressNextPauseHeader = false;
            _labelOverrides.Clear();
            _firstLetter.Reset();
            _dialogueLines.Clear();
            _letterNav.Clear();
            _interactionNav.Clear();
            _deliveryNav.Clear();
            _nightNav.Clear();
        }

        public void OnScreenChanged(ScreenId screen)
        {
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
            }

            // Always clear stale suppression so announcements never leak across screens
            SuppressNextFocusAnnouncement = false;
            _lastSelected = null;
            _lastValidSelectable = null;
            _creditsIndex = 0;
            // Closing Save Reset returns to the row it was opened from.
            if (screen != ScreenId.SaveResetModal && _lastScreen != ScreenId.SaveResetModal)
            {
                _settingsIndex = 0;
            }
            _lastScreen = screen;
            _saveResetPendingFocus = false;
            _dialogueLineNavStarted = false;
            _firstLetter.Reset();

            if (screen != ScreenId.DemoLetters)
            {
                _lastAnnouncedLetterPanel = null;
                _letterNav.Clear();
            }
            if (screen != ScreenId.InteractionPopup)
            {
                _interactionConfigured = false;
                _interactionNav.Clear();
            }
            if (screen != ScreenId.DeliveryReceipt)
            {
                _deliveryConfigured = false;
                _deliveryNav.Clear();
            }
            if (screen != ScreenId.NightSummary)
            {
                _nightConfigured = false;
                _nightPassedOut = false;
                _nightNav.Clear();
            }

            switch (screen)
            {
                case ScreenId.MainMenu:
                    EnsureMainMenuFocus(announce: true, announceQueued: true);
                    break;
                case ScreenId.Settings:
                    EnsureSettingsFocus();
                    break;
                case ScreenId.Credits:
                    AnnounceCreditsScreen();
                    break;
                case ScreenId.SaveResetModal:
                    EnsureSaveResetFocus();
                    break;
                case ScreenId.DemoLetters:
                    AnnounceAndFocusDemoLetter(useQueuedPriority: true);
                    break;
                case ScreenId.InGamePauseSettings:
                    EnsureInGamePauseFocus();
                    break;
                case ScreenId.InteractionPopup:
                    EnsureInteractionFocus();
                    break;
                case ScreenId.DeliveryReceipt:
                    EnsureDeliveryFocus();
                    break;
                case ScreenId.NightSummary:
                    EnsureNightPanelFocus();
                    break;
            }
        }

        public void Update(ModInput input, ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.MainMenu:
                    HandleStandardSelectableScreen(input, GetMainMenuSelectables(), allowCancel: false, onCancel: null);
                    break;
                case ScreenId.Settings:
                    HandleSettingsScreen(input);
                    break;
                case ScreenId.Credits:
                    HandleCreditsScreen(input);
                    break;
                case ScreenId.SaveResetModal:
                    HandleSaveResetScreen(input);
                    break;
                case ScreenId.DemoLetters:
                    HandleDemoLettersScreen(input);
                    break;
                case ScreenId.InGamePauseSettings:
                    HandleInGamePauseScreen(input);
                    break;
                case ScreenId.InteractionPopup:
                    HandleInteractionScreen(input);
                    break;
                case ScreenId.DeliveryReceipt:
                    HandleDeliveryScreen(input);
                    break;
                case ScreenId.NightSummary:
                    HandleNightSummaryScreen(input);
                    break;
                case ScreenId.Dialogue:
                    // Advance (Enter/Space/Gamepad South) is handled natively by InputsManager.OnUISubmit -> UIManager.OnSubmit()
                    // (do NOT duplicate ProgressDialogueWithInput here or gamepad skips lines).
                    // Up/Down/Home/End read dialogue line by line, or cleanly repeat a single-line dialogue!
                    // The game's own Submit action does not include Numpad Enter, so that one key is passed on here.
                    if (input.NumpadEnter && Singleton<UIManager>.HasInstance && UIManager.Dialogue != null)
                    {
                        UIManager.Dialogue.ProgressDialogueWithInput();
                        break;
                    }
                    TryHandleLineReading(input, _dialogueLines);
                    break;
            }

            // Track EventSystem selection changes on standard EventSystem-driven screens
            if (IsEventSystemDrivenScreen(screen))
            {
                PollEventSystemFocus(screen);
            }
        }

        private static bool IsEventSystemDrivenScreen(ScreenId screen)
        {
            return screen == ScreenId.MainMenu
                || screen == ScreenId.SaveResetModal
                || screen == ScreenId.InGamePauseSettings;
        }

        public void HealCurrentScreenFocus(ScreenId screen)
        {
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
            }

            if (TrySyncPopupNavigatorFocus(screen, out _, out _))
            {
                SuppressNextFocusAnnouncement = false;
                return;
            }

            var valid = GetValidSelectablesForScreen(screen);
            if (valid.Count == 0 || EventSystem.current == null)
            {
                return;
            }

            bool allowDisabled = screen == ScreenId.InteractionPopup;
            var cur = EventSystem.current.currentSelectedGameObject;
            if (IsObjectInValidSelectables(cur, valid, allowDisabled))
            {
                _lastSelected = cur;
                _lastValidSelectable = cur;
                SyncGameDefaultSelected(cur);
                SuppressNextFocusAnnouncement = false;
                return;
            }

            GameObject fallback = PickDefaultSelectable(screen, valid);
            SetSelectionSilent(fallback);
        }

        public void RestoreAfterOverlayClose(GameObject? savedSelection, ScreenId screen, bool announce)
        {
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
            }

            SyncSettings();

            // The language may have changed in the mod menu that just closed.
            switch (screen)
            {
                case ScreenId.InteractionPopup:
                    EnsureInteractionFocus();
                    break;
                case ScreenId.DeliveryReceipt:
                    EnsureDeliveryFocus();
                    break;
                case ScreenId.NightSummary:
                    EnsureNightPanelFocus();
                    break;
            }

            if (TrySyncPopupNavigatorFocus(screen, out var popupNav, out _))
            {
                if (announce && popupNav != null)
                {
                    string msg = popupNav.FormatCurrentAnnouncement(_loc);
                    if (!string.IsNullOrEmpty(msg))
                    {
                        _speech.Enqueue(msg, SpeechPriority.Queued);
                    }
                }
                return;
            }

            if (screen == ScreenId.Settings)
            {
                if (announce)
                {
                    var panel = GetActiveSettingsPanel();
                    if (panel != null)
                    {
                        var rows = GetSettingsRows(panel);
                        if (rows.Count > 0)
                        {
                            _settingsIndex = Mathf.Clamp(_settingsIndex, 0, rows.Count - 1);
                            AnnounceSettingsRow(panel, rows, SpeechPriority.Queued);
                        }
                    }
                }
                return;
            }

            if (screen == ScreenId.Credits)
            {
                if (announce)
                {
                    var credits = GetActiveCreditsPanel();
                    if (credits != null)
                    {
                        var entries = GetCreditsEntries(credits);
                        if (entries.Count > 0)
                        {
                            _creditsIndex = Mathf.Clamp(_creditsIndex, 0, entries.Count - 1);
                            AnnounceCreditEntry(entries, SpeechPriority.Queued);
                        }
                    }
                }
                return;
            }

            var valid = GetValidSelectablesForScreen(screen);
            if (valid.Count == 0 || EventSystem.current == null)
            {
                return;
            }

            bool allowDisabled = screen == ScreenId.InteractionPopup;
            GameObject target;
            if (IsObjectInValidSelectables(savedSelection, valid, allowDisabled))
            {
                target = savedSelection!;
            }
            else if (IsObjectInValidSelectables(EventSystem.current.currentSelectedGameObject, valid, allowDisabled))
            {
                target = EventSystem.current.currentSelectedGameObject;
            }
            else if (IsObjectInValidSelectables(_lastValidSelectable, valid, allowDisabled))
            {
                target = _lastValidSelectable!;
            }
            else
            {
                target = PickDefaultSelectable(screen, valid);
            }

            SetSelectionSilent(target);

            if (announce)
            {
                int idx = valid.FindIndex(s => s != null && s.gameObject == target);
                AnnounceGameObject(target, idx, valid.Count, SpeechPriority.Queued);
            }
        }

        private List<Selectable> GetValidSelectablesForScreen(ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.MainMenu:
                    return GetMainMenuSelectables();
                case ScreenId.SaveResetModal:
                {
                    var sr = GetActiveSaveReset();
                    return sr != null ? ToSelectables(GetSaveResetModalButtons(sr)) : new List<Selectable>();
                }
                case ScreenId.InGamePauseSettings:
                    return ToSelectables(GetInGamePauseButtons());
                case ScreenId.DemoLetters:
                {
                    var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
                    if (mgr == null || !TEMP_LettersManager.IsActive) return new List<Selectable>();
                    var panel = GetActiveLetterSubpanel(mgr);
                    return panel != null ? ToSelectables(GetDemoLetterButtons(panel)) : new List<Selectable>();
                }
                case ScreenId.InteractionPopup:
                    return GetInteractionSelectables();
                case ScreenId.DeliveryReceipt:
                    return (Singleton<UIManager>.HasInstance && UIManager.Delivery != null)
                        ? ToSelectables(GetActiveButtons(UIManager.Delivery.gameObject))
                        : new List<Selectable>();
                case ScreenId.NightSummary:
                {
                    var dn = GameReflection.GetSingleton<DayNightManager>();
                    if (dn == null) return new List<Selectable>();
                    var panel = GameReflection.GetField<NightPanel>(GameReflection.DayNight_Panel, dn);
                    if (panel == null) return new List<Selectable>();
                    var farmBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepFarmBtn, panel);
                    var tentBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepTentBtn, panel);
                    GameObject? active = (farmBtn != null && farmBtn.activeSelf) ? farmBtn : tentBtn;
                    if (active == null) return new List<Selectable>();
                    var b = active.GetComponentInChildren<Button>();
                    return b != null && b.gameObject.activeInHierarchy
                        ? new List<Selectable> { b }
                        : new List<Selectable>();
                }
                default:
                    return new List<Selectable>();
            }
        }

        private List<Selectable> GetInteractionSelectables()
        {
            var list = new List<Selectable>(2);
            var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
            var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);
            if (choiceBtn != null && choiceBtn.gameObject.activeInHierarchy) list.Add(choiceBtn);
            if (cancelBtn != null && cancelBtn.gameObject.activeInHierarchy) list.Add(cancelBtn);
            return list;
        }

        private static bool IsObjectInValidSelectables(GameObject? go, List<Selectable> valid, bool allowDisabled = false)
        {
            if (go == null || !go.activeInHierarchy)
            {
                return false;
            }

            for (int i = 0; i < valid.Count; i++)
            {
                var s = valid[i];
                if (s != null && s.gameObject == go && s.gameObject.activeInHierarchy && (allowDisabled || s.interactable))
                {
                    return true;
                }
            }
            return false;
        }

        private GameObject PickDefaultSelectable(ScreenId screen, List<Selectable> valid)
        {
            if (screen == ScreenId.SaveResetModal)
            {
                for (int i = 0; i < valid.Count; i++)
                {
                    if (valid[i] != null && ExtractControlLabel(valid[i].gameObject).IndexOf("No", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return valid[i].gameObject;
                    }
                }
            }
            else if (screen == ScreenId.InteractionPopup)
            {
                var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
                var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);
                if (choiceBtn != null && choiceBtn.gameObject.activeInHierarchy && choiceBtn.interactable)
                {
                    return choiceBtn.gameObject;
                }
                if (cancelBtn != null && cancelBtn.gameObject.activeInHierarchy)
                {
                    return cancelBtn.gameObject;
                }
            }

            if (IsObjectInValidSelectables(_lastValidSelectable, valid, allowDisabled: screen == ScreenId.InteractionPopup))
            {
                return _lastValidSelectable!;
            }

            return valid[0].gameObject;
        }

        private void PollEventSystemFocus(ScreenId screen)
        {
            if (EventSystem.current == null) return;
            var current = EventSystem.current.currentSelectedGameObject;
            if (current == _lastSelected)
            {
                // Watch dropdown value changes while open
                if (current != null)
                {
                    var dd = current.GetComponent<TMP_Dropdown>();
                    if (dd != null && dd.captionText != null)
                    {
                        string opt = dd.captionText.text ?? string.Empty;
                        if (opt != _lastDropdownOption)
                        {
                            _lastDropdownOption = opt;
                            string translatedOpt = _loc.TranslateGameText(opt);
                            string ddText = _settings.EffectiveAnnounceRoles
                                ? _loc.T("mod.ui.dropdown", translatedOpt)
                                : translatedOpt;
                            _speech.Enqueue(ddText, NavPriority());
                        }
                    }
                }
                return;
            }

            _lastSelected = current;
            if (SuppressNextFocusAnnouncement)
            {
                SuppressNextFocusAnnouncement = false;
                return;
            }

            if (current != null && current.activeInHierarchy)
            {
                var valid = GetValidSelectablesForScreen(screen);
                int idx = valid.FindIndex(s => s != null && s.gameObject == current);
                AnnounceGameObject(current, idx, valid.Count);
            }
        }

        public void AnnounceGameObject(GameObject go, int index = -1, int total = -1, SpeechPriority? priorityOverride = null)
        {
            if (go == null) return;

            string label = ExtractControlLabel(go);
            string translatedLabel = !string.IsNullOrEmpty(label)
                ? _loc.TranslateGameText(label)
                : go.name;

            var headerParts = new List<string>(4) { translatedLabel };

            var toggle = go.GetComponent<Toggle>();
            var dropdown = go.GetComponent<TMP_Dropdown>();
            var button = go.GetComponent<Button>();
            var selectable = go.GetComponent<Selectable>();

            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;

            if (toggle != null)
            {
                if (includeRoles)
                {
                    headerParts.Add(_loc.T("mod.ui.toggle_role"));
                }
                headerParts.Add(_loc.T(toggle.isOn ? "mod.ui.toggle_on" : "mod.ui.toggle_off"));
            }
            else if (dropdown != null)
            {
                string val = dropdown.captionText != null ? dropdown.captionText.text : string.Empty;
                _lastDropdownOption = val;
                string translatedVal = _loc.TranslateGameText(val);
                headerParts.Add(includeRoles
                    ? _loc.T("mod.ui.dropdown", translatedVal)
                    : translatedVal);
            }
            else if (button != null && includeRoles)
            {
                headerParts.Add(_loc.T("mod.ui.button"));
            }

            if (selectable != null && !selectable.interactable)
            {
                headerParts.Add(_loc.T("mod.ui.disabled"));
            }

            if (includePos && index >= 0 && total > 0)
            {
                headerParts.Add(_loc.T("pattern.ratio", index + 1, total));
            }

            string primary = string.Join(", ", headerParts);
            string tooltipSegment = string.Empty;
            if (_settings.AutoReadTooltips && !_settings.ConciseSpeech)
            {
                string tooltip = GameReflection.GetTooltipText(go);
                if (!string.IsNullOrEmpty(tooltip) && !string.Equals(tooltip, label, StringComparison.OrdinalIgnoreCase))
                {
                    tooltipSegment = _loc.T("mod.ui.tooltip", _loc.TranslateGameText(tooltip));
                }
            }

            string finalText = _loc.JoinSentences(primary, tooltipSegment);
            SpeechPriority priority = priorityOverride ?? NavPriority();
            if (_speech.Enqueue(finalText, priority))
            {
                MilkiDeliveryAccessPlugin.LogDebug($"Focus -> '{go.name}': {finalText}");
            }
        }

        private string ExtractControlLabel(GameObject go)
        {
            if (_labelOverrides.TryGetValue(go.GetInstanceID(), out string? forced) && !string.IsNullOrEmpty(forced))
            {
                return forced;
            }

            // Format InteractionUI's main choice button cleanly with localized cost units (instead of raw icon-less numbers like "Costs 1 (3) 2")
            if (Singleton<UIManager>.HasInstance && UIManager.Interaction != null && UIManager.Interaction.State == EMenuState.Opened)
            {
                var mainBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
                if (mainBtn != null && mainBtn.gameObject == go)
                {
                    var current = GameReflection.GetField<InteractionData>(GameReflection.InteractionUI_CurrentInteraction, UIManager.Interaction);
                    var plugin = MilkiDeliveryAccessPlugin.Instance;
                    if (current != null && plugin != null)
                    {
                        string content = _loc.TranslateGameText(current.Info.MainChoice.ContentText);
                        string costs = plugin.FormatCosts(current.Info.MainChoice.CostEffects, includeOwned: true);
                        if (!string.IsNullOrEmpty(content) && !string.IsNullOrEmpty(costs))
                        {
                            return $"{content} ({costs})";
                        }
                        if (!string.IsNullOrEmpty(content))
                        {
                            return content;
                        }
                        if (!string.IsNullOrEmpty(costs))
                        {
                            return costs;
                        }
                    }
                }
            }

            // Check direct or child TMP_Text
            var tmps = go.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var parts = new List<string>();
            for (int i = 0; i < tmps.Length; i++)
            {
                string cleaned = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(cleaned) && !parts.Contains(cleaned))
                {
                    parts.Add(cleaned);
                }
            }
            if (parts.Count > 0)
            {
                return string.Join(" ", parts);
            }

            // Fallback to legacy Text
            var txts = go.GetComponentsInChildren<Text>(includeInactive: false);
            for (int i = 0; i < txts.Length; i++)
            {
                string cleaned = TextSanitizer.Sanitize(txts[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(cleaned))
                {
                    return cleaned;
                }
            }

            // Fallback to parent sibling label only if parent is a small control wrapper (not a Canvas!)
            if (go.transform.parent != null && go.transform.parent.GetComponent<Canvas>() == null)
            {
                var siblingTmp = go.transform.parent.GetComponentInChildren<TMP_Text>(includeInactive: false);
                if (siblingTmp != null)
                {
                    string cleaned = TextSanitizer.Sanitize(siblingTmp.text, collapseNewlines: true);
                    if (!string.IsNullOrEmpty(cleaned))
                    {
                        return cleaned;
                    }
                }
            }

            return go.name;
        }

        // ---- Main Menu ----

        public void EnsureMainMenuFocus(bool announce = true, bool announceQueued = false)
        {
            var list = GetMainMenuSelectables();
            if (list.Count == 0)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning("FocusManager.EnsureMainMenuFocus: GetMainMenuSelectables() returned 0 buttons.");
                return;
            }

            if (EventSystem.current != null)
            {
                // Clear any stale inactive selection left over from TEMP_LettersManager
                EventSystem.current.SetSelectedGameObject(null);
                SetSelectionSilent(list[0].gameObject);
                if (announce)
                {
                    AnnounceGameObject(
                        list[0].gameObject,
                        index: 0,
                        total: list.Count,
                        priorityOverride: announceQueued ? SpeechPriority.Queued : (SpeechPriority?)null);
                }
            }
        }

        private List<Selectable> GetMainMenuSelectables()
        {
            var result = new List<Selectable>();
            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu == null) return result;

            var panelMain = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelMain, mainMenu);
            var panelSettings = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu);
            var panelCredits = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelCredit, mainMenu);

            // NOTE: In Milki Delivery Demo level0, Panel - Main._selectables is an empty array (Length == 0)!
            // Scan strictly inside Panel - Main (never off-screen Panel - Settings / Panel - Credits which stay active=True).
            if (panelMain != null)
            {
                var arr = GameReflection.GetField<Selectable[]>(GameReflection.MenuPanel_Selectables, panelMain);
                if (arr != null && arr.Length > 0)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] != null && arr[i].gameObject.activeInHierarchy && arr[i].interactable && !result.Contains(arr[i]))
                        {
                            result.Add(arr[i]);
                        }
                    }
                }

                // Primary reliable discovery for Panel - Main buttons (Play, Settings, Credits, Quit)
                var panelButtons = panelMain.GetComponentsInChildren<Button>(includeInactive: false);
                for (int i = 0; i < panelButtons.Length; i++)
                {
                    var b = panelButtons[i];
                    if (b != null && b.gameObject.activeInHierarchy && b.interactable && !result.Contains(b))
                    {
                        result.Add(b);
                    }
                }
            }

            // Explicitly locate the Steam Wishlist button (GO directly under Canvas with OnSteamButtonClicked listener)
            var allButtons = mainMenu.GetComponentsInChildren<Button>(includeInactive: false);
            for (int i = 0; i < allButtons.Length; i++)
            {
                var b = allButtons[i];
                if (b == null || !b.gameObject.activeInHierarchy || !b.interactable || result.Contains(b))
                {
                    continue;
                }

                // Never include off-screen Settings or Credits buttons
                if ((panelSettings != null && b.transform.IsChildOf(panelSettings.transform)) ||
                    (panelCredits != null && b.transform.IsChildOf(panelCredits.transform)))
                {
                    continue;
                }

                if (HasPersistentMethod(b, "OnSteamButtonClicked"))
                {
                    _labelOverrides[b.gameObject.GetInstanceID()] = "Wishlist";
                    result.Add(b);
                }
            }

            return result;
        }

        // ---- Settings Panel (Main Menu & In-Game) ----

        private MenuPanelSettings? GetActiveSettingsPanel()
        {
            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu != null)
            {
                var s = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu) as MenuPanelSettings;
                if (s != null && s.IsOpened) return s;
            }
            if (Singleton<UIManager>.HasInstance && UIManager.Settings != null && UIManager.Settings.State == EMenuState.Opened)
            {
                var s = GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings) as MenuPanelSettings;
                if (s != null && s.IsOpened) return s;
            }
            return null;
        }

        private enum SettingsRowKind { Resolution, Fullscreen, MusicVolume, SoundsVolume, AutoClickAnimals, BigCursor, ResetSave, Back }

        private List<SettingsRowKind> GetSettingsRows(MenuPanelSettings panel)
        {
            var rows = new List<SettingsRowKind>
            {
                SettingsRowKind.Resolution,
                SettingsRowKind.Fullscreen,
                SettingsRowKind.MusicVolume,
                SettingsRowKind.SoundsVolume,
                SettingsRowKind.AutoClickAnimals,
                SettingsRowKind.BigCursor
            };
            var saveReset = panel.GetComponentInChildren<SaveReset>(includeInactive: false);
            if (saveReset != null && SceneTransitionManager.CurrentScene == SceneTransitionManager.SCENE_MENU_MAIN)
            {
                rows.Add(SettingsRowKind.ResetSave);
            }
            rows.Add(SettingsRowKind.Back);
            return rows;
        }

        private void EnsureSettingsFocus()
        {
            var panel = GetActiveSettingsPanel();
            if (panel == null) return;
            var rows = GetSettingsRows(panel);
            _settingsIndex = Mathf.Clamp(_settingsIndex, 0, Mathf.Max(0, rows.Count - 1));
            AnnounceSettingsRow(panel, rows, priorityOverride: SpeechPriority.Queued);
        }

        private void HandleSettingsScreen(ModInput input)
        {
            var panel = GetActiveSettingsPanel();
            if (panel == null) return;

            var rows = GetSettingsRows(panel);
            if (rows.Count == 0) return;

            if (input.Cancel)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => panel.OnButtonBackToMainClicked(), ModAudioCue.UiClose);
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_settingsIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _settingsIndex = 0;
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                int last = rows.Count - 1;
                if (_settingsIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _settingsIndex = last;
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.Down || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_settingsIndex, +1, rows.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _settingsIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _settingsIndex = next;
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.Up || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_settingsIndex, -1, rows.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _settingsIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _settingsIndex = prev;
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.Left || input.Right || input.KeyPlus || input.KeyMinus || input.Confirm)
            {
                _firstLetter.Reset();
            }

            _settingsIndex = Mathf.Clamp(_settingsIndex, 0, rows.Count - 1);
            SettingsRowKind row = rows[_settingsIndex];
            switch (row)
            {
                case SettingsRowKind.Resolution:
                {
                    var dd = GameReflection.GetField<TMP_Dropdown>(GameReflection.SettingsPanel_ResolutionDropdown, panel);
                    if (dd != null && dd.options.Count > 0)
                    {
                        if (input.Right || input.KeyPlus)
                        {
                            int next = NavigationHelper.StepIndex(dd.value, +1, dd.options.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                            if (hitBoundary && next == dd.value)
                            {
                                _audio.PlayModCue(ModAudioCue.UiBoundary);
                                return;
                            }
                            if (next != dd.value)
                            {
                                Action apply = () =>
                                {
                                    dd.SetValueWithoutNotify(next);
                                    dd.RefreshShownValue();
                                    panel.OnResolutionDropdownValueSelected(next);
                                };
                                if (wrapped)
                                {
                                    _audio.PlayModCue(ModAudioCue.UiWrap);
                                    apply();
                                }
                                else
                                {
                                    _audio.RunWithCueFallback(apply, ModAudioCue.UiActivate);
                                }
                            }
                            AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                        }
                        else if (input.Left || input.KeyMinus)
                        {
                            int prev = NavigationHelper.StepIndex(dd.value, -1, dd.options.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                            if (hitBoundary && prev == dd.value)
                            {
                                _audio.PlayModCue(ModAudioCue.UiBoundary);
                                return;
                            }
                            if (prev != dd.value)
                            {
                                Action apply = () =>
                                {
                                    dd.SetValueWithoutNotify(prev);
                                    dd.RefreshShownValue();
                                    panel.OnResolutionDropdownValueSelected(prev);
                                };
                                if (wrapped)
                                {
                                    _audio.PlayModCue(ModAudioCue.UiWrap);
                                    apply();
                                }
                                else
                                {
                                    _audio.RunWithCueFallback(apply, ModAudioCue.UiActivate);
                                }
                            }
                            AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                        }
                        else if (input.Confirm)
                        {
                            AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                        }
                    }
                    break;
                }
                case SettingsRowKind.Fullscreen:
                {
                    if (input.Confirm || input.Left || input.Right)
                    {
                        bool next = !PlayerPrefsController.IsFullScreen;
                        _audio.RunWithCueFallback(() => panel.OnFullscreenToggle(next), ModAudioCue.UiActivate);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.MusicVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        int before = PlayerPrefsController.MusicVolume;
                        int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                        panel.OnMusicDownClicked();
                        if (PlayerPrefsController.MusicVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx) _audio.PlayModCue(ModAudioCue.UiActivate);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        int before = PlayerPrefsController.MusicVolume;
                        int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                        panel.OnMusicUpClicked();
                        if (PlayerPrefsController.MusicVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx) _audio.PlayModCue(ModAudioCue.UiActivate);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.SoundsVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        int before = PlayerPrefsController.SoundsVolume;
                        int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                        panel.OnSoundsDownClicked();
                        if (PlayerPrefsController.SoundsVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx) _audio.PlayModCue(ModAudioCue.UiActivate);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        int before = PlayerPrefsController.SoundsVolume;
                        int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                        panel.OnSoundsUpClicked();
                        if (PlayerPrefsController.SoundsVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx) _audio.PlayModCue(ModAudioCue.UiActivate);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.AutoClickAnimals:
                {
                    if (input.Confirm || input.Left || input.Right)
                    {
                        bool next = !SettingsData.IsAutoClickAnimals;
                        _audio.RunWithCueFallback(() => panel.OnToggleAutoClickAnimals(next), ModAudioCue.UiActivate);
                        var tgl = GameReflection.GetField<Toggle>(GameReflection.SettingsPanel_ToggleAutoClick, panel);
                        tgl?.SetIsOnWithoutNotify(next);
                        MilkiDeliveryAccessPlugin.Instance?.RememberAutoClickChoice(next);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.BigCursor:
                {
                    if (input.Confirm || input.Left || input.Right)
                    {
                        bool next = !SettingsData.IsBigCursor;
                        _audio.RunWithCueFallback(() => panel.OnToggleBigCursor(next), ModAudioCue.UiActivate);
                        var tgl = GameReflection.GetField<Toggle>(GameReflection.SettingsPanel_ToggleBigCursor, panel);
                        tgl?.SetIsOnWithoutNotify(next);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.ResetSave:
                {
                    if (input.Confirm)
                    {
                        var saveReset = panel.GetComponentInChildren<SaveReset>(includeInactive: false);
                        if (saveReset != null)
                        {
                            _audio.RunWithCueFallback(() => saveReset.OnButtonResetOpenClicked(), ModAudioCue.UiActivate);
                        }
                    }
                    break;
                }
                case SettingsRowKind.Back:
                {
                    if (input.Confirm)
                    {
                        _audio.RunWithCueFallback(() => panel.OnButtonBackToMainClicked(), ModAudioCue.UiClose);
                    }
                    break;
                }
            }

            if (!input.Confirm && !input.Left && !input.Right && !input.KeyPlus && !input.KeyMinus
                && _settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(rows.Count);
                for (int i = 0; i < rows.Count; i++)
                {
                    labels.Add(GetSettingsRowLabel(rows[i]));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _settingsIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _settingsIndex = matched;
                    AnnounceSettingsRow(panel, rows);
                }
            }
        }

        private string GetSettingsRowLabel(SettingsRowKind row)
        {
            return row switch
            {
                SettingsRowKind.Resolution => _loc.TranslateGameText("Game Resolution"),
                SettingsRowKind.Fullscreen => _loc.TranslateGameText("Fullscreen"),
                SettingsRowKind.MusicVolume => _loc.TranslateGameText("Music Volume"),
                SettingsRowKind.SoundsVolume => _loc.TranslateGameText("Sounds Volume"),
                SettingsRowKind.AutoClickAnimals => _loc.TranslateGameText("Auto click on animals"),
                SettingsRowKind.BigCursor => _loc.TranslateGameText("Bigger cursor"),
                SettingsRowKind.ResetSave => _loc.TranslateGameText("Reset Save"),
                _ => _loc.T("mod.ui.back")
            };
        }

        private void AnnounceSettingsRow(MenuPanelSettings panel, List<SettingsRowKind> rows, SpeechPriority? priorityOverride = null)
        {
            if (_settingsIndex < 0 || _settingsIndex >= rows.Count) return;
            var row = rows[_settingsIndex];
            var levels = GameReflection.GetField<float[]>(GameReflection.SettingsPanel_VolumeLevels, panel);
            // Verified across level0/level1/level2: _volumeLevels = [-80, -10, 0, +10] dB (indices 0..3, default 2).
            int maxLvl = levels != null && levels.Length > 0 ? levels.Length - 1 : 3;
            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;

            string text;
            switch (row)
            {
                case SettingsRowKind.Resolution:
                {
                    var dd = GameReflection.GetField<TMP_Dropdown>(GameReflection.SettingsPanel_ResolutionDropdown, panel);
                    string cur = dd != null && dd.captionText != null ? dd.captionText.text : string.Empty;
                    string valuePart = includeRoles ? _loc.T("mod.ui.dropdown", cur) : cur;
                    text = $"{_loc.TranslateGameText("Game Resolution")}, {valuePart}";
                    break;
                }
                case SettingsRowKind.Fullscreen:
                {
                    string state = _loc.T(PlayerPrefsController.IsFullScreen ? "mod.ui.toggle_on" : "mod.ui.toggle_off");
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Fullscreen")}, {_loc.T("mod.ui.toggle_role")}, {state}"
                        : $"{_loc.TranslateGameText("Fullscreen")}, {state}";
                    break;
                }
                case SettingsRowKind.MusicVolume:
                {
                    string preset = VolumePresetFormatter.Format(
                        PlayerPrefsController.MusicVolume,
                        maxLvl,
                        _loc,
                        announcePosition: includePos,
                        includePercent: false);
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Music Volume")}, {_loc.T("mod.ui.slider_role")}, {preset}"
                        : $"{_loc.TranslateGameText("Music Volume")}, {preset}";
                    break;
                }
                case SettingsRowKind.SoundsVolume:
                {
                    string preset = VolumePresetFormatter.Format(
                        PlayerPrefsController.SoundsVolume,
                        maxLvl,
                        _loc,
                        announcePosition: includePos,
                        includePercent: false);
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Sounds Volume")}, {_loc.T("mod.ui.slider_role")}, {preset}"
                        : $"{_loc.TranslateGameText("Sounds Volume")}, {preset}";
                    break;
                }
                case SettingsRowKind.AutoClickAnimals:
                {
                    string state = _loc.T(SettingsData.IsAutoClickAnimals ? "mod.ui.toggle_on" : "mod.ui.toggle_off");
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Auto click on animals")}, {_loc.T("mod.ui.toggle_role")}, {state}"
                        : $"{_loc.TranslateGameText("Auto click on animals")}, {state}";
                    break;
                }
                case SettingsRowKind.BigCursor:
                {
                    string state = _loc.T(SettingsData.IsBigCursor ? "mod.ui.toggle_on" : "mod.ui.toggle_off");
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Bigger cursor")}, {_loc.T("mod.ui.toggle_role")}, {state}"
                        : $"{_loc.TranslateGameText("Bigger cursor")}, {state}";
                    break;
                }
                case SettingsRowKind.ResetSave:
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Reset Save")}, {_loc.T("mod.ui.button")}"
                        : _loc.TranslateGameText("Reset Save");
                    break;
                default:
                    text = includeRoles
                        ? $"{_loc.T("mod.ui.back")}, {_loc.T("mod.ui.button")}"
                        : _loc.T("mod.ui.back");
                    break;
            }

            string finalText = includePos
                ? $"{text}, {_loc.T("pattern.ratio", _settingsIndex + 1, rows.Count)}"
                : text;

            _speech.Enqueue(finalText, priorityOverride ?? NavPriority());
        }

        // ---- Credits Panel ----

        private MenuPanelCredits? GetActiveCreditsPanel()
        {
            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu == null) return null;
            var c = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelCredit, mainMenu) as MenuPanelCredits;
            return c != null && c.IsOpened ? c : null;
        }

        private List<(string Text, Button? ActionButton)> GetCreditsEntries(MenuPanelCredits credits)
        {
            var list = new List<(string, Button?)>();
            var tmps = credits.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var seenText = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenButtons = new HashSet<Button>();

            for (int i = 0; i < tmps.Length; i++)
            {
                string raw = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (string.IsNullOrEmpty(raw) || raw == "n" || raw == "New Text") continue;
                var btn = tmps[i].GetComponentInParent<Button>();
                string translated = _loc.TranslateGameText(raw);
                if (seenText.Add(translated))
                {
                    if (btn != null && btn.interactable)
                    {
                        seenButtons.Add(btn);
                        list.Add((translated, btn));
                    }
                    else
                    {
                        list.Add((translated, null));
                    }
                }
            }

            // Explicitly include icon-only profile link buttons & Back button (no TMP_Text children in level0!)
            var buttons = credits.GetComponentsInChildren<Button>(includeInactive: false);
            Button? backButton = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                var btn = buttons[i];
                if (btn == null || !btn.gameObject.activeInHierarchy || !btn.interactable || seenButtons.Contains(btn))
                {
                    continue;
                }

                if (HasPersistentMethod(btn, "OnButtonBackToMainClicked") ||
                    btn.gameObject.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    backButton = btn;
                    seenButtons.Add(btn);
                    continue;
                }

                string? inferredLabel = InferCreditsButtonLabel(btn);
                if (!string.IsNullOrEmpty(inferredLabel))
                {
                    seenButtons.Add(btn);
                    list.Add((_loc.TranslateGameText(inferredLabel!), btn));
                }
            }

            if (backButton != null)
            {
                list.Add((_loc.T("mod.ui.back"), backButton));
            }

            return list;
        }

        private static string? InferCreditsButtonLabel(Button btn)
        {
            if (HasPersistentMethod(btn, "OnDiscordButtonClicked")) return "Discord";
            if (HasPersistentMethod(btn, "OnDootButtonClicked")) return "Doot";
            if (HasPersistentMethod(btn, "OnZakkuButtonClicked")) return "Zakku";
            if (HasPersistentMethod(btn, "OnBlibloopButtonClicked")) return "Blibloop";
            return btn.gameObject.name;
        }

        private void AnnounceCreditsScreen()
        {
            var credits = GetActiveCreditsPanel();
            if (credits == null) return;
            var entries = GetCreditsEntries(credits);
            _creditsIndex = 0;
            if (entries.Count > 0)
            {
                AnnounceCreditEntry(entries, SpeechPriority.Queued);
            }
        }

        private void HandleCreditsScreen(ModInput input)
        {
            var credits = GetActiveCreditsPanel();
            if (credits == null) return;

            if (input.Cancel)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => credits.OnButtonBackToMainClicked(), ModAudioCue.UiClose);
                return;
            }

            var entries = GetCreditsEntries(credits);
            if (entries.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_creditsIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _creditsIndex = 0;
                AnnounceCreditEntry(entries);
            }
            else if (input.End)
            {
                _firstLetter.Reset();
                int last = entries.Count - 1;
                if (_creditsIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _creditsIndex = last;
                AnnounceCreditEntry(entries);
            }
            else if (input.Down || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_creditsIndex, +1, entries.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _creditsIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _creditsIndex = next;
                AnnounceCreditEntry(entries);
            }
            else if (input.Up || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_creditsIndex, -1, entries.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _creditsIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _creditsIndex = prev;
                AnnounceCreditEntry(entries);
            }
            else if (input.Confirm)
            {
                _firstLetter.Reset();
                _creditsIndex = Mathf.Clamp(_creditsIndex, 0, entries.Count - 1);
                var entry = entries[_creditsIndex];
                if (entry.ActionButton != null)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Credits activate -> '{entry.Text}'");
                    bool isBack = HasPersistentMethod(entry.ActionButton, "OnButtonBackToMainClicked") ||
                                  entry.ActionButton.gameObject.name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0;
                    _audio.RunWithCueFallback(
                        () => entry.ActionButton.onClick.Invoke(),
                        isBack ? ModAudioCue.UiClose : ModAudioCue.UiActivate);
                }
                else
                {
                    AnnounceCreditEntry(entries, SpeechPriority.Interrupt);
                }
            }
            else if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    labels.Add(entries[i].Text);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _creditsIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _creditsIndex = matched;
                    AnnounceCreditEntry(entries);
                }
            }
        }

        private void AnnounceCreditEntry(List<(string Text, Button? ActionButton)> entries, SpeechPriority? priorityOverride = null)
        {
            if (entries.Count == 0) return;
            _creditsIndex = Mathf.Clamp(_creditsIndex, 0, entries.Count - 1);
            var e = entries[_creditsIndex];
            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;
            string role = (includeRoles && e.ActionButton != null) ? $", {_loc.T("mod.ui.button")}" : string.Empty;
            string pos = includePos ? $", {_loc.T("pattern.ratio", _creditsIndex + 1, entries.Count)}" : string.Empty;
            _speech.Enqueue($"{e.Text}{role}{pos}", priorityOverride ?? NavPriority());
        }

        // ---- Save Reset Modal ----

        private SaveReset? GetActiveSaveReset()
        {
            if (!ScreenDetector.IsSaveResetOpen) return null;
            return UnityEngine.Object.FindFirstObjectByType<SaveReset>();
        }

        private List<Button> GetSaveResetModalButtons(SaveReset sr)
        {
            // Scope strictly to SaveReset/Panel child so we NEVER include the opener "Button Save Reset/Button - Reset"!
            Transform? panelChild = sr.transform.Find("Panel");
            if (panelChild != null)
            {
                if (!panelChild.gameObject.activeInHierarchy)
                {
                    return new List<Button>();
                }
                return GetActiveButtons(panelChild.gameObject);
            }

            // Fallback if hierarchy changes: exclude any button wired to OnButtonResetOpenClicked
            var all = GetActiveButtons(sr.gameObject);
            all.RemoveAll(b => HasPersistentMethod(b, "OnButtonResetOpenClicked"));
            return all;
        }

        private void EnsureSaveResetFocus()
        {
            var sr = GetActiveSaveReset();
            if (sr == null) return;

            var buttons = GetSaveResetModalButtons(sr);
            if (buttons.Count > 0)
            {
                SelectSafeSaveResetButton(buttons);
                _saveResetPendingFocus = false;
            }
            else
            {
                // SaveReset/Panel is activated asynchronously by Animator; acquire focus once Panel becomes active.
                _saveResetPendingFocus = true;
            }

            _speech.Enqueue(_loc.T("mod.ui.save_reset_step1"), SpeechPriority.Interrupt);
        }

        private void SelectSafeSaveResetButton(List<Button> buttons)
        {
            var safe = buttons.Find(b => ExtractControlLabel(b.gameObject).IndexOf("No", StringComparison.OrdinalIgnoreCase) >= 0) ?? buttons[0];
            SetSelectionSilent(safe.gameObject);
        }

        private void HandleSaveResetScreen(ModInput input)
        {
            var sr = GetActiveSaveReset();
            if (sr == null) return;

            if (input.Cancel)
            {
                _audio.RunWithCueFallback(() => sr.OnButtonNoClicked(), ModAudioCue.UiClose);
                return;
            }

            var buttons = GetSaveResetModalButtons(sr);
            if (_saveResetPendingFocus && buttons.Count > 0)
            {
                SelectSafeSaveResetButton(buttons);
                _saveResetPendingFocus = false;
            }

            HandleStandardSelectableScreen(input, ToSelectables(buttons), allowCancel: false, onCancel: null);
        }

        // ---- Demo Letters / Popups Overlay (TEMP_LettersManager) ----

        /// <summary>
        /// Announces and focuses the active TEMP_LettersManager subpanel EXACTLY ONCE per activation.
        /// Uses Queued priority by default so startup mod.loaded and Demo welcome notice never cut each other off.
        /// Models the screen cleanly as [read-only letter lines...] + [real interactive buttons...] with initial
        /// focus on Button 0 so OK / Nice! / Got it! / Discord is immediately focused and announced.
        /// </summary>
        public void AnnounceAndFocusDemoLetter(bool useQueuedPriority = true)
        {
            var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
            if (mgr == null || !TEMP_LettersManager.IsActive) return;

            GameObject? activePanel = GetActiveLetterSubpanel(mgr);
            if (activePanel == null) return;

            // Deduplicate: prevents double-announcement between Harmony postfix and OnScreenChanged on Frame 0!
            if (_lastAnnouncedLetterPanel == activePanel)
            {
                return;
            }

            CollectLetterText(activePanel, out var readerSourceLines, out var paragraphs);
            var buttons = GetDemoLetterButtons(activePanel);

            // Never lock _lastAnnouncedLetterPanel while child content is still inactive (e.g. Panel - Ending's
            // EndLetter Animator keeps child 'Letter' inactive until t=9.0s). HandleDemoLettersScreen retries once active.
            if (paragraphs.Count == 0)
            {
                return;
            }

            _lastAnnouncedLetterPanel = activePanel;
            ConfigureLetterNav(readerSourceLines, buttons, keepFocus: false);

            string announcement = _loc.JoinSentences(paragraphs.ToArray());
            MilkiDeliveryAccessPlugin.Instance?.SpeakOpening(
                ScreenId.DemoLetters,
                () =>
                {
                    if (activePanel == null || !activePanel.activeInHierarchy) return string.Empty;
                    CollectLetterText(activePanel, out _, out var current);
                    if (_letterNav.IsOnButton) current.Add(_letterNav.FormatCurrentAnnouncement(_loc));
                    return _loc.JoinSentences(current.ToArray());
                },
                useQueuedPriority ? SpeechPriority.Queued : SpeechPriority.Interrupt);

            if (SceneTransitionManager.CurrentScene == SceneTransitionManager.SCENE_GAME_MAIN)
            {
                var letterPanel = GameReflection.GetField<GameObject>(GameReflection.Letters_Letter, mgr);
                if (activePanel == letterPanel)
                {
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Dialogue, announcement);
                }
            }
            MilkiDeliveryAccessPlugin.LogDebug($"DemoLetter announced ('{activePanel.name}', lines={_letterNav.TextLineCount}, buttons={_letterNav.ButtonCount}): {announcement}");
        }

        private void CollectLetterText(GameObject activePanel, out List<string> readerSourceLines, out List<string> paragraphs)
        {
            paragraphs = new List<string>();
            readerSourceLines = new List<string>();
            var tmps = activePanel.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tmps.Length; i++)
            {
                if (tmps[i].GetComponentInParent<Button>() != null) continue;
                string rawCollapsed = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(rawCollapsed) && rawCollapsed != "n" && seen.Add(rawCollapsed))
                {
                    // Translate with newlines preserved so game_th.txt matches exact multi-line keys AND line reader gets clean lines!
                    string translated = _loc.TranslateGameText(tmps[i].text);
                    if (!string.IsNullOrWhiteSpace(translated))
                    {
                        readerSourceLines.Add(translated);
                        paragraphs.Add(TextSanitizer.Sanitize(translated, collapseNewlines: true));
                    }
                }
            }
        }

        private void ConfigureLetterNav(List<string> lines, List<Button> buttons, bool keepFocus)
        {
            var buttonItems = BuildPopupButtonItems(buttons, fallbackLabel: _loc.T("installer.btn.close"));
            SyncPopupNavigator(_letterNav);
            _letterNav.Configure(
                lines,
                buttonItems,
                _loc.CurrentLanguage,
                splitInlineBullets: true,
                splitSingleLineSentences: true,
                keepFocus: keepFocus);
            SyncEventSystemFromNavigator(_letterNav, buttons);
        }

        private List<Button> GetDemoLetterButtons(GameObject activePanel)
        {
            var buttons = GetActiveButtons(activePanel);
            for (int i = 0; i < buttons.Count; i++)
            {
                var btn = buttons[i];
                if (HasPersistentMethod(btn, "OnDiscordButtonClicked"))
                {
                    _labelOverrides[btn.gameObject.GetInstanceID()] = "Discord";
                }
            }
            return buttons;
        }

        private void HandleDemoLettersScreen(ModInput input)
        {
            var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
            if (mgr == null || !TEMP_LettersManager.IsActive) return;

            GameObject? activePanel = GetActiveLetterSubpanel(mgr);
            if (activePanel == null) return;

            // If subpanel switched while canvas stayed active (or delayed Animator child just activated), announce once queued
            if (_lastAnnouncedLetterPanel != activePanel)
            {
                AnnounceAndFocusDemoLetter(useQueuedPriority: true);
            }

            if (IsWaitingForEndingLetter(mgr, activePanel))
            {
                if (_endingWaitSeconds < 0f || input.Cancel || input.Confirm)
                {
                    _speech.Enqueue(_loc.T("mod.ending_starting"), input.Cancel || input.Confirm ? SpeechPriority.Interrupt : SpeechPriority.Queued);
                }
                _endingWaitSeconds = Mathf.Max(0f, _endingWaitSeconds) + Mathf.Min(Time.unscaledDeltaTime, 0.25f);
                return;
            }

            if (input.Cancel)
            {
                _firstLetter.Reset();
                _speech.Stop();
                _audio.RunWithCueFallback(() => DismissActiveLetter(mgr), ModAudioCue.UiClose);
                return;
            }

            var buttons = GetDemoLetterButtons(activePanel);

            // While a letter's body and buttons are still inactive, do not let Enter dismiss it.
            if (_lastAnnouncedLetterPanel != activePanel && buttons.Count == 0)
            {
                return;
            }

            string fallbackLabel = _loc.T("installer.btn.close");
            SyncPopupNavigator(_letterNav);
            _letterNav.UpdateButtons(BuildPopupButtonItems(buttons, fallbackLabel), _loc.CurrentLanguage, focusFirstButtonIfNoneSelected: true);

            HandlePopupNavigatorInput(
                input,
                _letterNav,
                buttons,
                onActivateButton: (btnIndex, btn) =>
                {
                    if (btn == null)
                    {
                        _speech.Stop();
                        _audio.RunWithCueFallback(() => DismissActiveLetter(mgr), ModAudioCue.UiClose);
                        return;
                    }

                    MilkiDeliveryAccessPlugin.LogDebug($"DemoLetter confirm button [{btnIndex}] -> '{btn.gameObject.name}'");
                    ClearSelectionSilent();
                    bool isDiscord = HasPersistentMethod(btn, "OnDiscordButtonClicked") ||
                                     btn.gameObject.name.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isDiscord)
                    {
                        _speech.Stop();
                        ClearDemoLetterState();
                    }
                    _audio.RunWithCueFallback(
                        () => btn.onClick.Invoke(),
                        isDiscord ? ModAudioCue.UiActivate : ModAudioCue.UiClose);
                },
                allowFirstLetter: true);
        }

        /// <summary>
        /// The ending shows its letter about 9 seconds after it opens. Leaving before that would skip the letter, so
        /// Escape waits for it. It works again after 20 seconds in case the letter never appears.
        /// </summary>
        private bool IsWaitingForEndingLetter(TEMP_LettersManager mgr, GameObject activePanel)
        {
            if (_lastAnnouncedLetterPanel == activePanel
                || activePanel != GameReflection.GetField<GameObject>(GameReflection.Letters_Ending, mgr))
            {
                _endingWaitSeconds = -1f;
                return false;
            }
            return _endingWaitSeconds < 20f;
        }

        // Counted per frame here, so time spent in a mod menu or another window, which can stop the ending, is left out.
        private float _endingWaitSeconds = -1f;

        private static GameObject? GetActiveLetterSubpanel(TEMP_LettersManager mgr)
        {
            var letter = GameReflection.GetField<GameObject>(GameReflection.Letters_Letter, mgr);
            if (letter != null && letter.activeSelf) return letter;
            var ending = GameReflection.GetField<GameObject>(GameReflection.Letters_Ending, mgr);
            if (ending != null && ending.activeSelf) return ending;
            var back = GameReflection.GetField<GameObject>(GameReflection.Letters_BackToMenu, mgr);
            if (back != null && back.activeSelf) return back;
            var first = GameReflection.GetField<GameObject>(GameReflection.Letters_FirstTimeMenu, mgr);
            if (first != null && first.activeSelf) return first;
            return null;
        }

        private void DismissActiveLetter(TEMP_LettersManager mgr)
        {
            ClearDemoLetterState();
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            var letter = GameReflection.GetField<GameObject>(GameReflection.Letters_Letter, mgr);
            if (letter != null && letter.activeSelf)
            {
                mgr.OnButtonClicked();
                return;
            }
            var ending = GameReflection.GetField<GameObject>(GameReflection.Letters_Ending, mgr);
            if (ending != null && ending.activeSelf)
            {
                mgr.OnButtonQuitClicked();
                return;
            }
            mgr.OnButtonMenuClicked();
        }

        // ---- In-Game Pause / SettingsUI ----

        private List<Button> GetInGamePauseButtons()
        {
            var result = new List<Button>();
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return result;

            // Scope strictly to Canvas/Panel/Buttons (and exclude _inGameSettings subpanel even if left active off-screen)
            Transform? buttonsRoot = UIManager.Settings.transform.Find("Canvas/Panel/Buttons");
            if (buttonsRoot != null)
            {
                return GetActiveButtons(buttonsRoot.gameObject);
            }

            var inGameSettings = GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings);
            var all = GetActiveButtons(UIManager.Settings.gameObject);
            for (int i = 0; i < all.Count; i++)
            {
                if (inGameSettings != null && all[i].transform.IsChildOf(inGameSettings.transform))
                {
                    continue;
                }
                result.Add(all[i]);
            }
            return result;
        }

        private void EnsureInGamePauseFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return;
            var buttons = GetInGamePauseButtons();
            if (buttons.Count > 0)
            {
                SetSelectionSilent(buttons[0].gameObject);
            }

            bool suppressHeader = SuppressNextPauseHeader;
            SuppressNextPauseHeader = false;

            var saveTxt = GameReflection.GetField<TMP_Text>(GameReflection.SettingsUI_TextSaveTime, UIManager.Settings);
            string saveLine = saveTxt != null ? _loc.TranslateGameText(saveTxt.text) : string.Empty;
            string screenName = (_settings.AutoReadScreenTransitions && !suppressHeader)
                ? HelpRegistry.GetScreenName(ScreenId.InGamePauseSettings, _loc)
                : string.Empty;
            string header = _loc.JoinSentences(screenName, saveLine);
            if (!string.IsNullOrEmpty(header))
            {
                _speech.Enqueue(header, SpeechPriority.Queued);
            }

            if (buttons.Count > 0)
            {
                AnnounceGameObject(buttons[0].gameObject, 0, buttons.Count, SpeechPriority.Queued);
            }
        }

        private void HandleInGamePauseScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return;
            if (input.GamepadStart)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => UIManager.CloseMainMenus(shouldCloseWoodPanel: true), ModAudioCue.UiClose);
                return;
            }
            var buttons = GetInGamePauseButtons();
            HandleStandardSelectableScreen(input, ToSelectables(buttons), allowCancel: false, onCancel: null);
        }

        // ---- InteractionUI ----

        /// <param name="gamePrompt">The question in the game's own language, not translated.</param>
        public void SetupInteractionPopup(string gamePrompt, bool announceOpen = true)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return;

            var buttons = GetInteractionButtons();
            var buttonItems = BuildPopupButtonItems(buttons, fallbackLabel: _loc.TranslateGameText("Continue"));
            string prompt = _loc.TranslateGameText(gamePrompt);
            var promptLines = !string.IsNullOrWhiteSpace(prompt)
                ? new[] { prompt }
                : Array.Empty<string>();

            SyncPopupNavigator(_interactionNav);
            _interactionNav.Configure(
                promptLines,
                buttonItems,
                _loc.CurrentLanguage,
                initialButtonIndex: 0,
                splitInlineBullets: false,
                splitSingleLineSentences: false,
                keepFocus: !announceOpen);
            _interactionConfigured = true;
            SyncEventSystemFromNavigator(_interactionNav, buttons);

            if (announceOpen)
            {
                MilkiDeliveryAccessPlugin.Instance?.SpeakOpening(
                    ScreenId.InteractionPopup,
                    () =>
                    {
                        EnsureInteractionFocus();
                        string promptSpeech = (_settings.EffectiveAnnounceGameDescriptions || _interactionNav.ButtonCount == 0)
                            ? _loc.TranslateGameText(gamePrompt)
                            : string.Empty;
                        return _loc.JoinSentences(promptSpeech, _interactionNav.FormatCurrentAnnouncement(_loc));
                    });
            }
        }

        private void EnsureInteractionFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return;
            if (!_interactionConfigured)
            {
                var txt = GameReflection.GetField<TMP_Text>(GameReflection.InteractionUI_TextDialogue, UIManager.Interaction);
                SetupInteractionPopup(txt != null ? txt.text : string.Empty, announceOpen: false);
            }
            else
            {
                SyncPopupNavigator(_interactionNav);
                SyncEventSystemFromNavigator(_interactionNav, GetInteractionButtons());
            }
        }

        private void HandleInteractionScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return;

            if (input.Cancel)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => UIManager.Interaction.OnCancelButtonClicked(), ModAudioCue.UiClose);
                return;
            }

            if (!_interactionConfigured)
            {
                EnsureInteractionFocus();
            }

            var buttons = GetInteractionButtons();
            if (buttons.Count == 0 && !_interactionNav.HasContent) return;

            var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
            var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);

            SyncPopupNavigator(_interactionNav);
            _interactionNav.UpdateButtons(
                BuildPopupButtonItems(buttons, fallbackLabel: _loc.TranslateGameText("Continue")),
                _loc.CurrentLanguage,
                focusFirstButtonIfNoneSelected: true);

            HandlePopupNavigatorInput(
                input,
                _interactionNav,
                buttons,
                onActivateButton: (btnIndex, btn) =>
                {
                    if (btn == null) return;
                    MilkiDeliveryAccessPlugin.LogDebug($"InteractionPopup activate button [{btnIndex}] -> '{btn.gameObject.name}'");
                    if (cancelBtn != null && btn == cancelBtn)
                    {
                        _audio.RunWithCueFallback(() => UIManager.Interaction.OnCancelButtonClicked(), ModAudioCue.UiClose);
                    }
                    else if (choiceBtn != null && btn == choiceBtn)
                    {
                        if (choiceBtn.interactable)
                        {
                            _audio.RunWithCueFallback(() => UIManager.Interaction.OnMainChoiceButtonClicked(), ModAudioCue.UiActivate);
                        }
                        else
                        {
                            _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                        }
                    }
                    else if (btn.interactable)
                    {
                        _audio.RunWithCueFallback(() => btn.onClick.Invoke(), ModAudioCue.UiActivate);
                    }
                    else
                    {
                        _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                    }
                },
                allowFirstLetter: true);
        }

        private List<Button> GetInteractionButtons()
        {
            var list = new List<Button>(2);
            var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
            var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);
            if (choiceBtn != null && choiceBtn.gameObject.activeInHierarchy) list.Add(choiceBtn);
            if (cancelBtn != null && cancelBtn.gameObject.activeInHierarchy) list.Add(cancelBtn);
            return list;
        }

        private static Button? GetInteractionChoiceUnityButton(System.Reflection.FieldInfo? field)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return null;
            var icb = GameReflection.GetField<InteractionChoiceButton>(field, UIManager.Interaction);
            if (icb == null) return null;
            return GameReflection.GetField<Button>(GameReflection.InteractionChoiceBtn_Button, icb);
        }

        // ---- DeliveryUI ----

        public void SetupDeliveryReceipt(IEnumerable<string> lines, Func<string> buildSummary)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null) return;

            var buttons = GetDeliveryButtons();
            string fallbackLabel = _loc.T("installer.btn.close");
            var buttonItems = buttons.Count > 0
                ? BuildPopupButtonItems(buttons, fallbackLabel)
                : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };

            SyncPopupNavigator(_deliveryNav);
            _deliveryNav.Configure(lines, buttonItems, _loc.CurrentLanguage, initialButtonIndex: 0);
            _deliveryConfigured = true;
            SyncEventSystemFromNavigator(_deliveryNav, buttons);

            MilkiDeliveryAccessPlugin.Instance?.SpeakOpening(
                ScreenId.DeliveryReceipt,
                () =>
                {
                    EnsureDeliveryFocus();
                    return _loc.JoinSentences(buildSummary(), _deliveryNav.FormatCurrentAnnouncement(_loc));
                });
        }

        private List<Button> GetDeliveryButtons()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null)
            {
                return new List<Button>();
            }
            return GetActiveButtons(UIManager.Delivery.gameObject);
        }

        private void EnsureDeliveryFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null) return;
            var buttons = GetDeliveryButtons();
            if (!_deliveryConfigured)
            {
                string fallbackLabel = _loc.T("installer.btn.close");
                var buttonItems = buttons.Count > 0
                    ? BuildPopupButtonItems(buttons, fallbackLabel)
                    : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };
                var info = GameReflection.GetField<DeliveryInfo>(GameReflection.DeliveryUI_DeliveryInfo, UIManager.Delivery);
                IEnumerable<string> lines = (info.MilkCount > 0 || info.Money > 0)
                    ? new[]
                    {
                        _loc.T("mod.line.delivery_header"),
                        _loc.T("mod.line.delivery_bottles", info.MilkCount, info.PricePerBottle),
                        _loc.T("mod.line.delivery_total", info.Money)
                    }
                    : Array.Empty<string>();
                SyncPopupNavigator(_deliveryNav);
                _deliveryNav.Configure(lines, buttonItems, _loc.CurrentLanguage, keepFocus: true);
                _deliveryConfigured = true;
            }
            else
            {
                SyncPopupNavigator(_deliveryNav);
            }
            SyncEventSystemFromNavigator(_deliveryNav, buttons);
        }

        private void HandleDeliveryScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null) return;

            if (input.Cancel)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => UIManager.Delivery.OnQuitButtonClicked(), ModAudioCue.UiClose);
                return;
            }

            if (!_deliveryConfigured)
            {
                EnsureDeliveryFocus();
            }

            var buttons = GetDeliveryButtons();
            string fallbackLabel = _loc.T("installer.btn.close");
            var buttonItems = buttons.Count > 0
                ? BuildPopupButtonItems(buttons, fallbackLabel)
                : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };

            SyncPopupNavigator(_deliveryNav);
            _deliveryNav.UpdateButtons(buttonItems, _loc.CurrentLanguage, focusFirstButtonIfNoneSelected: true);

            HandlePopupNavigatorInput(
                input,
                _deliveryNav,
                buttons,
                onActivateButton: (_, _) =>
                {
                    _audio.RunWithCueFallback(() => UIManager.Delivery.OnQuitButtonClicked(), ModAudioCue.UiClose);
                },
                allowFirstLetter: true);
        }

        // ---- NightPanel ----

        public void SetupNightSummary(IEnumerable<string> lines, Func<string> buildSummary, bool isPassedOut = false)
        {
            _nightPassedOut = isPassedOut;
            var buttons = GetNightSummaryButtons();
            string fallbackLabel = _loc.TranslateGameText("Sleep until tomorrow.");
            var buttonItems = buttons.Count > 0
                ? BuildPopupButtonItems(buttons, fallbackLabel)
                : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };

            SyncPopupNavigator(_nightNav);
            _nightNav.Configure(lines, buttonItems, _loc.CurrentLanguage, initialButtonIndex: 0);
            _nightConfigured = true;
            SyncEventSystemFromNavigator(_nightNav, buttons);

            MilkiDeliveryAccessPlugin.Instance?.SpeakOpening(
                ScreenId.NightSummary,
                () =>
                {
                    EnsureNightPanelFocus();
                    return _loc.JoinSentences(buildSummary(), _nightNav.FormatCurrentAnnouncement(_loc));
                });
        }

        private List<Button> GetNightSummaryButtons()
        {
            var result = new List<Button>(1);
            var dn = GameReflection.GetSingleton<DayNightManager>();
            if (dn == null) return result;
            var panel = GameReflection.GetField<NightPanel>(GameReflection.DayNight_Panel, dn);
            if (panel == null) return result;
            var farmBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepFarmBtn, panel);
            var tentBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepTentBtn, panel);
            GameObject? active = (farmBtn != null && farmBtn.activeSelf) ? farmBtn : tentBtn;
            if (active != null)
            {
                var b = active.GetComponentInChildren<Button>();
                if (b != null && b.gameObject.activeInHierarchy)
                {
                    // The button itself only says "Sweet!". Use the name that the summary starts with.
                    _labelOverrides[b.gameObject.GetInstanceID()] = "Sleep until tomorrow.";
                    result.Add(b);
                }
            }
            return result;
        }

        private void EnsureNightPanelFocus()
        {
            var buttons = GetNightSummaryButtons();
            if (!_nightConfigured)
            {
                string fallbackLabel = _loc.TranslateGameText("Sleep until tomorrow.");
                var buttonItems = buttons.Count > 0
                    ? BuildPopupButtonItems(buttons, fallbackLabel)
                    : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                var lines = plugin != null
                    ? Patches.DialogueAndPopupPatches.BuildNightLines(plugin, _nightPassedOut)
                    : new List<string>();
                SyncPopupNavigator(_nightNav);
                _nightNav.Configure(lines, buttonItems, _loc.CurrentLanguage, keepFocus: true);
                _nightConfigured = true;
            }
            else
            {
                SyncPopupNavigator(_nightNav);
            }
            SyncEventSystemFromNavigator(_nightNav, buttons);
        }

        private void HandleNightSummaryScreen(ModInput input)
        {
            var dn = GameReflection.GetSingleton<DayNightManager>();
            if (dn == null) return;
            var panel = GameReflection.GetField<NightPanel>(GameReflection.DayNight_Panel, dn);
            if (panel == null) return;

            if (!_nightConfigured)
            {
                EnsureNightPanelFocus();
            }

            var buttons = GetNightSummaryButtons();
            string fallbackLabel = _loc.TranslateGameText("Sleep until tomorrow.");
            var buttonItems = buttons.Count > 0
                ? BuildPopupButtonItems(buttons, fallbackLabel)
                : new List<PopupButtonItem> { new PopupButtonItem(fallbackLabel, isInteractable: true) };

            SyncPopupNavigator(_nightNav);
            _nightNav.UpdateButtons(buttonItems, _loc.CurrentLanguage, focusFirstButtonIfNoneSelected: true);

            HandlePopupNavigatorInput(
                input,
                _nightNav,
                buttons,
                onActivateButton: (_, _) =>
                {
                    var farmBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepFarmBtn, panel);
                    var tentBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepTentBtn, panel);
                    if (tentBtn != null && tentBtn.activeSelf)
                    {
                        _audio.RunWithCueFallback(() => panel.OnSleepTentButtonClicked(), ModAudioCue.UiActivate);
                    }
                    else if (farmBtn != null && farmBtn.activeSelf)
                    {
                        _audio.RunWithCueFallback(() => panel.OnSleepFarmButtonClicked(), ModAudioCue.UiActivate);
                    }
                },
                allowFirstLetter: true);
        }

        // ---- Shared Button-Safe Popup Navigation Helpers ----

        private bool TrySyncPopupNavigatorFocus(
            ScreenId screen,
            out PopupLineAndButtonNavigator? nav,
            out List<Button> liveButtons)
        {
            nav = null;
            liveButtons = new List<Button>();

            switch (screen)
            {
                case ScreenId.DemoLetters:
                {
                    var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
                    var panel = (mgr != null && TEMP_LettersManager.IsActive) ? GetActiveLetterSubpanel(mgr) : null;
                    if (panel != null)
                    {
                        liveButtons = GetDemoLetterButtons(panel);
                    }
                    nav = _letterNav;
                    break;
                }
                case ScreenId.InteractionPopup:
                    liveButtons = GetInteractionButtons();
                    nav = _interactionNav;
                    break;
                case ScreenId.DeliveryReceipt:
                    liveButtons = GetDeliveryButtons();
                    nav = _deliveryNav;
                    break;
                case ScreenId.NightSummary:
                    liveButtons = GetNightSummaryButtons();
                    nav = _nightNav;
                    break;
                default:
                    return false;
            }

            SyncPopupNavigator(nav);
            SyncEventSystemFromNavigator(nav, liveButtons);
            return true;
        }

        private List<PopupButtonItem> BuildPopupButtonItems(List<Button> buttons, string fallbackLabel)
        {
            var items = new List<PopupButtonItem>(buttons.Count);
            for (int i = 0; i < buttons.Count; i++)
            {
                var btn = buttons[i];
                string label = ExtractButtonLabelOrFallback(btn.gameObject, fallbackLabel);
                items.Add(new PopupButtonItem(label, btn.interactable));
            }
            return items;
        }

        private string ExtractButtonLabelOrFallback(GameObject go, string fallbackLabel)
        {
            if (go == null) return fallbackLabel;

            if (_labelOverrides.TryGetValue(go.GetInstanceID(), out string? forced) && !string.IsNullOrEmpty(forced))
            {
                return _loc.TranslateGameText(forced!);
            }

            if (Singleton<UIManager>.HasInstance && UIManager.Interaction != null && UIManager.Interaction.State == EMenuState.Opened)
            {
                var mainBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
                if (mainBtn != null && mainBtn.gameObject == go)
                {
                    string formatted = ExtractControlLabel(go);
                    if (!string.IsNullOrEmpty(formatted) && !string.Equals(formatted, go.name, StringComparison.Ordinal))
                    {
                        return formatted;
                    }
                }
            }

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

            return !string.IsNullOrEmpty(fallbackLabel) ? fallbackLabel : go.name;
        }

        private void SyncEventSystemFromNavigator(PopupLineAndButtonNavigator nav, List<Button> liveButtons)
        {
            if (nav.IsOnButton && nav.FocusedButtonIndex >= 0 && nav.FocusedButtonIndex < liveButtons.Count)
            {
                var target = liveButtons[nav.FocusedButtonIndex];
                if (target != null && target.gameObject.activeInHierarchy)
                {
                    SetSelectionSilent(target.gameObject);
                    return;
                }
            }

            ClearSelectionSilent();
        }

        private void HandlePopupNavigatorInput(
            ModInput input,
            PopupLineAndButtonNavigator nav,
            List<Button> liveButtons,
            Action<int, Button?> onActivateButton,
            bool allowFirstLetter)
        {
            if (!nav.HasVisibleItems)
            {
                return;
            }

            if (input.Home || input.End || input.Up || input.Down)
            {
                _firstLetter.Reset();
                PopupNavResult res = input.Home ? nav.First(_loc)
                    : input.End ? nav.Last(_loc)
                    : input.Up ? nav.MovePrevious(_loc)
                    : nav.MoveNext(_loc);
                SyncEventSystemFromNavigator(nav, liveButtons);
                EmitPopupNavResult(res);
                return;
            }

            if (input.Tab || input.Right || input.ShiftTab || input.Left)
            {
                _firstLetter.Reset();
                PopupNavResult res = (input.Tab || input.Right)
                    ? nav.CycleNextButton(_loc)
                    : nav.CyclePreviousButton(_loc);
                SyncEventSystemFromNavigator(nav, liveButtons);
                EmitPopupNavResult(res);
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                PopupActivateResult act = nav.Activate(_loc);
                switch (act.Kind)
                {
                    case PopupActivateKind.RepeatLine:
                        if (act.HasSpeech)
                        {
                            _speech.Enqueue(act.Announcement, NavPriority(), langCode: null, allowDuplicate: true);
                        }
                        break;
                    case PopupActivateKind.ButtonDisabled:
                        if (act.HasSpeech)
                        {
                            _speech.Enqueue(act.Announcement, SpeechPriority.Interrupt);
                        }
                        break;
                    case PopupActivateKind.ActivateButton:
                    {
                        Button? target = (act.ButtonIndex >= 0 && act.ButtonIndex < liveButtons.Count)
                            ? liveButtons[act.ButtonIndex]
                            : null;
                        onActivateButton(act.ButtonIndex, target);
                        break;
                    }
                }
                return;
            }

            if (allowFirstLetter && _settings.FirstLetterNavigation && input.HasTypedText && nav.ButtonCount > 0)
            {
                var labels = new List<string>(nav.ButtonCount);
                for (int i = 0; i < nav.ButtonCount; i++)
                {
                    labels.Add(nav.Buttons[i].Label);
                }

                int curIdx = nav.IsOnButton ? nav.FocusedButtonIndex : -1;
                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, curIdx, _settings, _loc, _audio, _speech, out int matched))
                {
                    nav.SelectButton(matched);
                    SyncEventSystemFromNavigator(nav, liveButtons);
                    string msg = nav.FormatCurrentAnnouncement(_loc);
                    if (!string.IsNullOrEmpty(msg))
                    {
                        _speech.Enqueue(msg, NavPriority());
                    }
                }
                return;
            }

            // Passively keep EventSystem selection synced on idle frames without speaking
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
                if (nav.IsOnButton && nav.FocusedButtonIndex >= 0 && nav.FocusedButtonIndex < liveButtons.Count)
                {
                    var expected = liveButtons[nav.FocusedButtonIndex]?.gameObject;
                    if (expected != null && expected.activeInHierarchy && EventSystem.current.currentSelectedGameObject != expected)
                    {
                        SetSelectionSilent(expected);
                    }
                }
                else if (!nav.IsOnButton && EventSystem.current.currentSelectedGameObject != null)
                {
                    ClearSelectionSilent();
                }
            }
        }

        private void EmitPopupNavResult(PopupNavResult res)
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
                MilkiDeliveryAccessPlugin.LogDebug(
                    $"PopupNav (item={res.ItemIndex + 1}/{res.TotalCount}, isBtn={res.IsOnButton}, btn={res.ButtonIndex}, line={res.TextLineIndex}, repeat={res.Repeated}): {res.Announcement}");
            }
        }

        // ---- Shared Selectable Navigation Helpers ----

        private void HandleStandardSelectableScreen(ModInput input, List<Selectable> selectables, bool allowCancel, Action? onCancel)
        {
            if (allowCancel && input.Cancel)
            {
                _firstLetter.Reset();
                onCancel?.Invoke();
                return;
            }

            if (selectables.Count == 0)
            {
                if (input.Up || input.Down || input.Left || input.Right || input.Tab || input.ShiftTab || input.Home || input.End || input.Confirm)
                {
                    MilkiDeliveryAccessPlugin.Log?.LogWarning("FocusManager.HandleStandardSelectableScreen: 0 selectables available on input.");
                }
                return;
            }

            var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            bool hadValidSelection = IsObjectInValidSelectables(cur, selectables);
            if (hadValidSelection)
            {
                _lastValidSelectable = cur;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                JumpSelection(selectables, 0);
                return;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                JumpSelection(selectables, selectables.Count - 1);
                return;
            }

            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                CycleSelection(selectables, forward: true);
                return;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                CycleSelection(selectables, forward: false);
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                // If selection was lost or stale, recover & announce the target instead of blindly activating Play!
                if (!hadValidSelection || cur == null)
                {
                    GameObject fallback = IsObjectInValidSelectables(_lastValidSelectable, selectables)
                        ? _lastValidSelectable!
                        : selectables[0].gameObject;
                    int fallbackIdx = selectables.FindIndex(s => s != null && s.gameObject == fallback);
                    SetSelectionSilent(fallback);
                    AnnounceGameObject(fallback, fallbackIdx, selectables.Count, SpeechPriority.Interrupt);
                    return;
                }

                var btn = cur.GetComponent<Button>();
                if (btn != null && btn.interactable)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Activate button -> '{cur.name}'");
                    ModAudioCue cue = HasPersistentMethod(btn, "OnButtonNoClicked")
                        ? ModAudioCue.UiClose
                        : ModAudioCue.UiActivate;
                    _audio.RunWithCueFallback(() => btn.onClick.Invoke(), cue);
                    return;
                }
                var tgl = cur.GetComponent<Toggle>();
                if (tgl != null && tgl.interactable)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Toggle control -> '{cur.name}'");
                    _audio.RunWithCueFallback(() => tgl.isOn = !tgl.isOn, ModAudioCue.UiActivate);
                    int curIdx = selectables.FindIndex(s => s != null && s.gameObject == cur);
                    AnnounceGameObject(cur, curIdx, selectables.Count, SpeechPriority.Interrupt);
                }
                return;
            }

            if (TryHandleSelectableFirstLetter(input, selectables, cur))
            {
                return;
            }

            // Passively heal null/inactive/off-screen EventSystem selection on idle frames without spamming speech
            if (!hadValidSelection && EventSystem.current != null)
            {
                GameObject fallback = IsObjectInValidSelectables(_lastValidSelectable, selectables)
                    ? _lastValidSelectable!
                    : selectables[0].gameObject;
                SetSelectionSilent(fallback);
            }
        }

        private bool TryHandleSelectableFirstLetter(ModInput input, List<Selectable> selectables, GameObject? currentSelection)
        {
            if (!_settings.FirstLetterNavigation || !input.HasTypedText || selectables.Count == 0)
            {
                return false;
            }

            var labels = new List<string>(selectables.Count);
            for (int i = 0; i < selectables.Count; i++)
            {
                GameObject go = selectables[i].gameObject;
                string raw = ExtractControlLabel(go);
                labels.Add(!string.IsNullOrEmpty(raw) ? _loc.TranslateGameText(raw) : go.name);
            }

            int curIdx = selectables.FindIndex(s => s != null && s.gameObject == currentSelection);
            if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, curIdx, _settings, _loc, _audio, _speech, out int matched))
            {
                var target = selectables[matched].gameObject;
                SetSelectionSilent(target);
                AnnounceGameObject(target, matched, selectables.Count);
                return true;
            }

            return false;
        }

        private void JumpSelection(List<Selectable> selectables, int targetIdx)
        {
            if (selectables.Count == 0 || targetIdx < 0 || targetIdx >= selectables.Count) return;
            var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            int idx = selectables.FindIndex(s => s != null && s.gameObject == cur);
            if (idx == targetIdx)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return;
            }

            var target = selectables[targetIdx].gameObject;
            SetSelectionSilent(target);
            AnnounceGameObject(target, targetIdx, selectables.Count);
        }

        private void CycleSelection(List<Selectable> selectables, bool forward)
        {
            if (selectables.Count == 0) return;
            var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            int idx = selectables.FindIndex(s => s != null && s.gameObject == cur);
            int nextIdx = NavigationHelper.StepIndex(idx, forward ? +1 : -1, selectables.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
            if (hitBoundary && nextIdx == idx)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return;
            }
            if (wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }

            var target = selectables[nextIdx].gameObject;
            SetSelectionSilent(target);
            AnnounceGameObject(target, nextIdx, selectables.Count);
        }

        private SpeechPriority NavPriority() => _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued;

        private static bool HasPersistentMethod(Button button, string methodName)
        {
            if (button == null || button.onClick == null) return false;
            int count = button.onClick.GetPersistentEventCount();
            for (int i = 0; i < count; i++)
            {
                if (string.Equals(button.onClick.GetPersistentMethodName(i), methodName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void ClearSelectionSilent()
        {
            SuppressNextFocusAnnouncement = true;
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
                if (EventSystem.current.currentSelectedGameObject != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            }
            SyncGameDefaultSelected(null);
            _lastSelected = null;
            SuppressNextFocusAnnouncement = false;
        }

        private void SetSelectionSilent(GameObject target)
        {
            if (target == null) return;
            SuppressNextFocusAnnouncement = true;
            SetSelection(target);
            _lastSelected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : target;
            _lastValidSelectable = target;
            SuppressNextFocusAnnouncement = false;
        }

        private static void SetSelection(GameObject target)
        {
            if (EventSystem.current == null || target == null) return;
            EventSystem.current.sendNavigationEvents = false;
            EventSystem.current.SetSelectedGameObject(target);
            SyncGameDefaultSelected(target);
        }

        private static void SyncGameDefaultSelected(GameObject? target)
        {
            var inputsMgr = GameReflection.GetSingleton<InputsManager>();
            if (inputsMgr != null && GameReflection.Inputs_DefaultSelected != null)
            {
                try
                {
                    GameReflection.Inputs_DefaultSelected.SetValue(inputsMgr, target);
                }
                catch
                {
                    // Ignore reflection write failure
                }
            }
        }

        private static List<Button> GetActiveButtons(GameObject root)
        {
            var result = new List<Button>();
            var btns = root.GetComponentsInChildren<Button>(includeInactive: false);
            for (int i = 0; i < btns.Length; i++)
            {
                if (btns[i] != null && btns[i].gameObject.activeInHierarchy)
                {
                    result.Add(btns[i]);
                }
            }
            return result;
        }

        private static List<Selectable> ToSelectables(List<Button> buttons)
        {
            var list = new List<Selectable>(buttons.Count);
            for (int i = 0; i < buttons.Count; i++) list.Add(buttons[i]);
            return list;
        }
    }
}
