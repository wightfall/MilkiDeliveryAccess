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
    /// Accessible F6 Mod Settings overlay controller backed by <see cref="ModSettingsMenuModel"/>.
    /// Uses Group-Heading tree navigation (PageUp/PageDown land on group headings + count,
    /// Down enters setting 0, Up returns to heading, Left/Right adjusts toggles/choices/5% sliders with live cue previews,
    /// Enter toggles/previews/executes 2-step Reset All to Default, Esc/F6 closes and restores focus + Time.timeScale).
    /// </summary>
    internal sealed class ModSettingsController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsMenuModel _model;
        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private readonly Action<ModSettingsData, string?, string?> _onSettingsChanged;
        private readonly Action<GameObject?, bool>? _onRestoreFocus;

        private float _savedTimeScale = 1f;
        private GameObject? _savedSelectedObject;

        public bool IsOpen => _model.IsOpen;
        public ModSettingsData Settings => _model.Settings;
        public ModSettingsMenuModel Model => _model;

        public ModSettingsController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action<ModSettingsData, string?, string?> onSettingsChanged,
            Action<GameObject?, bool>? onRestoreFocus = null)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _onSettingsChanged = onSettingsChanged ?? throw new ArgumentNullException(nameof(onSettingsChanged));
            _onRestoreFocus = onRestoreFocus;

            _model = new ModSettingsMenuModel(settings);
            _model.SettingsChanged += HandleSettingsChanged;
        }

        public void Open()
        {
            if (_model.IsOpen) return;

            _firstLetter.Reset();
            _savedTimeScale = Time.timeScale;
            _savedSelectedObject = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            Time.timeScale = 0f;

            _audio.PlayModCue(ModAudioCue.UiActivate);
            string msg = _model.Open(_loc);
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug("ModSettings opened.");
        }

        public void Close(bool announce = true)
        {
            if (!_model.IsOpen) return;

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
            MilkiDeliveryAccessPlugin.LogDebug("ModSettings closed.");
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

        public bool HandleInput(ModInput input)
        {
            if (!_model.IsOpen)
            {
                return false;
            }

            if (input.Cancel || input.ModSettingsF6)
            {
                Close(announce: true);
                return true;
            }

            SettingsActionResult result;
            if (input.PageDown || input.TabNext)
            {
                _firstLetter.Reset();
                result = _model.NextGroup(_loc);
                EmitResult(result);
                return true;
            }

            if (input.PageUp || input.TabPrev)
            {
                _firstLetter.Reset();
                result = _model.PreviousGroup(_loc);
                EmitResult(result);
                return true;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                result = _model.First(_loc);
                EmitResult(result, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                result = _model.Last(_loc);
                EmitResult(result, playBoundaryIfNotMoved: true);
                return true;
            }

            if (input.Down || input.Tab)
            {
                _firstLetter.Reset();
                result = _model.MoveNext(_loc);
                EmitResult(result);
                return true;
            }

            if (input.Up || input.ShiftTab)
            {
                _firstLetter.Reset();
                result = _model.MovePrevious(_loc);
                EmitResult(result);
                return true;
            }

            if (input.Left || input.KeyMinus)
            {
                _firstLetter.Reset();
                result = _model.AdjustLeft(_loc);
                EmitResult(result, forceInterrupt: true);
                return true;
            }

            if (input.Right || input.KeyPlus)
            {
                _firstLetter.Reset();
                result = _model.AdjustRight(_loc);
                EmitResult(result, forceInterrupt: true);
                return true;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                result = _model.Activate(_loc);
                EmitResult(result, forceInterrupt: true);
                return true;
            }

            if (_model.Settings.FirstLetterNavigation && input.HasTypedText)
            {
                var steps = FirstLetterHelper.CollectSearchSteps(_firstLetter, input);
                SettingsActionResult? lastResult = null;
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
                        finalRes = new SettingsActionResult(
                            finalRes.Announcement,
                            moved: finalRes.Moved,
                            changed: finalRes.Changed,
                            hitBoundary: finalRes.HitBoundary,
                            changedGroup: finalRes.ChangedGroup,
                            previewCue: finalRes.PreviewCue,
                            wasReset: finalRes.WasReset,
                            changedSettingId: finalRes.ChangedSettingId,
                            changedSettingName: finalRes.ChangedSettingName,
                            changedSettingValue: finalRes.ChangedSettingValue,
                            wrapped: true);
                    }
                    EmitFirstLetterResult(finalRes, lastQuery);
                }
                return true;
            }

            return true;
        }

        private void EmitResult(SettingsActionResult result, bool forceInterrupt = false, bool playBoundaryIfNotMoved = false)
        {
            bool atBoundary = result.HitBoundary || (playBoundaryIfNotMoved && !result.Moved);
            if (result.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (atBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (result.PreviewCue.HasValue)
            {
                var item = _model.CurrentItem;
                if (item != null && string.Equals(item.Id, "game_cue_preview_volume", StringComparison.Ordinal))
                {
                    _audio.PlayGameCuePreview(ESoundName.ClicMid);
                }
                else
                {
                    float pan = result.PreviewCue.Value == ModAudioCue.BeaconTarget ? 0.45f : 0f;
                    _audio.PlayModCue(result.PreviewCue.Value, pan, ignoreDisabledToggle: true);
                }
            }
            else if (result.Changed && !result.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiActivate);
            }

            // Avoid repeating the same item announcement when navigation hits a non-wrapping boundary or Home/End is already there.
            if (atBoundary && !result.Moved && !result.Changed && !forceInterrupt)
            {
                return;
            }

            if (!string.IsNullOrEmpty(result.Announcement))
            {
                bool interrupt = forceInterrupt || _model.Settings.InterruptOnNavigation;
                _speech.Enqueue(result.Announcement, interrupt ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }

        private void EmitFirstLetterResult(SettingsActionResult result, string query)
        {
            string expectedNoMatch = query.Length > 0
                ? TextSanitizer.NormalizeForSpeech(_loc.T("mod.first_letter.no_match", query), _loc.CurrentLanguage)
                : string.Empty;
            bool isNoMatch = !result.Moved && !result.HitBoundary && !result.Wrapped
                && (string.IsNullOrEmpty(result.Announcement)
                    || (expectedNoMatch.Length > 0
                        && string.Equals(result.Announcement, expectedNoMatch, StringComparison.Ordinal)));

            if (result.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (result.HitBoundary || isNoMatch)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (result.HitBoundary && !result.Moved)
            {
                return;
            }

            if (isNoMatch && !_model.Settings.AnnounceFirstLetterNoMatch)
            {
                return;
            }

            if (!string.IsNullOrEmpty(result.Announcement))
            {
                _speech.Enqueue(
                    result.Announcement,
                    _model.Settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }
        }

        private void HandleSettingsChanged(ModSettingsData settings)
        {
            if (!_model.LastValueChanged)
            {
                return;
            }

            _onSettingsChanged(settings, _model.LastChangedSettingId, _model.LastChangedSettingValue);
        }
    }
}
