using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Manages global screen-reader shortcuts (F1, Shift+F1, F2, F3, F4, F5, Ctrl) and the interactive
    /// Shift+F1 Key List &amp; Sound Cues Browser overlay (pausing Time.timeScale and preserving EventSystem focus).
    /// </summary>
    internal sealed class HelpBrowserController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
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
            Action<string> onLanguageChangedPersist)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _onLanguageChangedPersist = onLanguageChangedPersist;
        }

        /// <summary>
        /// Processes global hotkeys. Returns true if the Help Browser consumed all input this frame.
        /// </summary>
        public bool HandleInput(ModInput input, ScreenId currentScreen)
        {
            // Immediate speech silence
            if (input.StopSpeechCtrl)
            {
                _speech.Stop();
            }

            // F4: Cycle language (works anywhere, even inside Help Browser)
            if (input.LanguageF4)
            {
                string code = _loc.CycleLanguage();
                _onLanguageChangedPersist(code);
                _speech.Output(_loc.T("lang.switched", _loc.CurrentLanguageInfo.NativeName), interrupt: true);
                return IsOpen;
            }

            // F5: Reconnect screen reader backend
            if (input.ReconnectF5)
            {
                bool ok = _speech.RefreshBackend();
                string msg = ok
                    ? _loc.T("mod.backend_refreshed", _speech.ActiveBackendName)
                    : _loc.T("mod.backend_unavailable");
                _speech.Output(msg, interrupt: true);
                return IsOpen;
            }

            // F2: Repeat last spoken utterance
            if (input.RepeatF2)
            {
                _historyCursor = -1;
                if (!_speech.RepeatLast())
                {
                    _speech.Output(_loc.T("mod.history_empty"), interrupt: true);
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
                    CloseBrowser();
                }
                else
                {
                    OpenBrowser();
                }
                return true;
            }

            // F1: Context-sensitive help for the exact active screen
            if (input.HelpF1)
            {
                _historyCursor = -1;
                string help = HelpRegistry.GetContextHelp(currentScreen, _loc);
                _speech.Output(help, interrupt: true);
                return IsOpen;
            }

            if (!_model.IsOpen)
            {
                return false;
            }

            // Help Browser modal navigation (consumes all inputs while open)
            if (input.Cancel)
            {
                CloseBrowser();
                return true;
            }

            if (input.PageDown || input.TabNext)
            {
                _model.NextGroup();
                _speech.Output($"{_model.FormatCurrentGroupAnnouncement(_loc)} {_model.FormatCurrentEntryAnnouncement(_loc)}", interrupt: true);
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                _model.PreviousGroup();
                _speech.Output($"{_model.FormatCurrentGroupAnnouncement(_loc)} {_model.FormatCurrentEntryAnnouncement(_loc)}", interrupt: true);
                return true;
            }

            if (input.Home)
            {
                _model.First();
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                _speech.Output(_model.FormatCurrentEntryAnnouncement(_loc), interrupt: true);
                return true;
            }

            if (input.End)
            {
                _model.Last();
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                _speech.Output(_model.FormatCurrentEntryAnnouncement(_loc), interrupt: true);
                return true;
            }

            if (input.Down || input.Right || input.Tab)
            {
                bool changedGroup = _model.MoveNext();
                if (changedGroup)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    _speech.Output($"{_model.FormatCurrentGroupAnnouncement(_loc)} {_model.FormatCurrentEntryAnnouncement(_loc)}", interrupt: true);
                }
                else
                {
                    _speech.Output(_model.FormatCurrentEntryAnnouncement(_loc), interrupt: true);
                }
                return true;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                bool changedGroup = _model.MovePrevious();
                if (changedGroup)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    _speech.Output($"{_model.FormatCurrentGroupAnnouncement(_loc)} {_model.FormatCurrentEntryAnnouncement(_loc)}", interrupt: true);
                }
                else
                {
                    _speech.Output(_model.FormatCurrentEntryAnnouncement(_loc), interrupt: true);
                }
                return true;
            }

            if (input.Confirm)
            {
                string msg = _model.Activate(_loc, cue => _audio.PlayReferenceCue(cue));
                _speech.Output(msg, interrupt: true);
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
            }
        }

        private void OpenBrowser()
        {
            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;
            _historyCursor = -1;

            string msg = _model.Open(_loc);
            _speech.Output(msg, interrupt: true);
        }

        private void CloseBrowser()
        {
            _audio.StopPreview();
            string msg = _model.Close(_loc);
            Time.timeScale = _savedTimeScale;

            if (EventSystem.current != null && _savedSelectedObject != null && _savedSelectedObject.activeInHierarchy)
            {
                EventSystem.current.SetSelectedGameObject(_savedSelectedObject);
            }
            _savedSelectedObject = null;
            _speech.Output(msg, interrupt: true);
        }

        private void SpeakNextHistoryItem()
        {
            var history = _speech.GetHistory();
            if (history.Count == 0)
            {
                _speech.Output(_loc.T("mod.history_empty"), interrupt: true);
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
            // Speak without polluting history ordering awkwardly (Speak/Output still works cleanly)
            _speech.Output(_loc.T("mod.history_item", displayIndex, history.Count, item), interrupt: true);
        }
    }
}
