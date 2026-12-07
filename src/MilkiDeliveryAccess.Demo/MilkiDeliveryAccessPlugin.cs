using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Patches;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MilkiDeliveryAccess.Demo
{
    [BepInPlugin(ModInfo.DemoPluginGuid, ModInfo.DemoPluginName, ModInfo.Version)]
    public sealed class MilkiDeliveryAccessPlugin : BaseUnityPlugin
    {
        internal static MilkiDeliveryAccessPlugin? Instance { get; private set; }
        internal static ManualLogSource? Log { get; private set; }

        internal PrismSpeechService Speech { get; private set; } = null!;
        internal LocalizationManager Loc { get; private set; } = null!;
        internal AudioBeaconSystem? Audio { get; private set; }
        internal FocusManager? FocusManager { get; private set; }

        private Harmony? _harmony;
        private ModInput _input = null!;
        private ScreenDetector _screenDetector = null!;
        private HelpBrowserController _helpBrowser = null!;
        private WorldNavigationController _worldNav = null!;
        private MapNavigator _mapNav = null!;
        private FarmShopInventoryController _fsi = null!;
        private MenuAccessibilityController _menuCtrl = null!;

        // BepInEx Config entries
        private ConfigEntry<string> _cfgLanguage = null!;
        private ConfigEntry<bool> _cfgBeaconEnabled = null!;
        private ConfigEntry<float> _cfgBeaconVolume = null!;
        private ConfigEntry<bool> _cfgAutoReadTooltips = null!;
        private ConfigEntry<bool> _cfgAnnounceTravelMilestones = null!;
        private ConfigEntry<bool> _cfgAutoEnableAutoClickAnimals = null!;

        private ScreenId _lastScreen = ScreenId.Unknown;
        private int _lastGameLanguageIndex = -1;
        private bool _announcedWelcome;
        private bool _appliedAutoClickPref;

        internal bool IsHelpBrowserOpen => _helpBrowser != null && _helpBrowser.IsOpen;
        internal bool IsSelectingCowFood => _fsi != null && _fsi.IsSelectingCowFood;
        internal bool AutoReadTooltips => _cfgAutoReadTooltips != null && _cfgAutoReadTooltips.Value;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            BindConfig();

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? AppDomain.CurrentDomain.BaseDirectory;

            // 1. Speech backend (Prism v0.18.4 x64)
            Speech = new PrismSpeechService(
                PrismSpeechService.DefaultHistoryCapacity,
                msg => Logger.LogInfo(msg));
            Speech.Initialize(pluginDir);

            // 2. Localization (EN/TH built-in + external locales/ including game_th.json & community locales)
            Loc = new LocalizationManager(loadEmbeddedResources: true);
            int loadedLocales = Loc.LoadExternalLocales(Path.Combine(pluginDir, "locales"));
            if (loadedLocales == 0)
            {
                loadedLocales = Loc.LoadExternalLocales(Path.Combine(pluginDir, "..", "locales"));
            }
            Loc.SetLanguage(_cfgLanguage.Value);
            Logger.LogInfo($"Localization ready: current='{Loc.CurrentLanguage}', externalFiles={loadedLocales}, gameCatalogCount={Loc.GetGameCatalogCount(Loc.CurrentLanguage)}.");

            // 3. Audio Beacon + Systems
            Audio = new AudioBeaconSystem(gameObject, _cfgBeaconEnabled.Value, _cfgBeaconVolume.Value);
            _input = new ModInput();
            _screenDetector = new ScreenDetector();

            _helpBrowser = new HelpBrowserController(
                Speech,
                Loc,
                Audio,
                code =>
                {
                    _cfgLanguage.Value = code;
                    Config.Save();
                });

            FocusManager = new FocusManager(Speech, Loc, Audio);

            _worldNav = new WorldNavigationController(
                Speech,
                Loc,
                Audio,
                () => _cfgAnnounceTravelMilestones.Value,
                enabled =>
                {
                    _cfgBeaconEnabled.Value = enabled;
                    Config.Save();
                });

            _mapNav = new MapNavigator(Speech, Loc, Audio);
            _fsi = new FarmShopInventoryController(Speech, Loc, Audio);
            _menuCtrl = new MenuAccessibilityController(Speech, Loc, _mapNav, _fsi);

            // 4. Apply Harmony patch groups with isolated try/catch guards
            _harmony = new Harmony(ModInfo.DemoPluginGuid);
            ApplyPatchGroup(typeof(FocusPatches), "FocusPatches");
            ApplyPatchGroup(typeof(DialogueAndPopupPatches), "DialogueAndPopupPatches");
            ApplyPatchGroup(typeof(GameplayPatches), "GameplayPatches");

            _lastGameLanguageIndex = PlayerPrefsController.LanguageIndex;
            SceneManager.sceneLoaded += OnSceneLoaded;

            string prismVersion = "unavailable";
            if (Speech.IsAvailable)
            {
                try
                {
                    prismVersion = PrismNative.PtrToUtf8String(PrismNative.prism_version_string());
                }
                catch
                {
                    prismVersion = "unknown";
                }
            }

            int patchCount = _harmony.GetPatchedMethods().Count();
            int thaiStrings = Loc.GetGameCatalogCount("th");
            Logger.LogInfo(
                $"=== {ModInfo.DemoPluginName} v{ModInfo.Version} Startup Summary === " +
                $"Prism={prismVersion} (Backend='{Speech.ActiveBackendName}', Available={Speech.IsAvailable}) | " +
                $"Language='{Loc.CurrentLanguage}' (ExternalFiles={loadedLocales}, ThaiGameStrings={thaiStrings}) | " +
                $"HarmonyPatchesApplied={patchCount}");
        }

        private void BindConfig()
        {
            _cfgLanguage = Config.Bind("General", "Language", "en", "Mod and screen reader language code (en, th, or external locale code).");
            _cfgBeaconEnabled = Config.Bind("AudioBeacon", "BeaconEnabled", true, "Enable procedural stereo audio beacon toward the selected world interactable.");
            _cfgBeaconVolume = Config.Bind("AudioBeacon", "BeaconVolume", 0.35f, new ConfigDescription("Audio beacon and UI cue volume (0.0 to 1.0).", new AcceptableValueRange<float>(0f, 1f)));
            _cfgAutoReadTooltips = Config.Bind("Speech", "AutoReadTooltips", true, "Automatically speak hover tooltips when activated.");
            _cfgAnnounceTravelMilestones = Config.Bind("Gameplay", "AnnounceTravelMilestones", true, "Announce distance remaining every 50 meters while biking.");
            _cfgAutoEnableAutoClickAnimals = Config.Bind("Gameplay", "AutoEnableAutoClickAnimals", true, "Automatically enable the game's built-in Auto Click Animals accessibility toggle if off.");
        }

        private void ApplyPatchGroup(Type patchType, string groupName)
        {
            try
            {
                _harmony?.PatchAll(patchType);
                Logger.LogInfo($"Applied Harmony patch group: {groupName}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to apply Harmony patch group {groupName}: {ex}");
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ScreenDetector.IsSaveResetOpen = false;
            ScreenDetector.IsFarmResultsOpen = false;
            _lastScreen = ScreenId.Unknown;
            StartCoroutine(RefreshAfterSceneLoad());
        }

        private IEnumerator RefreshAfterSceneLoad()
        {
            // Wait two frames so the Unity window & scene managers are live (enables Windows Narrator UIA)
            yield return null;
            yield return null;

            Speech.RefreshBackend();

            if (!_announcedWelcome)
            {
                _announcedWelcome = true;
                Speech.Output(Loc.T("mod.loaded"), interrupt: false);
            }

            if (!_appliedAutoClickPref && _cfgAutoEnableAutoClickAnimals.Value && SaveManager.IsSaveLoaded)
            {
                _appliedAutoClickPref = true;
                if (!SettingsData.IsAutoClickAnimals)
                {
                    SettingsData.SetIsAutoClickAnimals(true);
                    SaveManager.SaveSettings();
                }
            }
        }

        private void Update()
        {
            if (Audio != null)
            {
                Audio.Volume = _cfgBeaconVolume.Value;
            }

            // Future-proof check: watch PlayerPrefsController.LanguageIndex in case a future game update adds languages
            int gameLangIdx = PlayerPrefsController.LanguageIndex;
            if (gameLangIdx != _lastGameLanguageIndex)
            {
                _lastGameLanguageIndex = gameLangIdx;
                Logger.LogInfo($"Detected PlayerPrefsController.LanguageIndex change -> {gameLangIdx}.");
            }

            _input.Poll();

            ScreenId currentScreen = _screenDetector.Detect(_helpBrowser.IsOpen);

            // 1. Global shortcuts & Help Browser overlay (highest priority)
            if (_helpBrowser.HandleInput(_input, currentScreen))
            {
                return;
            }

            // Re-detect in case Help Browser just closed
            currentScreen = _screenDetector.Detect(_helpBrowser.IsOpen);

            // 2. Screen transition announcements & focus setup
            if (currentScreen != _lastScreen)
            {
                ScreenId prev = _lastScreen;
                _lastScreen = currentScreen;
                OnScreenTransition(prev, currentScreen);
            }

            // 3. Route input to active screen controller
            switch (currentScreen)
            {
                case ScreenId.GameplayStopped:
                    _worldNav.UpdateWorldStop(_input);
                    break;
                case ScreenId.GameplayTraveling:
                    _worldNav.UpdateTraveling(_input);
                    break;
                case ScreenId.Map:
                case ScreenId.Inventory:
                case ScreenId.Quests:
                case ScreenId.Upgrades:
                case ScreenId.Shop:
                case ScreenId.FarmCow:
                    _menuCtrl.Update(_input, currentScreen);
                    break;
                case ScreenId.InGamePauseSettings:
                    _menuCtrl.Update(_input, currentScreen);
                    FocusManager?.Update(_input, currentScreen);
                    break;
                default:
                    FocusManager?.Update(_input, currentScreen);
                    break;
            }
        }

        private void OnScreenTransition(ScreenId previous, ScreenId current)
        {
            if (current == ScreenId.Unknown || current == ScreenId.GameplayActionSequence)
            {
                return;
            }

            // Announce screen name for screens that don't speak a richer entry banner via patch/controller
            bool skipGenericHeader = current == ScreenId.Dialogue
                || current == ScreenId.InteractionPopup
                || current == ScreenId.DeliveryReceipt
                || current == ScreenId.NightSummary
                || current == ScreenId.DemoLetters
                || current == ScreenId.SaveResetModal
                || current == ScreenId.InGamePauseSettings
                || current == ScreenId.GameplayStopped
                || current == ScreenId.GameplayTraveling
                || current == ScreenId.Map
                || current == ScreenId.Inventory
                || current == ScreenId.Quests
                || current == ScreenId.Upgrades
                || current == ScreenId.Shop
                || current == ScreenId.FarmCow
                || current == ScreenId.Settings
                || current == ScreenId.Credits;

            if (!skipGenericHeader)
            {
                Speech.Output(HelpRegistry.GetScreenName(current, Loc), interrupt: false);
            }

            if (current == ScreenId.GameplayStopped)
            {
                _worldNav.OnEnteredWorldStop();
            }
            else if (current == ScreenId.GameplayTraveling)
            {
                _worldNav.OnEnteredTraveling();
            }
            else
            {
                _menuCtrl.OnScreenChanged(current);
                FocusManager?.OnScreenChanged(current);
            }
        }

        internal void SpeakModKey(string key, params object[] args)
        {
            Speech?.Output(Loc.T(key, args), interrupt: true);
        }

        internal string FormatCosts(ResourceChangeEffect[] costs)
        {
            return _fsi != null ? _fsi.FormatCosts(costs) : string.Empty;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _helpBrowser?.ForceCloseOnTeardown();
            _harmony?.UnpatchSelf();
            Speech?.Dispose();
            Instance = null;
        }
    }
}
