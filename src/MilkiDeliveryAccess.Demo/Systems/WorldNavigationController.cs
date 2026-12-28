using System;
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
    /// Full keyboard and gamepad world exploration, Steam-Overlay-safe target cycling (Left/Right, Tab, Home/End, optional Shift+Tab),
    /// World Scanner integration (5 categories), stereo audio beacon guidance, manual bike riding along location roads,
    /// HUD/location readouts, travel speed controls, configurable travel distance milestones (25/50/100m),
    /// and road animal catching.
    /// </summary>
    internal sealed class WorldNavigationController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly Action _persistSettings;

        private readonly List<Interactable> _allTargets = new List<Interactable>();
        private readonly List<Interactable> _targets = new List<Interactable>();
        private int _selectedIndex = -1;
        private ELocationId _lastLocationId = ELocationId.None;
        private Interactable? _lastPassedInteractable;
        private int _hitRoadEdgeSide;
        private bool _isManualRiding;
        private int _lastTravelMilestone = -1;
        private bool _announcedApproaching;
        private int _tripStartMeters;
        private WorldPath? _activeTripPath;
        private bool _pendingWorldStopArrival;

        public WorldNavigationController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            Action persistSettings)
        {
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _persistSettings = persistSettings ?? throw new ArgumentNullException(nameof(persistSettings));
        }

        public void ResetLocationTracking()
        {
            _lastLocationId = ELocationId.None;
            _activeTripPath = null;
            _pendingWorldStopArrival = false;
            _lastPassedInteractable = null;
            _hitRoadEdgeSide = 0;
            _isManualRiding = false;
        }

        public void OnEnteredWorldStop()
        {
            _activeTripPath = null;
            _lastPassedInteractable = null;
            _hitRoadEdgeSide = 0;
            _lastTravelMilestone = -1;
            _announcedApproaching = false;
            _tripStartMeters = 0;
            _audio.ResetTargetTracking();

            // TripManager enters WorldStop at XReached (10 world units before ArrivalPoint).
            // Never interrupt ArrivalPoint's roll-in (doing so would skip SetIsVisited, energy cost, and autosave!).
            if (GameReflection.IsBikeStickingToTarget())
            {
                _pendingWorldStopArrival = true;
                RefreshTargets();
                return;
            }

            _pendingWorldStopArrival = false;
            CancelManualRiding();
            FinishWorldStopEntry();
        }

        private void FinishWorldStopEntry()
        {
            RefreshTargets();
            ELocationId locId = TripManager.CurrentLocationId;
            if (locId != _lastLocationId && locId != ELocationId.None)
            {
                _lastLocationId = locId;
                AnnounceLocationBrief(SpeechPriority.Queued, recordInBuffer: true);
            }
        }

        public void OnEnteredTraveling()
        {
            CancelManualRiding();
            _pendingWorldStopArrival = false;
            _lastLocationId = ELocationId.None;
            _audio.ResetTargetTracking();

            WorldPath? currentPath = Singleton<World>.HasInstance ? World.Path : null;
            bool isNewTrip = currentPath == null || !ReferenceEquals(currentPath, _activeTripPath);
            if (isNewTrip)
            {
                _activeTripPath = currentPath;
                _lastTravelMilestone = -1;
                _announcedApproaching = false;
                _tripStartMeters = ComputeMetersToStop();
                AnnounceTravelStatus(SpeechPriority.Queued, recordInBuffer: true);
            }

            // Queue any road animal that spawned during ConfirmDestination() while MapUI was closing
            // so NVDA reads BOTH traveling departure AND crossing road animal cleanly with zero cutoff!
            string? deferredAnimal = Patches.GameplayPatches.ConsumeDeferredRoadAnimalCue();
            if (!string.IsNullOrEmpty(deferredAnimal))
            {
                _speech.Enqueue(deferredAnimal!, SpeechPriority.Queued);
            }
        }

        public List<ScannerEntry> BuildScannerEntries()
        {
            RefreshTargets();
            float playerX = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
            var entries = new List<ScannerEntry>(_allTargets.Count);

            for (int i = 0; i < _allTargets.Count; i++)
            {
                var inter = _allTargets[i];
                if (inter == null) continue;

                string id = GetInteractableId(inter);
                string name = DescribeInteractable(inter);
                ScannerCategory cat = ClassifyInteractable(inter, out string typeLabel, out bool hasQuest, out bool hasDelivery);
                float distMeters = NavigationMath.ComputeDistanceMeters(playerX, inter.InteractionBikeX);
                var dir = NavigationMath.ComputeDirection(playerX, inter.InteractionBikeX);

                entries.Add(new ScannerEntry(
                    id: id,
                    name: name,
                    typeLabel: typeLabel,
                    category: cat,
                    worldX: inter.transform.position.x,
                    distanceMeters: distMeters,
                    direction: dir,
                    hasQuest: hasQuest,
                    hasDelivery: hasDelivery));
            }

            return entries;
        }

        public bool SelectById(string id)
        {
            RefreshTargets();
            int idx = _targets.FindIndex(t => t != null && string.Equals(GetInteractableId(t), id, StringComparison.Ordinal));
            if (idx < 0)
            {
                // If active filter hid it, locate in _allTargets and add/switch
                idx = _allTargets.FindIndex(t => t != null && string.Equals(GetInteractableId(t), id, StringComparison.Ordinal));
                if (idx >= 0)
                {
                    _targets.Clear();
                    _targets.AddRange(_allTargets);
                }
            }

            if (idx >= 0 && idx < _targets.Count)
            {
                _selectedIndex = idx;
                _audio.ResetTargetTracking();
                return true;
            }
            return false;
        }

        public void SelectAndInteractById(string id)
        {
            if (SelectById(id))
            {
                InteractWithSelected();
            }
            else
            {
                _speech.Enqueue(_loc.T("mod.target_none"), SpeechPriority.Interrupt);
            }
        }

        /// <summary>
        /// Stops active manual bike riding immediately without disturbing interactable-ride targets.
        /// </summary>
        public void CancelManualRiding()
        {
            if (!_isManualRiding)
            {
                return;
            }

            _isManualRiding = false;
            _hitRoadEdgeSide = 0;
            // Never cancel a sticky ArrivalPoint / forced target roll-in
            if (GameReflection.IsBikeStickingToTarget())
            {
                return;
            }
            if (Singleton<Bike>.HasInstance && Bike.Mover != null)
            {
                Bike.Mover.ResetTarget();
            }
        }

        public void ToggleBeaconFromOutside()
        {
            ToggleBeacon();
        }

        public void UpdateWorldStop(ModInput input)
        {
            RefreshTargets();

            bool stickingToArrival = GameReflection.IsBikeStickingToTarget();
            if (_pendingWorldStopArrival && !stickingToArrival)
            {
                _pendingWorldStopArrival = false;
                FinishWorldStopEntry();
            }

            // HUD / Location readouts (Keyboard H/T or Controller Y / LT+Y)
            if (input.KeyH || input.GamepadHudStatus)
            {
                AnnounceHudSummary();
                return;
            }
            if (input.KeyT || input.GamepadLocationBrief)
            {
                AnnounceLocationBrief(SpeechPriority.Interrupt);
                return;
            }

            // Toggle stereo audio beacon (Keyboard B or Controller LT+X)
            if (input.KeyB || input.GamepadBeaconToggle)
            {
                ToggleBeacon();
                return;
            }

            // While Neha is finishing the automatic ArrivalPoint roll-in, do not accept movement/interact/sleep inputs
            // that would be silently dropped by BikeMover or prematurely cancel ArrivalPoint.
            if (stickingToArrival)
            {
                if (input.Confirm || input.KeyE || input.KeyQ || input.KeyN || input.KeyG || input.GamepadTent || input.GamepadSignpost
                    || input.WorldTargetPrev || input.WorldTargetNext || input.Home || input.End)
                {
                    _speech.Enqueue(_loc.T("mod.target_still_arriving"), SpeechPriority.Interrupt);
                }
                return;
            }

            // Direct HUD menu shortcuts (Quests Q, Tent N / RT+X, Signpost G / RT+Y; I/M/Esc are handled by game too)
            if (input.KeyQ)
            {
                CancelManualRiding();
                input.DiscardTypedText(swallowNextNativeFrame: true);
                TryOpenQuestsSafe();
                return;
            }
            if (input.KeyN || input.GamepadTent)
            {
                CancelManualRiding();
                input.DiscardTypedText(swallowNextNativeFrame: true);
                if (PlayerData.Upgrades.HasUpgrade(EUpgradeId.QuestTent))
                {
                    if (Singleton<Bike>.HasInstance && Bike.Mover != null)
                    {
                        Bike.Mover.ResetTarget();
                    }
                    DayNightManager.StartSleep(isTent: true);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.tent_unavailable"), SpeechPriority.Interrupt);
                }
                return;
            }
            if (input.KeyG || input.GamepadSignpost)
            {
                CancelManualRiding();
                input.DiscardTypedText(swallowNextNativeFrame: true);
                RideToSignpost();
                return;
            }

            // Jump to leftmost / rightmost world interactable (Home / End)
            if (input.Home)
            {
                JumpToTarget(0);
                return;
            }
            if (input.End)
            {
                JumpToTarget(_targets.Count - 1);
                return;
            }

            // Cycle nearby world interactables left-to-right (Arrow Left/Right, D-Pad Left/Right, Tab, Gamepad LB/RB, Home/End, optional Shift+Tab;
            // ,/. and [/] reserved for gameplay Message Buffer; Gamepad Left Stick X reserved for smooth manual bike riding)
            if (input.WorldTargetNext)
            {
                CycleTarget(+1);
                return;
            }
            if (input.WorldTargetPrev)
            {
                CycleTarget(-1);
                return;
            }

            // Interact with selected target (Enter / Space / E / Gamepad South)
            if (input.Confirm || input.KeyE)
            {
                CancelManualRiding();
                if (input.KeyE)
                {
                    input.DiscardTypedText(swallowNextNativeFrame: true);
                }
                InteractWithSelected();
                return;
            }

            // Continuous manual bike riding left/right (A / D or Gamepad Left Stick X) — WorldStop only
            if (Mathf.Abs(input.BikeRideAxis) > 0.1f && Singleton<Bike>.HasInstance)
            {
                HandleManualRiding(input.BikeRideAxis);
            }
            else
            {
                // Stop Neha immediately on release instead of coasting to the previous lookahead X!
                CancelManualRiding();
            }

            // Update stereo audio beacon toward selected world target (isolated so audio faults never disrupt world nav)
            if (_selectedIndex >= 0 && _selectedIndex < _targets.Count && Singleton<Bike>.HasInstance)
            {
                var target = _targets[_selectedIndex];
                if (target != null)
                {
                    try
                    {
                        _audio.UpdateBeacon(Bike.Position.x, target.InteractionBikeX, Time.deltaTime);
                    }
                    catch (Exception ex)
                    {
                        MilkiDeliveryAccessPlugin.Instance?.ReportSubsystemFault("AudioBeaconSystem", ex);
                    }
                }
            }
        }

        public void UpdateTraveling(ModInput input)
        {
            if (input.KeyH || input.KeyR || input.GamepadHudStatus)
            {
                AnnounceTravelStatus(SpeechPriority.Interrupt);
                return;
            }
            if (input.KeyT || input.GamepadLocationBrief)
            {
                AnnounceHudSummary();
                return;
            }

            if (input.KeyQ)
            {
                input.DiscardTypedText(swallowNextNativeFrame: true);
                TryOpenQuestsSafe();
                return;
            }

            // Speed controls: 1 / Space / unmodified Controller X (Pause/Resume toggle), 2 (Normal), 3 (Fast),
            // Controller LB / RB (step speed slower / faster: Paused <-> Normal <-> Fast)
            if (input.Key1 || input.Space || input.GamepadScannerToggle)
            {
                var cur = TimeManager.GetCurrentTravelSpeedName();
                var next = cur == EGameSpeedName.Paused ? EGameSpeedName.Normal : EGameSpeedName.Paused;
                TimeManager.SetTravelTimeSpeed(next);
                _speech.Enqueue(_loc.T("mod.speed_changed", GetLocalizedSpeedName(next)), SpeechPriority.Interrupt);
                return;
            }
            if (input.GamepadLeftShoulder)
            {
                var cur = TimeManager.GetCurrentTravelSpeedName();
                if (cur == EGameSpeedName.Paused)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                var next = cur == EGameSpeedName.VeryFast
                    ? EGameSpeedName.Fast
                    : (cur == EGameSpeedName.Fast ? EGameSpeedName.Normal : EGameSpeedName.Paused);
                TimeManager.SetTravelTimeSpeed(next);
                _speech.Enqueue(_loc.T("mod.speed_changed", GetLocalizedSpeedName(next)), SpeechPriority.Interrupt);
                return;
            }
            if (input.GamepadRightShoulder)
            {
                var cur = TimeManager.GetCurrentTravelSpeedName();
                if (cur == EGameSpeedName.Fast || cur == EGameSpeedName.VeryFast)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                var next = cur == EGameSpeedName.Paused ? EGameSpeedName.Normal : EGameSpeedName.Fast;
                TimeManager.SetTravelTimeSpeed(next);
                if (next == EGameSpeedName.Fast)
                {
                    GlobalData.SetHasSpedUpOnce(true);
                }
                _speech.Enqueue(_loc.T("mod.speed_changed", GetLocalizedSpeedName(next)), SpeechPriority.Interrupt);
                return;
            }
            if (input.Key2)
            {
                TimeManager.SetTravelTimeSpeed(EGameSpeedName.Normal);
                _speech.Enqueue(_loc.T("mod.speed_changed", GetLocalizedSpeedName(EGameSpeedName.Normal)), SpeechPriority.Interrupt);
                return;
            }
            if (input.Key3)
            {
                TimeManager.SetTravelTimeSpeed(EGameSpeedName.Fast);
                GlobalData.SetHasSpedUpOnce(true);
                _speech.Enqueue(_loc.T("mod.speed_changed", GetLocalizedSpeedName(EGameSpeedName.Fast)), SpeechPriority.Interrupt);
                return;
            }

            // Catch passing RoadAnimal: C or Gamepad South
            if (input.KeyC || input.GamepadSouth)
            {
                CatchActiveRoadAnimal();
                return;
            }

            int currentMeters = Mathf.Max(0, Mathf.RoundToInt(TripManager.DistanceToEndLocation * TripParams.MetersPerUnit));
            int metersToStop = ComputeMetersToStop();

            // Approaching destination visual cue (measured against WorldStop.XReached so short paths < 80m still announce cleanly)
            if (_settings.AnnounceVisualCues && !_announcedApproaching)
            {
                int threshold = _tripStartMeters > 0 ? Mathf.Min(30, Mathf.Max(10, _tripStartMeters / 4)) : 20;
                if (metersToStop > 1 && metersToStop <= threshold && (_tripStartMeters == 0 || _tripStartMeters > threshold))
                {
                    _announcedApproaching = true;
                    string approachMsg = _loc.T("mod.visual.approaching_dest", GetLocationName(TripManager.EndLocationId));
                    _speech.Enqueue(approachMsg, SpeechPriority.Queued);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, approachMsg);
                }
            }

            // Configurable travel distance milestones (25, 50, or 100 meters)
            if (_settings.AnnounceTravelMilestones)
            {
                int step = ModSettingsData.NormalizeTravelMilestoneMeters(_settings.TravelMilestoneMeters);
                int bucket = currentMeters / step;
                if (_lastTravelMilestone < 0)
                {
                    _lastTravelMilestone = bucket;
                }
                else if (bucket < _lastTravelMilestone && metersToStop > 5)
                {
                    _lastTravelMilestone = bucket;
                    string milestoneMsg = _loc.T("pattern.meters", (bucket + 1) * step);
                    _speech.Enqueue(milestoneMsg, SpeechPriority.Queued);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, milestoneMsg);
                }
            }
        }

        private static int ComputeMetersToStop()
        {
            if (Singleton<World>.HasInstance && World.EndLocation != null && Singleton<Bike>.HasInstance)
            {
                return Mathf.Max(0, Mathf.RoundToInt((World.EndLocation.XReached - Bike.Position.x) * TripParams.MetersPerUnit));
            }
            return Mathf.Max(0, Mathf.RoundToInt(TripManager.DistanceToEndLocation * TripParams.MetersPerUnit));
        }

        private void RefreshTargets()
        {
            Interactable? previous = (_selectedIndex >= 0 && _selectedIndex < _targets.Count) ? _targets[_selectedIndex] : null;
            _allTargets.Clear();
            _targets.Clear();

            var loc = TripManager.CurrentBikeLocation;
            if (loc == null)
            {
                _selectedIndex = -1;
                return;
            }

            var all = loc.GetComponentsInChildren<Interactable>(includeInactive: false);
            var valid = new List<Interactable>();
            for (int i = 0; i < all.Length; i++)
            {
                var inter = all[i];
                if (inter == null || !inter.gameObject.activeInHierarchy) continue;
                if (inter.GetComponent<ArrivalPoint>() != null) continue;
                if (inter.Clickable != null && !GameReflection.IsClickableActive(inter.Clickable)) continue;
                valid.Add(inter);
            }

            var sorted = NavigationMath.SortLeftToRight(valid, x => x.transform.position.x, x => x.gameObject.name);
            _allTargets.AddRange(sorted);

            // Direct WorldStop exploration always exposes ALL location interactables so switching categories
            // inside the F7 World Scanner overlay never silently hides objects during regular Left/Right/Tab exploration.
            _targets.AddRange(_allTargets);

            if (_targets.Count == 0)
            {
                _selectedIndex = -1;
            }
            else if (previous != null)
            {
                int idx = _targets.IndexOf(previous);
                _selectedIndex = idx >= 0 ? idx : 0;
            }
            else if (_selectedIndex < 0 || _selectedIndex >= _targets.Count)
            {
                _selectedIndex = 0;
            }
        }

        private void JumpToTarget(int targetIndex)
        {
            if (_targets.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.target_none"), SpeechPriority.Interrupt);
                return;
            }

            int clamped = Mathf.Clamp(targetIndex, 0, _targets.Count - 1);
            if (_selectedIndex == clamped)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return;
            }

            _selectedIndex = clamped;
            _audio.ResetTargetTracking();
            AnnounceSelectedTarget();
        }

        private void CycleTarget(int delta)
        {
            if (_targets.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.target_none"), SpeechPriority.Interrupt);
                return;
            }

            // With a single interactable (e.g. tutorial Day 1 at Farm), always re-announce it with live distance/direction.
            if (_targets.Count == 1)
            {
                _selectedIndex = 0;
                AnnounceSelectedTarget();
                return;
            }

            int next = NavigationHelper.StepIndex(_selectedIndex, delta, _targets.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
            if (hitBoundary && next == _selectedIndex)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                return;
            }
            if (wrapped)
            {
                _audio.PlayModCue(ModAudioCue.UiWrap);
            }

            _selectedIndex = next;
            _audio.ResetTargetTracking();
            AnnounceSelectedTarget();
        }

        private void TryOpenQuestsSafe()
        {
            var visible = QuestsManager.GetVisibleQuests();
            if (visible == null || visible.Count == 0)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
                _speech.Enqueue(_loc.T("mod.ui.no_quests_yet"), SpeechPriority.Interrupt);
                MilkiDeliveryAccessPlugin.Log?.LogWarning("WorldNavigationController: skipped OpenQuests (no visible quests).");
                return;
            }
            try
            {
                UIManager.OpenQuests();
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning($"WorldNavigationController: UIManager.OpenQuests failed: {ex.Message}");
            }
        }

        private void AnnounceSelectedTarget()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _targets.Count)
            {
                _speech.Enqueue(_loc.T("mod.target_none"), SpeechPriority.Interrupt);
                return;
            }

            var target = _targets[_selectedIndex];
            string name = DescribeInteractable(target);
            float playerX = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
            string dirText = FormatDirection(playerX, target.InteractionBikeX);

            string msg = _settings.EffectiveAnnouncePositions
                ? _loc.T("mod.target_announce", name, dirText, _selectedIndex + 1, _targets.Count)
                : _loc.T("mod.target_announce_no_pos", name, dirText);

            _speech.Enqueue(msg, _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
        }

        private void InteractWithSelected()
        {
            if (_targets.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.target_none"), SpeechPriority.Interrupt);
                return;
            }
            if (_selectedIndex < 0 || _selectedIndex >= _targets.Count)
            {
                _selectedIndex = 0;
            }

            var target = _targets[_selectedIndex];
            if (target == null) return;

            // The game ignores new targets until the bike has finished rolling in to the arrival point.
            if (GameReflection.IsBikeStickingToTarget())
            {
                _speech.Enqueue(_loc.T("mod.target_still_arriving"), SpeechPriority.Interrupt);
                return;
            }

            string name = DescribeInteractable(target);
            bool isHere = Singleton<Bike>.HasInstance
                && NavigationMath.ComputeDirection(Bike.Position.x, target.InteractionBikeX) == RelativeDirection.Here;
            string interactKey = isHere
                ? "mod.target_interacting_here"
                : (_settings.AnnounceVisualCues ? "mod.visual.riding_to" : "mod.target_interacting");
            _speech.Enqueue(_loc.T(interactKey, name), SpeechPriority.Interrupt);
            MilkiDeliveryAccessPlugin.LogDebug($"World interact -> '{target.gameObject.name}' ({name})");
            _audio.RunWithCueFallback(() => target.OnClicked(), ModAudioCue.UiActivate);
        }

        private void RideToSignpost()
        {
            for (int i = 0; i < _allTargets.Count; i++)
            {
                if (_allTargets[i].GetComponent<Signpost>() != null)
                {
                    SelectAndInteractById(GetInteractableId(_allTargets[i]));
                    return;
                }
            }
            _audio.PlayModCue(ModAudioCue.UiBoundary);
            _speech.Enqueue(_loc.T("mod.ui.signpost_unavailable"), SpeechPriority.Interrupt);
        }

        private void ToggleBeacon()
        {
            _settings.BeaconEnabled = !_settings.BeaconEnabled;
            _persistSettings();
            _audio.ResetTargetTracking();

            if (!_settings.BeaconEnabled)
            {
                _speech.Enqueue(_loc.T("mod.beacon_off"), SpeechPriority.Interrupt);
                return;
            }

            if (_selectedIndex >= 0 && _selectedIndex < _targets.Count)
            {
                string name = DescribeInteractable(_targets[_selectedIndex]);
                _speech.Enqueue(_loc.T("mod.beacon_on", name), SpeechPriority.Interrupt);
            }
            else
            {
                _speech.Enqueue(_loc.T("mod.beacon_no_target"), SpeechPriority.Interrupt);
            }
        }

        private void HandleManualRiding(float axis)
        {
            if (TripManager.State != ETripState.WorldStop || !Singleton<Bike>.HasInstance || Bike.Mover == null)
            {
                CancelManualRiding();
                return;
            }

            float centerX = TripManager.CurrentWorldStop != null
                ? TripManager.CurrentWorldStop.transform.position.x
                : 0f;
            float radius = TripParams.LocationMovementRadius;
            float targetX = NavigationMath.ComputeManualRideTargetX(
                Bike.Position.x,
                centerX,
                radius,
                axis,
                stepDistance: 1.25f,
                out int edgeSide);

            if (edgeSide != 0)
            {
                if (_isManualRiding)
                {
                    Bike.Mover.ResetTarget();
                    _isManualRiding = false;
                }

                if (_hitRoadEdgeSide != edgeSide)
                {
                    _hitRoadEdgeSide = edgeSide;
                    _audio.PlayModCue(ModAudioCue.UiBoundary, edgeSide < 0 ? -0.8f : 0.8f);
                    string edgeMsg = _loc.T(edgeSide < 0 ? "mod.road_edge_left" : "mod.road_edge_right");
                    _speech.Enqueue(edgeMsg, SpeechPriority.Queued);
                }
                return;
            }

            _hitRoadEdgeSide = 0;
            _isManualRiding = true;
            Bike.Mover.SetTargetX(targetX);

            if (!_settings.AutoAnnouncePassingObjects)
            {
                return;
            }

            // Announce passing close to an interactable (queued so it never interrupts travel/event speech)
            for (int i = 0; i < _targets.Count; i++)
            {
                var inter = _targets[i];
                if (NavigationMath.ComputeDirection(Bike.Position.x, inter.InteractionBikeX) == RelativeDirection.Here)
                {
                    if (_lastPassedInteractable != inter)
                    {
                        _lastPassedInteractable = inter;
                        _selectedIndex = i;
                        _audio.ResetTargetTracking();
                        string passMsg = _loc.T("scanner.passing_object", DescribeInteractable(inter));
                        _speech.Enqueue(passMsg, SpeechPriority.Queued);
                        MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, passMsg);
                    }
                    return;
                }
            }
            _lastPassedInteractable = null;
        }

        private void CatchActiveRoadAnimal()
        {
            if (GameReflection.RoadAnimal_OnClicked == null)
            {
                return;
            }

            var animals = UnityEngine.Object.FindObjectsByType<RoadAnimal>(FindObjectsSortMode.None);
            for (int i = 0; i < animals.Length; i++)
            {
                var animal = animals[i];
                if (animal == null || !animal.gameObject.activeInHierarchy) continue;
                bool clicked = GameReflection.GetBool(GameReflection.RoadAnimal_IsClicked, animal, false);
                if (!clicked)
                {
                    int moneyBefore = PlayerData.Money;
                    Patches.GameplayPatches.BeginSuppressResourceFx();
                    try
                    {
                        _audio.RunWithCueFallback(() => GameReflection.RoadAnimal_OnClicked.Invoke(animal, null), ModAudioCue.UiActivate);
                    }
                    finally
                    {
                        Patches.GameplayPatches.EndSuppressResourceFx();
                    }
                    int gained = Math.Max(1, PlayerData.Money - moneyBefore);
                    string caughtMsg = gained == 1
                        ? _loc.T("mod.animal_caught")
                        : _loc.T("mod.animal_caught_coins", gained);
                    _speech.Enqueue(caughtMsg, SpeechPriority.Queued);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, caughtMsg);
                    return;
                }
            }
            _speech.Enqueue(_loc.T("mod.animal_none"), SpeechPriority.Interrupt);
        }

        public void AnnounceHudSummary()
        {
            string time = _loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            string locName = GetCurrentLocationName();
            int milk = PlayerData.Inventory != null ? PlayerData.Inventory.GetMilkCount() : 0;
            string baseHud = _loc.T("mod.hud_summary", PlayerData.Day, time, locName, PlayerData.Energy, PlayerData.MaxEnergy, PlayerData.Money, milk);
            string unreadQuests = QuestsManager.IsAnyQuestUnread() ? _loc.T("mod.hud.unread_quests") : string.Empty;
            string newItems = (PlayerData.Inventory != null && PlayerData.Inventory.IsAnyItemNew()) ? _loc.T("mod.hud.new_items") : string.Empty;
            _speech.Enqueue(_loc.JoinSentences(baseHud, unreadQuests, newItems), SpeechPriority.Interrupt);
        }

        public void AnnounceLocationBrief(SpeechPriority priority, bool recordInBuffer = false)
        {
            string locName = GetCurrentLocationName();
            string time = _loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            string dayPhase = _loc.T("mod.daystate." + DayNightManager.DayState.ToString().ToLowerInvariant());
            string header = $"{locName}, {dayPhase}, {time}";
            string targetSummary = string.Empty;

            if (_targets.Count > 0 && _selectedIndex >= 0 && _selectedIndex < _targets.Count)
            {
                float playerX = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
                string first = DescribeInteractable(_targets[_selectedIndex]);
                string dir = FormatDirection(playerX, _targets[_selectedIndex].InteractionBikeX);
                targetSummary = _settings.EffectiveAnnouncePositions
                    ? _loc.T("mod.target_announce", first, dir, _selectedIndex + 1, _targets.Count)
                    : _loc.T("mod.target_announce_no_pos", first, dir);
            }

            string msg = _loc.JoinSentences(header, targetSummary);
            _speech.Enqueue(msg, priority);
            if (recordInBuffer)
            {
                MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, header);
            }
        }

        public void AnnounceTravelStatus(SpeechPriority priority, bool recordInBuffer = false)
        {
            string destName = GetLocationName(TripManager.EndLocationId);
            string speed = GetLocalizedSpeedName(TimeManager.GetCurrentTravelSpeedName());
            int meters = Mathf.Max(0, Mathf.RoundToInt(TripManager.DistanceToEndLocation * TripParams.MetersPerUnit));
            string distText = _loc.T("pattern.meters", meters);
            string time = _loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            string dayPhase = _loc.T("mod.daystate." + DayNightManager.DayState.ToString().ToLowerInvariant());
            int milk = PlayerData.Inventory != null ? PlayerData.Inventory.GetMilkCount() : 0;
            string clockMilk = _loc.T("mod.travel_clock_milk", time, dayPhase, milk);
            string msg = _loc.JoinSentences(
                _loc.T("mod.travel_summary", destName, speed, PlayerData.Energy, PlayerData.MaxEnergy, PlayerData.Money),
                distText,
                clockMilk);
            _speech.Enqueue(msg, priority);
            if (recordInBuffer)
            {
                MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Travel, msg);
            }
        }

        private static bool IsVendingMachineFillable(VendingMachine vm)
        {
            if (vm == null || !GameReflection.HasMultiSceneSingleton<QuestsManager>())
            {
                return false;
            }
            if (QuestsManager.GetQuest(EQuestId.YoyoMachines) is QUEST_YOYO_MACHINES machinesQuest
                && machinesQuest.Status == EQuestStatus.Ongoing
                && machinesQuest.Step == 0)
            {
                ELocationId vmLoc = GameReflection.GetField<ELocationId>(GameReflection.VendingMachine_LocationId, vm);
                return vmLoc != ELocationId.None && machinesQuest.IsMachineFillable(vmLoc);
            }
            return false;
        }

        private ScannerCategory ClassifyInteractable(Interactable inter, out string typeLabel, out bool hasQuest, out bool hasDelivery)
        {
            hasQuest = false;
            hasDelivery = false;

            var character = inter.GetComponent<Character>();
            if (character != null)
            {
                hasQuest = DayNightManager.DayState != EDayState.Night && QuestsManager.IsQuestActionOnCharacter(character.CharacterId);
                hasDelivery = HasReadyDeliveryAtCurrentLocation();
                typeLabel = _loc.T("scanner.cat.NpcAndDelivery");
                return ScannerCategory.NpcAndDelivery;
            }

            if (inter.GetComponent<FarmMailbox>() != null)
            {
                typeLabel = _loc.T("scanner.cat.NpcAndDelivery");
                return ScannerCategory.NpcAndDelivery;
            }

            if (inter.GetComponent<Signpost>() != null ||
                inter.GetComponent<PathRepairBox>() != null ||
                inter.GetComponent<DestroyedTruck>() != null)
            {
                typeLabel = _loc.T("scanner.cat.TravelAndExits");
                return ScannerCategory.TravelAndExits;
            }

            var vm = inter.GetComponent<VendingMachine>();
            if (vm != null)
            {
                hasQuest = IsVendingMachineFillable(vm);
                typeLabel = _loc.T("scanner.cat.ShopAndStations");
                return ScannerCategory.ShopAndStations;
            }

            if (inter.GetComponent<ShopTruck>() != null ||
                inter.GetComponent<UpgradesStation>() != null ||
                inter.GetComponent<FarmCow>() != null ||
                inter.GetComponent<FarmBed>() != null)
            {
                typeLabel = _loc.T("scanner.cat.ShopAndStations");
                return ScannerCategory.ShopAndStations;
            }

            typeLabel = _loc.T("scanner.cat.Resources");
            return ScannerCategory.Resources;
        }

        private static string GetInteractableId(Interactable inter)
        {
            return inter.GetInstanceID().ToString();
        }

        private string FormatDirection(float playerX, float targetX)
        {
            var dir = NavigationMath.ComputeDirection(playerX, targetX);
            if (dir == RelativeDirection.Here) return _loc.T("mod.dir.here");
            int meters = Math.Max(1, NavigationMath.ComputeRoundedMeters(playerX, targetX));
            return dir == RelativeDirection.Left ? _loc.T("mod.dir.left", meters) : _loc.T("mod.dir.right", meters);
        }

        private string GetCurrentLocationName()
        {
            if (TripManager.CurrentBikeLocation != null && TripManager.CurrentBikeLocation.Data != null)
            {
                return MapNavigator.ResolveLocationDisplayName(
                    TripManager.CurrentBikeLocation.Data,
                    TripManager.CurrentBikeLocation.Data.LocationId,
                    _loc,
                    forceVisitedName: true);
            }
            // On the road there is no current location, so say where the trip goes.
            if (TripManager.State == ETripState.Traveling && TripManager.EndLocationId != ELocationId.None)
            {
                return _loc.T("mod.visual.riding_to", GetLocationName(TripManager.EndLocationId));
            }
            return GetLocationName(TripManager.CurrentLocationId);
        }

        private string GetLocationName(ELocationId id)
        {
            if (id == ELocationId.None) return _loc.TranslateGameText("Undiscovered");
            try
            {
                var data = Database.World.GetLocationData(id);
                return MapNavigator.ResolveLocationDisplayName(data, id, _loc);
            }
            catch
            {
                return MapNavigator.FormatFallbackLocationName(id, _loc);
            }
        }

        private string GetLocalizedSpeedName(EGameSpeedName speed) => speed switch
        {
            EGameSpeedName.Paused => _loc.T("mod.speed.paused"),
            EGameSpeedName.Fast => _loc.T("mod.speed.fast"),
            EGameSpeedName.VeryFast => _loc.T("mod.speed.fast"),
            _ => _loc.T("mod.speed.normal")
        };

        private string DescribeInteractable(Interactable inter)
        {
            string label = DescribeInteractableCore(inter);
            if (DayNightManager.DayState == EDayState.Night &&
                GameReflection.GetBool(GameReflection.Interactable_IsUnusableAtNight, inter, false))
            {
                string nightTag = _loc.T("mod.unusable_at_night");
                label = label.EndsWith(")", StringComparison.Ordinal)
                    ? $"{label}, {nightTag}"
                    : $"{label} ({nightTag})";
            }
            return label;
        }

        private static bool HasReadyDeliveryAtCurrentLocation()
        {
            if (DayNightManager.DayState == EDayState.Night ||
                TripManager.CurrentBikeLocation == null ||
                !TripManager.CurrentBikeLocation.HasDeliveryAction() ||
                PlayerData.Inventory == null)
            {
                return false;
            }

            var d = DeliveriesManager.GetDeliveryInfo(TripManager.CurrentLocationId);
            return PlayerData.Inventory.GetMilkCount() >= d.MilkCount;
        }

        private string DescribeInteractableCore(Interactable inter)
        {
            var character = inter.GetComponent<Character>();
            if (character != null && character.Data != null)
            {
                string name = _loc.TranslateGameText(character.Data.DataObject.DisplayName);
                var tags = new List<string>();
                if (DayNightManager.DayState != EDayState.Night && QuestsManager.IsQuestActionOnCharacter(character.CharacterId))
                {
                    tags.Add(GetCharacterQuestCueText(character.CharacterId));
                }
                if (DayNightManager.DayState != EDayState.Night && TripManager.CurrentBikeLocation != null && TripManager.CurrentBikeLocation.HasDeliveryAction())
                {
                    var d = DeliveriesManager.GetDeliveryInfo(TripManager.CurrentLocationId);
                    string delivText = _loc.T("mod.delivery.request", d.MilkCount);
                    bool hasEnoughMilk = PlayerData.Inventory != null && PlayerData.Inventory.GetMilkCount() >= d.MilkCount;
                    tags.Add(_settings.AnnounceVisualCues && hasEnoughMilk
                        ? $"{_loc.T("mod.visual.delivery_ready")}, {delivText}"
                        : delivText);
                }
                if (tags.Count == 0 && _settings.AnnounceVisualCues && HasNewDialogue(character))
                {
                    tags.Add(_loc.T("mod.visual.wants_to_talk"));
                }
                return tags.Count > 0 ? $"{name} ({string.Join(", ", tags)})" : name;
            }

            if (inter.GetComponent<FarmCow>() != null)
            {
                string milki = _loc.TranslateGameText("Milki");
                if (_settings.AnnounceVisualCues)
                {
                    var tags = new List<string>(2)
                    {
                        _loc.T(PlayerData.CowWasFedToday ? "mod.visual.cow_fed" : "mod.visual.cow_ready")
                    };
                    if (PlayerData.CowWasPetToday)
                    {
                        tags.Add(_loc.T("mod.visual.cow_petted"));
                    }
                    return $"{milki} ({string.Join(", ", tags)})";
                }
                return PlayerData.CowWasFedToday ? $"{milki} ({_loc.T("mod.visual.cow_fed")})" : milki;
            }

            if (inter.GetComponent<Signpost>() != null)
            {
                return _loc.TranslateGameText("Map");
            }

            if (inter.GetComponent<ShopTruck>() != null)
            {
                return HelpRegistry.GetScreenName(ScreenId.Shop, _loc);
            }

            if (inter.GetComponent<UpgradesStation>() != null)
            {
                string upgName = HelpRegistry.GetScreenName(ScreenId.Upgrades, _loc);
                if (_settings.AnnounceVisualCues && GameReflection.HasMultiSceneSingleton<Database>())
                {
                    var upgradesDb = Database.Upgrades;
                    if (upgradesDb != null && upgradesDb.IsAnyUpgradeAvailable())
                    {
                        return $"{upgName} ({_loc.T("mod.visual.available")})";
                    }
                }
                return upgName;
            }

            if (inter.GetComponent<FarmBed>() != null)
            {
                return _loc.T("mod.obj.sleep_bed");
            }

            if (inter.GetComponent<FarmMailbox>() != null)
            {
                string boxName = _loc.T("mod.obj.mailbox");
                if (_settings.AnnounceVisualCues && GameReflection.HasMultiSceneSingleton<QuestsManager>())
                {
                    var firstDeliv = QuestsManager.GetQuest(EQuestId.YoyoFirstDelivery);
                    if (firstDeliv != null && firstDeliv.Status == EQuestStatus.Ongoing && firstDeliv.Step == 1)
                    {
                        return $"{boxName} ({_loc.T("mod.visual.mailbox_unread")})";
                    }
                }
                return boxName;
            }

            var vm = inter.GetComponent<VendingMachine>();
            if (vm != null)
            {
                bool broken = GameReflection.GetBool(GameReflection.VendingMachine_IsBroken, vm, false);
                bool fillable = IsVendingMachineFillable(vm);
                string baseName = _loc.TranslateGameText("Vending Machine");
                if (_settings.AnnounceVisualCues)
                {
                    var vmTags = new List<string>(2);
                    if (broken)
                    {
                        vmTags.Add(_loc.T("mod.visual.broken_machine"));
                    }
                    if (fillable)
                    {
                        vmTags.Add(_loc.T("mod.visual.quest_objective"));
                    }
                    return vmTags.Count > 0 ? $"{baseName} ({string.Join(", ", vmTags)})" : baseName;
                }
                if (fillable)
                {
                    return $"{baseName} ({_loc.T("mod.visual.available")})";
                }
                return broken ? $"{baseName} ({_loc.T("mod.ui.disabled")})" : baseName;
            }

            var repairBox = inter.GetComponent<PathRepairBox>();
            if (repairBox != null)
            {
                string repairName = inter.DataObject != null
                    ? _loc.TranslateGameText(inter.DataObject.InteractionInfo.MainChoice.ContentText)
                    : _loc.T("mod.obj.path_repair");
                ELocationId pStart = GameReflection.GetField<ELocationId>(GameReflection.PathRepairBox_PathStart, repairBox);
                ELocationId pEnd = GameReflection.GetField<ELocationId>(GameReflection.PathRepairBox_PathEnd, repairBox);
                bool isStillBlocked = pStart == ELocationId.None || pEnd == ELocationId.None || ProgressData.IsPathBlocked(pStart, pEnd);
                return _settings.AnnounceVisualCues && isStillBlocked
                    ? $"{repairName} ({_loc.T("mod.visual.broken_path")})"
                    : repairName;
            }

            if (inter.GetComponent<DestroyedTruck>() != null)
            {
                return _loc.T("mod.obj.broken_truck");
            }

            if (inter.GetComponent<LostShepherdSheep>() != null)
            {
                return _loc.TranslateGameText("Lost Sheep");
            }

            // DailyInteractable or generic Interactable
            string label = inter.DataObject != null
                ? _loc.TranslateGameText(inter.DataObject.InteractionInfo.DialogueLine)
                : inter.gameObject.name;

            if (string.IsNullOrEmpty(label) && inter.DataObject != null)
            {
                label = _loc.TranslateGameText(inter.DataObject.InteractionInfo.MainChoice.ContentText);
            }

            // The name goes in the middle of a longer sentence.
            label = label.TrimEnd(' ', '.');

            var daily = inter.GetComponent<DailyInteractable>();
            if (daily != null)
            {
                string? uid = GameReflection.GetField<string>(GameReflection.DailyInteractable_UniqueId, daily);
                bool used = !string.IsNullOrEmpty(uid) && TripData.IsDailyInteractableUsed(uid);
                if (_settings.AnnounceVisualCues)
                {
                    label = $"{label} ({_loc.T(used ? "mod.visual.already_collected" : "mod.visual.available")})";
                }
                else if (used)
                {
                    label = $"{label} ({_loc.T("mod.ui.disabled")})";
                }
            }

            return label;
        }

        /// <summary>
        /// True while the game shows its speech bubble icon over a character who still has something new to say.
        /// </summary>
        private static bool HasNewDialogue(Character character)
        {
            var prompt = GameReflection.GetField<SpriteRenderer>(GameReflection.Character_ActionPrompt, character);
            return prompt != null
                && prompt.gameObject.activeSelf
                && !GameReflection.GetBool(GameReflection.Character_IsDefaultDialogueDone, character, true);
        }

        private string GetCharacterQuestCueText(ECharacterId characterId)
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
                        if (q == null || !q.IsActive || !q.IsQuestActionOnCharacter(characterId)) continue;
                        if (q.Status == EQuestStatus.Available)
                        {
                            hasAvailable = true;
                        }
                        else if (q.Status == EQuestStatus.Ongoing)
                        {
                            if (IsQuestLikelyAtTurnInStep(q, characterId))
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

        internal static bool IsQuestLikelyAtTurnInStep(Quest q, ECharacterId? targetCharacter = null)
        {
            if (q == null || q.Status != EQuestStatus.Ongoing) return false;
            if (targetCharacter.HasValue && q.AssociatedCharacter != ECharacterId.None && q.AssociatedCharacter != targetCharacter.Value)
            {
                return false;
            }
            // Quest.GetQuestObjectives() only lists the objectives reached so far, so it cannot tell which step is the last.
            var allObjectives = GameReflection.GetField<string[]>(GameReflection.Quest_ObjectivesTexts, q);
            if (allObjectives == null || allObjectives.Length == 0) return false;
            return q.Step >= allObjectives.Length - 1;
        }
    }
}
