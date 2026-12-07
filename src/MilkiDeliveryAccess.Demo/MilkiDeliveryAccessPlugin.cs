using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Patches;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine;
using UnityEngine.EventSystems;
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
        internal ModSettingsData Settings { get; private set; } = null!;
        internal AudioBeaconSystem? Audio { get; private set; }
        internal FocusManager? FocusManager { get; private set; }
        internal MessageBufferController? MessageBuffer { get; private set; }

        private Harmony? _harmony;
        private ModConfigStore _configStore = null!;
        private ModInput _input = null!;
        private ScreenDetector _screenDetector = null!;
        private HelpBrowserController _helpBrowser = null!;
        private ModSettingsController _modSettings = null!;
        private WorldScannerController _worldScanner = null!;
        private WorldNavigationController _worldNav = null!;
        private MapNavigator _mapNav = null!;
        private FarmShopInventoryController _fsi = null!;
        private MenuAccessibilityController _menuCtrl = null!;
        private DebugCommandRunner _debugRunner = null!;

        private ScreenId _lastScreen = ScreenId.Unknown;
        private int _lastGameLanguageIndex = -1;
        private bool _announcedWelcome;
        private bool _appliedAutoClickPref;
        private float _lastUpdateErrorLogTime = -10f;

        internal bool IsHelpBrowserOpen => _helpBrowser != null && _helpBrowser.IsOpen;
        internal bool IsModSettingsOpen => _modSettings != null && _modSettings.IsOpen;
        internal bool IsWorldScannerOpen => _worldScanner != null && _worldScanner.IsOpen;
        internal bool IsAnyModOverlayOpen => IsHelpBrowserOpen || IsModSettingsOpen || IsWorldScannerOpen;
        internal bool IsSelectingCowFood => _fsi != null && _fsi.IsSelectingCowFood;
        internal bool AutoReadTooltips => Settings != null && Settings.AutoReadTooltips;

        internal static void LogDebug(string message)
        {
            var inst = Instance;
            if (inst != null && inst.Settings != null && inst.Settings.DebugLogging)
            {
                Log?.LogInfo("[Debug] " + message);
            }
        }

        internal bool CanSpeakGameEvent()
        {
            return Application.isFocused && !IsAnyModOverlayOpen;
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // 1. Bind & load all 39 ModSettingsData entries from BepInEx config
            _configStore = new ModConfigStore(Config);
            Settings = _configStore.Load();

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? AppDomain.CurrentDomain.BaseDirectory;

            // 2. Speech backend (Prism v0.18.4 x64 + thread-safe SpeechQueue)
            Speech = new PrismSpeechService(
                PrismSpeechService.DefaultHistoryCapacity,
                msg => Logger.LogInfo(msg));
            Speech.Initialize(pluginDir);

            // 3. Localization (EN/TH built-in .txt + external locales/*.txt with legacy .json fallback)
            Loc = new LocalizationManager(loadEmbeddedResources: true);
            int loadedLocales = Loc.LoadExternalLocales(Path.Combine(pluginDir, "locales"));
            if (loadedLocales == 0)
            {
                loadedLocales = Loc.LoadExternalLocales(Path.Combine(pluginDir, "..", "locales"));
            }
            Loc.SetLanguage(Settings.Language);
            Settings.Language = Loc.CurrentLanguage;
            Speech.LanguageCode = Loc.CurrentLanguage;
            Loc.LanguageChanged += OnLanguageChanged;
            Logger.LogInfo($"Localization ready: current='{Loc.CurrentLanguage}', externalFiles={loadedLocales}, activeGameTranslations={Loc.GetGameCatalogCount(Loc.CurrentLanguage)}.");

            // 4. Audio Beacon + Accessibility Controllers
            Audio = new AudioBeaconSystem(gameObject, Settings);
            _input = new ModInput();
            _screenDetector = new ScreenDetector();
            FocusManager = new FocusManager(Speech, Loc, Audio, Settings);

            _helpBrowser = new HelpBrowserController(
                Speech,
                Loc,
                Audio,
                Settings,
                code =>
                {
                    Settings.Language = code;
                    _configStore.Save(Settings);
                },
                HandleOverlayClosedFocus);

            _modSettings = new ModSettingsController(
                Speech,
                Loc,
                Audio,
                Settings,
                OnSettingsChangedFromMenu,
                HandleOverlayClosedFocus);

            _worldScanner = new WorldScannerController(
                Speech,
                Loc,
                Audio,
                Settings,
                () => _configStore.Save(Settings),
                HandleOverlayClosedFocus);

            _worldNav = new WorldNavigationController(
                Speech,
                Loc,
                Audio,
                Settings,
                () => _configStore.Save(Settings));

            _mapNav = new MapNavigator(Speech, Loc, Audio, Settings);
            _fsi = new FarmShopInventoryController(Speech, Loc, Audio, Settings);
            _menuCtrl = new MenuAccessibilityController(Speech, Loc, Audio, Settings, _mapNav, _fsi);
            MessageBuffer = new MessageBufferController(Speech, Loc, Audio, Settings);
            _debugRunner = new DebugCommandRunner(this, pluginDir);

            // 5. Apply Harmony patch groups with isolated try/catch guards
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
                $"Prism={prismVersion} (Backend='{Speech.ActiveBackendName}', ScreenReader={Speech.IsScreenReaderBackend}, Available={Speech.IsAvailable}) | " +
                $"Language='{Loc.CurrentLanguage}' (ExternalFiles={loadedLocales}, ThaiGameStrings={thaiStrings}) | " +
                $"WrapMenus={Settings.WrapMenus}, ShiftTab={Settings.EnableShiftTabNavigation}, DebugLogging={Settings.DebugLogging} | " +
                $"HarmonyPatchesApplied={patchCount}");
        }

        private void OnLanguageChanged(string newCode)
        {
            if (Speech != null)
            {
                Speech.LanguageCode = newCode;
            }
            LogDebug($"LanguageChanged -> '{newCode}'");
        }

        private void HandleOverlayClosedFocus(GameObject? savedSelection, bool announce)
        {
            if (IsAnyModOverlayOpen)
            {
                return;
            }

            ScreenId underlying = _screenDetector.Detect(false, false, false);
            FocusManager?.RestoreAfterOverlayClose(savedSelection, underlying, announce);
        }

        private void OnSettingsChangedFromMenu(ModSettingsData settings, string? changedId, string? changedValue)
        {
            if (Speech != null)
            {
                Speech.LanguageCode = Loc.CurrentLanguage;
            }

            _helpBrowser?.SyncSettings();
            _worldScanner?.SyncSettings();
            MessageBuffer?.SyncSettings();

            if (settings.AutoEnableAutoClickAnimals && SaveManager.IsSaveLoaded && !SettingsData.IsAutoClickAnimals)
            {
                SettingsData.SetIsAutoClickAnimals(true);
                SaveManager.SaveSettings();
            }

            bool isReset = string.Equals(changedId, "reset_defaults", StringComparison.Ordinal);
            bool saved = _configStore.Save(settings);
            if (saved || isReset)
            {
                string label = !string.IsNullOrEmpty(changedId) ? changedId! : "settings";
                string val = changedValue ?? (isReset ? "defaults" : string.Empty);
                LogDebug($"ModSettings saved: {label} = {val}");
            }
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
            Logger.LogInfo($"Scene loaded: '{scene.name}' (mode={mode})");
            ScreenDetector.IsSaveResetOpen = false;
            ScreenDetector.IsFarmResultsOpen = false;
            ScreenDetector.IsFarmResultsClosing = false;
            _modSettings?.Close(announce: false);
            _helpBrowser?.CloseIfOpen(announce: false);
            _worldScanner?.Close(announce: false);
            if (scene.name == SceneTransitionManager.SCENE_MENU_MAIN)
            {
                MessageBuffer?.Clear(resetActiveCategory: true);
                GameplayPatches.ResetSessionFlags();
            }
            FocusManager?.OnSceneReset();
            _lastScreen = ScreenId.Unknown;

            // Probe for a dedicated screen reader (e.g. Windows Narrator UIA) as early as possible
            // before scene Start() / TEMP_LettersManager speaks on a fallback engine.
            Speech?.RefreshBackend(onlyIfUnavailableOrFallback: true);

            StartCoroutine(RefreshAfterSceneLoad());
        }

        private IEnumerator RefreshAfterSceneLoad()
        {
            // Wait two frames so the Unity window & scene managers are live (enables Windows Narrator UIA)
            yield return null;
            yield return null;

            // CRITICAL FIX: Never stop/recreate an already-working dedicated screen reader (like NVDA/JAWS/Narrator)!
            // Only probe if backend is unavailable or on a fallback engine (OneCore/SAPI).
            Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);

            if (!_announcedWelcome)
            {
                _announcedWelcome = true;
                // Queue so startup mod.loaded NEVER interrupts or cuts off the Demo welcome popup!
                Speech.Enqueue(Loc.T("mod.loaded"), SpeechPriority.Queued);
            }

            if (!_appliedAutoClickPref && Settings.AutoEnableAutoClickAnimals && SaveManager.IsSaveLoaded)
            {
                _appliedAutoClickPref = true;
                if (!SettingsData.IsAutoClickAnimals)
                {
                    SettingsData.SetIsAutoClickAnimals(true);
                    SaveManager.SaveSettings();
                }
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _input?.OnFocusChanged(hasFocus);

            if (!hasFocus)
            {
                Audio?.StopAll();
                LogDebug("Application lost focus (Alt-Tab / Steam Overlay) — paused mod input and beacon.");
            }
            else
            {
                // Upgrade fallback speech engine to UIA/NVDA as soon as Unity's HWND gains focus
                // so the very first spoken popup never starts on OneCore and gets cut off later.
                Speech?.RefreshBackend(onlyIfUnavailableOrFallback: true);
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
                if (!IsAnyModOverlayOpen && _screenDetector != null)
                {
                    FocusManager?.HealCurrentScreenFocus(_screenDetector.Detect(false, false, false));
                }
                LogDebug("Application regained focus.");
            }
        }

        private void Update()
        {
            try
            {
                UpdateCore();
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime - _lastUpdateErrorLogTime >= 2f)
                {
                    _lastUpdateErrorLogTime = Time.unscaledTime;
                    Logger.LogError($"Unhandled exception in Update(): {ex}");
                }
            }
        }

        private void LateUpdate()
        {
            try
            {
                // If queued speech is about to flush on a fallback engine (e.g. OneCore at startup),
                // upgrade to UIA/screen reader BEFORE flushing so the utterance is never cut off mid-speech.
                if (Speech != null && Speech.PendingQueueCount > 0 && !Speech.IsScreenReaderBackend)
                {
                    Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);
                }

                // Coalesce any same-frame Queued utterances cleanly using language-aware JoinSentences
                Speech?.FlushPending(Loc.CurrentLanguage);
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime - _lastUpdateErrorLogTime >= 2f)
                {
                    _lastUpdateErrorLogTime = Time.unscaledTime;
                    Logger.LogError($"Unhandled exception in LateUpdate(): {ex}");
                }
            }
        }

        private void UpdateCore()
        {
            // Steam Overlay / Alt-Tab safety: never poll keys or pulse audio beacon while unfocused
            if (!Application.isFocused)
            {
                _input.Clear();
                if (Settings.EnableDebugCommands && _debugRunner != null)
                {
                    _debugRunner.Update(_screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen));
                }
                return;
            }

            // Watch PlayerPrefsController.LanguageIndex in case a future game update adds languages
            int gameLangIdx = PlayerPrefsController.LanguageIndex;
            if (gameLangIdx != _lastGameLanguageIndex)
            {
                _lastGameLanguageIndex = gameLangIdx;
                Logger.LogInfo($"Detected PlayerPrefsController.LanguageIndex change -> {gameLangIdx}.");
            }

            _input.Poll(Settings.EnableShiftTabNavigation);

            ScreenId currentScreen = _screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen);
            _debugRunner.Update(currentScreen);

            // 1. Global screen-reader hotkeys (Ctrl, F4, F5, F2, Shift+F1, F1)
            if (_helpBrowser.HandleGlobalHotkeys(
                _input,
                currentScreen,
                beforeOpenBrowser: () =>
                {
                    _modSettings.Close(announce: false);
                    _worldScanner.Close(announce: false);
                }))
            {
                return;
            }

            // 2. F6 Mod Settings toggle (available on any screen)
            if (_input.ModSettingsF6)
            {
                if (_modSettings.IsOpen)
                {
                    _modSettings.Close(announce: true);
                }
                else
                {
                    _helpBrowser.CloseIfOpen(announce: false);
                    _worldScanner.Close(announce: false);
                    _modSettings.Open();
                }
                return;
            }

            // 3. F7 World Scanner toggle (active during GameplayStopped or closing if already open)
            if (_input.WorldScannerF7)
            {
                if (_worldScanner.IsOpen)
                {
                    _worldScanner.Close(announce: true);
                    return;
                }
                if (currentScreen == ScreenId.GameplayStopped)
                {
                    _helpBrowser.CloseIfOpen(announce: false);
                    _modSettings.Close(announce: false);
                    _worldScanner.TryOpen(_worldNav);
                    return;
                }
            }

            // 3b. Opt-in debug hotkeys (F9 status, Shift+F9 audit_cues; strictly disabled unless EnableDebugCommands == true)
            if (_debugRunner.TryHandleHotkey(_input, currentScreen))
            {
                return;
            }

            // 4. Active mod overlay modal input routing
            if (_helpBrowser.HandleBrowserInput(_input))
            {
                return;
            }
            if (_modSettings.HandleInput(_input))
            {
                return;
            }
            if (_worldScanner.HandleInput(_input, _worldNav))
            {
                return;
            }

            // 5. Screen transition announcements & focus setup
            if (currentScreen != _lastScreen)
            {
                ScreenId prev = _lastScreen;
                _lastScreen = currentScreen;
                OnScreenTransition(prev, currentScreen);
            }

            // 5b. Gameplay-only categorized message buffer review (, / . / [ / ] + Shift + Controller Right Stick)
            if (MessageBuffer != null && MessageBuffer.HandleInput(_input, currentScreen))
            {
                return;
            }

            // 6. Route input to active game screen controller
            switch (currentScreen)
            {
                case ScreenId.MenuTransition:
                case ScreenId.SceneTransition:
                    break;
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
                    if (!_menuCtrl.Update(_input, currentScreen))
                    {
                        FocusManager?.Update(_input, currentScreen);
                    }
                    break;
                default:
                    FocusManager?.Update(_input, currentScreen);
                    break;
            }
        }

        private void OnScreenTransition(ScreenId previous, ScreenId current)
        {
            Logger.LogInfo($"Screen transition: {previous} -> {current}");

            if (current == ScreenId.Unknown
                || current == ScreenId.GameplayActionSequence
                || current == ScreenId.MenuTransition
                || current == ScreenId.SceneTransition)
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
                || current == ScreenId.Credits
                || current == ScreenId.IntroCutscene;

            if (!skipGenericHeader && Settings.AutoReadScreenTransitions)
            {
                Speech.Enqueue(HelpRegistry.GetScreenName(current, Loc), SpeechPriority.Queued);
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

        internal void RecordGameplayMessage(BufferCategory category, string? text)
        {
            MessageBuffer?.Record(category, text);
        }

        internal void SimulateFocusForDebug(bool hasFocus)
        {
            OnApplicationFocus(hasFocus);
        }

        internal void CloseAllModOverlaysForDebug()
        {
            _helpBrowser?.CloseIfOpen(announce: false);
            _modSettings?.Close(announce: false);
            _worldScanner?.Close(announce: false);
        }

        internal void ApplyExternalSettingChangeForDebug(string settingId, string value)
        {
            if (Speech != null)
            {
                Speech.LanguageCode = Loc.CurrentLanguage;
            }
            _helpBrowser?.SyncSettings();
            _worldScanner?.SyncSettings();
            MessageBuffer?.SyncSettings();

            if (Settings.AutoEnableAutoClickAnimals && SaveManager.IsSaveLoaded && !SettingsData.IsAutoClickAnimals)
            {
                SettingsData.SetIsAutoClickAnimals(true);
                SaveManager.SaveSettings();
            }

            _configStore.Save(Settings);
            LogDebug($"ModSettings saved: {settingId} = {value}");
        }

        internal bool QueueSyntheticKeyForDebug(string keyName)
        {
            return _input != null && _input.QueueSyntheticKey(keyName);
        }

        internal bool QueueSyntheticPadForDebug(string actionName)
        {
            return _input != null && _input.QueueSyntheticPad(actionName);
        }

        internal void SpeakModKey(string key, SpeechPriority priority = SpeechPriority.Interrupt, params object[] args)
        {
            Speech?.Enqueue(Loc.T(key, args), priority);
        }

        internal string FormatCosts(ResourceChangeEffect[] costs)
        {
            return _fsi != null ? _fsi.FormatCosts(costs) : string.Empty;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Loc != null)
            {
                Loc.LanguageChanged -= OnLanguageChanged;
            }
            _helpBrowser?.ForceCloseOnTeardown();
            _modSettings?.ForceCloseOnTeardown();
            _worldScanner?.ForceCloseOnTeardown();
            Audio?.StopAll();
            _harmony?.UnpatchSelf();
            Speech?.Dispose();
            Instance = null;
        }
    }
}
