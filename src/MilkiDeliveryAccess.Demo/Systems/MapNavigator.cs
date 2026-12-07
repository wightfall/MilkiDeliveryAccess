using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Full keyboard and gamepad node-graph navigator for MapUI.
    /// Lists revealed MapPoints (prioritizing directly connected travel targets when opened from a Signpost),
    /// announces complete location/character/delivery/quest/road/cost details using language-aware JoinSentences,
    /// respects WrapMenus + UiBoundary, and triggers travel via Enter/Space/Gamepad South.
    /// </summary>
    internal sealed class MapNavigator
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;

        private readonly List<MapPoint> _points = new List<MapPoint>();
        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private int _index;

        public void ResetFirstLetter() => _firstLetter.Reset();

        public MapNavigator(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _settings = settings;
        }

        public void OnOpened()
        {
            _firstLetter.Reset();
            RebuildPoints();
            if (_points.Count == 0) return;

            // Default selection: first connected travel target when from Signpost, else current location
            if (UIManager.Map.IsFromSignpost)
            {
                int connIdx = _points.FindIndex(p => Database.World.AreLocationsConnected(TripManager.CurrentLocationId, p.LocationId));
                _index = connIdx >= 0 ? connIdx : 0;
            }
            else
            {
                int curIdx = _points.FindIndex(p => p.LocationId == TripManager.CurrentLocationId);
                _index = curIdx >= 0 ? curIdx : 0;
            }

            SelectAndAnnounce(SpeechPriority.Queued);
        }

        public void Update(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Map == null || UIManager.Map.State != EMenuState.Opened)
            {
                return;
            }

            if (_points.Count == 0)
            {
                RebuildPoints();
                if (_points.Count == 0) return;
            }

            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_index, +1, _points.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _index)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _index = next;
                SelectAndAnnounce();
                return;
            }

            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_index, -1, _points.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _index)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _index = prev;
                SelectAndAnnounce();
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_index == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _index = 0;
                SelectAndAnnounce();
                return;
            }

            if (input.End)
            {
                _firstLetter.Reset();
                int last = _points.Count - 1;
                if (_index == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _index = last;
                SelectAndAnnounce();
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                TryTravelToSelected();
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(_points.Count);
                for (int i = 0; i < _points.Count; i++)
                {
                    var pData = Database.World.GetLocationData(_points[i].LocationId);
                    string label = pData != null && pData.IsVisited
                        ? _loc.TranslateGameText(pData.DataObject.DisplayName)
                        : _loc.TranslateGameText("Undiscovered");
                    labels.Add(label);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _index, _settings, _loc, _audio, _speech, out int matched))
                {
                    _index = matched;
                    SelectAndAnnounce();
                }
            }
        }

        private void RebuildPoints()
        {
            _points.Clear();
            if (!Singleton<UIManager>.HasInstance || UIManager.Map == null) return;

            var map = GameReflection.GetField<Map>(GameReflection.MapUI_Map, UIManager.Map);
            if (map == null) return;

            var all = GameReflection.GetField<MapPoint[]>(GameReflection.Map_Points, map);
            if (all == null) return;

            var connected = new List<MapPoint>();
            var current = new List<MapPoint>();
            var others = new List<MapPoint>();

            ELocationId curLoc = TripManager.CurrentLocationId;
            for (int i = 0; i < all.Length; i++)
            {
                var pt = all[i];
                if (pt == null || !pt.gameObject.activeSelf) continue;
                var data = Database.World.GetLocationData(pt.LocationId);
                if (data == null || !data.IsRevealed) continue;

                if (pt.LocationId == curLoc)
                {
                    current.Add(pt);
                }
                else if (curLoc != ELocationId.None && Database.World.AreLocationsConnected(curLoc, pt.LocationId))
                {
                    connected.Add(pt);
                }
                else
                {
                    others.Add(pt);
                }
            }

            // Connected destinations first (for quick travel), then current location, then remaining discovered nodes
            _points.AddRange(connected);
            _points.AddRange(current);
            _points.AddRange(others);
        }

        private void SelectAndAnnounce(SpeechPriority? priorityOverride = null)
        {
            if (_index < 0 || _index >= _points.Count) return;
            var pt = _points[_index];
            UIManager.Map.SelectDestination(pt.LocationId);

            var data = Database.World.GetLocationData(pt.LocationId);
            if (data == null) return;

            var parts = new List<string>(8);
            string locName = data.IsVisited
                ? _loc.TranslateGameText(data.DataObject.DisplayName)
                : _loc.TranslateGameText("Undiscovered");

            bool isHere = TripManager.CurrentLocationId == pt.LocationId;
            bool isConnected = !isHere && TripManager.CurrentLocationId != ELocationId.None
                && Database.World.AreLocationsConnected(TripManager.CurrentLocationId, pt.LocationId);

            if (isHere)
            {
                parts.Add($"{locName}, {_loc.T("mod.dir.here")}");
            }
            else if (isConnected)
            {
                parts.Add(locName);
                var path = Database.World.GetPathData(TripManager.CurrentLocationId, pt.LocationId);
                if (path != null && path.DataObject != null)
                {
                    var roadInfo = TripParams.GetRoadTypeInfo(path.DataObject.RoadType);
                    string reqState = roadInfo.IsRequirementsMet()
                        ? _loc.T("mod.ui.map_connected")
                        : _loc.T("mod.ui.map_locked_tires");
                    bool isSlow = PlayerData.Energy < path.DataObject.EnergyCost;
                    int minutes = isSlow ? Mathf.RoundToInt(12f / TripParams.NoEnergyMoveSpeedRatio) : 12;
                    string roadDetail = $"{_loc.TranslateGameText(roadInfo.DisplayedName)}, {_loc.T("mod.ui.cost_energy", path.DataObject.EnergyCost)}, {_loc.T("mod.map.travel_time", minutes)}";
                    if (isSlow)
                    {
                        roadDetail = $"{roadDetail}, {_loc.TranslateGameText("Slow")}";
                    }
                    parts.Add(reqState);
                    if (_settings.AnnounceVisualCues && ProgressData.IsPathBlocked(TripManager.CurrentLocationId, pt.LocationId))
                    {
                        parts.Add(_loc.T("mod.visual.broken_path"));
                    }
                    parts.Add(roadDetail);
                }
            }
            else
            {
                parts.Add(locName);
                parts.Add(_loc.T("mod.ui.map_not_connected"));
            }

            // Character & trust
            if (data.DataObject.HasCharacter)
            {
                var ch = Database.Characters.GetCharacterData(data.DataObject.CharacterId);
                string chName = data.IsCharacterRevealed
                    ? _loc.TranslateGameText(ch.DataObject.DisplayName)
                    : _loc.TranslateGameText("Someone is there");
                int pct = Mathf.RoundToInt(ch.LoveRatio * 100f);
                parts.Add(data.IsCharacterRevealed ? $"{chName} ({pct}%)" : chName);
            }

            // Delivery & Quest markers
            if (DeliveriesManager.HasDelivery(pt.LocationId) && DayNightManager.DayState != EDayState.Night)
            {
                var deliv = DeliveriesManager.GetDeliveryInfo(pt.LocationId);
                string delivText = _loc.TranslateGameText($"Deliver {deliv.MilkCount} fresh milk");
                parts.Add(_settings.AnnounceVisualCues
                    ? $"{_loc.T("mod.visual.delivery_ready")}, {delivText}"
                    : delivText);
            }

            if (QuestsManager.IsQuestActionAtLocation(pt.LocationId) && DayNightManager.DayState != EDayState.Night)
            {
                parts.Add(GetLocationQuestCueText(pt.LocationId));
            }

            // Pickable resources & utilities when revealed
            if (data.IsActivityRevealed && !_settings.ConciseSpeech)
            {
                if (data.DataObject.PickableItemIds != null && data.DataObject.PickableItemIds.Length > 0)
                {
                    var names = new List<string>();
                    foreach (var itemId in data.DataObject.PickableItemIds)
                    {
                        var itemObj = Database.Items.GetItemDataObject(itemId);
                        if (itemObj != null) names.Add(_loc.TranslateGameText(itemObj.DisplayName));
                    }
                    if (names.Count > 0) parts.Add(string.Join(", ", names));
                }

                if (data.DataObject.UtilityIds != null && data.DataObject.UtilityIds.Length > 0)
                {
                    var names = new List<string>();
                    foreach (var uId in data.DataObject.UtilityIds)
                    {
                        var uInfo = UIParams.GetUtilityInfo(uId);
                        if (!string.IsNullOrEmpty(uInfo.Name)) names.Add(_loc.TranslateGameText(uInfo.Name));
                    }
                    if (names.Count > 0) parts.Add(string.Join(", ", names));
                }
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _index + 1, _points.Count));
            }

            SpeechPriority priority = priorityOverride ?? (_settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priority);
        }

        private void TryTravelToSelected()
        {
            if (_index < 0 || _index >= _points.Count) return;
            var pt = _points[_index];

            if (!UIManager.Map.IsFromSignpost)
            {
                _speech.Enqueue(_loc.T("mod.ui.map_browse_only"), SpeechPriority.Interrupt);
                return;
            }

            if (pt.LocationId == TripManager.CurrentLocationId ||
                !Database.World.AreLocationsConnected(TripManager.CurrentLocationId, pt.LocationId))
            {
                _speech.Enqueue(_loc.T("mod.ui.map_not_connected"), SpeechPriority.Interrupt);
                return;
            }

            var path = Database.World.GetPathData(TripManager.CurrentLocationId, pt.LocationId);
            if (path != null && path.DataObject != null)
            {
                var roadInfo = TripParams.GetRoadTypeInfo(path.DataObject.RoadType);
                if (!roadInfo.IsRequirementsMet())
                {
                    _speech.Enqueue(_loc.T("mod.ui.map_locked_tires"), SpeechPriority.Interrupt);
                    return;
                }
            }

            UIManager.Map.SelectDestination(pt.LocationId);
            _audio.RunWithCueFallback(() => UIManager.Map.ConfirmDestination(), ModAudioCue.UiActivate);
        }

        private string GetLocationQuestCueText(ELocationId locationId)
        {
            if (_settings.AnnounceVisualCues && GameReflection.HasMultiSceneSingleton<QuestsManager>())
            {
                var qMgr = GameReflection.GetMultiSceneSingleton<QuestsManager>();
                var quests = GameReflection.GetField<Quest[]>(GameReflection.QuestsManager_Quests, qMgr);
                if (quests != null)
                {
                    bool hasAvailable = false;
                    bool hasOngoing = false;
                    for (int i = 0; i < quests.Length; i++)
                    {
                        var q = quests[i];
                        if (q == null || !q.IsActive || !q.IsQuestActionAtLocation(locationId)) continue;
                        if (q.Status == EQuestStatus.Available) hasAvailable = true;
                        else if (q.Status == EQuestStatus.Ongoing) hasOngoing = true;
                    }

                    if (hasOngoing) return _loc.T("mod.visual.quest_complete_ready");
                    if (hasAvailable) return _loc.T("mod.visual.quest_available");
                }
            }

            return _loc.TranslateGameText("Has an ongoing quest");
        }
    }
}
