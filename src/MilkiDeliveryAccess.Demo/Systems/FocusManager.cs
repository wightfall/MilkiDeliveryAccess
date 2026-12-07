using System.Collections.Generic;
using System.Text;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Guarantees zero focus issues across standard UI screens:
    /// MainMenu, Settings (incl. SettingBars, TMP_Dropdown, Toggles), Credits, SaveResetModal,
    /// DemoLetters (TEMP_LettersManager), InGamePauseSettings, InteractionPopup, DeliveryReceipt, and NightSummary.
    /// Monitors EventSystem.current.currentSelectedGameObject and speaks translated role/state/value/tooltip.
    /// </summary>
    internal sealed class FocusManager
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;

        private GameObject? _lastSelected;
        private string? _lastDropdownOption;
        private int _creditsIndex;
        private int _settingsIndex;

        public bool SuppressNextFocusAnnouncement { get; set; }

        public FocusManager(PrismSpeechService speech, LocalizationManager loc, AudioBeaconSystem audio)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
        }

        public void OnScreenChanged(ScreenId screen)
        {
            _lastSelected = null;
            _creditsIndex = 0;
            _settingsIndex = 0;

            switch (screen)
            {
                case ScreenId.MainMenu:
                    EnsureMainMenuFocus();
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
                    AnnounceAndFocusDemoLetter();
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
                    if (input.GamepadSouth && Singleton<UIManager>.HasInstance && UIManager.Dialogue != null)
                    {
                        UIManager.Dialogue.ProgressDialogueWithInput();
                    }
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
                // Also watch dropdown value changes while open
                if (current != null)
                {
                    var dd = current.GetComponent<TMP_Dropdown>();
                    if (dd != null && dd.captionText != null)
                    {
                        string opt = dd.captionText.text ?? string.Empty;
                        if (opt != _lastDropdownOption)
                        {
                            _lastDropdownOption = opt;
                            _speech.Output(_loc.T("mod.ui.dropdown", _loc.TranslateGameText(opt)), interrupt: true);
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

        public void AnnounceGameObject(GameObject go, int index = -1, int total = -1)
        {
            if (go == null) return;

            string label = ExtractControlLabel(go);
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(label))
            {
                sb.Append(_loc.TranslateGameText(label));
            }
            else
            {
                sb.Append(go.name);
            }

            var toggle = go.GetComponent<Toggle>();
            var dropdown = go.GetComponent<TMP_Dropdown>();
            var button = go.GetComponent<Button>();
            var selectable = go.GetComponent<Selectable>();

            if (toggle != null)
            {
                sb.Append(", ").Append(_loc.T(toggle.isOn ? "mod.ui.toggle_on" : "mod.ui.toggle_off"));
            }
            else if (dropdown != null)
            {
                string val = dropdown.captionText != null ? dropdown.captionText.text : string.Empty;
                _lastDropdownOption = val;
                sb.Append(", ").Append(_loc.T("mod.ui.dropdown", _loc.TranslateGameText(val)));
            }
            else if (button != null)
            {
                sb.Append(", ").Append(_loc.T("mod.ui.button"));
            }

            if (selectable != null && !selectable.interactable)
            {
                sb.Append(", ").Append(_loc.T("mod.ui.disabled"));
            }

            if (index >= 0 && total > 0)
            {
                sb.Append(", ").Append(_loc.T("pattern.ratio", index + 1, total));
            }

            string tooltip = GameReflection.GetTooltipText(go);
            if (!string.IsNullOrEmpty(tooltip) && !string.Equals(tooltip, label, System.StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(". ").Append(_loc.T("mod.ui.tooltip", _loc.TranslateGameText(tooltip)));
            }

            _speech.Output(sb.ToString(), interrupt: true);
        }

        private static string ExtractControlLabel(GameObject go)
        {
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

            // Fallback to parent sibling label (e.g. toggle or slider whose label is a sibling)
            if (go.transform.parent != null)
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

        public void EnsureMainMenuFocus()
        {
            var list = GetMainMenuSelectables();
            if (list.Count > 0 && EventSystem.current != null)
            {
                SetSelection(list[0].gameObject);
            }
        }

        private static List<Selectable> GetMainMenuSelectables()
        {
            var result = new List<Selectable>();
            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu == null) return result;

            var panelMain = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelMain, mainMenu);
            if (panelMain != null)
            {
                var arr = GameReflection.GetField<Selectable[]>(GameReflection.MenuPanel_Selectables, panelMain);
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] != null && arr[i].gameObject.activeInHierarchy && arr[i].interactable)
                        {
                            result.Add(arr[i]);
                        }
                    }
                }
            }

            // Also include any active Wishlist button in MainMenuManager if not in _selectables
            var allButtons = mainMenu.GetComponentsInChildren<Button>(includeInactive: false);
            for (int i = 0; i < allButtons.Length; i++)
            {
                var b = allButtons[i];
                if (b != null && b.interactable && !result.Contains(b) && b.gameObject.activeInHierarchy)
                {
                    string lbl = ExtractControlLabel(b.gameObject);
                    if (lbl.IndexOf("Wishlist", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.Add(b);
                    }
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
            AnnounceSettingsRow(panel, GetSettingsRows(panel));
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
                if (_settingsIndex + 1 < rows.Count) _settingsIndex++;
                else { _settingsIndex = 0; _audio.PlayModCue(ModAudioCue.UiBoundary); }
                AnnounceSettingsRow(panel, rows);
                return;
            }

            if (input.Up || input.ShiftTab)
            {
                if (_settingsIndex > 0) _settingsIndex--;
                else { _settingsIndex = rows.Count - 1; _audio.PlayModCue(ModAudioCue.UiBoundary); }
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
                            int next = (dd.value + 1) % dd.options.Count;
                            dd.value = next;
                            dd.RefreshShownValue();
                            panel.OnResolutionDropdownValueSelected(next);
                            AnnounceSettingsRow(panel, rows);
                        }
                        else if (input.Left || input.KeyMinus)
                        {
                            int prev = (dd.value - 1 + dd.options.Count) % dd.options.Count;
                            dd.value = prev;
                            dd.RefreshShownValue();
                            panel.OnResolutionDropdownValueSelected(prev);
                            AnnounceSettingsRow(panel, rows);
                        }
                        else if (input.Confirm)
                        {
                            AnnounceSettingsRow(panel, rows);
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
                        AnnounceSettingsRow(panel, rows);
                    }
                    break;
                }
                case SettingsRowKind.MusicVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        panel.OnMusicDownClicked();
                        AnnounceSettingsRow(panel, rows);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        panel.OnMusicUpClicked();
                        AnnounceSettingsRow(panel, rows);
                    }
                    break;
                }
                case SettingsRowKind.SoundsVolume:
                {
                    if (input.Left || input.KeyMinus)
                    {
                        panel.OnSoundsDownClicked();
                        AnnounceSettingsRow(panel, rows);
                    }
                    else if (input.Right || input.KeyPlus || input.Confirm)
                    {
                        panel.OnSoundsUpClicked();
                        AnnounceSettingsRow(panel, rows);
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
                        AnnounceSettingsRow(panel, rows);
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
                        AnnounceSettingsRow(panel, rows);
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

        private void AnnounceSettingsRow(MenuPanelSettings panel, List<SettingsRowKind> rows)
        {
            if (_settingsIndex < 0 || _settingsIndex >= rows.Count) return;
            var row = rows[_settingsIndex];
            var levels = GameReflection.GetField<float[]>(GameReflection.SettingsPanel_VolumeLevels, panel);
            int maxLvl = levels != null && levels.Length > 0 ? levels.Length - 1 : 4;

            string text;
            switch (row)
            {
                case SettingsRowKind.Resolution:
                {
                    var dd = GameReflection.GetField<TMP_Dropdown>(GameReflection.SettingsPanel_ResolutionDropdown, panel);
                    string cur = dd != null && dd.captionText != null ? dd.captionText.text : "";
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
                    text = $"{_loc.TranslateGameText("Reset Save")}, {_loc.T("mod.ui.button")}";
                    break;
                default:
                    text = $"{_loc.TranslateGameText("Back")}, {_loc.T("mod.ui.button")}";
                    break;
            }

            _speech.Output($"{text}, {_loc.T("pattern.ratio", _settingsIndex + 1, rows.Count)}", interrupt: true);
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
            var seen = new HashSet<string>();
            for (int i = 0; i < tmps.Length; i++)
            {
                string raw = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (string.IsNullOrEmpty(raw) || raw == "n" || raw == "New Text") continue;
                var btn = tmps[i].GetComponentInParent<Button>();
                string translated = _loc.TranslateGameText(raw);
                if (seen.Add(translated))
                {
                    list.Add((translated, btn != null && btn.interactable ? btn : null));
                }
            }
            return list;
        }

        private void AnnounceCreditsScreen()
        {
            var credits = GetActiveCreditsPanel();
            if (credits == null) return;
            var entries = GetCreditsEntries(credits);
            _creditsIndex = 0;
            if (entries.Count > 0)
            {
                AnnounceCreditEntry(entries);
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
                if (_creditsIndex + 1 < entries.Count) _creditsIndex++;
                else { _creditsIndex = 0; _audio.PlayModCue(ModAudioCue.UiBoundary); }
                AnnounceCreditEntry(entries);
            }
            else if (input.Up || input.ShiftTab)
            {
                if (_creditsIndex > 0) _creditsIndex--;
                else { _creditsIndex = entries.Count - 1; _audio.PlayModCue(ModAudioCue.UiBoundary); }
                AnnounceCreditEntry(entries);
            }
            else if (input.Confirm)
            {
                var entry = entries[_creditsIndex];
                if (entry.ActionButton != null)
                {
                    entry.ActionButton.onClick.Invoke();
                }
                else
                {
                    AnnounceCreditEntry(entries);
                }
            }
        }

        private void AnnounceCreditEntry(List<(string Text, Button? ActionButton)> entries)
        {
            var e = entries[_creditsIndex];
            string role = e.ActionButton != null ? $", {_loc.T("mod.ui.button")}" : string.Empty;
            _speech.Output($"{e.Text}{role}, {_loc.T("pattern.ratio", _creditsIndex + 1, entries.Count)}", interrupt: true);
        }

        // ---- Save Reset Modal ----

        private SaveReset? GetActiveSaveReset()
        {
            if (!ScreenDetector.IsSaveResetOpen) return null;
            return Object.FindFirstObjectByType<SaveReset>();
        }

        private void EnsureSaveResetFocus()
        {
            var sr = GetActiveSaveReset();
            if (sr == null) return;
            var buttons = GetActiveButtons(sr.gameObject);
            if (buttons.Count > 0)
            {
                // Default focus on "No!" (safe default) if found, otherwise first button
                var safe = buttons.Find(b => ExtractControlLabel(b.gameObject).IndexOf("No", System.StringComparison.OrdinalIgnoreCase) >= 0) ?? buttons[0];
                SuppressNextFocusAnnouncement = true;
                SetSelection(safe.gameObject);
            }
            _speech.Output(_loc.T("mod.ui.save_reset_step1"), interrupt: true);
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

            var buttons = GetActiveButtons(sr.gameObject);
            HandleStandardSelectableScreen(input, ToSelectables(buttons), allowCancel: false, onCancel: null);
        }

        // ---- Demo Letters / Popups Overlay (TEMP_LettersManager) ----

        public void AnnounceAndFocusDemoLetter()
        {
            var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
            if (mgr == null || !TEMP_LettersManager.IsActive) return;

            GameObject? activePanel = GetActiveLetterSubpanel(mgr);
            if (activePanel == null) return;

            var sb = new StringBuilder();
            var tmps = activePanel.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var seen = new HashSet<string>();
            for (int i = 0; i < tmps.Length; i++)
            {
                if (tmps[i].GetComponentInParent<Button>() != null) continue;
                string txt = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(txt) && txt != "n" && seen.Add(txt))
                {
                    if (sb.Length > 0) sb.Append(" ");
                    sb.Append(_loc.TranslateGameText(txt));
                }
            }

            var buttons = GetActiveButtons(activePanel);
            if (buttons.Count > 0)
            {
                SuppressNextFocusAnnouncement = true;
                SetSelection(buttons[0].gameObject);
            }

            if (sb.Length > 0)
            {
                _speech.Output(sb.ToString(), interrupt: true);
            }
        }

        private void HandleDemoLettersScreen(ModInput input)
        {
            var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
            if (mgr == null || !TEMP_LettersManager.IsActive) return;

            GameObject? activePanel = GetActiveLetterSubpanel(mgr);
            if (activePanel == null) return;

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

        private void EnsureInGamePauseFocus()
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return;
            var buttons = GetActiveButtons(UIManager.Settings.gameObject);
            if (buttons.Count > 0)
            {
                SuppressNextFocusAnnouncement = true;
                SetSelection(buttons[0].gameObject);
            }

            var saveTxt = GameReflection.GetField<TMP_Text>(GameReflection.SettingsUI_TextSaveTime, UIManager.Settings);
            string saveLine = saveTxt != null ? _loc.TranslateGameText(saveTxt.text) : string.Empty;
            string screenName = HelpRegistry.GetScreenName(ScreenId.InGamePauseSettings, _loc);
            string firstLabel = buttons.Count > 0 ? _loc.TranslateGameText(ExtractControlLabel(buttons[0].gameObject)) : string.Empty;
            _speech.Output($"{screenName}. {saveLine}. {firstLabel}".Trim(), interrupt: true);
        }

        private void HandleInGamePauseScreen(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Settings == null) return;
            var buttons = GetActiveButtons(UIManager.Settings.gameObject);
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
                    _speech.Output(_loc.T("mod.ui.cannot_afford"), interrupt: true);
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
                SuppressNextFocusAnnouncement = true;
                SetSelection(b != null ? b.gameObject : active);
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

        private void HandleStandardSelectableScreen(ModInput input, List<Selectable> selectables, bool allowCancel, System.Action? onCancel)
        {
            if (allowCancel && input.Cancel)
            {
                onCancel?.Invoke();
                return;
            }

            if (selectables.Count == 0) return;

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
                }

                var btn = cur.GetComponent<Button>();
                if (btn != null && btn.interactable)
                {
                    btn.onClick.Invoke();
                    return;
                }
                var tgl = cur.GetComponent<Toggle>();
                if (tgl != null && tgl.interactable)
                {
                    tgl.isOn = !tgl.isOn;
                    AnnounceGameObject(cur);
                }
            }
        }

        private void CycleSelection(List<Selectable> selectables, bool forward)
        {
            if (selectables.Count == 0) return;
            var cur = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            int idx = selectables.FindIndex(s => s.gameObject == cur);
            if (idx < 0)
            {
                idx = forward ? 0 : selectables.Count - 1;
            }
            else
            {
                int next = forward ? idx + 1 : idx - 1;
                if (next < 0)
                {
                    next = selectables.Count - 1;
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                }
                else if (next >= selectables.Count)
                {
                    next = 0;
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                }
                idx = next;
            }

            var target = selectables[idx].gameObject;
            SuppressNextFocusAnnouncement = true;
            SetSelection(target);
            AnnounceGameObject(target, idx, selectables.Count);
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
