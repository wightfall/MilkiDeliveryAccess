using System;
using System.Collections.Generic;
using System.Text;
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

            bool isFromSignpost = UIManager.Map != null && UIManager.Map.IsFromSignpost;
            if (_settings.AutoReadScreenTransitions)
            {
                _speech.Enqueue(
                    _loc.T(isFromSignpost ? "mod.map.mode_travel" : "mod.map.mode_browse"),
                    SpeechPriority.Queued);
            }

            // Default selection: first connected travel target when from Signpost, else current location (or EndLocationId while traveling)
            if (isFromSignpost)
            {
                int connIdx = _points.FindIndex(p => Database.World.AreLocationsConnected(TripManager.CurrentLocationId, p.LocationId));
                _index = connIdx >= 0 ? connIdx : 0;
            }
            else if (TripManager.CurrentLocationId != ELocationId.None)
            {
                int curIdx = _points.FindIndex(p => p.LocationId == TripManager.CurrentLocationId);
                _index = curIdx >= 0 ? curIdx : 0;
            }
            else if (TripManager.EndLocationId != ELocationId.None)
            {
                int destIdx = _points.FindIndex(p => p.LocationId == TripManager.EndLocationId);
                _index = destIdx >= 0 ? destIdx : 0;
            }
            else
            {
                _index = 0;
            }

            SelectAndAnnounce(SpeechPriority.Queued);
        }

        public void ReannounceCurrent()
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
            _index = Mathf.Clamp(_index, 0, _points.Count - 1);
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
                    labels.Add(ResolveLocationDisplayName(pData, _points[i].LocationId, _loc));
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
                if (pt == null || pt.LocationId == ELocationId.None) continue;
                var data = Database.World.GetLocationData(pt.LocationId);
                if (data == null) continue;

                // Include every revealed MapPoint even if its GameObject missed activation on post-quest refresh,
                // plus any directly adjacent blocked-bridge node (visually drawn with a broken-path cross).
                bool isAdjacentBlocked = curLoc != ELocationId.None
                    && pt.LocationId != curLoc
                    && ProgressData.IsPathBlocked(curLoc, pt.LocationId)
                    && HasRawPath(curLoc, pt.LocationId);
                if (!data.IsRevealed && !isAdjacentBlocked) continue;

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

            // Guard UIManager.Map.SelectDestination so unfinished Biome 2 assets (e.g. missing CharacterDataObject
            // for charId 4/5/6 in MapDescriptionPanel.RefreshCharacter) never throw and silence the node!
            try
            {
                UIManager.Map.SelectDestination(pt.LocationId);
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.LogDebug($"Map.SelectDestination({pt.LocationId}) guarded error: {ex.Message}");
            }

            string announcement = BuildLocationAnnouncement(pt.LocationId, _index, _points.Count);
            if (string.IsNullOrWhiteSpace(announcement))
            {
                announcement = FormatFallbackLocationName(pt.LocationId, _loc);
            }

            SpeechPriority priority = priorityOverride ?? (_settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            // allowDuplicate: true so moving rapidly between two adjacent undiscovered nodes when
            // AnnouncePositions is off is never dropped by rapid-duplicate suppression.
            _speech.Enqueue(announcement, priority, langCode: null, allowDuplicate: priorityOverride == null);
            MilkiDeliveryAccessPlugin.LogDebug($"Map -> '{pt.LocationId}' ({_index + 1}/{_points.Count}): {announcement}");
        }

        internal string BuildLocationAnnouncement(ELocationId locationId, int index, int total)
        {
            var data = Database.World.GetLocationData(locationId);
            var dobj = data != null ? data.DataObject : null;

            var parts = new List<string>(8);
            string locName = ResolveLocationDisplayName(data, locationId, _loc);

            ELocationId curLoc = TripManager.CurrentLocationId;
            bool isTraveling = curLoc == ELocationId.None && TripManager.State == ETripState.Traveling;
            bool isHere = curLoc != ELocationId.None && curLoc == locationId;
            bool isConnected = !isHere && curLoc != ELocationId.None
                && Database.World.AreLocationsConnected(curLoc, locationId);
            bool isBlockedDirect = !isHere && !isConnected && curLoc != ELocationId.None
                && ProgressData.IsPathBlocked(curLoc, locationId)
                && HasRawPath(curLoc, locationId);
            bool isFromSignpost = Singleton<UIManager>.HasInstance && UIManager.Map != null && UIManager.Map.IsFromSignpost;

            if (isHere)
            {
                parts.Add($"{locName}, {_loc.T("mod.dir.here")}");
            }
            else if (isTraveling && locationId == TripManager.EndLocationId)
            {
                parts.Add(locName);
                parts.Add(_loc.T("mod.map.ongoing_dest"));
            }
            else if (isTraveling && locationId == TripManager.StartLocationId)
            {
                parts.Add(locName);
                parts.Add(_loc.T("mod.map.ongoing_start"));
            }
            else if (isConnected)
            {
                parts.Add(locName);
                var path = TryGetPathDataQuiet(curLoc, locationId);
                if (path != null && path.DataObject != null)
                {
                    var roadInfo = TripParams.GetRoadTypeInfo(path.DataObject.RoadType);
                    string reqState = roadInfo.IsRequirementsMet()
                        ? _loc.T(isFromSignpost ? "mod.ui.map_connected" : "mod.map.connected_browse")
                        : FormatRequiredTiresText(roadInfo);
                    bool isSlow = PlayerData.Energy < path.DataObject.EnergyCost;
                    float rawTimeUnits = isSlow ? Mathf.RoundToInt(12f / TripParams.NoEnergyMoveSpeedRatio) : 12f;
                    string durText = MilkiDeliveryAccessPlugin.Instance != null
                        ? MilkiDeliveryAccessPlugin.Instance.FormatGameDuration(rawTimeUnits)
                        : _loc.FormatDurationMinutes(Mathf.RoundToInt(rawTimeUnits * 5f));
                    string rawRoadName = !string.IsNullOrWhiteSpace(roadInfo.DisplayedName)
                        ? _loc.TranslateGameText(roadInfo.DisplayedName)
                        : path.DataObject.RoadType.ToString();
                    string roadName = _loc.T("mod.map.road_type", rawRoadName);
                    string roadDetail = $"{roadName}, {_loc.T("mod.ui.cost_energy", path.DataObject.EnergyCost)}, {_loc.T("mod.map.travel_duration", durText)}";
                    if (isSlow)
                    {
                        roadDetail = $"{roadDetail}, {_loc.T("mod.visual.low_energy_slow")}";
                    }
                    parts.Add(reqState);
                    parts.Add(roadDetail);
                }
                else
                {
                    parts.Add(_loc.T(isFromSignpost ? "mod.ui.map_connected" : "mod.map.connected_browse"));
                }
            }
            else if (isBlockedDirect)
            {
                parts.Add(locName);
                parts.Add(_loc.T("mod.visual.broken_path"));
                var path = TryGetPathDataQuiet(curLoc, locationId);
                if (path != null && path.DataObject != null)
                {
                    var roadInfo = TripParams.GetRoadTypeInfo(path.DataObject.RoadType);
                    string rawRoadName = !string.IsNullOrWhiteSpace(roadInfo.DisplayedName)
                        ? _loc.TranslateGameText(roadInfo.DisplayedName)
                        : path.DataObject.RoadType.ToString();
                    string roadName = _loc.T("mod.map.road_type", rawRoadName);
                    parts.Add($"{roadName}, {_loc.T("mod.ui.cost_energy", path.DataObject.EnergyCost)}");
                }
            }
            else
            {
                parts.Add(locName);
                // On the road there is no current place to be connected to.
                if (curLoc != ELocationId.None)
                {
                    parts.Add(DescribeRoute(curLoc, locationId) ?? _loc.T("mod.ui.map_not_connected"));
                }
            }

            // The map shows where each place lies. This also tells several "Undiscovered" places apart.
            if (!isHere && curLoc != ELocationId.None)
            {
                string? direction = DescribeMapDirection(curLoc, locationId);
                if (direction != null) parts[0] = $"{parts[0]}, {direction}";
            }

            // Character & trust (null-guarded & avoids Unity Debug.LogError on Biome 2 placeholder charId 4/5/6)
            if (data != null && dobj != null && dobj.HasCharacter)
            {
                if (!data.IsCharacterRevealed)
                {
                    parts.Add(_loc.TranslateGameText("Someone is there"));
                }
                else
                {
                    CharacterData? ch = TryGetCharacterDataQuiet(dobj.CharacterId);
                    if (ch != null && ch.DataObject != null && !string.IsNullOrWhiteSpace(ch.DataObject.DisplayName))
                    {
                        string chName = _loc.TranslateGameText(ch.DataObject.DisplayName);
                        int pct = ch.LoveMax > 0 ? Mathf.RoundToInt(ch.LoveRatio * 100f) : 0;
                        parts.Add($"{chName} ({pct}%)");
                    }
                    else
                    {
                        parts.Add(_loc.TranslateGameText("Someone is there"));
                    }
                }
            }

            // Delivery & Quest markers (only announce "delivery ready" when player holds enough fresh milk!)
            if (DeliveriesManager.HasDelivery(locationId) && DayNightManager.DayState != EDayState.Night)
            {
                var deliv = DeliveriesManager.GetDeliveryInfo(locationId);
                string delivText = _loc.T("mod.delivery.request", deliv.MilkCount);
                bool hasEnoughMilk = PlayerData.Inventory != null && PlayerData.Inventory.GetMilkCount() >= deliv.MilkCount;
                parts.Add(_settings.AnnounceVisualCues && hasEnoughMilk
                    ? $"{_loc.T("mod.visual.delivery_ready")}, {delivText}"
                    : delivText);
            }

            if (QuestsManager.IsQuestActionAtLocation(locationId) && DayNightManager.DayState != EDayState.Night)
            {
                parts.Add(GetLocationQuestCueText(locationId));
            }

            // Pickable resources & utilities when revealed (or undiscovered-activity indicator when hidden)
            if (data != null && dobj != null && !_settings.ConciseSpeech)
            {
                bool hasResources = dobj.PickableItemIds != null && dobj.PickableItemIds.Length > 0;
                bool hasUtilities = dobj.UtilityIds != null && dobj.UtilityIds.Length > 0;

                if (data.IsActivityRevealed)
                {
                    if (hasResources)
                    {
                        var names = new List<string>();
                        foreach (var itemId in dobj.PickableItemIds!)
                        {
                            var itemObj = Database.Items.GetItemDataObject(itemId);
                            if (itemObj != null && !string.IsNullOrWhiteSpace(itemObj.DisplayName))
                            {
                                names.Add(_loc.TranslateGameText(itemObj.DisplayName));
                            }
                        }
                        if (names.Count > 0) parts.Add(string.Join(", ", names));
                    }

                    if (hasUtilities)
                    {
                        var names = new List<string>();
                        foreach (var uId in dobj.UtilityIds!)
                        {
                            var uInfo = UIParams.GetUtilityInfo(uId);
                            if (!string.IsNullOrEmpty(uInfo.Name)) names.Add(_loc.TranslateGameText(uInfo.Name));
                        }
                        if (names.Count > 0) parts.Add(string.Join(", ", names));
                    }
                }
                else if (hasResources || hasUtilities)
                {
                    parts.Add(_loc.T("mod.map.unrevealed_activity"));
                }
            }

            if (_settings.EffectiveAnnouncePositions && index >= 0 && total > 0)
            {
                parts.Add(_loc.T("pattern.ratio", index + 1, total));
            }

            return _loc.JoinSentences(parts.ToArray());
        }

        internal string DumpAllPointsForDebug()
        {
            if (!GameReflection.HasMultiSceneSingleton<Database>() || Database.World == null)
            {
                return "error: Database.World unavailable";
            }

            RebuildPoints();
            var sb = new StringBuilder();
            sb.AppendLine($"curLoc={TripManager.CurrentLocationId}, activeMapPoints={_points.Count}");
            int silentRevealed = 0;
            for (int i = 0; i < _points.Count; i++)
            {
                var pt = _points[i];
                var d = Database.World.GetLocationData(pt.LocationId);
                string text = BuildLocationAnnouncement(pt.LocationId, i, _points.Count);
                if (string.IsNullOrWhiteSpace(text)) silentRevealed++;
                sb.AppendLine($"  [REVEALED {i + 1}/{_points.Count}] id={pt.LocationId}({(int)pt.LocationId}) active={pt.gameObject.activeSelf} visited={d?.IsVisited} revealed={d?.IsRevealed} => {text}");
            }

            int silentAll = 0;
            var allDatas = Database.World.LocationDatas;
            for (int i = 0; i < allDatas.Count; i++)
            {
                var d = allDatas[i];
                if (d == null) continue;
                string rawName = d.DataObject != null ? d.DataObject.DisplayName : "<null>";
                string resolvedVisited = ResolveLocationDisplayName(d, d.LocationId, _loc, forceVisitedName: true);
                string text = BuildLocationAnnouncement(d.LocationId, i, allDatas.Count);
                if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(resolvedVisited)) silentAll++;
                sb.AppendLine($"  [ALL] id={d.LocationId}({(int)d.LocationId}) raw='{rawName}' visitedName='{resolvedVisited}' visited={d.IsVisited} revealed={d.IsRevealed} => {text}");
            }

            sb.Append($"summary: silentRevealed={silentRevealed}, silentAll={silentAll}, totalLocations={allDatas.Count}");
            return sb.ToString();
        }

        internal static string ResolveLocationDisplayName(
            LocationData? data,
            ELocationId locationId,
            LocalizationManager loc,
            bool forceVisitedName = false)
        {
            var dobj = data != null ? data.DataObject : null;
            if (data != null && !data.IsVisited && !forceVisitedName)
            {
                string undisc = loc.TranslateGameText("Undiscovered");
                if (string.IsNullOrWhiteSpace(undisc))
                {
                    undisc = "Undiscovered";
                }

                // Distinguish post-bridge Forest (Biome 2) undiscovered nodes clearly (e.g. B2_Shop -> "Undiscovered (Forest)")
                if (dobj != null && dobj.BiomeId == EBiomeId.Forest)
                {
                    string biomeLabel = loc.TranslateGameText("Forest");
                    if (!string.IsNullOrWhiteSpace(biomeLabel))
                    {
                        return $"{undisc} ({biomeLabel})";
                    }
                }
                return undisc;
            }

            if (dobj != null && !IsPlaceholderName(dobj.DisplayName))
            {
                string translated = loc.TranslateGameText(dobj.DisplayName);
                if (!string.IsNullOrWhiteSpace(translated))
                {
                    return translated;
                }
            }

            return FormatFallbackLocationName(locationId, loc);
        }

        internal static bool IsPlaceholderName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string trimmed = name!.Trim();
            return string.Equals(trimmed, "TODO", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "FILL_ME", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FormatFallbackLocationName(ELocationId locationId, LocalizationManager loc) => locationId switch
        {
            ELocationId.B1_ResourcesWoodBerries => loc.T("mod.loc.fallback_wood_berries"),
            ELocationId.B2_Shop => loc.TranslateGameText("Forest"),
            ELocationId.B2_Delivery1 => loc.T("mod.loc.fallback_forest_area", 1),
            ELocationId.B2_Delivery2 => loc.T("mod.loc.fallback_forest_area", 2),
            ELocationId.B2_Delivery3 => loc.T("mod.loc.fallback_forest_area", 3),
            ELocationId.B2_DeliveryCottagecore => loc.T("mod.loc.fallback_cottage"),
            ELocationId.B2_DeliveryHermit => loc.T("mod.loc.fallback_hermit"),
            ELocationId.B2_DeliveryShepherd => loc.T("mod.loc.fallback_shepherd"),
            ELocationId.B2_ResourcesAlmond => loc.T("mod.loc.fallback_almond"),
            ELocationId.B2_ResourcesWood => loc.TranslateGameText("Green Grove"),
            ELocationId.B2_ResourcesStrawberry => loc.T("mod.loc.fallback_strawberry"),
            ELocationId.B2_MountainTop => loc.T("mod.loc.fallback_mountain_top"),
            _ => locationId.ToString().Replace("B1_", string.Empty).Replace("B2_", string.Empty).Replace("_", " ")
        };

        private static CharacterData? TryGetCharacterDataQuiet(ECharacterId characterId)
        {
            if (characterId == ECharacterId.None || !GameReflection.HasMultiSceneSingleton<Database>() || Database.Characters == null)
            {
                return null;
            }
            try
            {
                var objs = GameReflection.GetField<CharacterDataObject[]>(GameReflection.CharactersDb_DataObjects, Database.Characters);
                if (objs != null)
                {
                    bool exists = false;
                    for (int i = 0; i < objs.Length; i++)
                    {
                        if (objs[i] != null && objs[i].CharacterId == characterId)
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        return null;
                    }
                }
                return Database.Characters.GetCharacterData(characterId);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Says how many trips away a place is and where to go first, using only roads the map shows as open.
        /// Returns null when no such way is known.
        /// </summary>
        private string? DescribeRoute(ELocationId from, ELocationId to)
        {
            if (from == ELocationId.None) return null;
            var map = GameReflection.GetField<Map>(GameReflection.MapUI_Map, UIManager.Map);
            var paths = map != null ? GameReflection.GetField<MapPath[]>(GameReflection.Map_Paths, map) : null;
            if (paths == null) return null;

            var rideable = new List<KeyValuePair<int, int>>();
            var open = new List<KeyValuePair<int, int>>();
            for (int i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                if (path == null || path.PathDataObject == null) continue;
                ELocationId a = path.LocationId1;
                ELocationId b = path.LocationId2;
                if (!IsRevealed(a) || !IsRevealed(b) || ProgressData.IsPathBlocked(a, b)) continue;

                var road = new KeyValuePair<int, int>((int)a, (int)b);
                open.Add(road);
                if (TripParams.GetRoadTypeInfo(path.PathDataObject.RoadType).IsRequirementsMet()) rideable.Add(road);
            }

            var route = MapRouteFinder.FindRoute((int)from, (int)to, rideable);
            bool needsTires = route.Count == 0;
            if (needsTires) route = MapRouteFinder.FindRoute((int)from, (int)to, open);
            if (route.Count < 2) return null;

            var first = (ELocationId)route[0];
            string firstName = ResolveLocationDisplayName(Database.World.GetLocationData(first), first, _loc);
            string? direction = DescribeMapDirection(from, first);
            if (direction != null) firstName = $"{firstName}, {direction}";
            string text = _loc.T("mod.map.route", route.Count, firstName);
            return needsTires ? _loc.JoinSentences(text, _loc.T("mod.map.route_needs_tires")) : text;
        }

        private static bool IsRevealed(ELocationId id)
        {
            var data = Database.World.GetLocationData(id);
            return data != null && data.IsRevealed;
        }

        private string? DescribeMapDirection(ELocationId from, ELocationId to)
        {
            var map = GameReflection.GetField<Map>(GameReflection.MapUI_Map, UIManager.Map);
            var all = map != null ? GameReflection.GetField<MapPoint[]>(GameReflection.Map_Points, map) : null;
            if (all == null) return null;

            MapPoint? a = null;
            MapPoint? b = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].LocationId == from) a = all[i];
                else if (all[i].LocationId == to) b = all[i];
            }
            if (a == null || b == null) return null;

            Vector3 delta = b.transform.localPosition - a.transform.localPosition;
            string? point = MapRouteFinder.CompassPoint(delta.x, delta.y);
            return point != null ? _loc.T("mod.map.dir." + point) : null;
        }

        private static bool HasRawPath(ELocationId a, ELocationId b)
        {
            return TryGetPathDataQuiet(a, b) != null;
        }

        private static PathData? TryGetPathDataQuiet(ELocationId a, ELocationId b)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Map == null) return null;
            var map = GameReflection.GetField<Map>(GameReflection.MapUI_Map, UIManager.Map);
            if (map == null) return null;
            var paths = GameReflection.GetField<MapPath[]>(GameReflection.Map_Paths, map);
            if (paths == null) return Database.World.GetPathData(a, b);
            for (int i = 0; i < paths.Length; i++)
            {
                var mp = paths[i];
                if (mp != null && mp.IsPath(a, b))
                {
                    return Database.World.GetPathData(a, b);
                }
            }
            return null;
        }

        private string FormatRequiredTiresText(RoadTypeInfo roadInfo)
        {
            try
            {
                if (roadInfo.RequiredUpgrade != EUpgradeId.None && GameReflection.HasMultiSceneSingleton<Database>() && Database.Upgrades != null)
                {
                    var upgObj = Database.Upgrades.GetUpgradeDataObject(roadInfo.RequiredUpgrade);
                    if (upgObj != null && !string.IsNullOrWhiteSpace(upgObj.DisplayName))
                    {
                        return _loc.T("mod.map.requires_tires", _loc.TranslateGameText(upgObj.DisplayName));
                    }
                }
            }
            catch
            {
                // Fallback below
            }
            return _loc.T("mod.ui.map_locked_tires");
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
                bool blocked = pt.LocationId != TripManager.CurrentLocationId
                    && TripManager.CurrentLocationId != ELocationId.None
                    && ProgressData.IsPathBlocked(TripManager.CurrentLocationId, pt.LocationId)
                    && HasRawPath(TripManager.CurrentLocationId, pt.LocationId);
                _speech.Enqueue(_loc.T(blocked ? "mod.visual.broken_path" : "mod.ui.map_not_connected"), SpeechPriority.Interrupt);
                return;
            }

            var path = Database.World.GetPathData(TripManager.CurrentLocationId, pt.LocationId);
            if (path != null && path.DataObject != null)
            {
                var roadInfo = TripParams.GetRoadTypeInfo(path.DataObject.RoadType);
                if (!roadInfo.IsRequirementsMet())
                {
                    _speech.Enqueue(FormatRequiredTiresText(roadInfo), SpeechPriority.Interrupt);
                    return;
                }
            }

            try
            {
                UIManager.Map.SelectDestination(pt.LocationId);
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.LogDebug($"Map.SelectDestination({pt.LocationId}) guarded error before confirm: {ex.Message}");
            }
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
                    bool hasReadyToTurnIn = false;
                    bool hasIntermediateOngoing = false;
                    for (int i = 0; i < quests.Length; i++)
                    {
                        var q = quests[i];
                        if (q == null || !q.IsActive || !q.IsQuestActionAtLocation(locationId)) continue;
                        if (q.Status == EQuestStatus.Available)
                        {
                            hasAvailable = true;
                        }
                        else if (q.Status == EQuestStatus.Ongoing)
                        {
                            if (WorldNavigationController.IsQuestLikelyAtTurnInStep(q))
                            {
                                hasReadyToTurnIn = true;
                            }
                            else
                            {
                                hasIntermediateOngoing = true;
                            }
                        }
                    }

                    if (hasReadyToTurnIn) return _loc.T("mod.visual.quest_complete_ready");
                    if (hasIntermediateOngoing) return _loc.T("mod.visual.quest_objective");
                    if (hasAvailable) return _loc.T("mod.visual.quest_available");
                }
            }

            return _loc.TranslateGameText("Has an ongoing quest");
        }
    }
}
