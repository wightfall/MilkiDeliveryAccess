using System;
using System.Text;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Gameplay-only categorized message buffer controller backed by <see cref="MessageBufferModel"/>.
    /// Navigation hotkeys are strictly active during gameplay screens (never menus or overlays),
    /// and only gameplay events (Dialogue, Quests, Deliveries, Travel, TimeAndStatus) are recorded.
    /// </summary>
    internal sealed class MessageBufferController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly MessageBufferModel _model;

        // A held stick repeats its input, and would cut the message off each time.
        private const float DisabledMessageRepeatSeconds = 2f;
        private float _disabledMessageAllowedAt;

        public MessageBufferModel Model => _model;

        public MessageBufferController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _model = new MessageBufferModel(
                MessageBufferModel.DefaultCapacityPerCategory,
                wrapNavigation: _settings.WrapMenus,
                announcePositions: _settings.EffectiveAnnouncePositions);
        }

        public static bool IsGameplayScreen(ScreenId screen)
        {
            return screen == ScreenId.GameplayStopped
                || screen == ScreenId.GameplayTraveling
                || screen == ScreenId.GameplayActionSequence
                || screen == ScreenId.Dialogue
                || screen == ScreenId.IntroCutscene;
        }

        public void SyncSettings()
        {
            _model.WrapNavigation = _settings.WrapMenus;
            _model.AnnouncePositions = _settings.EffectiveAnnouncePositions;
        }

        public bool Record(BufferCategory category, string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            return _model.Add(category, text, langCode: _loc.CurrentLanguage);
        }

        public void Clear(bool resetActiveCategory = true)
        {
            _model.Clear(resetActiveCategory);
        }

        /// <summary>
        /// Handles keyboard and controller buffer review bindings exclusively during gameplay.
        /// Returns true if a buffer hotkey was consumed this frame.
        /// </summary>
        public bool HandleInput(ModInput input, ScreenId currentScreen)
        {
            if (!IsGameplayScreen(currentScreen))
            {
                return false;
            }
            if (!_settings.BufferEnabled)
            {
                if (!input.BufferPrevMsg && !input.BufferNextMsg && !input.BufferFirstMsg && !input.BufferLastMsg
                    && !input.BufferPrevCat && !input.BufferNextCat && !input.BufferFirstCat && !input.BufferLastCat)
                {
                    return false;
                }
                if (UnityEngine.Time.unscaledTime >= _disabledMessageAllowedAt)
                {
                    _speech.Enqueue(_loc.T("buffer.disabled"), SpeechPriority.Interrupt);
                }
                _disabledMessageAllowedAt = UnityEngine.Time.unscaledTime + DisabledMessageRepeatSeconds;
                return true;
            }

            SyncSettings();

            if (input.BufferFirstMsg)
            {
                Emit(_model.FirstMessage(_loc));
                return true;
            }
            if (input.BufferLastMsg)
            {
                Emit(_model.LastMessage(_loc));
                return true;
            }
            if (input.BufferPrevMsg)
            {
                Emit(_model.PreviousMessage(_loc));
                return true;
            }
            if (input.BufferNextMsg)
            {
                Emit(_model.NextMessage(_loc));
                return true;
            }
            if (input.BufferFirstCat)
            {
                Emit(_model.FirstCategory(_loc));
                return true;
            }
            if (input.BufferLastCat)
            {
                Emit(_model.LastCategory(_loc));
                return true;
            }
            if (input.BufferPrevCat)
            {
                Emit(_model.PreviousCategory(_loc));
                return true;
            }
            if (input.BufferNextCat)
            {
                Emit(_model.NextCategory(_loc));
                return true;
            }

            return false;
        }

        public void SeedSampleEntries()
        {
            Record(BufferCategory.Dialogue, "Yoyo: Welcome! What do you need today?");
            Record(BufferCategory.Dialogue, "Neha: Ready for morning deliveries.");
            Record(BufferCategory.Quests, _loc.T("mod.ui.quest_new", "Yoyo's First Delivery"));
            Record(BufferCategory.Deliveries, _loc.T("mod.ui.delivery_receipt", 2, 3, 6));
            Record(BufferCategory.Travel, _loc.T("pattern.meters", 100));
            Record(BufferCategory.TimeAndStatus, $"{_loc.T("mod.daystate.morning")}, 8:00 AM");
        }

        public string DumpSummary()
        {
            var sb = new StringBuilder();
            sb.Append($"Active={_model.ActiveCategory} (cursor={_model.CurrentIndex}, count={_model.CurrentCount})");
            for (int i = 0; i < MessageBufferModel.AllCategories.Count; i++)
            {
                var cat = MessageBufferModel.AllCategories[i];
                var entries = _model.GetEntries(cat);
                sb.AppendLine();
                sb.Append($"  [{cat}] count={entries.Count} cursor={_model.GetCursor(cat)}");
                for (int j = 0; j < entries.Count; j++)
                {
                    sb.AppendLine();
                    sb.Append($"    [{j}] {entries[j].Text}");
                }
            }
            return sb.ToString();
        }

        private void Emit(BufferMoveResult res)
        {
            if (res.Wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }
            else if (res.HitBoundary)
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
    }
}
