using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Full keyboard and gamepad world exploration, target cycling, stereo audio beacon guidance,
    /// manual bike riding along location roads, HUD/location readouts, travel speed controls,
    /// travel distance milestones, and road animal catching.
    /// </summary>
    internal sealed class WorldNavigationController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly Func<bool> _announceTravelMilestones;
        private readonly Action<bool> _persistBeaconEnabled;

        private readonly List<Interactable> _targets = new List<Interactable>();
        private int _selectedIndex = -1;
        private ELocationId _lastLocationId = ELocationId.None;
        private Interactable? _lastPassedInteractable;
        private bool _hitRoadEdge;
        private int _lastTravelMilestone = -1;

        public WorldNavigationController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            Func<bool> announceTravelMilestones,
            Action<bool> persistBeaconEnabled)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _announceTravelMilestones = announceTravelMilestones;
            _persistBeaconEnabled = persistBeaconEnabled;
        }

        public void OnEnteredWorldStop()
        {
            RefreshTargets();
            _lastPassedInteractable = null;
            _hitRoadEdge = false;
            _lastTravelMilestone = -1;
            _audio.ResetTargetTracking();

            ELocationId locId = TripManager.CurrentLocationId;
            if (locId != _lastLocationId && locId != ELocationId.None)
            {
                _lastLocationId = locId;
                AnnounceLocationBrief();
            }
        }

        public void OnEnteredTraveling()
        {
            _lastTravelMilestone = -1;
            _audio.ResetTargetTracking();
            AnnounceTravelStatus();
        }

        public void UpdateWorldStop(ModInput input)
        {
            RefreshTargets();

            // HUD / Location readouts
            if (input.KeyH)
            {
                AnnounceHudSummary();
                return;
            }
            if (input.KeyT)
            {
                AnnounceLocationBrief();
                return;
            }

            // Direct HUD menu shortcuts (Quests Q, Tent N, Signpost G; I/M/Esc are handled by game too)
            if (input.KeyQ)
            {
                UIManager.OpenQuests();
                return;
            }
            if (input.KeyN)
            {
                if (PlayerData.Upgrades.HasUpgrade(EUpgradeId.QuestTent))
                {
                    DayNightManager.StartSleep(isTent: true);
                }
                else
                {
                    _speech.Output(_loc.T("mod.ui.tent_unavailable"), interrupt: true);
                }
                return;
            }
            if (input.KeyG)
            {
                RideToSignpost();
                return;
            }

            // Toggle stereo audio beacon
            if (input.KeyB)
            {
                ToggleBeacon();
                return;
            }

            // Cycle nearby world interactables left-to-right (Tab / Shift+Tab, Left / Right, LB / RB)
            if (input.Tab || input.Right || input.TabNext)
            {
                CycleTarget(+1);
                return;
            }
            if (input.ShiftTab || input.Left || input.TabPrev)
            {
                CycleTarget(-1);
                return;
            }

            // Interact with selected target (Enter / Space / E / Gamepad South)
            if (input.Confirm || input.KeyE)
            {
                InteractWithSelected();
                return;
            }

            // Continuous manual bike riding left/right (A / D or Gamepad Left Stick X)
            if (Mathf.Abs(input.BikeRideAxis) > 0.1f && Singleton<Bike>.HasInstance)
            {
                HandleManualRiding(input.BikeRideAxis);
            }
            else
            {
                _hitRoadEdge = false;
            }

            // Update stereo audio beacon toward selected world target
            if (_selectedIndex >= 0 && _selectedIndex < _targets.Count && Singleton<Bike>.HasInstance)
            {
                var target = _targets[_selectedIndex];
                if (target != null)
                {
                    _audio.UpdateBeacon(Bike.Position.x, target.InteractionBikeX, Time.deltaTime);
                }
            }
        }

        public void UpdateTraveling(ModInput input)
        {
            if (input.KeyH || input.KeyR)
            {
                AnnounceTravelStatus();
                return;
            }

            if (input.KeyQ)
            {
                UIManager.OpenQuests();
                return;
            }

            // Speed controls: 1 or Space (Pause/Resume toggle), 2 (Normal), 3 (Fast)
            if (input.Key1 || input.Space)
            {
                var cur = TimeManager.GetCurrentTravelSpeedName();
                var next = cur == EGameSpeedName.Paused ? EGameSpeedName.Normal : EGameSpeedName.Paused;
                TimeManager.SetTravelTimeSpeed(next);
                _speech.Output(_loc.T("mod.speed_changed", GetLocalizedSpeedName(next)), interrupt: true);
                return;
            }
            if (input.Key2)
            {
                TimeManager.SetTravelTimeSpeed(EGameSpeedName.Normal);
                _speech.Output(_loc.T("mod.speed_changed", GetLocalizedSpeedName(EGameSpeedName.Normal)), interrupt: true);
                return;
            }
            if (input.Key3)
            {
                TimeManager.SetTravelTimeSpeed(EGameSpeedName.Fast);
                GlobalData.SetHasSpedUpOnce(true);
                _speech.Output(_loc.T("mod.speed_changed", GetLocalizedSpeedName(EGameSpeedName.Fast)), interrupt: true);
                return;
            }

            // Catch passing RoadAnimal: C or Gamepad South
            if (input.KeyC || input.GamepadSouth)
            {
                CatchActiveRoadAnimal();
                return;
            }

            // Optional travel distance milestones (every 50m)
            if (_announceTravelMilestones())
            {
                int meters = Mathf.Max(0, Mathf.RoundToInt(TripManager.DistanceToEndLocation * TripParams.MetersPerUnit));
                int bucket = meters / 50;
                if (_lastTravelMilestone < 0)
                {
                    _lastTravelMilestone = bucket;
                }
                else if (bucket < _lastTravelMilestone && meters > 10)
                {
                    _lastTravelMilestone = bucket;
                    _speech.Output(_loc.T("pattern.meters", (bucket + 1) * 50), interrupt: false);
                }
            }
        }

        private void RefreshTargets()
        {
            Interactable? previous = (_selectedIndex >= 0 && _selectedIndex < _targets.Count) ? _targets[_selectedIndex] : null;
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
            _targets.AddRange(sorted);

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

        private void CycleTarget(int delta)
        {
            if (_targets.Count == 0)
            {
                _speech.Output(_loc.T("mod.target_none"), interrupt: true);
                return;
            }

            if (_selectedIndex < 0)
            {
                _selectedIndex = delta > 0 ? 0 : _targets.Count - 1;
            }
            else
            {
                int next = _selectedIndex + delta;
                if (next < 0)
                {
                    next = _targets.Count - 1;
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                }
                else if (next >= _targets.Count)
                {
                    next = 0;
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                }
                _selectedIndex = next;
            }

            _audio.ResetTargetTracking();
            AnnounceSelectedTarget();
        }

        private void AnnounceSelectedTarget()
        {
            if (_selectedIndex < 0 || _selectedIndex >= _targets.Count)
            {
                _speech.Output(_loc.T("mod.target_none"), interrupt: true);
                return;
            }

            var target = _targets[_selectedIndex];
            string name = DescribeInteractable(target);
            float playerX = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
            string dirText = FormatDirection(playerX, target.InteractionBikeX);
            _speech.Output(_loc.T("mod.target_announce", name, dirText, _selectedIndex + 1, _targets.Count), interrupt: true);
        }

        private void InteractWithSelected()
        {
            if (_targets.Count == 0)
            {
                _speech.Output(_loc.T("mod.target_none"), interrupt: true);
                return;
            }
            if (_selectedIndex < 0 || _selectedIndex >= _targets.Count)
            {
                _selectedIndex = 0;
            }

            var target = _targets[_selectedIndex];
            if (target == null) return;

            string name = DescribeInteractable(target);
            _speech.Output(_loc.T("mod.target_interacting", name), interrupt: true);
            target.OnClicked();
        }

        private void RideToSignpost()
        {
            for (int i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].GetComponent<Signpost>() != null)
                {
                    _selectedIndex = i;
                    InteractWithSelected();
                    return;
                }
            }
            _speech.Output(_loc.T("mod.target_none"), interrupt: true);
        }

        private void ToggleBeacon()
        {
            _audio.BeaconEnabled = !_audio.BeaconEnabled;
            _persistBeaconEnabled(_audio.BeaconEnabled);
            _audio.ResetTargetTracking();

            if (!_audio.BeaconEnabled)
            {
                _speech.Output(_loc.T("mod.beacon_off"), interrupt: true);
                return;
            }

            if (_selectedIndex >= 0 && _selectedIndex < _targets.Count)
            {
                string name = DescribeInteractable(_targets[_selectedIndex]);
                _speech.Output(_loc.T("mod.beacon_on", name), interrupt: true);
            }
            else
            {
                _speech.Output(_loc.T("mod.beacon_no_target"), interrupt: true);
            }
        }

        private void HandleManualRiding(float axis)
        {
            float radius = TripParams.LocationMovementRadius;
            float targetX = Mathf.Clamp(Bike.Position.x + axis * 2.5f, -radius, radius);

            if ((axis < 0f && Bike.Position.x <= -radius + 0.1f) || (axis > 0f && Bike.Position.x >= radius - 0.1f))
            {
                if (!_hitRoadEdge)
                {
                    _hitRoadEdge = true;
                    _audio.PlayModCue(ModAudioCue.UiBoundary, axis < 0f ? -0.8f : 0.8f);
                }
                return;
            }

            _hitRoadEdge = false;
            Bike.Mover.SetTargetX(targetX);

            // Announce passing close to an interactable
            for (int i = 0; i < _targets.Count; i++)
            {
                var inter = _targets[i];
                if (NavigationMath.ComputeDirection(Bike.Position.x, inter.InteractionBikeX) == RelativeDirection.Here)
                {
                    if (_lastPassedInteractable != inter)
                    {
                        _lastPassedInteractable = inter;
                        _selectedIndex = i;
                        _speech.Output(DescribeInteractable(inter), interrupt: true);
                    }
                    return;
                }
            }
            _lastPassedInteractable = null;
        }

        private void CatchActiveRoadAnimal()
        {
            var animals = UnityEngine.Object.FindObjectsByType<RoadAnimal>(FindObjectsSortMode.None);
            for (int i = 0; i < animals.Length; i++)
            {
                var animal = animals[i];
                if (animal == null || !animal.gameObject.activeInHierarchy) continue;
                bool clicked = GameReflection.GetBool(GameReflection.RoadAnimal_IsClicked, animal, false);
                if (!clicked)
                {
                    GameReflection.RoadAnimal_OnClicked?.Invoke(animal, null);
                    _speech.Output(_loc.T("mod.animal_caught"), interrupt: true);
                    return;
                }
            }
            _speech.Output(_loc.T("mod.animal_none"), interrupt: true);
        }

        public void AnnounceHudSummary()
        {
            string time = _loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            string locName = GetCurrentLocationName();
            int milk = PlayerData.Inventory != null ? PlayerData.Inventory.GetMilkCount() : 0;
            _speech.Output(
                _loc.T("mod.hud_summary", PlayerData.Day, time, locName, PlayerData.Energy, PlayerData.MaxEnergy, PlayerData.Money, milk),
                interrupt: true);
        }

        public void AnnounceLocationBrief()
        {
            string locName = GetCurrentLocationName();
            string time = _loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            string dayPhase = _loc.T("mod.daystate." + DayNightManager.DayState.ToString().ToLowerInvariant());
            string msg = $"{locName}, {dayPhase}, {time}.";
            if (_targets.Count > 0 && _selectedIndex >= 0 && _selectedIndex < _targets.Count)
            {
                float playerX = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
                string first = DescribeInteractable(_targets[_selectedIndex]);
                string dir = FormatDirection(playerX, _targets[_selectedIndex].InteractionBikeX);
                msg += " " + _loc.T("mod.target_announce", first, dir, _selectedIndex + 1, _targets.Count);
            }
            _speech.Output(msg, interrupt: true);
        }

        public void AnnounceTravelStatus()
        {
            string destName = GetLocationName(TripManager.EndLocationId);
            string speed = GetLocalizedSpeedName(TimeManager.GetCurrentTravelSpeedName());
            int meters = Mathf.Max(0, Mathf.RoundToInt(TripManager.DistanceToEndLocation * TripParams.MetersPerUnit));
            string distText = _loc.T("pattern.meters", meters);
            _speech.Output(
                $"{_loc.T("mod.travel_summary", destName, speed, PlayerData.Energy, PlayerData.MaxEnergy, PlayerData.Money)} {distText}.",
                interrupt: true);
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
                return _loc.TranslateGameText(TripManager.CurrentBikeLocation.Data.DataObject.DisplayName);
            }
            return GetLocationName(TripManager.CurrentLocationId);
        }

        private string GetLocationName(ELocationId id)
        {
            if (id == ELocationId.None) return _loc.TranslateGameText("Undiscovered");
            try
            {
                var data = Database.World.GetLocationData(id);
                if (data != null && data.DataObject != null)
                {
                    return data.IsVisited
                        ? _loc.TranslateGameText(data.DataObject.DisplayName)
                        : _loc.TranslateGameText("Undiscovered");
                }
            }
            catch
            {
            }
            return id.ToString();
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
            var character = inter.GetComponent<Character>();
            if (character != null && character.Data != null)
            {
                string name = _loc.TranslateGameText(character.Data.DataObject.DisplayName);
                var tags = new List<string>();
                if (QuestsManager.IsQuestActionOnCharacter(character.CharacterId))
                {
                    tags.Add(_loc.TranslateGameText("Has an ongoing quest"));
                }
                if (TripManager.CurrentBikeLocation != null && TripManager.CurrentBikeLocation.HasDeliveryAction())
                {
                    var d = DeliveriesManager.GetDeliveryInfo(TripManager.CurrentLocationId);
                    tags.Add(_loc.TranslateGameText($"Deliver {d.MilkCount} fresh milk"));
                }
                return tags.Count > 0 ? $"{name} ({string.Join(", ", tags)})" : name;
            }

            if (inter.GetComponent<FarmCow>() != null)
            {
                string milki = _loc.TranslateGameText("Milki");
                return PlayerData.CowWasFedToday ? $"{milki} ({_loc.T("mod.ui.toggle_on")})" : milki;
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
                return HelpRegistry.GetScreenName(ScreenId.Upgrades, _loc);
            }

            if (inter.GetComponent<FarmBed>() != null)
            {
                return _loc.TranslateGameText("Sleep");
            }

            if (inter.GetComponent<FarmMailbox>() != null)
            {
                return _loc.TranslateGameText("Mailbox");
            }

            var vm = inter.GetComponent<VendingMachine>();
            if (vm != null)
            {
                bool broken = GameReflection.GetBool(GameReflection.VendingMachine_IsBroken, vm, false);
                string baseName = _loc.TranslateGameText("Vending Machine");
                return broken ? $"{baseName} ({_loc.T("mod.ui.disabled")})" : baseName;
            }

            if (inter.GetComponent<PathRepairBox>() != null)
            {
                return inter.DataObject != null
                    ? _loc.TranslateGameText(inter.DataObject.InteractionInfo.MainChoice.ContentText)
                    : _loc.TranslateGameText("Repair");
            }

            if (inter.GetComponent<DestroyedTruck>() != null)
            {
                return _loc.TranslateGameText("Broken Truck");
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

            var daily = inter.GetComponent<DailyInteractable>();
            if (daily != null)
            {
                string? uid = GameReflection.GetField<string>(GameReflection.DailyInteractable_UniqueId, daily);
                if (!string.IsNullOrEmpty(uid) && TripData.IsDailyInteractableUsed(uid))
                {
                    label = $"{label} ({_loc.T("mod.ui.disabled")})";
                }
            }

            return label;
        }
    }
}
