using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Diagnostics;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Input;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Patches;
using MilkiDeliveryAccess.Demo.Reflection;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace MilkiDeliveryAccess.Demo
{
    [BepInPlugin(ModInfo.DemoPluginGuid, ModInfo.DemoPluginName, ModInfo.Version)]
    public sealed class MilkiDeliveryAccessPlugin : BaseUnityPlugin
    {
        private const int SubsystemFailurePauseThreshold = 5;
        private const float SubsystemErrorLogThrottleSeconds = 5f;

        private sealed class SubsystemFaultState
        {
            public int ConsecutiveErrors;
            public bool Paused;
            public float LastLogTime = -999f;
        }

        internal static MilkiDeliveryAccessPlugin? Instance { get; private set; }
        internal static ManualLogSource? Log { get; private set; }

        internal PrismSpeechService Speech { get; private set; } = null!;
        internal LocalizationManager Loc { get; private set; } = null!;
        internal ModSettingsData Settings { get; private set; } = null!;
        internal PatchHealthReport PatchHealth { get; private set; } = new PatchHealthReport();
        internal InputModeTracker InputModeTracker { get; private set; } = null!;
        internal AudioBeaconSystem? Audio { get; private set; }
        internal FocusManager? FocusManager { get; private set; }
        internal MessageBufferController? MessageBuffer { get; private set; }

        private readonly Dictionary<string, SubsystemFaultState> _subsystemFaults =
            new Dictionary<string, SubsystemFaultState>(StringComparer.Ordinal);
        private bool _announcedSubsystemError;

        private Harmony? _harmony;
        private ModConfigStore _configStore = null!;
        private ModInput _input = null!;
        private SteamOverlayMonitor _steamOverlay = null!;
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
        private bool _preOverlayHoldActive;
        private float _preOverlayHoldExpiresAt;
        private bool _speechHoldForAutoDismiss;
        private float _speechHoldExpiresAt;

        private const float PreOverlaySpeechHoldSeconds = 0.038f;
        private const float AutoDismissSpeechHoldHardCapSeconds = 0.45f;
        private const long RecentUtteranceReplayWindowMs = 500;

        internal bool IsHelpBrowserOpen => _helpBrowser != null && _helpBrowser.IsOpen;
        internal bool IsModSettingsOpen => _modSettings != null && _modSettings.IsOpen;
        internal bool IsWorldScannerOpen => _worldScanner != null && _worldScanner.IsOpen;
        internal bool IsSteamOverlayOpen => _steamOverlay != null && _steamOverlay.IsOverlayOpen;
        internal bool ShouldSuppressSteamCancel => _steamOverlay != null && _steamOverlay.ShouldSuppressCancel;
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
            return Application.isFocused && !IsAnyModOverlayOpen && !IsSteamOverlayOpen;
        }

        /// <summary>How long to wait after the game window gets focus, so the screen reader's own window title does not cut the text off.</summary>
        private const float MissedOpeningFocusDelaySeconds = 0.5f;

        private Func<string>? _missedOpening;
        private ScreenId _missedOpeningScreen;
        private float _missedOpeningReadyAt;
        private bool _overlayClosingByF8;

        /// <summary>
        /// Speaks the text of a dialogue or popup that just opened. If the player is in another window, the Steam
        /// Overlay or a mod menu, it is spoken when they come back and that screen is still open.
        /// </summary>
        /// <param name="buildMessage">Called when the text is spoken, so it has the language and focus of that moment.</param>
        internal void SpeakOpening(ScreenId screen, Func<string> buildMessage, SpeechPriority priority = SpeechPriority.Queued)
        {
            if (CanSpeakGameEvent())
            {
                _missedOpening = null;
                Speech.Enqueue(buildMessage(), priority);
                return;
            }
            _missedOpening = buildMessage;
            _missedOpeningScreen = screen;
        }

        private const int MaxMissedBubbles = 4;
        private readonly List<Func<string>> _missedBubbles = new List<Func<string>>();

        /// <summary>
        /// Speaks a tutorial or shop bubble. These appear next to a screen instead of being one, so when the player is
        /// away they are kept apart from <see cref="SpeakOpening"/> and spoken after it.
        /// </summary>
        /// <param name="buildMessage">Returns an empty text when the bubble is no longer there.</param>
        internal void SpeakBubble(Func<string> buildMessage, SpeechPriority priority)
        {
            if (CanSpeakGameEvent())
            {
                Speech.Enqueue(buildMessage(), priority);
                return;
            }
            if (_missedBubbles.Count == MaxMissedBubbles) _missedBubbles.RemoveAt(0);
            _missedBubbles.Add(buildMessage);
        }

        private bool IsMissedOpeningFor(ScreenId screen)
        {
            return _missedOpening != null && screen == _missedOpeningScreen;
        }

        private void SpeakMissedOpening(ScreenId current)
        {
            if ((_missedOpening == null && _missedBubbles.Count == 0)
                || IsAnyModOverlayOpen
                || Time.unscaledTime < _missedOpeningReadyAt
                || current == ScreenId.Unknown
                || current == ScreenId.SceneTransition
                || current == ScreenId.MenuTransition
                || current == ScreenId.GameplayActionSequence)
            {
                return;
            }

            Func<string>? buildMessage = _missedOpening;
            bool stillOpen = IsMissedOpeningFor(current);
            _missedOpening = null;
            if (stillOpen && buildMessage != null)
            {
                Speech.Enqueue(buildMessage(), SpeechPriority.Queued);
            }

            var bubbles = _missedBubbles.ToArray();
            _missedBubbles.Clear();
            foreach (Func<string> buildBubble in bubbles)
            {
                string text = buildBubble();
                if (text.Length > 0) Speech.Enqueue(text, SpeechPriority.Queued);
            }
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // 1. Bind & load all 46 ModSettingsData entries from BepInEx config
            _configStore = new ModConfigStore(Config);
            _configStore.WriteFailed += OnSettingsWriteFailed;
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

            // 4. Audio Beacon + Input Mode Tracking + Accessibility Controllers
            Audio = new AudioBeaconSystem(gameObject, Settings);
            InputModeTracker = new InputModeTracker();
            InputModeTracker.ModeChanged += OnInputModeChanged;
            _input = new ModInput(InputModeTracker);
            _steamOverlay = new SteamOverlayMonitor(msg => Logger.LogInfo(msg), LogDebug);
            Loc.ActiveInputMode = InputModeTracker.ActiveMode;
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

            // 5. Apply every Harmony hook individually inside its own try/catch via ResilientPatcher
            _harmony = new Harmony(ModInfo.DemoPluginGuid);
            PatchHealth = ResilientPatcher.ApplyAll(_harmony, Logger);
            Logger.LogInfo(PatchHealth.FormatSummary());
            if (!PatchHealth.IsFullyHealthy)
            {
                Logger.LogWarning(PatchHealth.FormatFailedDetails());
            }

            try
            {
                _lastGameLanguageIndex = PlayerPrefsController.LanguageIndex;
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Could not read initial PlayerPrefsController.LanguageIndex: {ex.Message}");
            }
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
                $"WrapMenus={Settings.WrapMenus}, FirstLetterNav={Settings.FirstLetterNavigation}, ShiftTab={Settings.EnableShiftTabNavigation}, StartupDemoNotice={Settings.ShowStartupDemoNotice}, SteamOverlayLoaded={_steamOverlay.IsSteamOverlayLoaded}, DebugLogging={Settings.DebugLogging} | " +
                $"HarmonyPatchesApplied={patchCount} (Healthy={PatchHealth.SucceededCount}/{PatchHealth.TotalCount}, Failed={PatchHealth.FailedCount})");
        }

        private void OnInputModeChanged(InputMode mode)
        {
            if (Loc != null)
            {
                Loc.ActiveInputMode = mode;
            }
            LogDebug($"InputModeChanged -> {mode}");
        }

        private void OnLanguageChanged(string newCode)
        {
            if (Speech != null)
            {
                Speech.LanguageCode = newCode;
            }
            FocusManager?.OnLanguageChanged();
            _fsi?.OnLanguageChanged();
            if (_worldNav != null) _worldScanner?.OnLanguageChanged(_worldNav);
            LogDebug($"LanguageChanged -> '{newCode}'");
        }

        private void HandleOverlayClosedFocus(GameObject? savedSelection, bool announce)
        {
            if (IsAnyModOverlayOpen)
            {
                return;
            }

            ScreenId underlying = _screenDetector.Detect(false, false, false);
            if (IsMissedOpeningFor(underlying))
            {
                // The whole text, with the focused button, is spoken next.
                announce = false;
            }
            if (underlying == ScreenId.FarmCow && ScreenDetector.IsFarmResultsOpen)
            {
                _fsi?.RestoreFarmResultsAfterOverlayClose(announce);
                return;
            }
            if (underlying == ScreenId.Map)
            {
                if (announce) _mapNav?.ReannounceCurrent();
                return;
            }
            if (underlying == ScreenId.Inventory
                || underlying == ScreenId.Quests
                || underlying == ScreenId.Upgrades
                || underlying == ScreenId.Shop
                || underlying == ScreenId.FarmCow)
            {
                if (announce) _fsi?.ReannounceCurrentScreen(underlying);
                return;
            }
            FocusManager?.RestoreAfterOverlayClose(savedSelection, underlying, announce);
        }

        private bool _settingsWriteFailureSpoken;
        private bool _settingsWriteFailurePending;
        private int _settingsWriteFailureFrame;

        private void OnSettingsWriteFailed()
        {
            if (_settingsWriteFailureSpoken) return;
            _settingsWriteFailurePending = true;
            _settingsWriteFailureFrame = Time.frameCount;
        }

        /// <summary>
        /// Speaks the notice a frame later, after the changed setting itself, which interrupts anything already queued.
        /// </summary>
        private void SpeakPendingSettingsWriteFailure()
        {
            if (!_settingsWriteFailurePending || !_announcedWelcome || Time.frameCount <= _settingsWriteFailureFrame) return;
            _settingsWriteFailurePending = false;
            _settingsWriteFailureSpoken = true;
            Speech?.Enqueue(Loc.T("settings.not_saved"), SpeechPriority.Queued);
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
            FocusManager?.SyncSettings();
            _fsi?.SyncSettings();

            try
            {
                if (settings.AutoEnableAutoClickAnimals && SaveManager.IsSaveLoaded && !SettingsData.IsAutoClickAnimals)
                {
                    SettingsData.SetIsAutoClickAnimals(true);
                    SaveManager.SaveSettings();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed syncing AutoClickAnimals preference: {ex.Message}");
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

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Logger.LogInfo($"Scene loaded: '{scene.name}' (mode={mode})");
            ResetSubsystemFaults();
            ResilientPatcher.ResetErrorThrottle();
            ScreenDetector.IsSaveResetOpen = false;
            ScreenDetector.IsFarmResultsOpen = false;
            ScreenDetector.IsFarmResultsClosing = false;
            _missedOpening = null;
            RunSubsystem("ModSettings", () => _modSettings?.Close(announce: false));
            RunSubsystem("HelpBrowser", () => _helpBrowser?.CloseIfOpen(announce: false));
            RunSubsystem("WorldScanner", () => _worldScanner?.Close(announce: false));
            try
            {
                if (scene.name == SceneTransitionManager.SCENE_MENU_MAIN)
                {
                    MessageBuffer?.Clear(resetActiveCategory: true);
                    GameplayPatches.ResetSessionFlags();
                }
                else
                {
                    GameplayPatches.OnSceneChanged();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"OnSceneLoaded session reset warning: {ex.Message}");
            }
            RunSubsystem("FocusManager", () => FocusManager?.OnSceneReset());
            DialogueAndPopupPatches.ResetLastSpeaker();
            _worldNav?.ResetLocationTracking();
            _fsi?.ClearFarmResultsState();
            _fsi?.ClearFarmCowSelectionState();
            _menuCtrl?.ResetFirstLetter();
            _appliedAutoClickPref = false;
            _lastScreen = ScreenId.Unknown;

            // Probe for a dedicated screen reader (e.g. Windows Narrator UIA) as early as possible
            // before scene Start() / TEMP_LettersManager speaks on a fallback engine.
            Speech?.RefreshBackend(onlyIfUnavailableOrFallback: true);

            StartCoroutine(RefreshAfterSceneLoad());
        }

        /// <summary>
        /// Remembers the player's own choice in the game's settings, so the mod does not switch the option back on later.
        /// </summary>
        internal void RememberAutoClickChoice(bool enabled)
        {
            if (Settings.AutoEnableAutoClickAnimals == enabled) return;
            Settings.AutoEnableAutoClickAnimals = enabled;
            _configStore.Save(Settings);
        }

        internal void EnsureWelcomeAnnounced()
        {
            if (_announcedWelcome || Speech == null || Loc == null)
            {
                return;
            }

            _announcedWelcome = true;
            // Upgrade fallback engine before queuing welcome so NVDA/Narrator speaks mod.loaded FIRST,
            // ahead of either the Demo welcome notice (when enabled) or Main Menu (when Demo notice is disabled).
            Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);
            Speech.Enqueue(Loc.T("mod.loaded"), SpeechPriority.Queued);

            if (PatchHealth != null && !PatchHealth.IsFullyHealthy)
            {
                string warn = PatchHealth.FormatWarningAnnouncement(Loc);
                if (!string.IsNullOrEmpty(warn))
                {
                    Speech.Enqueue(warn, SpeechPriority.Queued);
                }
            }
        }

        private IEnumerator RefreshAfterSceneLoad()
        {
            // Wait two frames so the Unity window & scene managers are live (enables Windows Narrator UIA)
            yield return null;
            yield return null;

            // CRITICAL FIX: Never stop/recreate an already-working dedicated screen reader (like NVDA/JAWS/Narrator)!
            // Only probe if backend is unavailable or on a fallback engine (OneCore/SAPI).
            Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);

            // Fallback in case the initial scene had no early letter/screen transition announcement yet
            EnsureWelcomeAnnounced();

            try
            {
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
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed applying startup AutoClickAnimals preference: {ex.Message}");
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _input?.OnFocusChanged(hasFocus);
            _steamOverlay?.OnFocusChanged();

            if (!hasFocus)
            {
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
                RunSubsystem("AudioBeaconSystem", () => Audio?.StopAll());
                RunSubsystem("WorldNavigationController", () => _worldNav?.CancelManualRiding());
                LogDebug("Application lost focus (Alt-Tab / Steam Overlay) — paused mod input and beacon.");
            }
            else
            {
                _missedOpeningReadyAt = Time.unscaledTime + MissedOpeningFocusDelaySeconds;

                // Upgrade fallback speech engine to UIA/NVDA as soon as Unity's HWND gains focus
                // so the very first spoken popup never starts on OneCore and gets cut off later.
                Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
                if (!IsAnyModOverlayOpen && _screenDetector != null)
                {
                    ScreenId cur = RunSubsystem("ScreenDetector", () => _screenDetector.Detect(false, false, false), ScreenId.Unknown);
                    RunSubsystem("FocusManager", () => FocusManager?.HealCurrentScreenFocus(cur));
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

        private void ReleaseShiftTabSpeechHold(bool notifyNoOverlayIfPreHold)
        {
            bool wasPreHoldOnly = _preOverlayHoldActive && !_speechHoldForAutoDismiss;
            _preOverlayHoldActive = false;
            _preOverlayHoldExpiresAt = 0f;
            _speechHoldForAutoDismiss = false;
            _speechHoldExpiresAt = 0f;

            if (wasPreHoldOnly && notifyNoOverlayIfPreHold)
            {
                _steamOverlay?.NotifyShiftTabNoOverlayObserved();
            }

            if (Speech != null && Speech.IsEmissionHeld)
            {
                Speech.EndEmissionHold(Loc?.CurrentLanguage);
            }
        }

        private void UpdateShiftTabSpeechHold()
        {
            if (Speech == null)
            {
                return;
            }

            if (!Speech.IsEmissionHeld)
            {
                _preOverlayHoldActive = false;
                _speechHoldForAutoDismiss = false;
                return;
            }

            float now = Time.unscaledTime;
            if (_speechHoldForAutoDismiss)
            {
                if (_steamOverlay != null && _steamOverlay.ShouldHoldSpeechAfterAutoDismiss && now < _speechHoldExpiresAt)
                {
                    return;
                }
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
                return;
            }

            if (_preOverlayHoldActive)
            {
                if (now < _preOverlayHoldExpiresAt)
                {
                    return;
                }
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: true);
                return;
            }

            Speech.EndEmissionHold(Loc?.CurrentLanguage);
        }

        private Vector2 _lastPointerPosition;
        private float _lastPointerMoveTime = -10f;

        /// <summary>
        /// True when the player is moving the mouse, as opposed to it resting wherever it was left.
        /// </summary>
        internal bool PointerMovedRecently()
        {
            Vector2 position = CursorManager.CursorPosition;
            if (position != _lastPointerPosition)
            {
                _lastPointerPosition = position;
                _lastPointerMoveTime = Time.unscaledTime;
            }
            return Time.unscaledTime - _lastPointerMoveTime < 1f;
        }

        private const int ScreenReaderProbeIntervalMs = 5000;
        private float _nextScreenReaderProbeAt;

        private void LateUpdate()
        {
            try
            {
                PointerMovedRecently();
                UpdateShiftTabSpeechHold();
                SpeakPendingSettingsWriteFailure();

                // If queued speech is about to flush on a fallback engine (e.g. OneCore at startup),
                // upgrade to UIA/screen reader BEFORE flushing so the utterance is never cut off mid-speech.
                // Menu speech interrupts and never waits in the queue, so also look again every few seconds while the
                // mod is speaking. That finds a screen reader that was restarted during the game. UIA counts as a screen
                // reader, but NVDA or JAWS may only have been starting when it was chosen.
                if (Speech != null && (!Speech.IsScreenReaderBackend || Speech.IsGeneralScreenReaderRoute)
                    && ((Speech.PendingQueueCount > 0 && !Speech.IsScreenReaderBackend)
                        || (Time.unscaledTime >= _nextScreenReaderProbeAt
                            && Speech.GetRecentDispatchedText(ScreenReaderProbeIntervalMs) != null)))
                {
                    _nextScreenReaderProbeAt = Time.unscaledTime + ScreenReaderProbeIntervalMs / 1000f;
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
            // Monitor Steam Overlay state and low-level Shift+Tab / F8 hook before focus gate
            // because Steam Overlay keeps Application.isFocused == true while stealing Unity keyboard input.
            _input.ReadReleasesBeforeOverlay(out bool tabReleasedNow, out bool shiftReleasedNow);
            if (tabReleasedNow) _steamOverlay.NotifyUnityTabReleased();
            if (shiftReleasedNow) _steamOverlay.NotifyUnityShiftReleased();

            _steamOverlay.Update(
                Settings.EnableShiftTabNavigation,
                out bool steamOverlayOpened,
                out bool steamOverlayClosed,
                out bool steamOverlaySilentRecovered,
                out bool steamOverlayAutoDismissStarted,
                out bool steamOverlayCloseRequested,
                out bool lowLevelShiftTab,
                out bool lowLevelForwardTab);

            if (steamOverlayAutoDismissStarted)
            {
                // Hold speech emission across synthetic VK_ESCAPE auto-dismiss + post-key-up settle so NVDA
                // never silences the Shift+Tab navigation announcement mid-utterance (cutting off "X of 5").
                _preOverlayHoldActive = false;
                _speechHoldForAutoDismiss = true;
                _speechHoldExpiresAt = Time.unscaledTime + AutoDismissSpeechHoldHardCapSeconds;
                bool alreadyHeld = Speech.IsEmissionHeld;
                if (!alreadyHeld)
                {
                    Speech.BeginEmissionHold();
                }
                if (!Speech.HasHeldUtterance)
                {
                    string? recent = Speech.GetRecentDispatchedText(RecentUtteranceReplayWindowMs);
                    if (!string.IsNullOrEmpty(recent))
                    {
                        Speech.StageReplayDuringHold(recent, Loc.CurrentLanguage);
                    }
                }
            }

            if (steamOverlayOpened)
            {
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
                RunSubsystem("AudioBeaconSystem", () => Audio?.StopAll());
                RunSubsystem("WorldNavigationController", () => _worldNav?.CancelManualRiding());
                _input.Clear();
                _input.DiscardPendingDeviceNotices();
                Logger.LogInfo("Steam Overlay opened — paused mod input and beacon.");
                Speech.Enqueue(Loc.T("mod.steam_overlay.opened"), SpeechPriority.High);
                _overlayClosingByF8 = false;
            }
            else if (steamOverlayClosed)
            {
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
                _input.OnFocusChanged(true);
                if (_overlayClosingByF8)
                {
                    _input.OnOverlayClosedByF8();
                }
                _overlayClosingByF8 = false;
                Speech.RefreshBackend(onlyIfUnavailableOrFallback: true);
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
                ScreenId resumedScreen = RunSubsystem(
                    "ScreenDetector",
                    () => _screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen),
                    ScreenId.Unknown);
                string resumedName = HelpRegistry.GetScreenName(resumedScreen, Loc);
                Logger.LogInfo($"Steam Overlay closed — returned to {resumedScreen}.");
                Speech.Enqueue(Loc.T("mod.steam_overlay.closed", resumedName), SpeechPriority.High);
                if (!IsAnyModOverlayOpen)
                {
                    HandleOverlayClosedFocus(null, announce: true);
                }
            }
            else if (steamOverlaySilentRecovered)
            {
                _input.OnSilentOverlayDismissed(_steamOverlay.TabReleasedWhileOpen);
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
                if (!IsAnyModOverlayOpen)
                {
                    ScreenId cur = RunSubsystem(
                        "ScreenDetector",
                        () => _screenDetector.Detect(false, false, false),
                        ScreenId.Unknown);
                    RunSubsystem("FocusManager", () => FocusManager?.HealCurrentScreenFocus(cur));
                }
            }

            if (steamOverlayCloseRequested)
            {
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
                Logger.LogInfo("Closing Steam Overlay via F8 shortcut.");
                Speech.Enqueue(Loc.T("mod.steam_overlay.closing"), SpeechPriority.High);
                _steamOverlay.TriggerCloseOverlayAsync();
                _overlayClosingByF8 = true;
            }

            UpdateShiftTabSpeechHold();

            if (_steamOverlay.IsOverlayOpen)
            {
                _input.Clear();
                _input.DiscardPendingDeviceNotices();
                if (Settings.EnableDebugCommands && _debugRunner != null)
                {
                    ScreenId ovScreen = RunSubsystem(
                        "ScreenDetector",
                        () => _screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen),
                        ScreenId.Unknown);
                    RunSubsystem("DebugCommandRunner", () => _debugRunner.Update(ovScreen));
                }
                return;
            }

            // Steam Overlay / Alt-Tab safety: never poll keys or pulse audio beacon while unfocused
            if (!Application.isFocused)
            {
                _input.Clear();
                _input.DiscardPendingDeviceNotices();
                if (Settings.EnableDebugCommands && _debugRunner != null)
                {
                    ScreenId bgScreen = RunSubsystem(
                        "ScreenDetector",
                        () => _screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen),
                        ScreenId.Unknown);
                    RunSubsystem("DebugCommandRunner", () => _debugRunner.Update(bgScreen));
                }
                return;
            }

            // Watch PlayerPrefsController.LanguageIndex in case a future game update adds languages
            try
            {
                int gameLangIdx = PlayerPrefsController.LanguageIndex;
                if (gameLangIdx != _lastGameLanguageIndex)
                {
                    _lastGameLanguageIndex = gameLangIdx;
                    Logger.LogInfo($"Detected PlayerPrefsController.LanguageIndex change -> {gameLangIdx}.");
                }
            }
            catch
            {
                // Ignore if PlayerPrefsController layout changes in a future build
            }

            _input.AcceptUnityTab ??= _steamOverlay.AcceptUnityTab;
            _input.Poll(
                Settings.EnableShiftTabNavigation,
                lowLevelShiftTab,
                _steamOverlay.ShouldSuppressCancel,
                _steamOverlay.IsShiftPhysicallyHeld,
                lowLevelForwardTab,
                Settings.FirstLetterNavigation);

            if (_input.UnityReceivedF8)
            {
                _steamOverlay.NotifyUnityObservedF8();
            }
            if (_input.F8ReleasedAfterOverlayClose)
            {
                _steamOverlay.NotifyF8ReleasedAfterClose();
            }
            _steamOverlay.NotifyUnityShiftState(_input.ShiftHeld);
            if (_input.ShiftTab && !lowLevelShiftTab)
            {
                _steamOverlay.NotifyUnityShiftTab(_input.IsUnityTabDown);
                if (_steamOverlay.ShouldPreHoldShiftTabSpeech)
                {
                    _preOverlayHoldActive = true;
                    _preOverlayHoldExpiresAt = Time.unscaledTime + PreOverlaySpeechHoldSeconds;
                    if (!Speech.IsEmissionHeld)
                    {
                        Speech.BeginEmissionHold();
                    }
                }
            }
            else if (_preOverlayHoldActive && !_speechHoldForAutoDismiss && _input.HasNonShiftTabInputThisFrame)
            {
                ReleaseShiftTabSpeechHold(notifyNoOverlayIfPreHold: false);
            }
            if (_input.TabReleased)
            {
                _steamOverlay.NotifyUnityTabReleased();
            }

            // Announce controller plug/unplug events (InputSystem.onDeviceChange) cleanly on the Unity main thread
            while (_input.TryDequeueDeviceNotice(out var deviceNotice))
            {
                string connMsg = InputModeTracker.FormatConnectionAnnouncement(Loc, deviceNotice.Connected, deviceNotice.ControllerName);
                Logger.LogInfo(
                    $"Controller {(deviceNotice.Connected ? "connected" : "disconnected")}: '{deviceNotice.ControllerName}' " +
                    $"(connectedCount={InputModeTracker.ConnectedControllerCount}, inputMode={InputModeTracker.ActiveMode})");
                if (!string.IsNullOrEmpty(connMsg))
                {
                    Speech.Enqueue(connMsg, SpeechPriority.High);
                }
            }

            ScreenId currentScreen = RunSubsystem(
                "ScreenDetector",
                () => _screenDetector.Detect(IsHelpBrowserOpen, IsModSettingsOpen, IsWorldScannerOpen),
                ScreenId.Unknown);
            RunSubsystem("DebugCommandRunner", () => _debugRunner.Update(currentScreen));

            // 1. Global screen-reader hotkeys (Ctrl, F4, F5, F2, Shift+F1, F1) — isolated so F1/Shift+F1 always stay alive
            if (RunSubsystem("HelpBrowser", () => _helpBrowser.HandleGlobalHotkeys(
                _input,
                currentScreen,
                beforeOpenBrowser: () =>
                {
                    _input.DiscardTypedText(swallowNextNativeFrame: true);
                    RunSubsystem("ModSettings", () => _modSettings.Close(announce: false));
                    RunSubsystem("WorldScanner", () => _worldScanner.Close(announce: false));
                }), false))
            {
                return;
            }

            // 1b. F8 when Steam Overlay is NOT open: reset any stuck keys, heal game focus, and confirm current screen
            if (_input.CloseOverlayF8)
            {
                ModInput.ResetInputDevicesSafe();
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
                string screenName = HelpRegistry.GetScreenName(currentScreen, Loc);
                Speech.Enqueue(Loc.T("mod.steam_overlay.not_open", screenName), SpeechPriority.High);
                if (!IsAnyModOverlayOpen)
                {
                    HandleOverlayClosedFocus(null, announce: true);
                }
                return;
            }

            // 2. F6 Mod Settings toggle (available on any screen)
            if (_input.ModSettingsF6)
            {
                RunSubsystem("ModSettings", () =>
                {
                    if (_modSettings.IsOpen)
                    {
                        _modSettings.Close(announce: true);
                    }
                    else
                    {
                        _input.DiscardTypedText(swallowNextNativeFrame: true);
                        _helpBrowser.CloseIfOpen(announce: false);
                        _worldScanner.Close(announce: false);
                        _modSettings.Open();
                    }
                });
                return;
            }

            // 3. F7 / Controller X World Scanner toggle (active during GameplayStopped or closing if already open)
            if (_input.WorldScannerF7 || (!_worldScanner.IsOpen && currentScreen == ScreenId.GameplayStopped && _input.GamepadScannerToggle))
            {
                if (_worldScanner.IsOpen)
                {
                    RunSubsystem("WorldScanner", () => _worldScanner.Close(announce: true));
                    return;
                }
                if (currentScreen == ScreenId.GameplayStopped)
                {
                    RunSubsystem("WorldScanner", () =>
                    {
                        _input.DiscardTypedText(swallowNextNativeFrame: true);
                        _helpBrowser.CloseIfOpen(announce: false);
                        _modSettings.Close(announce: false);
                        _worldScanner.TryOpen(_worldNav);
                    });
                    return;
                }
                if (!IsAnyModOverlayOpen)
                {
                    Speech.Enqueue(Loc.T("scanner.only_stopped"), SpeechPriority.Interrupt);
                    return;
                }
            }

            // 3a. Controller Start opens Pause Menu during gameplay (and resumes from Pause Menu via FocusManager)
            if (_input.GamepadStart
                && !IsAnyModOverlayOpen
                && (currentScreen == ScreenId.GameplayStopped || currentScreen == ScreenId.GameplayTraveling)
                && Singleton<UIManager>.HasInstance
                && !UIManager.IsAnyMenuOpened)
            {
                RunSubsystem("MenuAccessibilityController", () =>
                {
                    _worldNav.CancelManualRiding();
                    UIManager.OpenSettings();
                });
                return;
            }

            // 3b. Opt-in debug hotkeys (F9 status, Shift+F9 audit_cues; strictly disabled unless EnableDebugCommands == true)
            if (RunSubsystem("DebugCommandRunner", () => _debugRunner.TryHandleHotkey(_input, currentScreen), false))
            {
                return;
            }

            // 4. Active mod overlay modal input routing
            if (RunSubsystem("HelpBrowser", () => _helpBrowser.HandleBrowserInput(_input), false))
            {
                return;
            }
            if (RunSubsystem("ModSettings", () => _modSettings.HandleInput(_input), false))
            {
                return;
            }
            if (RunSubsystem("WorldScanner", () => _worldScanner.HandleInput(_input, _worldNav), false))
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
            SpeakMissedOpening(currentScreen);

            // 5b. Gameplay-only categorized message buffer review (, / . / [ / ] + Shift + Controller Right Stick)
            if (MessageBuffer != null && RunSubsystem("MessageBuffer", () => MessageBuffer.HandleInput(_input, currentScreen), false))
            {
                return;
            }

            // 6. Route input to active game screen controller (independently fault-isolated)
            switch (currentScreen)
            {
                case ScreenId.MenuTransition:
                case ScreenId.SceneTransition:
                    break;
                case ScreenId.GameplayStopped:
                    RunSubsystem("WorldNavigationController", () => _worldNav.UpdateWorldStop(_input));
                    break;
                case ScreenId.GameplayTraveling:
                    RunSubsystem("WorldNavigationController", () => _worldNav.UpdateTraveling(_input));
                    break;
                case ScreenId.Map:
                case ScreenId.Inventory:
                case ScreenId.Quests:
                case ScreenId.Upgrades:
                case ScreenId.Shop:
                case ScreenId.FarmCow:
                    RunSubsystem("MenuAccessibilityController", () => _menuCtrl.Update(_input, currentScreen));
                    break;
                case ScreenId.InGamePauseSettings:
                    if (!RunSubsystem("MenuAccessibilityController", () => _menuCtrl.Update(_input, currentScreen), false))
                    {
                        RunSubsystem("FocusManager", () => FocusManager?.Update(_input, currentScreen));
                    }
                    break;
                default:
                    RunSubsystem("FocusManager", () => FocusManager?.Update(_input, currentScreen));
                    break;
            }
        }

        private void OnScreenTransition(ScreenId previous, ScreenId current)
        {
            Logger.LogInfo($"Screen transition: {previous} -> {current}");

            // Always clear DemoLetters panel dedupe cache BEFORE early returns / GameplayStopped branches
            // so reopening Farm Mailbox always re-reads the letter body and focuses the button!
            if (previous == ScreenId.DemoLetters && current != ScreenId.DemoLetters)
            {
                FocusManager?.ClearDemoLetterState();
            }

            // Always cancel any active manual bike riding when leaving GameplayStopped
            if (previous == ScreenId.GameplayStopped && current != ScreenId.GameplayStopped)
            {
                _worldNav.CancelManualRiding();
            }

            // Clear Cow Nook food-picker state whenever leaving FarmCow so Escape/I/M can never stay blocked
            if (previous == ScreenId.FarmCow && current != ScreenId.FarmCow)
            {
                _fsi?.ClearFarmCowSelectionState();
            }

            // Reset location tracking when waking from NightSummary so waking up at the same location always announces the new day brief
            if (previous == ScreenId.NightSummary && current != ScreenId.NightSummary)
            {
                _worldNav?.ResetLocationTracking();
            }

            // Always reset type-ahead buffers AND discard opening-hotkey text bleed
            // whenever the active screen changes (e.g. pressing I, M, Q, G, or E).
            _input?.DiscardTypedText(swallowNextNativeFrame: true, screenChanged: true);
            FocusManager?.ResetFirstLetter();
            _menuCtrl?.ResetFirstLetter();

            if (current == ScreenId.Unknown
                || current == ScreenId.GameplayActionSequence
                || current == ScreenId.MenuTransition
                || current == ScreenId.SceneTransition)
            {
                return;
            }

            // Ensure "Milki Delivery Access loaded..." is ALWAYS spoken first before the initial
            // Main Menu or Demo welcome notice announcement on game startup.
            if (!_announcedWelcome)
            {
                EnsureWelcomeAnnounced();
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

            bool interruptDismissedDemo = previous == ScreenId.DemoLetters && current == ScreenId.MainMenu;
            if (interruptDismissedDemo)
            {
                // Stop any ongoing long Demo notice utterance immediately so Main Menu speaks right away
                Speech.Stop();
            }

            if (!skipGenericHeader && Settings.AutoReadScreenTransitions)
            {
                Speech.Enqueue(
                    HelpRegistry.GetScreenName(current, Loc),
                    interruptDismissedDemo ? SpeechPriority.Interrupt : SpeechPriority.Queued);
            }

            if (current == ScreenId.GameplayStopped)
            {
                GameplayPatches.MarkGameplayEntered();
                RunSubsystem("WorldNavigationController", () => _worldNav?.OnEnteredWorldStop());
            }
            else if (current == ScreenId.GameplayTraveling)
            {
                GameplayPatches.MarkGameplayEntered();
                RunSubsystem("WorldNavigationController", () => _worldNav?.OnEnteredTraveling());
            }
            else
            {
                RunSubsystem("MenuAccessibilityController", () => _menuCtrl?.OnScreenChanged(current));
                RunSubsystem("FocusManager", () => FocusManager?.OnScreenChanged(current));
            }
        }

        private void ResetSubsystemFaults()
        {
            _subsystemFaults.Clear();
            _announcedSubsystemError = false;
        }

        internal void ReportSubsystemFault(string subsystemName, Exception ex)
        {
            if (!_subsystemFaults.TryGetValue(subsystemName, out var state))
            {
                state = new SubsystemFaultState();
                _subsystemFaults[subsystemName] = state;
            }

            state.ConsecutiveErrors++;
            float now = Time.unscaledTime;
            if (now - state.LastLogTime >= SubsystemErrorLogThrottleSeconds)
            {
                state.LastLogTime = now;
                Logger.LogError($"Subsystem '{subsystemName}' error ({state.ConsecutiveErrors}/{SubsystemFailurePauseThreshold}): {ex}");
            }

            if (!state.Paused && state.ConsecutiveErrors >= SubsystemFailurePauseThreshold)
            {
                state.Paused = true;
                Logger.LogWarning($"Subsystem '{subsystemName}' paused for the remainder of this scene after {SubsystemFailurePauseThreshold} consecutive errors; other accessibility features remain active.");
                if (!_announcedSubsystemError && Speech != null && Loc != null)
                {
                    _announcedSubsystemError = true;
                    Speech.Enqueue(Loc.T("mod.subsystem_error"), SpeechPriority.Queued);
                }
            }
        }

        private void RunSubsystem(string subsystemName, Action action)
        {
            if (_subsystemFaults.TryGetValue(subsystemName, out var state) && state.Paused)
            {
                return;
            }

            try
            {
                action();
                if (state != null)
                {
                    state.ConsecutiveErrors = 0;
                }
            }
            catch (Exception ex)
            {
                ReportSubsystemFault(subsystemName, ex);
            }
        }

        private T RunSubsystem<T>(string subsystemName, Func<T> func, T fallback)
        {
            if (_subsystemFaults.TryGetValue(subsystemName, out var state) && state.Paused)
            {
                return fallback;
            }

            try
            {
                T value = func();
                if (state != null)
                {
                    state.ConsecutiveErrors = 0;
                }
                return value;
            }
            catch (Exception ex)
            {
                ReportSubsystemFault(subsystemName, ex);
                return fallback;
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

        internal bool SimulateSteamOverlayForDebug(bool open)
        {
            return _steamOverlay != null && _steamOverlay.SimulateOverlayStateForDebug(open);
        }

        internal string GetSteamOverlayStatusForDebug()
        {
            return _steamOverlay != null
                ? $"steamOverlayLoaded={_steamOverlay.IsSteamOverlayLoaded}, overlayOpen={_steamOverlay.IsOverlayOpen}, hookInstalled={_steamOverlay.IsLowLevelHookInstalled}, matchedPid={_steamOverlay.MatchedCurrentPid}"
                : "steamOverlay=null";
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
            FocusManager?.SyncSettings();
            _fsi?.SyncSettings();

            try
            {
                if (Settings.AutoEnableAutoClickAnimals && SaveManager.IsSaveLoaded && !SettingsData.IsAutoClickAnimals)
                {
                    SettingsData.SetIsAutoClickAnimals(true);
                    SaveManager.SaveSettings();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed syncing AutoClickAnimals preference (debug): {ex.Message}");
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

        internal bool SimulateControllerDeviceForDebug(bool connected, int deviceId, string? displayName)
        {
            return _input != null && _input.SimulateDeviceChangeForDebug(connected, deviceId, displayName);
        }

        internal InputMode SetInputModeForDebug(InputMode mode)
        {
            InputModeTracker?.SetMode(mode);
            if (Loc != null)
            {
                Loc.ActiveInputMode = mode;
            }
            return InputModeTracker != null ? InputModeTracker.ActiveMode : mode;
        }

        internal void DiscardTypedText(bool swallowNextNativeFrame = false)
        {
            _input?.DiscardTypedText(swallowNextNativeFrame);
        }

        internal void SetupFarmResults(IReadOnlyList<string> lines, Func<string> buildSummary)
        {
            if (_fsi != null)
            {
                _fsi.SetupFarmResults(lines, buildSummary);
            }
            else
            {
                SpeakOpening(ScreenId.FarmCow, buildSummary);
            }
        }

        internal void ClearFarmResultsState()
        {
            _fsi?.ClearFarmResultsState();
        }

        internal string DumpMapPointsForDebug()
        {
            return _mapNav != null ? _mapNav.DumpAllPointsForDebug() : "error: MapNavigator unavailable";
        }

        internal void SetSyntheticRideForDebug(float axis, int frames)
        {
            _input?.SetSyntheticRideForDebug(axis, frames);
        }

        internal bool QueueSyntheticKeyWithTextForDebug(string keyName, string text)
        {
            return _input != null && _input.QueueSyntheticKeyWithText(keyName, text);
        }

        internal bool QueueSyntheticTextForDebug(string text)
        {
            return _input != null && _input.QueueSyntheticText(text);
        }

        internal void SpeakModKey(string key, SpeechPriority priority = SpeechPriority.Interrupt, params object[] args)
        {
            Speech?.Enqueue(Loc.T(key, args), priority);
        }

        internal string FormatCosts(ResourceChangeEffect[] costs, bool includeOwned = false, string? loveCharacterName = null)
        {
            return _fsi != null ? _fsi.FormatCosts(costs, includeOwned, loveCharacterName) : string.Empty;
        }

        internal string FormatGameDuration(float timeUnits)
        {
            float absUnits = Mathf.Abs(timeUnits);
            float hoursPerDay = Math.Max(1f, TripParams.HourEnd - TripParams.HourStart);
            float maxTime = Math.Max(1f, TripParams.MaxTime);
            float hoursSpan = hoursPerDay * absUnits / maxTime;
            TimeSpan ts = TimeSpan.FromHours(hoursSpan);
            int hours = (int)ts.TotalHours;
            int step = Math.Max(1, TripParams.MinutesDisplay);
            int mins = Mathf.FloorToInt((float)ts.Minutes / step) * step;
            int totalMinutes = hours * 60 + mins;
            if (totalMinutes == 0 && absUnits > 0f)
            {
                totalMinutes = Math.Max(1, Mathf.RoundToInt(hoursSpan * 60f));
            }
            return Loc.FormatDurationMinutes(totalMinutes);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Loc != null)
            {
                Loc.LanguageChanged -= OnLanguageChanged;
            }
            if (InputModeTracker != null)
            {
                InputModeTracker.ModeChanged -= OnInputModeChanged;
            }
            _helpBrowser?.ForceCloseOnTeardown();
            _modSettings?.ForceCloseOnTeardown();
            _worldScanner?.ForceCloseOnTeardown();
            _steamOverlay?.Dispose();
            _input?.Dispose();
            Audio?.Dispose();
            RestoreGameInputSystemOnTeardown();
            _harmony?.UnpatchSelf();
            Speech?.Dispose();
            Instance = null;
            Log = null;
        }

        private static void RestoreGameInputSystemOnTeardown()
        {
            try
            {
                var inputsMgr = GameReflection.GetSingleton<InputsManager>();
                if (inputsMgr != null)
                {
                    var playerInput = GameReflection.GetField<UnityEngine.InputSystem.PlayerInput>(GameReflection.Inputs_PlayerInput, inputsMgr);
                    var submitRef = GameReflection.GetField<UnityEngine.InputSystem.InputActionReference>(GameReflection.Inputs_SubmitRef, inputsMgr);
                    if (playerInput != null && playerInput.uiInputModule != null && submitRef != null)
                    {
                        playerInput.uiInputModule.submit = submitRef;
                    }
                    if (EventSystem.current != null)
                    {
                        EventSystem.current.sendNavigationEvents = InputsManager.IsInMenu;
                    }
                }
            }
            catch
            {
                // Ignore teardown errors
            }
        }
    }
}
