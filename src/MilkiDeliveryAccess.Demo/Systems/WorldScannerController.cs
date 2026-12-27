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
    /// Accessible F7 World Scanner overlay controller backed by <see cref="WorldScannerModel"/>.
    /// Lists and filters nearby location interactables by category, allows jumping/interacting directly,
    /// and syncs category selection &amp; wrapping with <see cref="ModSettingsData"/>.
    /// </summary>
    internal sealed class WorldScannerController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly WorldScannerModel _model;
        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private readonly Action _onCategoryPersisted;
        private readonly Action<GameObject?, bool>? _onRestoreFocus;

        private float _savedTimeScale = 1f;
        private GameObject? _savedSelectedObject;

        public bool IsOpen { get; private set; }
        public WorldScannerModel Model => _model;

        public WorldScannerController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action onCategoryPersisted,
            Action<GameObject?, bool>? onRestoreFocus = null)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onCategoryPersisted = onCategoryPersisted ?? throw new ArgumentNullException(nameof(onCategoryPersisted));
            _onRestoreFocus = onRestoreFocus;

            _model = new WorldScannerModel(_settings.ScannerCategory, _settings.WrapMenus, _settings.EffectiveAnnouncePositions);
        }

        public void SyncSettings()
        {
            _model.WrapNavigation = _settings.WrapMenus;
            _model.AnnouncePositions = _settings.EffectiveAnnouncePositions;
            _model.AnnounceFirstLetterNoMatch = _settings.AnnounceFirstLetterNoMatch;
            if (_model.ActiveCategory != _settings.ScannerCategory)
            {
                _model.SetCategory(_settings.ScannerCategory);
            }
        }

        public bool TryOpen(WorldNavigationController worldNav)
        {
            if (!_settings.ScannerEnabled)
            {
                _speech.Enqueue(_loc.T("scanner.disabled"), SpeechPriority.Interrupt);
                return false;
            }

            if (IsOpen) return true;

            _firstLetter.Reset();
            SyncSettings();
            var entries = worldNav.BuildScannerEntries();
            _model.UpdateEntries(entries, sortLeftToRight: true);

            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;
            IsOpen = true;

            _audio.PlayModCue(ModAudioCue.UiActivate);
            string msg = _model.FormatOpenAnnouncement(_loc);
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug($"WorldScanner opened: category={_model.ActiveCategory}, filtered={_model.FilteredEntries.Count}, total={_model.AllEntries.Count}.");
            return true;
        }

        /// <summary>The entries hold finished text, so build them again. The selected one stays selected.</summary>
        public void OnLanguageChanged(WorldNavigationController worldNav)
        {
            if (IsOpen)
            {
                _model.UpdateEntries(worldNav.BuildScannerEntries(), sortLeftToRight: true);
            }
        }

        public void Close(bool announce = false)
        {
            if (!IsOpen) return;

            _firstLetter.Reset();
            IsOpen = false;
            Time.timeScale = _savedTimeScale;

            var saved = _savedSelectedObject;
            _savedSelectedObject = null;

            if (announce)
            {
                _audio.PlayModCue(ModAudioCue.UiClose);
                _speech.Enqueue(_loc.T("screen.GameplayStopped.name"), SpeechPriority.Interrupt);
            }

            _onRestoreFocus?.Invoke(saved, false);
            MilkiDeliveryAccessPlugin.LogDebug("WorldScanner closed.");
        }

        public void ForceCloseOnTeardown()
        {
            _firstLetter.Reset();
            if (IsOpen)
            {
                IsOpen = false;
                Time.timeScale = _savedTimeScale;
                _savedSelectedObject = null;
            }
        }

        public bool HandleInput(ModInput input, WorldNavigationController worldNav)
        {
            if (!IsOpen)
            {
                return false;
            }

            _model.WrapNavigation = _settings.WrapMenus;
            _model.AnnouncePositions = _settings.EffectiveAnnouncePositions;
            _model.AnnounceFirstLetterNoMatch = _settings.AnnounceFirstLetterNoMatch;

            if (input.Cancel || input.WorldScannerF7 || input.GamepadScannerToggle)
            {
                Close(announce: true);
                return true;
            }

            if (input.PageDown || input.TabNext)
            {
                _firstLetter.Reset();
                var res = _model.NextCategory(_loc);
                PersistCategoryIfChanged(res);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                _firstLetter.Reset();
                var res = _model.PreviousCategory(_loc);
                PersistCategoryIfChanged(res);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                var res = _model.NextItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                var res = _model.PreviousItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                var res = _model.FirstItem(_loc);
                EmitResult(res, worldNav, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                var res = _model.LastItem(_loc);
                EmitResult(res, worldNav, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.CtrlKeyB || (!_settings.FirstLetterNavigation && input.KeyB) || input.GamepadNorth || input.GamepadBeaconToggle)
            {
                _firstLetter.Reset();
                var cur = _model.CurrentEntry;
                if (cur == null)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    _speech.Enqueue(_model.FormatCurrentAnnouncement(_loc), SpeechPriority.Interrupt);
                    return true;
                }
                worldNav.SelectById(cur.Id);
                worldNav.ToggleBeaconFromOutside();
                return true;
            }

            if (input.Confirm || (!_settings.FirstLetterNavigation && input.KeyE))
            {
                _firstLetter.Reset();
                var cur = _model.CurrentEntry;
                if (cur != null)
                {
                    Close(announce: false);
                    worldNav.SelectAndInteractById(cur.Id);
                }
                else
                {
                    _speech.Enqueue(_model.FormatCurrentAnnouncement(_loc), SpeechPriority.Interrupt);
                }
                return true;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var steps = FirstLetterHelper.CollectSearchSteps(_firstLetter, input);
                ScannerMoveResult? lastResult = null;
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
                        finalRes = new ScannerMoveResult(finalRes.Announcement, finalRes.Entry, finalRes.Category, finalRes.Moved, finalRes.HitBoundary, wrapped: true);
                    }
                    EmitFirstLetterResult(finalRes, lastQuery, worldNav);
                }
                return true;
            }

            return true;
        }

        private void PersistCategoryIfChanged(ScannerMoveResult res)
        {
            if (_settings.ScannerCategory != res.Category)
            {
                _settings.ScannerCategory = res.Category;
                _onCategoryPersisted();
            }
        }

        private void EmitResult(ScannerMoveResult res, WorldNavigationController worldNav, bool playBoundaryIfNotMoved = false)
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

            if (atBoundary && !res.Moved && _model.FilteredEntries.Count > 0)
            {
                return;
            }

            if (res.Entry != null)
            {
                worldNav.SelectById(res.Entry.Id);
            }

            if (!string.IsNullOrEmpty(res.Announcement))
            {
                _speech.Enqueue(
                    res.Announcement,
                    _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }

        private void EmitFirstLetterResult(ScannerMoveResult res, string query, WorldNavigationController worldNav)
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

            if (res.HitBoundary && !res.Moved && _model.FilteredEntries.Count > 0)
            {
                return;
            }

            if (isNoMatch && !_settings.AnnounceFirstLetterNoMatch)
            {
                return;
            }

            if (!isNoMatch && !res.HitBoundary && res.Entry != null)
            {
                worldNav.SelectById(res.Entry.Id);
            }

            if (!string.IsNullOrEmpty(res.Announcement))
            {
                _speech.Enqueue(
                    res.Announcement,
                    _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }
    }
}
