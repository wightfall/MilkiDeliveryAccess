using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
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

        private GameObject? _lastSelected;
        private string? _lastDropdownOption;
        private GameObject? _lastAnnouncedLetterPanel;
        private bool _saveResetPendingFocus;
        private int _creditsIndex;
        private int _settingsIndex;

        public bool SuppressNextFocusAnnouncement { get; set; }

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
        }

        public void OnSceneReset()
        {
            _lastSelected = null;
            _lastDropdownOption = null;
            _lastAnnouncedLetterPanel = null;
            _saveResetPendingFocus = false;
            SuppressNextFocusAnnouncement = false;
            _labelOverrides.Clear();
        }

        public void OnScreenChanged(ScreenId screen)
        {
            // Always clear stale suppression so announcements never leak across screens
            SuppressNextFocusAnnouncement = false;
            _lastSelected = null;
            _creditsIndex = 0;
            _settingsIndex = 0;
            _saveResetPendingFocus = false;

            if (screen != ScreenId.DemoLetters)
            {
                _lastAnnouncedLetterPanel = null;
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
                    // Handled natively by InputsManager.OnUISubmit -> UIManager.OnSubmit() for Keyboard + Gamepad South
                    // (do NOT duplicate ProgressDialogueWithInput here or gamepad skips lines).
                    break;
            }

            // Track EventSystem selection changes on standard EventSystem-driven screens
            if (IsEventSystemDrivenScreen(screen))
            {
                PollEventSystemFocus();
            }
        }

        private static bool IsEventSystemDrivenScreen(ScreenId screen)
        {
            return screen == ScreenId.MainMenu
                || screen == ScreenId.SaveResetModal
                || screen == ScreenId.InGamePauseSettings
                || screen == ScreenId.InteractionPopup
                || screen == ScreenId.DeliveryReceipt
                || screen == ScreenId.NightSummary;
        }

        private void PollEventSystemFocus()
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
                            _speech.Enqueue(
                                _loc.T("mod.ui.dropdown", _loc.TranslateGameText(opt)),
                                NavPriority());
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
                AnnounceGameObject(current);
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

            bool includeRolesAndPos = _settings.AnnounceRolesAndPositions && !_settings.ConciseSpeech;

            if (toggle != null)
            {
                headerParts.Add(_loc.T(toggle.isOn ? "mod.ui.toggle_on" : "mod.ui.toggle_off"));
            }
            else if (dropdown != null)
            {
                string val = dropdown.captionText != null ? dropdown.captionText.text : string.Empty;
                _lastDropdownOption = val;
                headerParts.Add(_loc.T("mod.ui.dropdown", _loc.TranslateGameText(val)));
            }
            else if (button != null && includeRolesAndPos)
            {
                headerParts.Add(_loc.T("mod.ui.button"));
            }

            if (selectable != null && !selectable.interactable)
            {
                headerParts.Add(_loc.T("mod.ui.disabled"));
            }

            if (includeRolesAndPos && index >= 0 && total > 0)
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
            _speech.Enqueue(finalText, priority);
            MilkiDeliveryAccessPlugin.LogDebug($"Focus -> '{go.name}': {finalText}");
        }

        private string ExtractControlLabel(GameObject go)
        {
            if (_labelOverrides.TryGetValue(go.GetInstanceID(), out string? forced) && !string.IsNullOrEmpty(forced))
            {
                return forced;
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
                SuppressNextFocusAnnouncement = true;
                SetSelection(list[0].gameObject);
                _lastSelected = list[0].gameObject;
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
            _settingsIndex = 0;
            AnnounceSettingsRow(panel, GetSettingsRows(panel), priorityOverride: SpeechPriority.Queued);
        }

        private void HandleSettingsScreen(ModInput input)
        {
            var panel = GetActiveSettingsPanel();
            if (panel == null) return;

            var rows = GetSettingsRows(panel);
            if (rows.Count == 0) return;

            if (input.Cancel)
            {
                panel.OnButtonBackToMainClicked();
                return;
            }

            if (input.Down || input.Tab)
            {
                _settingsIndex = NavigationHelper.StepIndex(_settingsIndex, +1, rows.Count, _settings.WrapMenus, out bool hitBoundary);
                if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.Up || input.ShiftTab)
            {
                _settingsIndex = NavigationHelper.StepIndex(_settingsIndex, -1, rows.Count, _settings.WrapMenus, out bool hitBoundary);
                if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                AnnounceSettingsRow(panel, rows);
                return;
            }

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
                            int next = NavigationHelper.StepIndex(dd.value, +1, dd.options.Count, _settings.WrapMenus, out bool hitBoundary);
                            if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                            if (next != dd.value)
                            {
                                dd.SetValueWithoutNotify(next);
                                dd.RefreshShownValue();
                                panel.OnResolutionDropdownValueSelected(next);
                            }
                            AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                        }
                        else if (input.Left || input.KeyMinus)
                        {
                            int prev = NavigationHelper.StepIndex(dd.value, -1, dd.options.Count, _settings.WrapMenus, out bool hitBoundary);
                            if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                            if (prev != dd.value)
                            {
                                dd.SetValueWithoutNotify(prev);
                                dd.RefreshShownValue();
                                panel.OnResolutionDropdownValueSelected(prev);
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
                        panel.OnFullscreenToggle(next);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.MusicVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        int before = PlayerPrefsController.MusicVolume;
                        panel.OnMusicDownClicked();
                        if (PlayerPrefsController.MusicVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        int before = PlayerPrefsController.MusicVolume;
                        panel.OnMusicUpClicked();
                        if (PlayerPrefsController.MusicVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.SoundsVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        int before = PlayerPrefsController.SoundsVolume;
                        panel.OnSoundsDownClicked();
                        if (PlayerPrefsController.SoundsVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        int before = PlayerPrefsController.SoundsVolume;
                        panel.OnSoundsUpClicked();
                        if (PlayerPrefsController.SoundsVolume == before) _audio.PlayModCue(ModAudioCue.UiBoundary);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.AutoClickAnimals:
                {
                    if (input.Confirm || input.Left || input.Right)
                    {
                        bool next = !SettingsData.IsAutoClickAnimals;
                        panel.OnToggleAutoClickAnimals(next);
                        var tgl = GameReflection.GetField<Toggle>(GameReflection.SettingsPanel_ToggleAutoClick, panel);
                        tgl?.SetIsOnWithoutNotify(next);
                        AnnounceSettingsRow(panel, rows, SpeechPriority.Interrupt);
                    }
                    break;
                }
                case SettingsRowKind.BigCursor:
                {
                    if (input.Confirm || input.Left || input.Right)
                    {
                        bool next = !SettingsData.IsBigCursor;
                        panel.OnToggleBigCursor(next);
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
                        saveReset?.OnButtonResetOpenClicked();
                    }
                    break;
                }
                case SettingsRowKind.Back:
                {
                    if (input.Confirm)
                    {
                        panel.OnButtonBackToMainClicked();
                    }
                    break;
                }
            }
        }

        private void AnnounceSettingsRow(MenuPanelSettings panel, List<SettingsRowKind> rows, SpeechPriority? priorityOverride = null)
        {
            if (_settingsIndex < 0 || _settingsIndex >= rows.Count) return;
            var row = rows[_settingsIndex];
            var levels = GameReflection.GetField<float[]>(GameReflection.SettingsPanel_VolumeLevels, panel);
            int maxLvl = levels != null && levels.Length > 0 ? levels.Length - 1 : 4;
            bool includeRoles = _settings.AnnounceRolesAndPositions && !_settings.ConciseSpeech;

            string text;
            switch (row)
            {
                case SettingsRowKind.Resolution:
                {
                    var dd = GameReflection.GetField<TMP_Dropdown>(GameReflection.SettingsPanel_ResolutionDropdown, panel);
                    string cur = dd != null && dd.captionText != null ? dd.captionText.text : string.Empty;
                    text = $"{_loc.TranslateGameText("Game Resolution")}, {_loc.T("mod.ui.dropdown", cur)}";
                    break;
                }
                case SettingsRowKind.Fullscreen:
                    text = $"{_loc.TranslateGameText("Fullscreen")}, {_loc.T(PlayerPrefsController.IsFullScreen ? "mod.ui.toggle_on" : "mod.ui.toggle_off")}";
                    break;
                case SettingsRowKind.MusicVolume:
                    text = $"{_loc.TranslateGameText("Music Volume")}, {_loc.T("pattern.ratio", PlayerPrefsController.MusicVolume, maxLvl)}";
                    break;
                case SettingsRowKind.SoundsVolume:
                    text = $"{_loc.TranslateGameText("Sounds Volume")}, {_loc.T("pattern.ratio", PlayerPrefsController.SoundsVolume, maxLvl)}";
                    break;
                case SettingsRowKind.AutoClickAnimals:
                    text = $"{_loc.TranslateGameText("Auto click on animals")}, {_loc.T(SettingsData.IsAutoClickAnimals ? "mod.ui.toggle_on" : "mod.ui.toggle_off")}";
                    break;
                case SettingsRowKind.BigCursor:
                    text = $"{_loc.TranslateGameText("Bigger cursor")}, {_loc.T(SettingsData.IsBigCursor ? "mod.ui.toggle_on" : "mod.ui.toggle_off")}";
                    break;
                case SettingsRowKind.ResetSave:
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Reset Save")}, {_loc.T("mod.ui.button")}"
                        : _loc.TranslateGameText("Reset Save");
                    break;
                default:
                    text = includeRoles
                        ? $"{_loc.TranslateGameText("Back")}, {_loc.T("mod.ui.button")}"
                        : _loc.TranslateGameText("Back");
                    break;
            }

            string finalText = includeRoles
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
                list.Add((_loc.TranslateGameText("Back"), backButton));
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
                credits.OnButtonBackToMainClicked();
                return;
            }

            var entries = GetCreditsEntries(credits);
            if (entries.Count == 0) return;

            if (input.Down || input.Tab)
            {
                _creditsIndex = NavigationHelper.StepIndex(_creditsIndex, +1, entries.Count, _settings.WrapMenus, out bool hitBoundary);
                if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                AnnounceCreditEntry(entries);
            }
            else if (input.Up || input.ShiftTab)
            {
                _creditsIndex = NavigationHelper.StepIndex(_creditsIndex, -1, entries.Count, _settings.WrapMenus, out bool hitBoundary);
                if (hitBoundary) _audio.PlayModCue(ModAudioCue.UiBoundary);
                AnnounceCreditEntry(entries);
            }
            else if (input.Confirm)
            {
                var entry = entries[_creditsIndex];
                if (entry.ActionButton != null)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Credits activate -> '{entry.Text}'");
                    entry.ActionButton.onClick.Invoke();
                }
                else
                {
                    AnnounceCreditEntry(entries, SpeechPriority.Interrupt);
                }
            }
        }

        private void AnnounceCreditEntry(List<(string Text, Button? ActionButton)> entries, SpeechPriority? priorityOverride = null)
        {
            var e = entries[_creditsIndex];
            bool includeRoles = _settings.AnnounceRolesAndPositions && !_settings.ConciseSpeech;
            string role = (includeRoles && e.ActionButton != null) ? $", {_loc.T("mod.ui.button")}" : string.Empty;
            string pos = includeRoles ? $", {_loc.T("pattern.ratio", _creditsIndex + 1, entries.Count)}" : string.Empty;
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
            SuppressNextFocusAnnouncement = true;
            SetSelection(safe.gameObject);
            _lastSelected = safe.gameObject;
        }

        private void HandleSaveResetScreen(ModInput input)
        {
            var sr = GetActiveSaveReset();
            if (sr == null) return;

            if (input.Cancel)
            {
                sr.OnButtonNoClicked();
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
            _lastAnnouncedLetterPanel = activePanel;

            var paragraphs = new List<string>();
            var tmps = activePanel.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tmps.Length; i++)
            {
                if (tmps[i].GetComponentInParent<Button>() != null) continue;
                string txt = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(txt) && txt != "n" && seen.Add(txt))
                {
                    paragraphs.Add(_loc.TranslateGameText(txt));
                }
            }

            var buttons = GetActiveButtons(activePanel);
            if (buttons.Count > 0)
            {
                SetSelection(buttons[0].gameObject);
                _lastSelected = buttons[0].gameObject;
            }

            if (paragraphs.Count > 0)
            {
                string announcement = _loc.JoinSentences(paragraphs.ToArray());
                _speech.Enqueue(announcement, useQueuedPriority ? SpeechPriority.Queued : SpeechPriority.Interrupt);
                MilkiDeliveryAccessPlugin.LogDebug($"DemoLetter announced ('{activePanel.name}'): {announcement}");
            }
        }

        private void HandleDemoLettersScreen(ModInput input)
        {
            var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
            if (mgr == null || !TEMP_LettersManager.IsActive) return;

            GameObject? activePanel = GetActiveLetterSubpanel(mgr);
            if (activePanel == null) return;

            // If subpanel switched while canvas stayed active, announce the new subpanel once
            if (_lastAnnouncedLetterPanel != activePanel)
            {
                AnnounceAndFocusDemoLetter(useQueuedPriority: false);
            }

            if (input.Cancel)
            {
                DismissActiveLetter(mgr);
                return;
            }

            var buttons = GetActiveButtons(activePanel);
            if (buttons.Count > 0 && (input.Tab || input.ShiftTab || input.Left || input.Right || input.Up || input.Down))
            {
                HandleStandardSelectableScreen(input, ToSelectables(buttons), allowCancel: false, onCancel: null);
                return;
            }

            if (input.Confirm)
            {
                var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                var curBtn = cur != null ? cur.GetComponent<Button>() : null;
                if (curBtn != null && buttons.Contains(curBtn))
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"DemoLetter confirm button -> '{curBtn.gameObject.name}'");
                    if (EventSystem.current != null)
                    {
                        EventSystem.current.SetSelectedGameObject(null);
                    }
                    curBtn.onClick.Invoke();
                }
                else
                {
                    DismissActiveLetter(mgr);
                }
            }
        }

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

        private static void DismissActiveLetter(TEMP_LettersManager mgr)
        {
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
                SuppressNextFocusAnnouncement = true;
                SetSelection(buttons[0].gameObject);
                _lastSelected = buttons[0].gameObject;
            }

            var saveTxt = GameReflection.GetField<TMP_Text>(GameReflection.SettingsUI_TextSaveTime, UIManager.Settings);
            string saveLine = saveTxt != null ? _loc.TranslateGameText(saveTxt.text) : string.Empty;
            string screenName = HelpRegistry.GetScreenName(ScreenId.InGamePauseSettings, _loc);
            string firstLabel = buttons.Count > 0 ? _loc.TranslateGameText(ExtractControlLabel(buttons[0].gameObject)) : string.Empty;
            string msg = _loc.JoinSentences(screenName, saveLine, firstLabel);
            _speech.Enqueue(msg, SpeechPriority.Queued);
        }

        private void HandleInGamePauseScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return;
            var buttons = GetInGamePauseButtons();
            HandleStandardSelectableScreen(input, ToSelectables(buttons), allowCancel: false, onCancel: null);
        }

        // ---- InteractionUI ----

        private void EnsureInteractionFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return;
            var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
            var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);
            var target = (choiceBtn != null && choiceBtn.interactable) ? choiceBtn : cancelBtn;
            if (target != null)
            {
                SuppressNextFocusAnnouncement = true;
                SetSelection(target.gameObject);
                _lastSelected = target.gameObject;
            }
        }

        private void HandleInteractionScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return;

            if (input.Cancel)
            {
                UIManager.Interaction.OnCancelButtonClicked();
                return;
            }

            var list = new List<Selectable>();
            var choiceBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_ChoiceButton);
            var cancelBtn = GetInteractionChoiceUnityButton(GameReflection.InteractionUI_CancelButton);
            if (choiceBtn != null && choiceBtn.gameObject.activeInHierarchy) list.Add(choiceBtn);
            if (cancelBtn != null && cancelBtn.gameObject.activeInHierarchy) list.Add(cancelBtn);

            if (input.Up || input.Down || input.Left || input.Right || input.Tab || input.ShiftTab)
            {
                CycleSelection(list, forward: input.Down || input.Right || input.Tab);
                return;
            }

            if (input.Confirm)
            {
                var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (cancelBtn != null && cur == cancelBtn.gameObject)
                {
                    UIManager.Interaction.OnCancelButtonClicked();
                }
                else if (choiceBtn != null && choiceBtn.interactable)
                {
                    UIManager.Interaction.OnMainChoiceButtonClicked();
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
            }
        }

        private static Button? GetInteractionChoiceUnityButton(System.Reflection.FieldInfo? field)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Interaction == null) return null;
            var icb = GameReflection.GetField<InteractionChoiceButton>(field, UIManager.Interaction);
            if (icb == null) return null;
            return GameReflection.GetField<Button>(GameReflection.InteractionChoiceBtn_Button, icb);
        }

        // ---- DeliveryUI ----

        private void EnsureDeliveryFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null) return;
            var buttons = GetActiveButtons(UIManager.Delivery.gameObject);
            if (buttons.Count > 0)
            {
                SuppressNextFocusAnnouncement = true;
                SetSelection(buttons[0].gameObject);
                _lastSelected = buttons[0].gameObject;
            }
        }

        private void HandleDeliveryScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Delivery == null) return;
            if (input.Confirm || input.Cancel)
            {
                UIManager.Delivery.OnQuitButtonClicked();
            }
        }

        // ---- NightPanel ----

        private void EnsureNightPanelFocus()
        {
            var dn = GameReflection.GetSingleton<DayNightManager>();
            if (dn == null) return;
            var panel = GameReflection.GetField<NightPanel>(GameReflection.DayNight_Panel, dn);
            if (panel == null) return;
            var farmBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepFarmBtn, panel);
            var tentBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepTentBtn, panel);
            GameObject? active = (farmBtn != null && farmBtn.activeSelf) ? farmBtn : tentBtn;
            if (active != null)
            {
                var b = active.GetComponentInChildren<Button>();
                var target = b != null ? b.gameObject : active;
                SuppressNextFocusAnnouncement = true;
                SetSelection(target);
                _lastSelected = target;
            }
        }

        private void HandleNightSummaryScreen(ModInput input)
        {
            if (!input.Confirm) return;
            var dn = GameReflection.GetSingleton<DayNightManager>();
            if (dn == null) return;
            var panel = GameReflection.GetField<NightPanel>(GameReflection.DayNight_Panel, dn);
            if (panel == null) return;

            var farmBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepFarmBtn, panel);
            var tentBtn = GameReflection.GetField<GameObject>(GameReflection.NightPanel_SleepTentBtn, panel);
            if (tentBtn != null && tentBtn.activeSelf)
            {
                panel.OnSleepTentButtonClicked();
            }
            else if (farmBtn != null && farmBtn.activeSelf)
            {
                panel.OnSleepFarmButtonClicked();
            }
        }

        // ---- Shared Selectable Navigation Helpers ----

        private void HandleStandardSelectableScreen(ModInput input, List<Selectable> selectables, bool allowCancel, Action? onCancel)
        {
            if (allowCancel && input.Cancel)
            {
                onCancel?.Invoke();
                return;
            }

            if (selectables.Count == 0)
            {
                if (input.Up || input.Down || input.Left || input.Right || input.Tab || input.Confirm)
                {
                    MilkiDeliveryAccessPlugin.Log?.LogWarning("FocusManager.HandleStandardSelectableScreen: 0 selectables available on input.");
                }
                return;
            }

            if (input.Down || input.Right || input.Tab)
            {
                CycleSelection(selectables, forward: true);
                return;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                CycleSelection(selectables, forward: false);
                return;
            }

            if (input.Confirm)
            {
                var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (cur == null || !selectables.Exists(s => s.gameObject == cur))
                {
                    SetSelection(selectables[0].gameObject);
                    cur = selectables[0].gameObject;
                    _lastSelected = cur;
                }

                var btn = cur.GetComponent<Button>();
                if (btn != null && btn.interactable)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Activate button -> '{cur.name}'");
                    btn.onClick.Invoke();
                    return;
                }
                var tgl = cur.GetComponent<Toggle>();
                if (tgl != null && tgl.interactable)
                {
                    MilkiDeliveryAccessPlugin.LogDebug($"Toggle control -> '{cur.name}'");
                    tgl.isOn = !tgl.isOn;
                    AnnounceGameObject(cur, priorityOverride: SpeechPriority.Interrupt);
                }
            }
        }

        private void CycleSelection(List<Selectable> selectables, bool forward)
        {
            if (selectables.Count == 0) return;
            var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            int idx = selectables.FindIndex(s => s.gameObject == cur);
            int nextIdx = NavigationHelper.StepIndex(idx, forward ? +1 : -1, selectables.Count, _settings.WrapMenus, out bool hitBoundary);
            if (hitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            var target = selectables[nextIdx].gameObject;
            SuppressNextFocusAnnouncement = true;
            SetSelection(target);
            _lastSelected = target;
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

        private static void SetSelection(GameObject target)
        {
            if (EventSystem.current == null || target == null) return;
            EventSystem.current.sendNavigationEvents = false;
            EventSystem.current.SetSelectedGameObject(target);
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
