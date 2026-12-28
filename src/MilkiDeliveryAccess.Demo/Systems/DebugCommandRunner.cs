using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Input;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Opt-in debug test command runner gated strictly by <see cref="ModSettingsData.EnableDebugCommands"/>.
    /// Polls <c>debug_commands.txt</c> in the plugin folder when enabled, executes queued commands
    /// (including non-blocking <c>wait &lt;ms&gt;</c> delays), writes results to <c>debug_command_result.txt</c>,
    /// and logs every executed command to <c>BepInEx/LogOutput.log</c>.
    /// </summary>
    internal sealed class DebugCommandRunner
    {
        private const float PollIntervalSeconds = 0.12f;

        private readonly MilkiDeliveryAccessPlugin _plugin;
        private readonly string _commandsPath;
        private readonly string _resultPath;
        private readonly Queue<string> _pending = new Queue<string>();
        private readonly StringBuilder _batchLog = new StringBuilder();

        private float _pollTimer;
        private float _waitTimer;
        private bool _batchDirty;

        public DebugCommandRunner(MilkiDeliveryAccessPlugin plugin, string pluginDir)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
            _commandsPath = Path.Combine(pluginDir, "debug_commands.txt");
            _resultPath = Path.Combine(pluginDir, "debug_command_result.txt");
        }

        public void Update(ScreenId currentScreen)
        {
            if (!_plugin.Settings.EnableDebugCommands)
            {
                if (_pending.Count > 0)
                {
                    _pending.Clear();
                    _waitTimer = 0f;
                }
                if (_batchDirty)
                {
                    FlushResultFile();
                }
                return;
            }

            float dt = Mathf.Min(Mathf.Max(0f, Time.unscaledDeltaTime), 0.25f);

            if (_pending.Count == 0)
            {
                _pollTimer -= dt;
                if (_pollTimer <= 0f)
                {
                    _pollTimer = PollIntervalSeconds;
                    TryLoadCommandFile();
                }
            }

            if (_waitTimer > 0f)
            {
                _waitTimer -= dt;
                if (_waitTimer > 0f)
                {
                    return;
                }
            }

            // Execute up to 16 non-wait/non-input commands per frame; stop immediately on wait or queued input
            // so Unity frames advance properly between simulated presses.
            int steps = 0;
            while (_pending.Count > 0 && steps < 16)
            {
                string line = _pending.Dequeue();
                steps++;

                string result = ExecuteLine(line, currentScreen, out bool yieldFrame);
                string entry = $"[{DateTime.Now:HH:mm:ss.fff}] > {line} => {result}";
                MilkiDeliveryAccessPlugin.Log?.LogInfo("[DebugCmd] " + entry);
                _batchLog.AppendLine(entry);
                _batchDirty = true;

                if (yieldFrame || _waitTimer > 0f)
                {
                    break;
                }
            }

            if (_batchDirty && _pending.Count == 0 && _waitTimer <= 0f)
            {
                FlushResultFile();
            }
        }

        public bool TryHandleHotkey(ModInput input, ScreenId currentScreen)
        {
            if (!_plugin.Settings.EnableDebugCommands)
            {
                return false;
            }

            if (input.ShiftF9)
            {
                string summary = RunAuditCues(out string fullReport);
                MilkiDeliveryAccessPlugin.Log?.LogInfo("[DebugCmd] Shift+F9 audit_cues:\n" + fullReport);
                WriteStandaloneResult("audit_cues", fullReport);
                _plugin.Speech.Enqueue(_plugin.Loc.T("mod.debug.executed", summary), SpeechPriority.High);
                return true;
            }

            if (input.DebugF9)
            {
                string status = BuildStatusLine(currentScreen);
                MilkiDeliveryAccessPlugin.Log?.LogInfo("[DebugCmd] F9 status => " + status);
                WriteStandaloneResult("status", status);
                _plugin.Speech.Enqueue(_plugin.Loc.T("mod.debug.executed", status), SpeechPriority.High);
                return true;
            }

            return false;
        }

        public string TryExecuteCommand(string commandLine, ScreenId currentScreen)
        {
            if (!_plugin.Settings.EnableDebugCommands)
            {
                string msg = _plugin.Loc.T("mod.debug.disabled");
                _plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
                return msg;
            }

            string res = ExecuteLine(commandLine, currentScreen, out _);
            WriteStandaloneResult(commandLine, res);
            return res;
        }

        private void TryLoadCommandFile()
        {
            try
            {
                if (!File.Exists(_commandsPath))
                {
                    return;
                }

                string[] lines = File.ReadAllLines(_commandsPath, Encoding.UTF8);
                bool hasAny = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    _pending.Enqueue(trimmed);
                    hasAny = true;
                }

                if (hasAny)
                {
                    File.WriteAllText(_commandsPath, string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    _batchLog.Clear();
                    _batchLog.AppendLine($"=== Debug Command Batch ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
                    _batchDirty = true;
                }
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning($"[DebugCmd] Failed reading '{_commandsPath}': {ex.Message}");
            }
        }

        private void FlushResultFile()
        {
            try
            {
                File.WriteAllText(_resultPath, _batchLog.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                _batchDirty = false;
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning($"[DebugCmd] Failed writing '{_resultPath}': {ex.Message}");
            }
        }

        private void WriteStandaloneResult(string cmd, string output)
        {
            try
            {
                string body = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] > {cmd}{Environment.NewLine}{output}{Environment.NewLine}";
                File.WriteAllText(_resultPath, body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Ignore standalone result write failure
            }
        }

        private string ExecuteLine(string rawLine, ScreenId currentScreen, out bool yieldFrame)
        {
            yieldFrame = false;
            string line = (rawLine ?? string.Empty).Trim();
            if (line.Length == 0)
            {
                return "empty";
            }

            string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts[0].ToLowerInvariant();

            try
            {
                switch (cmd)
                {
                    case "help":
                        return "Commands: help, status, patch_health, audit_cues, play_cue <name>, dump_map, speech_history [n], buffer_seed, buffer_dump, buffer_clear, " +
                               "open_letter <first|back|letter|ending|ending_live>, open_savereset, " +
                               "open_menu <main|settings|credits|inventory|map|map_signpost|quests|pause|pause_settings|upgrades|shop|farmcow|delivery|night|interaction|dialogue|dialogue_multi|dialogue_chain>, " +
                               "close_menus, spawn_road_animal, spawn_road_event, spawn_road_dog, trigger_daystate <morning|day|sunset|night>, " +
                               "give_resources <money> <milk> <energy> [hay], teleport <ELocationId>, travel <ELocationId>, " +
                               "set_setting <id> <value>, ride <left|right|stop> [frames], queue_key <key>, queue_key_text <key> <text>, queue_pad <action>, queue_text <text>, simulate_focus <false|true>, simulate_overlay <open|close>, simulate_device <connect|disconnect> [id] [name], input_mode [keyboard|controller], wait <ms>";

                    case "dump_map":
                        return _plugin.DumpMapPointsForDebug();

                    case "speech_history":
                    {
                        int limit = 20;
                        if (parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLimit) && parsedLimit > 0)
                        {
                            limit = parsedLimit;
                        }
                        var hist = _plugin.Speech.GetHistory();
                        int start = Math.Max(0, hist.Count - limit);
                        var sbHist = new StringBuilder();
                        sbHist.AppendLine($"speech_history ({hist.Count - start}/{hist.Count}):");
                        for (int i = start; i < hist.Count; i++)
                        {
                            sbHist.AppendLine($"  [{i}] {hist[i]}");
                        }
                        return sbHist.ToString().TrimEnd();
                    }

                    case "status":
                        return BuildStatusLine(currentScreen);

                    case "patch_health":
                        return ExecutePatchHealth();

                    case "audit_cues":
                    {
                        string summary = RunAuditCues(out string full);
                        return $"{summary}{Environment.NewLine}{full}";
                    }

                    case "play_cue":
                        return parts.Length >= 2 ? ExecutePlayCue(parts[1]) : "error: usage play_cue <name>";

                    case "buffer_seed":
                        _plugin.MessageBuffer?.SeedSampleEntries();
                        return $"ok: seeded buffer (All={_plugin.MessageBuffer?.Model.GetCount(BufferCategory.All) ?? 0})";

                    case "buffer_dump":
                        return _plugin.MessageBuffer != null ? _plugin.MessageBuffer.DumpSummary() : "error: buffer unavailable";

                    case "buffer_clear":
                        _plugin.MessageBuffer?.Clear(resetActiveCategory: true);
                        return "ok: buffer cleared";

                    case "open_letter":
                        return ExecuteOpenLetter(parts.Length >= 2 ? parts[1] : "first");

                    case "open_savereset":
                        return ExecuteOpenSaveReset();

                    case "open_menu":
                        return parts.Length >= 2 ? ExecuteOpenMenu(parts[1]) : "error: usage open_menu <name>";

                    case "close_menus":
                        return ExecuteCloseMenus();

                    case "spawn_road_animal":
                        return ExecuteRoadEvent(GameReflection.RoadEvents_SpawnRandomAnimal, "SpawnRandomAnimal", requirePath: false);

                    case "spawn_road_event":
                        return ExecuteRoadEvent(GameReflection.RoadEvents_SpawnRandomInteractable, "SpawnRandomInteractable", requirePath: true);

                    case "spawn_road_dog":
                        return ExecuteRoadEvent(GameReflection.RoadEvents_SpawnDog, "SpawnDog", requirePath: true);

                    case "trigger_daystate":
                        return parts.Length >= 2 ? ExecuteTriggerDayState(parts[1]) : "error: usage trigger_daystate <morning|day|sunset|night>";

                    case "give_resources":
                        return ExecuteGiveResources(parts);

                    case "teleport":
                        return parts.Length >= 2 ? ExecuteTeleport(parts[1]) : "error: usage teleport <ELocationId>";

                    case "travel":
                        return parts.Length >= 2 ? ExecuteTravel(parts[1]) : "error: usage travel <ELocationId>";

                    case "set_setting":
                        return parts.Length >= 3 ? ExecuteSetSetting(parts[1], parts[2]) : "error: usage set_setting <id> <value>";

                    case "ride":
                    {
                        if (parts.Length < 2) return "error: usage ride <left|right|stop> [frames]";
                        string dir = parts[1].ToLowerInvariant();
                        int frames = 15;
                        if (parts.Length >= 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f))
                        {
                            frames = Mathf.Clamp(f, 0, 300);
                        }
                        float axis = dir == "left" ? -1f : dir == "right" ? 1f : 0f;
                        if (dir == "stop") frames = 0;
                        _plugin.SetSyntheticRideForDebug(axis, frames);
                        yieldFrame = true;
                        return $"ok: ride dir={dir}, axis={axis:0.##}, frames={frames}";
                    }

                    case "queue_key":
                        if (parts.Length < 2) return "error: usage queue_key <key>";
                        yieldFrame = true;
                        return ExecuteQueueKey(parts[1]);

                    case "queue_key_text":
                        if (parts.Length < 3) return "error: usage queue_key_text <key> <text>";
                        yieldFrame = true;
                        return _plugin.QueueSyntheticKeyWithTextForDebug(parts[1], parts[2])
                            ? $"ok: queued key '{parts[1]}' with text '{parts[2]}'"
                            : $"error: unknown key '{parts[1]}'";

                    case "queue_pad":
                        if (parts.Length < 2) return "error: usage queue_pad <action>";
                        yieldFrame = true;
                        return ExecuteQueuePad(parts[1]);

                    case "queue_text":
                    {
                        int firstWs = line.IndexOfAny(new[] { ' ', '\t' });
                        if (firstWs < 0 || firstWs + 1 >= line.Length)
                        {
                            return "error: usage queue_text <text>";
                        }
                        string payload = line.Substring(firstWs + 1).Trim();
                        if (payload.Length == 0)
                        {
                            return "error: usage queue_text <text>";
                        }
                        yieldFrame = true;
                        return ExecuteQueueText(payload);
                    }

                    case "simulate_focus":
                        if (parts.Length < 2 || !bool.TryParse(parts[1], out bool focused))
                        {
                            return "error: usage simulate_focus <false|true>";
                        }
                        yieldFrame = true;
                        _plugin.SimulateFocusForDebug(focused);
                        return $"ok: simulated OnApplicationFocus({focused})";

                    case "simulate_overlay":
                    {
                        if (parts.Length < 2)
                        {
                            return "error: usage simulate_overlay <open|close>";
                        }
                        string mode = parts[1].ToLowerInvariant();
                        bool openState;
                        if (mode == "open" || mode == "true" || mode == "on") openState = true;
                        else if (mode == "close" || mode == "false" || mode == "off") openState = false;
                        else return "error: usage simulate_overlay <open|close>";
                        yieldFrame = true;
                        bool changed = _plugin.SimulateSteamOverlayForDebug(openState);
                        return $"ok: simulated Steam Overlay {(openState ? "open" : "close")} (changed={changed})";
                    }

                    case "simulate_device":
                        yieldFrame = true;
                        return ExecuteSimulateDevice(line, parts);

                    case "input_mode":
                        return ExecuteInputMode(parts);

                    case "wait":
                        if (parts.Length < 2 || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ms) || ms < 0f)
                        {
                            return "error: usage wait <ms>";
                        }
                        _waitTimer = Mathf.Clamp(ms / 1000f, 0f, 30f);
                        yieldFrame = true;
                        return $"ok: waiting {ms:0} ms";

                    default:
                        return $"error: unknown command '{cmd}' (use 'help')";
                }
            }
            catch (Exception ex)
            {
                return $"error: {ex.GetType().Name}: {ex.Message}";
            }
        }

        private string BuildStatusLine(ScreenId currentScreen)
        {
            string scene = SceneTransitionManager.CurrentScene ?? "unknown";
            string selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
                ? EventSystem.current.currentSelectedGameObject.name
                : "null";
            bool sendNav = EventSystem.current != null && EventSystem.current.sendNavigationEvents;
            int bufAll = _plugin.MessageBuffer != null ? _plugin.MessageBuffer.Model.GetCount(BufferCategory.All) : 0;
            string bikeInfo = Singleton<Bike>.HasInstance
                ? $", bikeX={Bike.Position.x:0.00}, stopX={(TripManager.CurrentWorldStop != null ? TripManager.CurrentWorldStop.transform.position.x : 0f):0.00}"
                : string.Empty;
            string locInfo = Singleton<TripManager>.HasInstance
                ? $"loc={TripManager.CurrentLocationId}, trip={TripManager.State}, day={PlayerData.Day}, phase={DayNightManager.DayState}, money={PlayerData.Money}, energy={PlayerData.Energy}/{PlayerData.MaxEnergy}{bikeInfo}"
                : "inMainMenu";
            return $"scene='{scene}', screen={currentScreen}, selected='{selected}', sendNav={sendNav}, focused={Application.isFocused}, " +
                   $"timeScale={Time.timeScale:0.##}, lang={_plugin.Loc.CurrentLanguage}, inputMode={_plugin.InputModeTracker.ActiveMode}, controllers={_plugin.InputModeTracker.ConnectedControllerCount}, " +
                   $"backend='{_plugin.Speech.ActiveBackendName}', " +
                   $"wrap={_plugin.Settings.WrapMenus}, shiftTab={_plugin.Settings.EnableShiftTabNavigation}, {_plugin.GetSteamOverlayStatusForDebug()}, bufferAll={bufAll}, " +
                   $"gameSounds={Patches.GameplayPatches.GameSoundPlayCount}, {locInfo}";
        }

        private string RunAuditCues(out string fullReport)
        {
            if (_plugin.Audio == null)
            {
                fullReport = "AudioBeaconSystem unavailable.";
                return fullReport;
            }
            return _plugin.Audio.AuditAllCues(out fullReport);
        }

        private string ExecutePlayCue(string name)
        {
            if (_plugin.Audio == null) return "error: audio unavailable";

            if (Enum.TryParse(name, ignoreCase: true, out ModAudioCue modCue) && modCue != ModAudioCue.None)
            {
                _plugin.Audio.PlayModCue(modCue, modCue == ModAudioCue.BeaconTarget ? 0.45f : 0f, ignoreDisabledToggle: true);
                return $"ok: played ModAudioCue.{modCue}";
            }

            if (Enum.TryParse(name, ignoreCase: true, out ESoundName gameCue) && gameCue != ESoundName.None)
            {
                _plugin.Audio.PlayGameCuePreview(gameCue);
                return $"ok: played ESoundName.{gameCue}";
            }

            for (int i = 0; i < SoundCueInfo.AllCues.Count; i++)
            {
                var info = SoundCueInfo.AllCues[i];
                if (string.Equals(info.Id, name, StringComparison.OrdinalIgnoreCase))
                {
                    _plugin.Audio.PlayReferenceCue(info);
                    return $"ok: played SoundCueInfo.{info.Id}";
                }
            }

            return $"error: unknown cue '{name}'";
        }

        private string ExecuteOpenLetter(string kind)
        {
            if (!Singleton<TEMP_LettersManager>.HasInstance)
            {
                return "error: TEMP_LettersManager not present in current scene";
            }

            switch (kind.ToLowerInvariant())
            {
                case "first":
                    Patches.DialogueAndPopupPatches.AllowOpenFirstTimeForDebug = true;
                    try
                    {
                        TEMP_LettersManager.OpenFirstTimeMenu();
                    }
                    finally
                    {
                        Patches.DialogueAndPopupPatches.AllowOpenFirstTimeForDebug = false;
                    }
                    return "ok: opened first-time letter";
                case "back":
                    TEMP_LettersManager.OpenBackToMenu();
                    return "ok: opened back-to-menu letter";
                case "ending_live":
                    // As in the game: the letter itself appears after about 9 seconds.
                    TEMP_LettersManager.OpenEnding();
                    return "ok: opened ending letter without skipping its animation";
                case "ending":
                {
                    TEMP_LettersManager.OpenEnding();
                    // Panel - Ending plays a 9.4s EndLetter Animator clip that keeps child 'Letter' inactive until t=9.0s.
                    // Fast-forward the Animator to its non-looping end pose so ending text & buttons are immediately testable.
                    var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
                    var ending = mgr != null ? GameReflection.GetField<GameObject>(GameReflection.Letters_Ending, mgr) : null;
                    bool letterActive = false;
                    if (ending != null)
                    {
                        var anim = ending.GetComponent<Animator>();
                        if (anim != null && anim.isActiveAndEnabled)
                        {
                            anim.Play(0, 0, 1f);
                            anim.Update(0f);
                        }
                        var letterChild = ending.transform.Find("Letter");
                        if (letterChild != null)
                        {
                            if (!letterChild.gameObject.activeSelf && anim != null && anim.isActiveAndEnabled)
                            {
                                anim.Update(10f);
                            }
                            if (!letterChild.gameObject.activeSelf)
                            {
                                letterChild.gameObject.SetActive(true);
                            }
                            letterActive = letterChild.gameObject.activeSelf;
                        }
                    }
                    _plugin.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
                    return $"ok: opened ending letter (letterActive={letterActive})";
                }
                case "letter":
                    if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN)
                    {
                        return "error: 'open_letter letter' requires Game - Main (dismissing touches QuestsManager)";
                    }
                    TEMP_LettersManager.OpenLetter();
                    return "ok: opened mailbox letter";
                default:
                    return $"error: unknown letter type '{kind}' (use first|back|letter|ending)";
            }
        }

        private static string ExecuteOpenSaveReset()
        {
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_MENU_MAIN)
            {
                return "error: open_savereset requires Menu - Main";
            }

            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu != null)
            {
                var panelSettings = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu);
                if (panelSettings != null && !panelSettings.IsOpened)
                {
                    MainMenuManager.OpenPanelSettings();
                }
            }

            var sr = UnityEngine.Object.FindFirstObjectByType<SaveReset>(FindObjectsInactive.Include);
            if (sr == null)
            {
                return "error: SaveReset component not found";
            }

            sr.OnButtonResetOpenClicked();
            return "ok: opened SaveReset modal";
        }

        private static string ExecuteOpenMenu(string menu)
        {
            string key = menu.ToLowerInvariant();
            if (SceneTransitionManager.CurrentScene == SceneTransitionManager.SCENE_MENU_MAIN)
            {
                switch (key)
                {
                    case "main":
                        MainMenuManager.OpenPanelMain();
                        return "ok: opened Main panel";
                    case "settings":
                        MainMenuManager.OpenPanelSettings();
                        return "ok: opened Main Menu Settings";
                    case "credits":
                        MainMenuManager.OpenPanelCredits();
                        return "ok: opened Credits";
                }
            }

            if (!Singleton<UIManager>.HasInstance)
            {
                return $"error: menu '{menu}' requires Game - Main (UIManager missing)";
            }

            switch (key)
            {
                case "inventory":
                    UIManager.OpenInventory();
                    return "ok: opened Inventory";
                case "map":
                    UIManager.OpenMap(isFromSignpost: false);
                    return "ok: opened Map (browse)";
                case "map_signpost":
                    UIManager.OpenMap(isFromSignpost: true);
                    return "ok: opened Map (signpost)";
                case "quests":
                    if (QuestsManager.GetVisibleQuests().Count == 0)
                    {
                        return "error: 0 visible quests in current save";
                    }
                    UIManager.OpenQuests();
                    return "ok: opened Quests";
                case "pause":
                    UIManager.OpenSettings();
                    return "ok: opened Pause Settings";
                case "pause_settings":
                case "settings":
                    if (UIManager.Settings.State != EMenuState.Opened)
                    {
                        UIManager.OpenSettings();
                    }
                    UIManager.Settings.OnSettingsButtonClicked();
                    return "ok: opened In-Game Settings subpanel";
                case "upgrades":
                    UIManager.OpenUpgrades();
                    return "ok: opened Upgrades";
                case "shop":
                    UIManager.OpenShop();
                    return "ok: opened Shop";
                case "farmcow":
                    if (PlayerData.CowWasFedToday) return "error: Milki was fed today; the game opens the cow nook again tomorrow";
                    UIManager.OpenFarmCow();
                    return "ok: opened FarmCow";
                case "delivery":
                {
                    var sampleInfo = new DeliveryInfo
                    {
                        LocationId = TripManager.CurrentLocationId != ELocationId.None ? TripManager.CurrentLocationId : ELocationId.B1_Farm,
                        MilkCount = 2
                    };
                    var data = new DeliveryActionData { DeliveryInfo = sampleInfo };
                    if (Singleton<ActionsManager>.HasInstance && !ActionsManager.IsActing)
                    {
                        ActionsManager.StartAction(data);
                    }
                    else
                    {
                        UIManager.OpenDelivery(data);
                    }
                    return $"ok: opened Delivery receipt ({sampleInfo.MilkCount}x{sampleInfo.PricePerBottle}={sampleInfo.Money})";
                }
                case "night":
                    if (!Singleton<DayNightManager>.HasInstance) return "error: DayNightManager missing";
                    DayNightManager.StartSleep(isTent: false);
                    return "ok: opened Night summary";
                case "interaction":
                {
                    float wx = Singleton<Bike>.HasInstance ? Bike.Position.x : 0f;
                    var data = new InteractionData
                    {
                        Info = InteractionsParams.ConfirmTravelInfo,
                        WorldX = wx
                    };
                    if (Singleton<ActionsManager>.HasInstance && !ActionsManager.IsActing)
                    {
                        ActionsManager.StartAction(data);
                    }
                    else
                    {
                        UIManager.OpenInteraction(data);
                    }
                    return "ok: opened sample Interaction popup";
                }
                case "dialogue":
                {
                    Vector2 pos = Singleton<Bike>.HasInstance ? (Vector2)Bike.Position : Vector2.zero;
                    var data = new DialogueData
                    {
                        WorldPosition = pos,
                        DialogueInfo = new DialogueInfo
                        {
                            Lines = new[]
                            {
                                new DialogueLine { Name = "Yoyo", Dialogue = "Debug test dialogue line one." },
                                new DialogueLine { Name = "Neha", Dialogue = "Debug test dialogue line two." }
                            }
                        }
                    };
                    if (Singleton<ActionsManager>.HasInstance && !ActionsManager.IsActing)
                    {
                        ActionsManager.StartAction(data);
                    }
                    else
                    {
                        UIManager.OpenDialogue(data);
                    }
                    return "ok: opened sample Dialogue";
                }
                case "dialogue_multi":
                {
                    Vector2 pos = Singleton<Bike>.HasInstance ? (Vector2)Bike.Position : Vector2.zero;
                    var data = new DialogueData
                    {
                        WorldPosition = pos,
                        DialogueInfo = new DialogueInfo
                        {
                            Lines = new[]
                            {
                                new DialogueLine { Name = "Yoyo", Dialogue = "First dialogue line.\nSecond dialogue line.\nThird dialogue line." }
                            }
                        }
                    };
                    if (Singleton<ActionsManager>.HasInstance && !ActionsManager.IsActing)
                    {
                        ActionsManager.StartAction(data);
                    }
                    else
                    {
                        UIManager.OpenDialogue(data);
                    }
                    return "ok: opened sample multi-line Dialogue";
                }
                case "dialogue_chain":
                {
                    // Two dialogues in a row, as after a delivery. The game names the speaker on the first line only.
                    if (!Singleton<ActionsManager>.HasInstance || ActionsManager.IsActing) return "error: another action is running";
                    Vector2 pos = Singleton<Bike>.HasInstance ? (Vector2)Bike.Position : Vector2.zero;
                    for (int i = 1; i <= 2; i++)
                    {
                        ActionsManager.AddActionToQueue(new DialogueData
                        {
                            WorldPosition = pos,
                            DialogueInfo = new DialogueInfo
                            {
                                Lines = new[]
                                {
                                    new DialogueLine { Name = "Yoyo", Dialogue = $"Dialogue {i}, line one." },
                                    new DialogueLine { Name = string.Empty, Dialogue = $"Dialogue {i}, line two." }
                                }
                            }
                        });
                    }
                    ActionsManager.StartActionQueue();
                    return "ok: opened two sample dialogues in a row";
                }
                default:
                    return $"error: unknown menu '{menu}'";
            }
        }

        private string ExecuteCloseMenus()
        {
            _plugin.CloseAllModOverlaysForDebug();

            if (SceneTransitionManager.CurrentScene == SceneTransitionManager.SCENE_MENU_MAIN)
            {
                var sr = UnityEngine.Object.FindFirstObjectByType<SaveReset>();
                if (sr != null && ScreenDetector.IsSaveResetOpen)
                {
                    sr.OnButtonNoClicked();
                }

                var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
                if (mainMenu != null)
                {
                    var s = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu);
                    if (s != null && s.IsOpened) s.OnButtonBackToMainClicked();
                    var c = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelCredit, mainMenu);
                    if (c != null && c.IsOpened) c.OnButtonBackToMainClicked();
                }
            }

            if (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
            {
                var mgr = GameReflection.GetSingleton<TEMP_LettersManager>();
                var canvas = mgr != null ? GameReflection.GetField<GameObject>(GameReflection.Letters_Canvas, mgr) : null;
                canvas?.SetActive(false);
                _plugin.FocusManager?.ClearDemoLetterState();
            }

            if (Singleton<UIManager>.HasInstance)
            {
                var inGameSettings = UIManager.Settings != null
                    ? GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings)
                    : null;
                if (inGameSettings != null && inGameSettings.IsOpened)
                {
                    inGameSettings.Close();
                }

                if (UIManager.IsAnyMenuOpened)
                {
                    UIManager.CloseMainMenus(shouldCloseWoodPanel: true);
                }
                UIManager.CloseShop();
                UIManager.CloseFarmCow();
                UIManager.CloseInteraction();
                UIManager.CloseDelivery();

                if (UIManager.Dialogue != null && UIManager.Dialogue.State != EMenuState.Closed)
                {
                    UIManager.Dialogue.Initialize();
                    Patches.DialogueAndPopupPatches.ResetLastSpeaker();
                    if (Singleton<ActionsManager>.HasInstance &&
                        GameReflection.GetField<ActionData>(GameReflection.ActionsManager_CurrentActionData, null) is DialogueData)
                    {
                        ActionsManager.CancelAction();
                    }
                    else
                    {
                        UIManager.RefreshMenuStatus();
                    }
                }
            }

            return "ok: closed active menus and mod overlays";
        }

        private static string ExecuteRoadEvent(System.Reflection.MethodInfo? method, string label, bool requirePath)
        {
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN || !Singleton<RoadEventsManager>.HasInstance)
            {
                return $"error: {label} requires Game - Main";
            }
            if (requirePath && World.Path == null)
            {
                return $"error: {label} requires an active travel path (World.Path == null)";
            }
            if (method == null)
            {
                return $"error: reflection method {label} missing";
            }
            if (requirePath && World.Path != null && World.Path.Interactable != null)
            {
                if (Singleton<Bike>.HasInstance)
                {
                    Bike.Mover.ResetTarget();
                }
                UnityEngine.Object.Destroy(World.Path.Interactable.gameObject);
            }
            method.Invoke(null, null);
            if (requirePath && TripManager.State == ETripState.Traveling && World.Path != null && World.Path.Interactable != null && Singleton<Bike>.HasInstance)
            {
                Bike.Mover.ResetTarget();
                Bike.Mover.SetTarget(World.Path.Interactable);
            }
            return $"ok: invoked RoadEventsManager.{label}()";
        }

        private static string ExecuteTriggerDayState(string phaseArg)
        {
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN || !Singleton<DayNightManager>.HasInstance)
            {
                return "error: trigger_daystate requires Game - Main";
            }
            if (!Enum.TryParse(phaseArg, ignoreCase: true, out EDayState target))
            {
                return $"error: invalid day state '{phaseArg}' (use morning|day|sunset|night)";
            }

            float timeLeft = target switch
            {
                EDayState.Morning => TripParams.MaxTime,
                EDayState.Day => TripParams.TimeDay,
                EDayState.Sunset => TripParams.TimeSunset,
                EDayState.Night => TripParams.TimeNight,
                _ => TripParams.TimeDay
            };
            PlayerData.SetTimeLeft(timeLeft);

            if (DayNightManager.DayState != target && GameReflection.DayNight_ChangeDayState != null)
            {
                var dn = GameReflection.GetSingleton<DayNightManager>();
                GameReflection.DayNight_ChangeDayState.Invoke(dn, new object[] { target });
            }

            return $"ok: dayState={DayNightManager.DayState}, time={PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}";
        }

        private static string ExecuteGiveResources(string[] parts)
        {
            if (parts.Length < 4 ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int money) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int milk) ||
                !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int energy))
            {
                return "error: usage give_resources <money> <milk> <energy> [hay]";
            }

            int hay = 0;
            if (parts.Length >= 5 && !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out hay))
            {
                return "error: invalid [hay] integer";
            }

            if (money != 0) PlayerData.ChangeMoney(money, showFX: false);
            if (energy != 0) PlayerData.ChangeEnergy(energy, showFX: false);
            if (PlayerData.Inventory != null)
            {
                if (milk > 0) PlayerData.Inventory.AddInventoryItem(EInventoryItemId.MilkNormal, milk, showFX: false);
                if (hay > 0) PlayerData.Inventory.AddInventoryItem(EInventoryItemId.CowFoodHay, hay, showFX: false);
            }

            int totalMilk = PlayerData.Inventory != null ? PlayerData.Inventory.GetMilkCount() : 0;
            return $"ok: money={PlayerData.Money}, energy={PlayerData.Energy}/{PlayerData.MaxEnergy}, milk={totalMilk}, hayAdded={hay}";
        }

        private static string ExecuteTeleport(string locArg)
        {
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN || !Singleton<TripManager>.HasInstance)
            {
                return "error: teleport requires Game - Main";
            }
            if (!Enum.TryParse(locArg, ignoreCase: true, out ELocationId locId) || locId == ELocationId.None)
            {
                return $"error: unknown ELocationId '{locArg}'";
            }

            TripManager.TeleportToLocation(locId);
            return $"ok: teleported to {locId} (note: game saved main save)";
        }

        private static string ExecuteTravel(string locArg)
        {
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN || !Singleton<TripManager>.HasInstance)
            {
                return "error: travel requires Game - Main";
            }
            if (TripManager.State != ETripState.WorldStop)
            {
                return $"error: travel requires WorldStop (current state={TripManager.State})";
            }
            if (!Enum.TryParse(locArg, ignoreCase: true, out ELocationId locId) || locId == ELocationId.None)
            {
                return $"error: unknown ELocationId '{locArg}'";
            }

            ELocationId cur = TripManager.CurrentLocationId;
            if (cur == ELocationId.None || !Database.World.AreLocationsConnected(cur, locId))
            {
                return $"error: no unblocked path from {cur} to {locId}";
            }

            TripManager.TravelToLocation(locId);
            return $"ok: started travel toward {locId}";
        }

        private string ExecuteSetSetting(string id, string rawVal)
        {
            var s = _plugin.Settings;
            string key = id.Trim().ToLowerInvariant();

            bool TryBool(out bool b) => bool.TryParse(rawVal, out b) ||
                ((rawVal == "1" || rawVal.Equals("on", StringComparison.OrdinalIgnoreCase)) && (b = true)) ||
                ((rawVal == "0" || rawVal.Equals("off", StringComparison.OrdinalIgnoreCase)) && !(b = false));

            bool TryVol(out float v)
            {
                v = 0f;
                string cleaned = rawVal.Trim().TrimEnd('%');
                if (!float.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                {
                    return false;
                }
                v = parsed > 1.001f || rawVal.EndsWith("%", StringComparison.Ordinal)
                    ? ModSettingsData.FromPercent(Mathf.RoundToInt(parsed))
                    : ModSettingsData.Clamp01(parsed);
                return true;
            }

            bool ok = true;
            switch (key)
            {
                case "language":
                    _plugin.Loc.SetLanguage(rawVal);
                    s.Language = _plugin.Loc.CurrentLanguage;
                    break;
                case "show_startup_demo_notice": ok = TryBool(out bool b34); if (ok) s.ShowStartupDemoNotice = b34; break;
                case "interrupt_on_navigation": ok = TryBool(out bool b1); if (ok) s.InterruptOnNavigation = b1; break;
                case "announce_sound_cue_preview": ok = TryBool(out bool b2); if (ok) s.AnnounceSoundCuePreview = b2; break;
                case "auto_read_tooltips": ok = TryBool(out bool b3); if (ok) s.AutoReadTooltips = b3; break;
                case "auto_read_screen_transitions": ok = TryBool(out bool b4); if (ok) s.AutoReadScreenTransitions = b4; break;
                case "announce_roles": ok = TryBool(out bool b5); if (ok) s.AnnounceRoles = b5; break;
                case "announce_positions": ok = TryBool(out bool b6); if (ok) s.AnnouncePositions = b6; break;
                case "announce_mod_descriptions": ok = TryBool(out bool b7); if (ok) s.AnnounceModDescriptions = b7; break;
                case "announce_mod_hints": ok = TryBool(out bool b8); if (ok) s.AnnounceModHints = b8; break;
                case "announce_game_descriptions": ok = TryBool(out bool b9); if (ok) s.AnnounceGameDescriptions = b9; break;
                case "announce_quest_rewards": ok = TryBool(out bool b28); if (ok) s.AnnounceQuestRewards = b28; break;
                case "announce_resource_changes": ok = TryBool(out bool b29); if (ok) s.AnnounceResourceChanges = b29; break;
                case "announce_visual_cues": ok = TryBool(out bool b30); if (ok) s.AnnounceVisualCues = b30; break;
                case "announce_travel_milestones": ok = TryBool(out bool b10); if (ok) s.AnnounceTravelMilestones = b10; break;
                case "travel_milestone_meters":
                    ok = int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m);
                    if (ok) s.TravelMilestoneMeters = ModSettingsData.NormalizeTravelMilestoneMeters(m);
                    break;
                case "auto_click_animals": ok = TryBool(out bool b11); if (ok) s.AutoEnableAutoClickAnimals = b11; break;
                case "concise_speech": ok = TryBool(out bool b12); if (ok) s.ConciseSpeech = b12; break;
                case "enable_shift_tab_navigation": ok = TryBool(out bool b13); if (ok) s.EnableShiftTabNavigation = b13; break;
                case "debug_logging": ok = TryBool(out bool b14); if (ok) s.DebugLogging = b14; break;
                case "enable_debug_commands": ok = TryBool(out bool b15); if (ok) s.EnableDebugCommands = b15; break;
                case "wrap_menus": ok = TryBool(out bool b16); if (ok) s.WrapMenus = b16; break;
                case "first_letter_navigation": ok = TryBool(out bool b31); if (ok) s.FirstLetterNavigation = b31; break;
                case "announce_first_letter_no_match": ok = TryBool(out bool b32); if (ok) s.AnnounceFirstLetterNoMatch = b32; break;
                case "arrow_key_line_reading": ok = TryBool(out bool b33); if (ok) s.ArrowKeyLineReading = b33; break;
                case "scanner_enabled": ok = TryBool(out bool b17); if (ok) s.ScannerEnabled = b17; break;
                case "scanner_category":
                    ok = Enum.TryParse(rawVal, ignoreCase: true, out ScannerCategory sc);
                    if (ok) s.ScannerCategory = sc;
                    break;
                case "auto_announce_passing": ok = TryBool(out bool b18); if (ok) s.AutoAnnouncePassingObjects = b18; break;
                case "buffer_enabled": ok = TryBool(out bool b19); if (ok) s.BufferEnabled = b19; break;
                case "master_cue_volume": ok = TryVol(out float v1); if (ok) s.MasterCueVolume = v1; break;
                case "beacon_enabled": ok = TryBool(out bool b20); if (ok) s.BeaconEnabled = b20; break;
                case "beacon_target_enabled": ok = TryBool(out bool b21); if (ok) s.BeaconTargetEnabled = b21; break;
                case "beacon_target_volume": ok = TryVol(out float v2); if (ok) s.BeaconTargetVolume = v2; break;
                case "beacon_arrival_enabled": ok = TryBool(out bool b22); if (ok) s.BeaconArrivalEnabled = b22; break;
                case "beacon_arrival_volume": ok = TryVol(out float v3); if (ok) s.BeaconArrivalVolume = v3; break;
                case "ui_boundary_enabled": ok = TryBool(out bool b23); if (ok) s.UiBoundaryEnabled = b23; break;
                case "ui_boundary_volume": ok = TryVol(out float v4); if (ok) s.UiBoundaryVolume = v4; break;
                case "ui_wrap_enabled": ok = TryBool(out bool b24); if (ok) s.UiWrapEnabled = b24; break;
                case "ui_wrap_volume": ok = TryVol(out float v5); if (ok) s.UiWrapVolume = v5; break;
                case "ui_activate_enabled": ok = TryBool(out bool b25); if (ok) s.UiActivateEnabled = b25; break;
                case "ui_activate_volume": ok = TryVol(out float v6); if (ok) s.UiActivateVolume = v6; break;
                case "ui_close_enabled": ok = TryBool(out bool b26); if (ok) s.UiCloseEnabled = b26; break;
                case "ui_close_volume": ok = TryVol(out float v7); if (ok) s.UiCloseVolume = v7; break;
                case "notification_ping_enabled": ok = TryBool(out bool b27); if (ok) s.NotificationPingEnabled = b27; break;
                case "notification_ping_volume": ok = TryVol(out float v8); if (ok) s.NotificationPingVolume = v8; break;
                case "game_cue_preview_volume": ok = TryVol(out float v9); if (ok) s.GameCuePreviewVolume = v9; break;
                default:
                    return $"error: unknown setting id '{id}'";
            }

            if (!ok)
            {
                return $"error: invalid value '{rawVal}' for '{id}'";
            }

            _plugin.ApplyExternalSettingChangeForDebug(key, rawVal);
            return $"ok: {key} = {rawVal}";
        }

        private string ExecuteQueueKey(string keyName)
        {
            if (!_plugin.QueueSyntheticKeyForDebug(keyName))
            {
                return $"error: unknown key '{keyName}'";
            }
            return $"ok: queued key '{keyName}'";
        }

        private string ExecuteQueuePad(string actionName)
        {
            if (!_plugin.QueueSyntheticPadForDebug(actionName))
            {
                return $"error: unknown pad action '{actionName}'";
            }
            return $"ok: queued pad '{actionName}'";
        }

        private string ExecuteQueueText(string text)
        {
            if (!_plugin.QueueSyntheticTextForDebug(text))
            {
                return $"error: no navigable characters in '{text}'";
            }
            return $"ok: queued text '{text}' ({text.Length} chars)";
        }

        private string ExecuteSimulateDevice(string rawLine, string[] parts)
        {
            if (parts.Length < 2)
            {
                return "error: usage simulate_device <connect|disconnect> [id] [name]";
            }

            string action = parts[1].ToLowerInvariant();
            bool connected;
            if (action == "connect" || action == "add" || action == "added" || action == "reconnect")
            {
                connected = true;
            }
            else if (action == "disconnect" || action == "remove" || action == "removed")
            {
                connected = false;
            }
            else
            {
                return $"error: unknown action '{parts[1]}' (use connect|disconnect)";
            }

            int deviceId = 9001;
            int nameStartPart = 2;
            if (parts.Length >= 3 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId))
            {
                deviceId = parsedId;
                nameStartPart = 3;
            }

            string name = parts.Length > nameStartPart
                ? string.Join(" ", parts, nameStartPart, parts.Length - nameStartPart)
                : string.Empty;

            bool emitted = _plugin.SimulateControllerDeviceForDebug(connected, deviceId, name);
            return $"ok: simulate_device {(connected ? "connect" : "disconnect")} id={deviceId} name='{name}' emitted={emitted} mode={_plugin.InputModeTracker.ActiveMode} controllers={_plugin.InputModeTracker.ConnectedControllerCount}";
        }

        private string ExecuteInputMode(string[] parts)
        {
            if (parts.Length < 2)
            {
                return $"inputMode={_plugin.InputModeTracker.ActiveMode}, controllers={_plugin.InputModeTracker.ConnectedControllerCount}";
            }

            string raw = parts[1].ToLowerInvariant();
            InputMode target;
            if (raw == "keyboard" || raw == "kb")
            {
                target = InputMode.Keyboard;
            }
            else if (raw == "controller" || raw == "gamepad" || raw == "pad")
            {
                target = InputMode.Controller;
            }
            else
            {
                return $"error: invalid input_mode '{parts[1]}' (use keyboard|controller)";
            }

            InputMode actual = _plugin.SetInputModeForDebug(target);
            return $"ok: inputMode={actual}";
        }

        private string ExecutePatchHealth()
        {
            var report = _plugin.PatchHealth;
            if (report == null)
            {
                return "error: PatchHealthReport unavailable";
            }

            var sb = new StringBuilder();
            sb.AppendLine(report.FormatSummary());
            var hooks = report.AllHooks;
            for (int i = 0; i < hooks.Count; i++)
            {
                sb.AppendLine(hooks[i].ToString());
            }
            return sb.ToString().TrimEnd();
        }
    }
}
