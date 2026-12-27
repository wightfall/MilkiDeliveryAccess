using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Manages global screen-reader shortcuts (F1, Shift+F1, F2, F4, F5, Ctrl) and the interactive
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
        private readonly Action<GameObject?, bool>? _onRestoreFocus;
        private readonly ReferenceBrowserModel _model = new ReferenceBrowserModel();
        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();

        private float _savedTimeScale = 1f;
        private GameObject? _savedSelectedObject;

        public bool IsOpen => _model.IsOpen;

        public HelpBrowserController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action<string> onLanguageChangedPersist,
            Action<GameObject?, bool>? onRestoreFocus = null)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onLanguageChangedPersist = onLanguageChangedPersist ?? throw new ArgumentNullException(nameof(onLanguageChangedPersist));
            _onRestoreFocus = onRestoreFocus;
            SyncSettings();
        }

        public void SyncSettings()
        {
            _model.WrapNavigation = _settings.WrapMenus;
            _model.AnnouncePositions = _settings.EffectiveAnnouncePositions;
            _model.AnnounceDescriptions = _settings.EffectiveAnnounceModDescriptions;
            _model.AnnounceHints = _settings.EffectiveAnnounceModHints;
            _model.AnnounceFirstLetterNoMatch = _settings.AnnounceFirstLetterNoMatch;
        }

        public void CloseIfOpen(bool announce = false)
        {
            if (_model.IsOpen)
            {
                CloseBrowser(announce);
            }
        }

        /// <summary>
        /// Processes global hotkeys (Ctrl, F4, F5, F2, Shift+F1, F1) and Shift+F1 Browser modal input.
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
                string msg = !ok
                    ? _loc.T("mod.backend_unavailable")
                    : _loc.T(
                        _speech.IsScreenReaderBackend ? "mod.backend_refreshed" : "mod.backend_windows_voice",
                        _speech.ActiveBackendName);
                _speech.Enqueue(msg, SpeechPriority.High);
                return IsOpen;
            }

            // F2: Repeat last spoken utterance
            if (input.RepeatF2)
            {
                if (!_speech.RepeatLast())
                {
                    _speech.Enqueue(_loc.T("mod.repeat_empty"), SpeechPriority.Interrupt);
                }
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

            SyncSettings();

            if (input.Cancel)
            {
                CloseBrowser(announce: true);
                return true;
            }

            if (input.PageDown || input.TabNext)
            {
                _firstLetter.Reset();
                EmitMoveResult(_model.NextGroup(_loc));
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                _firstLetter.Reset();
                EmitMoveResult(_model.PreviousGroup(_loc));
                return true;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                var res = _model.First(_loc);
                EmitMoveResult(res, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                var res = _model.Last(_loc);
                EmitMoveResult(res, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                EmitMoveResult(_model.MoveNext(_loc));
                return true;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                EmitMoveResult(_model.MovePrevious(_loc));
                return true;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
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

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var steps = FirstLetterHelper.CollectSearchSteps(_firstLetter, input);
                BrowserMoveResult? lastResult = null;
                string lastQuery = string.Empty;
                bool anyWrapped = false;
                for (int i = 0; i < steps.Count; i++)
                {
                    lastQuery = steps[i].Query;
                    lastResult = _model.FindFirstLetter(steps[i].Query, _loc, steps[i].CycleFromNext);
                    if (lastResult.Value.Wrapped) anyWrapped = true;
                }

                if (lastResult.HasValue)
                {
                    var finalRes = lastResult.Value;
                    if (anyWrapped && !finalRes.Wrapped)
                    {
                        finalRes = new BrowserMoveResult(finalRes.Announcement, finalRes.Moved, finalRes.HitBoundary, finalRes.ChangedGroup, wrapped: true);
                    }
                    EmitFirstLetterResult(finalRes, lastQuery);
                }
                return true;
            }

            return true;
        }

        public void ForceCloseOnTeardown()
        {
            _firstLetter.Reset();
            if (_model.IsOpen)
            {
                _audio.StopPreview();
                Time.timeScale = _savedTimeScale;
                _model.Close(_loc);
                _savedSelectedObject = null;
            }
        }

        private void EmitMoveResult(BrowserMoveResult res, bool playBoundaryIfNotMoved = false)
        {
            bool atBoundary = res.HitBoundary || (playBoundaryIfNotMoved && !res.Moved);
            if (res.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (atBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (atBoundary && !res.Moved)
            {
                return;
            }

            if (!string.IsNullOrEmpty(res.Announcement))
            {
                _speech.Enqueue(
                    res.Announcement,
                    _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }

        private void EmitFirstLetterResult(BrowserMoveResult res, string query)
        {
            string expectedNoMatch = query.Length > 0
                ? TextSanitizer.NormalizeForSpeech(_loc.T("mod.first_letter.no_match", query), _loc.CurrentLanguage)
                : string.Empty;
            bool isNoMatch = !res.Moved && !res.HitBoundary && !res.Wrapped
                && (string.IsNullOrEmpty(res.Announcement)
                    || (expectedNoMatch.Length > 0
                        && string.Equals(res.Announcement, expectedNoMatch, StringComparison.Ordinal)));

            if (res.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (res.HitBoundary || isNoMatch)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (res.HitBoundary && !res.Moved)
            {
                return;
            }

            if (isNoMatch && !_settings.AnnounceFirstLetterNoMatch)
            {
                return;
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
            _firstLetter.Reset();
            SyncSettings();
            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;

            _audio.PlayModCue(ModAudioCue.UiActivate);
            string msg = _model.Open(_loc);
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug("HelpBrowser opened.");
        }

        private void CloseBrowser(bool announce)
        {
            _firstLetter.Reset();
            _audio.StopPreview();
            string msg = _model.Close(_loc);
            Time.timeScale = _savedTimeScale;

            var saved = _savedSelectedObject;
            _savedSelectedObject = null;

            if (announce)
            {
                _audio.PlayModCue(ModAudioCue.UiClose);
                _speech.Enqueue(msg, SpeechPriority.Interrupt);
            }

            _onRestoreFocus?.Invoke(saved, announce);
            MilkiDeliveryAccessPlugin.LogDebug("HelpBrowser closed.");
        }
    }
}
