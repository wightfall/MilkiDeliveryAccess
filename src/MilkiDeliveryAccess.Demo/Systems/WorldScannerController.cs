using System;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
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
        private readonly Action _onCategoryPersisted;

        private float _savedTimeScale = 1f;
        private GameObject? _savedSelectedObject;

        public bool IsOpen { get; private set; }
        public WorldScannerModel Model => _model;

        public WorldScannerController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action onCategoryPersisted)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _onCategoryPersisted = onCategoryPersisted ?? throw new ArgumentNullException(nameof(onCategoryPersisted));

            _model = new WorldScannerModel(_settings.ScannerCategory, _settings.WrapMenus);
        }

        public void SyncSettings()
        {
            _model.WrapNavigation = _settings.WrapMenus;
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

            SyncSettings();
            var entries = worldNav.BuildScannerEntries();
            _model.UpdateEntries(entries, sortLeftToRight: true);

            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;
            IsOpen = true;

            bool includePos = _settings.AnnounceRolesAndPositions && !_settings.ConciseSpeech;
            string summary = _model.FormatAreaSummary(_loc);
            string current = _model.FilteredEntries.Count > 0
                ? _model.FormatCurrentAnnouncement(_loc, includePosition: includePos)
                : string.Empty;

            string msg = _loc.JoinSentences(summary, current);
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug($"WorldScanner opened: category={_model.ActiveCategory}, filtered={_model.FilteredEntries.Count}, total={_model.AllEntries.Count}.");
            return true;
        }

        public void Close(bool announce = false)
        {
            if (!IsOpen) return;

            IsOpen = false;
            Time.timeScale = _savedTimeScale;

            if (EventSystem.current != null && _savedSelectedObject != null && _savedSelectedObject.activeInHierarchy)
            {
                EventSystem.current.SetSelectedGameObject(_savedSelectedObject);
            }
            _savedSelectedObject = null;

            if (announce)
            {
                _speech.Enqueue(_loc.T("screen.GameplayStopped.name"), SpeechPriority.Interrupt);
            }
            MilkiDeliveryAccessPlugin.LogDebug("WorldScanner closed.");
        }

        public void ForceCloseOnTeardown()
        {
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

            if (input.Cancel || input.WorldScannerF7)
            {
                Close(announce: true);
                return true;
            }

            if (input.PageDown || input.TabNext)
            {
                var res = _model.NextCategory(_loc);
                PersistCategoryIfChanged(res);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                var res = _model.PreviousCategory(_loc);
                PersistCategoryIfChanged(res);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Down || input.Right || input.Tab || input.Period)
            {
                var res = _model.NextItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Up || input.Left || input.ShiftTab || input.Comma)
            {
                var res = _model.PreviousItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.Home)
            {
                var res = _model.FirstItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.End)
            {
                var res = _model.LastItem(_loc);
                EmitResult(res, worldNav);
                return true;
            }

            if (input.KeyB)
            {
                var cur = _model.CurrentEntry;
                if (cur != null)
                {
                    worldNav.SelectById(cur.Id);
                }
                worldNav.ToggleBeaconFromOutside();
                return true;
            }

            if (input.Confirm || input.KeyE)
            {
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

        private void EmitResult(ScannerMoveResult res, WorldNavigationController worldNav)
        {
            if (res.HitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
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
    }
}
