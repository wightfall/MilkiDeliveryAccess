using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Manages global screen-reader shortcuts (F1, Shift+F1, F2, F3, F4, F5, Ctrl) and the interactive
    /// Shift+F1 Key List &amp; Sound Cues Reference Browser overlay with Group-Heading tree navigation,
    /// global WrapMenus support, and optional silent sound cue previews (AnnounceSoundCuePreview).
    /// </summary>
    internal sealed class HelpBrowserController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly Action<string> _onLanguageChangedPersist;
        private readonly ReferenceBrowserModel _model = new ReferenceBrowserModel();

        private float _savedTimeScale = 1f;
        private GameObject? _savedSelectedObject;
        private int _historyCursor = -1;

        public bool IsOpen => _model.IsOpen;

        public HelpBrowserController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action<string> onLanguageChangedPersist)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onLanguageChangedPersist = onLanguageChangedPersist ?? throw new ArgumentNullException(nameof(onLanguageChangedPersist));
            _model.WrapNavigation = _settings.WrapMenus;
        }

        public void SyncSettings()
        {
            _model.WrapNavigation = _settings.WrapMenus;
        }

        public void CloseIfOpen(bool announce = false)
        {
            if (_model.IsOpen)
            {
                CloseBrowser(announce);
            }
        }

        /// <summary>
        /// Processes global hotkeys (Ctrl, F4, F5, F2, F3, Shift+F1, F1) and Shift+F1 Browser modal input.
        /// Returns true if the Help Browser consumed all input this frame.
        /// </summary>
        public bool HandleGlobalHotkeys(ModInput input, ScreenId currentScreen, Action? beforeOpenBrowser = null)
        {
            // Immediate speech silence + queue clear
            if (input.StopSpeechCtrl)
            {
                _speech.Stop();
            }

            // F4: Cycle language (works anywhere, even inside overlays)
            if (input.LanguageF4)
            {
                string code = _loc.CycleLanguage();
                _settings.Language = code;
                _speech.LanguageCode = code;
                _onLanguageChangedPersist(code);
                _speech.Enqueue(_loc.T("lang.switched", _loc.CurrentLanguageInfo.NativeName), SpeechPriority.High);
                return IsOpen;
            }

            // F5: Explicit manual screen reader backend reconnect
            if (input.ReconnectF5)
            {
                bool ok = _speech.RefreshBackend(onlyIfUnavailableOrFallback: false);
                string msg = ok
                    ? _loc.T("mod.backend_refreshed", _speech.ActiveBackendName)
                    : _loc.T("mod.backend_unavailable");
                _speech.Enqueue(msg, SpeechPriority.High);
                return IsOpen;
            }

            // F2: Repeat last spoken utterance
            if (input.RepeatF2)
            {
                _historyCursor = -1;
                if (!_speech.RepeatLast())
                {
                    _speech.Enqueue(_loc.T("mod.history_empty"), SpeechPriority.Interrupt);
                }
                return IsOpen;
            }

            // F3: Cycle speech history backwards (newest -> oldest)
            if (input.HistoryF3)
            {
                SpeakNextHistoryItem();
                return IsOpen;
            }

            // Shift+F1: Toggle Key List & Sound Cues Browser
            if (input.ShiftF1)
            {
                if (_model.IsOpen)
                {
                    CloseBrowser(announce: true);
                }
                else
                {
                    beforeOpenBrowser?.Invoke();
                    OpenBrowser();
                }
                return true;
            }

            // F1: Context-sensitive help for the exact active screen
            if (input.HelpF1)
            {
                _historyCursor = -1;
                string help = HelpRegistry.GetContextHelp(currentScreen, _loc);
                _speech.Enqueue(help, SpeechPriority.High);
                return IsOpen;
            }

            return false;
        }

        public bool HandleBrowserInput(ModInput input)
        {
            if (!_model.IsOpen)
            {
                return false;
            }

            _model.WrapNavigation = _settings.WrapMenus;

            if (input.Cancel)
            {
                CloseBrowser(announce: true);
                return true;
            }

            if (input.PageDown || input.TabNext)
            {
                EmitMoveResult(_model.NextGroup(_loc));
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                EmitMoveResult(_model.PreviousGroup(_loc));
                return true;
            }

            if (input.Home)
            {
                var res = _model.First(_loc);
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                EmitMoveResult(res, skipBoundaryCue: true);
                return true;
            }

            if (input.End)
            {
                var res = _model.Last(_loc);
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                EmitMoveResult(res, skipBoundaryCue: true);
                return true;
            }

            if (input.Down || input.Right || input.Tab)
            {
                EmitMoveResult(_model.MoveNext(_loc));
                return true;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                EmitMoveResult(_model.MovePrevious(_loc));
                return true;
            }

            if (input.Confirm)
            {
                string msg = _model.Activate(
                    _loc,
                    cue => _audio.PlayReferenceCue(cue),
                    announceCuePreview: _settings.AnnounceSoundCuePreview);

                if (!string.IsNullOrEmpty(msg))
                {
                    _speech.Enqueue(msg, SpeechPriority.Interrupt);
                }
                return true;
            }

            return true;
        }

        public void ForceCloseOnTeardown()
        {
            if (_model.IsOpen)
            {
                _audio.StopPreview();
                Time.timeScale = _savedTimeScale;
                _model.Close(_loc);
                _savedSelectedObject = null;
            }
        }

        private void EmitMoveResult(BrowserMoveResult res, bool skipBoundaryCue = false)
        {
            if (!skipBoundaryCue && res.HitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (!string.IsNullOrEmpty(res.Announcement))
            {
                _speech.Enqueue(
                    res.Announcement,
                    _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }

        private void OpenBrowser()
        {
            _model.WrapNavigation = _settings.WrapMenus;
            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;
            _historyCursor = -1;

            string msg = _model.Open(_loc);
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug("HelpBrowser opened.");
        }

        private void CloseBrowser(bool announce)
        {
            _audio.StopPreview();
            string msg = _model.Close(_loc);
            Time.timeScale = _savedTimeScale;

            if (EventSystem.current != null && _savedSelectedObject != null && _savedSelectedObject.activeInHierarchy)
            {
                EventSystem.current.SetSelectedGameObject(_savedSelectedObject);
            }
            _savedSelectedObject = null;

            if (announce)
            {
                _speech.Enqueue(msg, SpeechPriority.Interrupt);
            }
            MilkiDeliveryAccessPlugin.LogDebug("HelpBrowser closed.");
        }

        private void SpeakNextHistoryItem()
        {
            var history = _speech.GetHistory();
            if (history.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.history_empty"), SpeechPriority.Interrupt);
                return;
            }

            if (_historyCursor < 0 || _historyCursor >= history.Count)
            {
                _historyCursor = history.Count - 1;
            }
            else
            {
                _historyCursor = (_historyCursor - 1 + history.Count) % history.Count;
            }

            int displayIndex = history.Count - _historyCursor;
            string item = history[_historyCursor];
            _speech.Enqueue(_loc.T("mod.history_item", displayIndex, history.Count, item), SpeechPriority.High);
        }
    }
}
