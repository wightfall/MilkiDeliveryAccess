using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MilkiDeliveryAccess.Core.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace MilkiDeliveryAccess.Demo.Input
{
    internal readonly struct ControllerDeviceNotice
    {
        public bool Connected { get; }
        public string ControllerName { get; }

        public ControllerDeviceNotice(bool connected, string controllerName)
        {
            Connected = connected;
            ControllerName = controllerName ?? string.Empty;
        }
    }

    /// <summary>
    /// Unified Keyboard + Gamepad input polling for Milki Delivery Demo (Unity 6 InputSystem + Legacy fallback).
    /// Tracks controller plug/unplug events via <see cref="InputSystem.onDeviceChange"/> and automatically switches
    /// between Controller and Keyboard prompt modes on deliberate input (drift-safe).
    /// Application.isFocused-safe (Steam Overlay / Alt-Tab safe) and avoids Shift+Tab conflicts with Steam Overlay
    /// unless explicitly enabled in Mod Settings.
    /// </summary>
    internal sealed class ModInput : IDisposable
    {
        private const int MaxPendingTextChars = 64;
        private const float StickDeadzone = 0.55f;
        private const float RepeatInitialDelay = 0.35f;
        private const float RepeatInterval = 0.14f;
        private const float StuckModifierTimeoutSeconds = 0.06f;
        private const float MaxDeltaStepSeconds = 0.25f;

        private const int VkTab = 0x09;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkEscape = 0x1B;
        private const int VkF8 = 0x77;

        private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        private float _stickNavTimerX;
        private float _stickNavTimerY;
        private int _lastStickX;
        private int _lastStickY;

        private float _rStickNavTimerX;
        private float _rStickNavTimerY;
        private int _lastRStickX;
        private int _lastRStickY;

        private readonly HeldKeyLatch _f8Latch = new HeldKeyLatch();
        private float _ignoreF8Seconds;
        private bool _awaitF8Release;

        /// <summary>True when Unity saw an F8 press this frame, also one that <see cref="CloseOverlayF8"/> leaves out.</summary>
        public bool UnityReceivedF8 { get; private set; }

        /// <summary>True once, a moment after F8 closed the overlay, when F8 is no longer held.</summary>
        public bool F8ReleasedAfterOverlayClose { get; private set; }

        public delegate bool TabFilter(out bool withShift);

        /// <summary>Asked for every Tab press from Unity: whether it counts, and whether Shift was really held.</summary>
        public TabFilter? AcceptUnityTab { get; set; }

        public bool IsUnityTabDown => Keyboard.current != null && Keyboard.current.tabKey.isPressed;

        /// <summary>True when the player let go of Tab this frame.</summary>
        public bool TabReleased { get; private set; }

        /// <summary>
        /// Call when F8 closed Steam Overlay: while it is still held, its key repeats must not count as new presses.
        /// </summary>
        public void OnOverlayClosedByF8()
        {
            _ignoreF8Seconds = 0.6f;
            _awaitF8Release = true;
        }

        private readonly Queue<Action<ModInput>> _syntheticQueue = new Queue<Action<ModInput>>();
        private readonly object _textLock = new object();
        private readonly List<char> _pendingTextChars = new List<char>(16);
        private readonly List<char> _typedChars = new List<char>(16);
        private readonly object _deviceLock = new object();
        private readonly Queue<ControllerDeviceNotice> _pendingDeviceNotices = new Queue<ControllerDeviceNotice>();
        private readonly InputModeTracker _modeTracker;
        private readonly TabKeyRecoveryTracker _tabRecovery = new TabKeyRecoveryTracker();
        private readonly TabBurstTracker _tabBurst = new TabBurstTracker();
        private Keyboard? _subscribedKeyboard;
        private bool _subscribedDeviceChange;
        private int _swallowNativeTextFrames;
        private bool _disposed;

        private bool _prevLeftTriggerHeld;
        private bool _prevRightTriggerHeld;
        private bool _prevLeftStickActive;
        private bool _prevRightStickActive;

        private bool _verifyModifiersAfterFocusRegain;
        private int _skipFramesAfterFocusRegain;
        private int _recentDeviceResetFrames;
        private float _shiftUnverifiedHeldSeconds;
        private float _ctrlUnverifiedHeldSeconds;
        private float _altUnverifiedHeldSeconds;
        private float _tabUnverifiedHeldSeconds;
        private float _escapeUnverifiedHeldSeconds;

        public ModInput(InputModeTracker? modeTracker = null)
        {
            _modeTracker = modeTracker ?? new InputModeTracker();
            InitializeDeviceTracking();
        }

        public InputModeTracker ModeTracker => _modeTracker;
        public InputMode ActiveMode => _modeTracker.ActiveMode;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
        private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

        // Set 1 scan codes: the place of the key on the keyboard, the same on every layout.
        private const uint ScanMinus = 0x0C;
        private const uint ScanEquals = 0x0D;
        private const uint ScanLeftBracket = 0x1A;
        private const uint ScanRightBracket = 0x1B;
        private const uint MapVkToChar = 2;
        private const uint MapScanToVk = 3;

        public bool Up { get; private set; }
        public bool Down { get; private set; }
        public bool Left { get; private set; }
        public bool Right { get; private set; }
        public bool WorldTargetPrev { get; private set; }
        public bool WorldTargetNext { get; private set; }
        public bool Tab { get; private set; }
        public bool ShiftTab { get; private set; }
        public bool ShiftHeld { get; private set; }
        public bool CtrlTab { get; private set; }
        public bool PageUp { get; private set; }
        public bool PageDown { get; private set; }
        public bool Home { get; private set; }
        public bool End { get; private set; }
        public bool Enter { get; private set; }
        /// <summary>Numpad Enter alone. <see cref="Enter"/> is also true.</summary>
        public bool NumpadEnter { get; private set; }
        public bool Space { get; private set; }
        public bool Confirm => Enter || Space || GamepadSouth;
        public bool Cancel { get; private set; }
        public bool TabPrev { get; private set; }
        public bool TabNext { get; private set; }
        public bool Comma { get; private set; }
        public bool Period { get; private set; }
        public bool GamepadSouth { get; private set; }
        public bool GamepadEast { get; private set; }
        public bool GamepadWest { get; private set; }
        public bool GamepadNorth { get; private set; }
        public bool GamepadStart { get; private set; }
        public bool GamepadLeftShoulder { get; private set; }
        public bool GamepadRightShoulder { get; private set; }
        public bool GamepadScannerToggle { get; private set; }
        public bool GamepadBeaconToggle { get; private set; }
        public bool GamepadTent { get; private set; }
        public bool GamepadHudStatus { get; private set; }
        public bool GamepadLocationBrief { get; private set; }
        public bool GamepadSignpost { get; private set; }

        // Global mod keys
        public bool HelpF1 { get; private set; }
        public bool ShiftF1 { get; private set; }
        public bool RepeatF2 { get; private set; }
        public bool LanguageF4 { get; private set; }
        public bool ReconnectF5 { get; private set; }
        public bool ModSettingsF6 { get; private set; }
        public bool WorldScannerF7 { get; private set; }
        public bool CloseOverlayF8 { get; private set; }
        public bool DebugF9 { get; private set; }
        public bool ShiftF9 { get; private set; }
        public bool StopSpeechCtrl { get; private set; }

        // Gameplay-only Message Buffer navigation (Keyboard ,/. / [/] + Shift, Controller Right Stick + LT)
        public bool BufferPrevMsg { get; private set; }
        public bool BufferNextMsg { get; private set; }
        public bool BufferFirstMsg { get; private set; }
        public bool BufferLastMsg { get; private set; }
        public bool BufferPrevCat { get; private set; }
        public bool BufferNextCat { get; private set; }
        public bool BufferFirstCat { get; private set; }
        public bool BufferLastCat { get; private set; }

        // Contextual hotkeys
        public bool KeyB { get; private set; }
        public bool KeyH { get; private set; }
        public bool KeyT { get; private set; }
        public bool KeyG { get; private set; }
        public bool KeyI { get; private set; }
        public bool KeyM { get; private set; }
        public bool KeyQ { get; private set; }
        public bool KeyN { get; private set; }
        public bool KeyP { get; private set; }
        public bool KeyC { get; private set; }
        public bool KeyR { get; private set; }
        public bool KeyE { get; private set; }
        public bool KeyX { get; private set; }
        public bool KeyDelete { get; private set; }
        public bool Key1 { get; private set; }
        public bool Key2 { get; private set; }
        public bool Key3 { get; private set; }
        public bool KeyPlus { get; private set; }
        public bool KeyMinus { get; private set; }

        // Ctrl+letter menu actions (always available even when FirstLetterNavigation is enabled)
        public bool CtrlKeyB { get; private set; }
        public bool CtrlKeyC { get; private set; }
        public bool CtrlKeyH { get; private set; }
        public bool CtrlKeyP { get; private set; }
        public bool CtrlKeyX { get; private set; }

        // Unicode / Thai / ASCII characters typed this frame via Keyboard.current.onTextInput (or synthetic debug queue)
        public IReadOnlyList<char> TypedChars => _typedChars;
        public bool HasTypedText => _typedChars.Count > 0;

        /// <summary>
        /// True when any navigation, action, hotkey, or typed-character input other than <c>Shift+Tab</c>
        /// fired this frame, allowing callers to flush any brief pre-overlay Shift+Tab speech hold immediately.
        /// </summary>
        public bool HasNonShiftTabInputThisFrame =>
            Up || Down || Left || Right || Tab || CtrlTab
            || PageUp || PageDown || Home || End || Enter || Space || Cancel
            || TabPrev || TabNext || Comma || Period
            || HelpF1 || ShiftF1 || RepeatF2 || LanguageF4 || ReconnectF5
            || ModSettingsF6 || WorldScannerF7 || CloseOverlayF8 || DebugF9 || ShiftF9 || StopSpeechCtrl
            || BufferPrevMsg || BufferNextMsg || BufferFirstMsg || BufferLastMsg
            || BufferPrevCat || BufferNextCat || BufferFirstCat || BufferLastCat
            || KeyB || KeyH || KeyT || KeyG || KeyI || KeyM || KeyQ || KeyN || KeyP || KeyC || KeyR || KeyE || KeyX
            || KeyDelete || Key1 || Key2 || Key3 || KeyPlus || KeyMinus
            || CtrlKeyB || CtrlKeyC || CtrlKeyH || CtrlKeyP || CtrlKeyX
            || HasTypedText
            || GamepadSouth || GamepadEast || GamepadWest || GamepadNorth || GamepadStart
            || GamepadLeftShoulder || GamepadRightShoulder;

        public bool ContainsAsciiChar(char target)
        {
            char lower = char.ToLowerInvariant(target);
            for (int i = 0; i < _typedChars.Count; i++)
            {
                char ch = _typedChars[i];
                if (ch <= 0x7F && char.ToLowerInvariant(ch) == lower)
                {
                    return true;
                }
            }
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnsubscribeDeviceChange();
            UnsubscribeKeyboard();
            ClearPendingText();
            DiscardPendingDeviceNotices();
            _typedChars.Clear();
        }

        public bool TryDequeueDeviceNotice(out ControllerDeviceNotice notice)
        {
            lock (_deviceLock)
            {
                if (_pendingDeviceNotices.Count > 0)
                {
                    notice = _pendingDeviceNotices.Dequeue();
                    return true;
                }
            }

            notice = default;
            return false;
        }

        public void DiscardPendingDeviceNotices()
        {
            lock (_deviceLock)
            {
                _pendingDeviceNotices.Clear();
            }
        }

        public bool SimulateDeviceChangeForDebug(bool connected, int deviceId, string? rawDisplayName)
        {
            if (_disposed) return false;

            if (connected)
            {
                if (_modeTracker.TryHandleControllerConnected(deviceId, rawDisplayName, null, out string name))
                {
                    EnqueueDeviceNotice(connected: true, name);
                    return true;
                }
                return false;
            }

            if (_modeTracker.TryHandleControllerDisconnected(deviceId, rawDisplayName, null, out string discName))
            {
                EnqueueDeviceNotice(connected: false, discName);
                return true;
            }
            return false;
        }

        private void InitializeDeviceTracking()
        {
            try
            {
                var all = Gamepad.all;
                for (int i = 0; i < all.Count; i++)
                {
                    var gp = all[i];
                    if (gp != null)
                    {
                        _modeTracker.SeedConnectedController(gp.deviceId, gp.displayName, gp.description.product);
                    }
                }
            }
            catch
            {
                // Ignore InputSystem enumeration errors during early init or unit stubs
            }

            try
            {
                InputSystem.onDeviceChange += HandleDeviceChange;
                InputSystem.onEvent += HandleInputEvent;
                _subscribedDeviceChange = true;
            }
            catch
            {
                _subscribedDeviceChange = false;
            }
        }

        private void UnsubscribeDeviceChange()
        {
            if (!_subscribedDeviceChange)
            {
                return;
            }

            _subscribedDeviceChange = false;
            try
            {
                InputSystem.onDeviceChange -= HandleDeviceChange;
                InputSystem.onEvent -= HandleInputEvent;
            }
            catch
            {
                // Ignore teardown errors
            }
        }

        private void HandleDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (_disposed || device is not Gamepad gp)
            {
                return;
            }

            try
            {
                switch (change)
                {
                    case InputDeviceChange.Added:
                    case InputDeviceChange.Reconnected:
                        if (_modeTracker.TryHandleControllerConnected(gp.deviceId, gp.displayName, gp.description.product, out string connName))
                        {
                            EnqueueDeviceNotice(connected: true, connName);
                        }
                        break;

                    case InputDeviceChange.Removed:
                    case InputDeviceChange.Disconnected:
                        if (_modeTracker.TryHandleControllerDisconnected(gp.deviceId, gp.displayName, gp.description.product, out string discName))
                        {
                            EnqueueDeviceNotice(connected: false, discName);
                        }
                        break;
                }
            }
            catch
            {
                // Never throw back into Unity's native InputSystem device callback
            }
        }

        private void EnqueueDeviceNotice(bool connected, string controllerName)
        {
            lock (_deviceLock)
            {
                if (_pendingDeviceNotices.Count < 16)
                {
                    _pendingDeviceNotices.Enqueue(new ControllerDeviceNotice(connected, controllerName));
                }
            }
        }

        private void EnsureKeyboardTextSubscription(Keyboard? kb)
        {
            if (_disposed || ReferenceEquals(kb, _subscribedKeyboard))
            {
                return;
            }

            UnsubscribeKeyboard();
            if (kb != null)
            {
                try
                {
                    kb.onTextInput += HandleTextInput;
                    _subscribedKeyboard = kb;
                }
                catch
                {
                    _subscribedKeyboard = null;
                }
            }
        }

        private void UnsubscribeKeyboard()
        {
            var prev = _subscribedKeyboard;
            _subscribedKeyboard = null;
            if (prev != null)
            {
                try
                {
                    prev.onTextInput -= HandleTextInput;
                }
                catch
                {
                    // Ignore teardown errors
                }
            }
        }

        private void HandleTextInput(char ch)
        {
            if (_disposed || !Application.isFocused || char.IsControl(ch))
            {
                return;
            }

            lock (_textLock)
            {
                if (_pendingTextChars.Count < MaxPendingTextChars)
                {
                    _pendingTextChars.Add(ch);
                }
            }
        }

        /// <summary>
        /// Immediately discards current-frame and queued native text input so menu-opening hotkeys
        /// (such as I, M, Q, G, E, or Thai keys on the same physical position) never bleed into
        /// first-letter navigation on a newly opened screen, panel, or overlay.
        /// Optionally also swallows delayed native WM_CHAR characters arriving on the next frame
        /// without blocking later user typing or synthetic debug text injection.
        /// </summary>
        /// <param name="screenChanged">True when the game changed the screen by itself. Tab presses that still wait after a
        /// long frame then stay, because the player may have pressed them for the new screen.</param>
        public void DiscardTypedText(bool swallowNextNativeFrame = false, bool screenChanged = false)
        {
            if (screenChanged)
            {
                _tabBurst.DiscardActivations();
            }
            else
            {
                _tabBurst.Discard();
            }

            _typedChars.Clear();
            ClearPendingText();
            if (swallowNextNativeFrame && _swallowNativeTextFrames < 1)
            {
                _swallowNativeTextFrames = 1;
            }
        }

        private void ClearPendingText()
        {
            lock (_textLock)
            {
                _pendingTextChars.Clear();
            }
        }

        private bool TypesLetter(uint scanCode)
        {
            return LetterKeyGuard.TypesLetter(ReadLayoutChar(scanCode), _typedChars);
        }

        private static uint ReadLayoutChar(uint scanCode)
        {
            if (!IsWindows)
            {
                return 0;
            }

            try
            {
                IntPtr layout = GetKeyboardLayout(0);
                uint virtualKey = MapVirtualKeyEx(scanCode, MapScanToVk, layout);
                return virtualKey == 0 ? 0 : MapVirtualKeyEx(virtualKey, MapVkToChar, layout);
            }
            catch
            {
                return 0;
            }
        }

        private void DrainPendingTextIntoTypedChars()
        {
            _typedChars.Clear();
            if (_swallowNativeTextFrames > 0)
            {
                _swallowNativeTextFrames--;
                ClearPendingText();
                return;
            }

            lock (_textLock)
            {
                if (_pendingTextChars.Count > 0)
                {
                    _typedChars.AddRange(_pendingTextChars);
                    _pendingTextChars.Clear();
                }
            }
        }

        // Continuous manual riding axis (A/D or Gamepad Left Stick X)
        public float BikeRideAxis { get; private set; }

        public void Clear()
        {
            ClearButtonsOnly();
            ClearPendingText();
            _tabBurst.Discard();
            _swallowNativeTextFrames = 0;
            _shiftUnverifiedHeldSeconds = 0f;
            _ctrlUnverifiedHeldSeconds = 0f;
            _altUnverifiedHeldSeconds = 0f;
            _tabUnverifiedHeldSeconds = 0f;
            _escapeUnverifiedHeldSeconds = 0f;
        }

        private void ClearButtonsOnly()
        {
            Up = Down = Left = Right = false;
            WorldTargetPrev = WorldTargetNext = false;
            Tab = ShiftTab = ShiftHeld = CtrlTab = false;
            PageUp = PageDown = Home = End = false;
            Enter = NumpadEnter = Space = Cancel = false;
            TabPrev = TabNext = Comma = Period = false;
            GamepadSouth = GamepadEast = GamepadWest = GamepadNorth = false;
            GamepadStart = GamepadLeftShoulder = GamepadRightShoulder = false;
            GamepadScannerToggle = GamepadBeaconToggle = GamepadTent = false;
            GamepadHudStatus = GamepadLocationBrief = GamepadSignpost = false;
            HelpF1 = ShiftF1 = RepeatF2 = LanguageF4 = ReconnectF5 = false;
            ModSettingsF6 = WorldScannerF7 = CloseOverlayF8 = DebugF9 = ShiftF9 = StopSpeechCtrl = false;
            BufferPrevMsg = BufferNextMsg = BufferFirstMsg = BufferLastMsg = false;
            BufferPrevCat = BufferNextCat = BufferFirstCat = BufferLastCat = false;
            KeyB = KeyH = KeyT = KeyG = KeyI = KeyM = KeyQ = KeyN = KeyP = KeyC = KeyR = KeyE = KeyX = false;
            CtrlKeyB = CtrlKeyC = CtrlKeyH = CtrlKeyP = CtrlKeyX = false;
            KeyDelete = Key1 = Key2 = Key3 = KeyPlus = KeyMinus = false;
            _typedChars.Clear();
            BikeRideAxis = 0f;
            _lastStickX = 0;
            _lastStickY = 0;
            _stickNavTimerX = 0f;
            _stickNavTimerY = 0f;
            _lastRStickX = 0;
            _lastRStickY = 0;
            _rStickNavTimerX = 0f;
            _rStickNavTimerY = 0f;
            _prevLeftTriggerHeld = false;
            _prevRightTriggerHeld = false;
            _prevLeftStickActive = false;
            _prevRightStickActive = false;
        }

        public bool QueueSyntheticKey(string keyName)
        {
            if (string.IsNullOrWhiteSpace(keyName)) return false;
            string k = keyName.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "");
            Action<ModInput>? act = k switch
            {
                "up" or "uparrow" => m => m.Up = true,
                "down" or "downarrow" => m => m.Down = true,
                "left" or "leftarrow" => m => { m.Left = true; m.WorldTargetPrev = true; },
                "right" or "rightarrow" => m => { m.Right = true; m.WorldTargetNext = true; },
                "tab" => m => { m.Tab = true; m.WorldTargetNext = true; },
                "shift+tab" or "shifttab" => m => { m.ShiftTab = true; m.WorldTargetPrev = true; },
                "ctrl+tab" or "ctrltab" => m => { m.CtrlTab = true; m.TabNext = true; },
                "pageup" or "pgup" => m => m.PageUp = true,
                "pagedown" or "pgdn" => m => m.PageDown = true,
                "home" => m => m.Home = true,
                "end" => m => m.End = true,
                "enter" or "return" => m => m.Enter = true,
                "numpadenter" => m => { m.Enter = true; m.NumpadEnter = true; },
                "space" => m => m.Space = true,
                "esc" or "escape" or "cancel" => m => m.Cancel = true,
                "f1" => m => m.HelpF1 = true,
                "shift+f1" or "shiftf1" => m => m.ShiftF1 = true,
                "f2" => m => m.RepeatF2 = true,
                "f4" => m => m.LanguageF4 = true,
                "f5" => m => m.ReconnectF5 = true,
                "f6" => m => m.ModSettingsF6 = true,
                "f7" => m => m.WorldScannerF7 = true,
                "f8" => m => m.CloseOverlayF8 = true,
                "f9" => m => m.DebugF9 = true,
                "shift+f9" or "shiftf9" => m => m.ShiftF9 = true,
                "ctrl" or "control" => m => m.StopSpeechCtrl = true,
                "comma" or "," => m => { m.Comma = true; m.BufferPrevMsg = true; },
                "period" or "." => m => { m.Period = true; m.BufferNextMsg = true; },
                "shift+comma" or "shiftcomma" or "<" => m => m.BufferFirstMsg = true,
                "shift+period" or "shiftperiod" or ">" => m => m.BufferLastMsg = true,
                "leftbracket" or "[" => m => { m.TabPrev = true; m.BufferPrevCat = true; },
                "rightbracket" or "]" => m => { m.TabNext = true; m.BufferNextCat = true; },
                "shift+leftbracket" or "shiftleftbracket" or "{" => m => m.BufferFirstCat = true,
                "shift+rightbracket" or "shiftrightbracket" or "}" => m => m.BufferLastCat = true,
                "b" => m => m.KeyB = true,
                "h" => m => m.KeyH = true,
                "t" => m => m.KeyT = true,
                "g" => m => m.KeyG = true,
                "i" => m => m.KeyI = true,
                "m" => m => m.KeyM = true,
                "q" => m => m.KeyQ = true,
                "n" => m => m.KeyN = true,
                "p" => m => m.KeyP = true,
                "c" => m => m.KeyC = true,
                "r" => m => m.KeyR = true,
                "e" => m => m.KeyE = true,
                "x" => m => m.KeyX = true,
                "ctrl+b" or "ctrlb" => m => m.CtrlKeyB = true,
                "ctrl+c" or "ctrlc" => m => m.CtrlKeyC = true,
                "ctrl+h" or "ctrlh" => m => m.CtrlKeyH = true,
                "ctrl+p" or "ctrlp" => m => m.CtrlKeyP = true,
                "ctrl+x" or "ctrlx" => m => m.CtrlKeyX = true,
                "delete" or "del" => m => m.KeyDelete = true,
                "1" => m => m.Key1 = true,
                "2" => m => m.Key2 = true,
                "3" => m => m.Key3 = true,
                "plus" or "+" or "=" => m => m.KeyPlus = true,
                "minus" or "-" => m => m.KeyMinus = true,
                _ => null
            };
            if (act == null) return false;
            _syntheticQueue.Enqueue(m =>
            {
                m._modeTracker.NotifyKeyboardInput();
                act(m);
            });
            return true;
        }

        public bool QueueSyntheticPad(string actionName)
        {
            if (string.IsNullOrWhiteSpace(actionName)) return false;
            string a = actionName.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "");
            Action<ModInput>? act = a switch
            {
                "rstick_up" => m => m.BufferPrevMsg = true,
                "rstick_down" => m => m.BufferNextMsg = true,
                "rstick_left" => m => m.BufferPrevCat = true,
                "rstick_right" => m => m.BufferNextCat = true,
                "lt_rstick_up" => m => m.BufferFirstMsg = true,
                "lt_rstick_down" => m => m.BufferLastMsg = true,
                "lt_rstick_left" => m => m.BufferFirstCat = true,
                "lt_rstick_right" => m => m.BufferLastCat = true,
                "south" or "a" => m => m.GamepadSouth = true,
                "east" or "b" => m => { m.GamepadEast = true; m.Cancel = true; },
                "west" or "x" => m => { m.GamepadWest = true; m.GamepadScannerToggle = true; },
                "north" or "y" => m => { m.GamepadNorth = true; m.GamepadHudStatus = true; },
                "lt_x" => m => m.GamepadBeaconToggle = true,
                "rt_x" => m => m.GamepadTent = true,
                "lt_y" => m => m.GamepadLocationBrief = true,
                "rt_y" => m => m.GamepadSignpost = true,
                "select" or "view" => m => m.HelpF1 = true,
                "lt_select" => m => m.ShiftF1 = true,
                "rt_select" => m => m.ModSettingsF6 = true,
                "start" or "menu" => m => m.GamepadStart = true,
                "l3" => m => m.StopSpeechCtrl = true,
                "r3" => m => m.RepeatF2 = true,
                "lb" or "leftshoulder" => m => { m.GamepadLeftShoulder = true; m.TabPrev = true; m.WorldTargetPrev = true; },
                "rb" or "rightshoulder" => m => { m.GamepadRightShoulder = true; m.TabNext = true; m.WorldTargetNext = true; },
                "dpad_up" => m => m.Up = true,
                "dpad_down" => m => m.Down = true,
                "dpad_left" => m => { m.Left = true; m.WorldTargetPrev = true; },
                "dpad_right" => m => { m.Right = true; m.WorldTargetNext = true; },
                _ => null
            };
            if (act == null) return false;
            _syntheticQueue.Enqueue(m =>
            {
                m._modeTracker.NotifyControllerInput();
                act(m);
            });
            return true;
        }

        public bool QueueSyntheticKeyWithText(string keyName, string text)
        {
            if (string.IsNullOrWhiteSpace(keyName)) return false;
            var filtered = new List<char>(text?.Length ?? 0);
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text!.Length; i++)
                {
                    if (!char.IsControl(text[i]))
                    {
                        filtered.Add(text[i]);
                    }
                }
            }

            if (!QueueSyntheticKey(keyName)) return false;
            if (filtered.Count == 0) return true;

            // Combine with the just-enqueued key action so both fire on the exact same frame
            // (mirroring real hardware WM_KEYDOWN + WM_CHAR text bleed during menu transitions).
            var actions = _syntheticQueue.ToArray();
            _syntheticQueue.Clear();
            for (int i = 0; i < actions.Length - 1; i++)
            {
                _syntheticQueue.Enqueue(actions[i]);
            }
            Action<ModInput> lastAct = actions[actions.Length - 1];
            _syntheticQueue.Enqueue(m =>
            {
                lastAct(m);
                m._typedChars.AddRange(filtered);
            });
            return true;
        }

        public bool QueueSyntheticText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var filtered = new List<char>(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (!char.IsControl(ch))
                {
                    filtered.Add(ch);
                }
            }

            if (filtered.Count == 0) return false;
            _syntheticQueue.Enqueue(m =>
            {
                m._modeTracker.NotifyKeyboardInput();
                m._typedChars.AddRange(filtered);
            });
            return true;
        }

        private void ApplyPendingSynthetic()
        {
            if (_syntheticQueue.Count > 0)
            {
                _syntheticQueue.Dequeue().Invoke(this);
            }
        }

        private void HandleInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (!(device is Keyboard kb) || !(eventPtr.IsA<StateEvent>() || eventPtr.IsA<DeltaStateEvent>()))
            {
                return;
            }

            try
            {
                if (!kb.tabKey.ReadValueFromEvent(eventPtr, out float tab))
                {
                    return;
                }

                _tabBurst.OnKeyboardEvent(new TabBurstKeys
                {
                    Tab = tab > 0.5f,
                    Shift = IsDownInEvent(kb.leftShiftKey, eventPtr) || IsDownInEvent(kb.rightShiftKey, eventPtr),
                    Ctrl = IsDownInEvent(kb.leftCtrlKey, eventPtr) || IsDownInEvent(kb.rightCtrlKey, eventPtr),
                    Alt = IsDownInEvent(kb.leftAltKey, eventPtr) || IsDownInEvent(kb.rightAltKey, eventPtr),
                    Enter = IsDownInEvent(kb.enterKey, eventPtr),
                    NumpadEnter = IsDownInEvent(kb.numpadEnterKey, eventPtr),
                    Space = IsDownInEvent(kb.spaceKey, eventPtr)
                });
            }
            catch (Exception)
            {
                // Tab still works the normal way, so a problem here must not disturb the game's input.
            }
        }

        private static bool IsDownInEvent(UnityEngine.InputSystem.Controls.KeyControl key, InputEventPtr eventPtr)
        {
            return key.ReadValueFromEvent(eventPtr, out float value) && value > 0.5f;
        }

        public void OnFocusChanged(bool hasFocus)
        {
            Clear();
            ResetInputDevicesSafe();
            _recentDeviceResetFrames = 2;
            if (hasFocus)
            {
                bool osTabKnown = TryIsOsKeyDown(VkTab, out bool osTabDown);
                _tabRecovery.SyncPhysicalTabState(osTabKnown, osTabDown);
                _verifyModifiersAfterFocusRegain = true;
                _skipFramesAfterFocusRegain = 1;
            }
            else
            {
                _tabRecovery.Reset();
                _verifyModifiersAfterFocusRegain = false;
                _skipFramesAfterFocusRegain = 0;
            }
        }

        /// <summary>
        /// Lightweight recovery after silently auto-dismissing Steam Overlay during Shift+Tab navigation:
        /// synchronizes physical OS Tab state immediately (re-arming Tab if already released while preventing
        /// double-fires if still held), clears confirmed-stuck Unity keyboard state immediately when safe
        /// (no other non-modifier key freshly pressed this frame), and arms full OS verification in <see cref="Poll"/>.
        /// </summary>
        /// <param name="tabReleased">True when Tab was let go while the overlay was open, so the next press is a new one.</param>
        public void OnSilentOverlayDismissed(bool tabReleased)
        {
            ClearButtonsOnly();
            ClearPendingText();

            bool osTabKnown = TryIsOsKeyDown(VkTab, out bool osTabDown);
            bool osShiftKnown = TryIsOsKeyDown(VkShift, out bool osShiftDown);
            bool osEscKnown = TryIsOsKeyDown(VkEscape, out bool osEscDown);
            // Hold OS Tab edge re-arming briefly across GameOverlayRenderer64's teardown so its
            // temporary GetAsyncKeyState==0 -> 1 snap on a still-held Shift+Tab never double-fires.
            _tabRecovery.NotifyOverlaySilentClosed(tabReleased: tabReleased);
            _tabBurst.ForgetModifiers();

            var kb = Keyboard.current;
            if (kb != null)
            {
                bool tabStuck = osTabKnown && !osTabDown && kb.tabKey != null && kb.tabKey.isPressed;
                bool shiftStuck = osShiftKnown && !osShiftDown
                    && ((kb.leftShiftKey != null && kb.leftShiftKey.isPressed)
                        || (kb.rightShiftKey != null && kb.rightShiftKey.isPressed));
                bool escStuck = osEscKnown && !osEscDown && kb.escapeKey != null && kb.escapeKey.isPressed;

                // Never clobber a physically held Tab or a fresh non-modifier keypress on this recovery frame.
                if ((tabStuck || shiftStuck || escStuck)
                    && !(osTabKnown && osTabDown)
                    && !HasFreshNonModifierKeyPressed(kb))
                {
                    ResetInputDevicesSafe();
                    _recentDeviceResetFrames = 2;
                    MilkiDeliveryAccessPlugin.LogDebug(
                        $"ModInput: Cleared stuck keyboard state on silent overlay close (tabStuck={tabStuck}, shiftStuck={shiftStuck}, escStuck={escStuck}).");
                }
            }

            _verifyModifiersAfterFocusRegain = true;
            _skipFramesAfterFocusRegain = 0;
        }

        /// <summary>
        /// Reads whether the player let go of Tab or Shift on this frame. Call it before the overlay is checked: once the
        /// overlay counts as open, <see cref="Poll"/> is not called any more and the release would go unnoticed.
        /// </summary>
        public void ReadReleasesBeforeOverlay(out bool tabReleased, out bool shiftReleased)
        {
            tabReleased = false;
            shiftReleased = false;

            var kb = Keyboard.current;
            // Resetting the keyboard also looks like a release.
            if (kb == null || !Application.isFocused || _recentDeviceResetFrames > 0 || _tabRecovery.IsInPostOverlayOsSettle)
            {
                return;
            }

            tabReleased = kb.tabKey.wasReleasedThisFrame && !kb.tabKey.isPressed;
            shiftReleased = (kb.leftShiftKey.wasReleasedThisFrame || kb.rightShiftKey.wasReleasedThisFrame)
                && !kb.leftShiftKey.isPressed
                && !kb.rightShiftKey.isPressed;
        }

        private static bool HasFreshNonModifierKeyPressed(Keyboard kb)
        {
            try
            {
                var allKeys = kb.allKeys;
                for (int i = 0; i < allKeys.Count; i++)
                {
                    var keyCtrl = allKeys[i];
                    if (keyCtrl == null || !keyCtrl.wasPressedThisFrame)
                    {
                        continue;
                    }

                    Key code = keyCtrl.keyCode;
                    if (code == Key.LeftShift || code == Key.RightShift
                        || code == Key.LeftCtrl || code == Key.RightCtrl
                        || code == Key.LeftAlt || code == Key.RightAlt
                        || code == Key.Escape)
                    {
                        continue;
                    }

                    return true;
                }
            }
            catch
            {
                // Ignore InputSystem enumeration errors
            }

            return false;
        }

        public static void ResetInputDevicesSafe()
        {
            try
            {
                var kb = Keyboard.current;
                if (kb != null && kb.added)
                {
                    InputSystem.ResetDevice(kb);
                }
            }
            catch
            {
                // Ignore InputSystem reset errors during teardown/probes
            }

            try
            {
                var gp = Gamepad.current;
                if (gp != null && gp.added)
                {
                    InputSystem.ResetDevice(gp);
                }
            }
            catch
            {
                // Ignore InputSystem reset errors during teardown/probes
            }
        }

        public void Poll(
            bool enableShiftTabNavigation = false,
            bool injectLowLevelShiftTab = false,
            bool suppressEscape = false,
            bool externalShiftHeld = false,
            bool injectLowLevelForwardTab = false,
            bool firstLetterNavigation = false)
        {
            if (!Application.isFocused)
            {
                Clear();
                return;
            }

            var kb = Keyboard.current;
            EnsureKeyboardTextSubscription(kb);

            if (_skipFramesAfterFocusRegain > 0)
            {
                _skipFramesAfterFocusRegain--;
                _tabBurst.Discard();
                ClearButtonsOnly();
                ClearPendingText();
                return;
            }

            var gp = Gamepad.current;
            float dt = Mathf.Min(Mathf.Max(0f, Time.unscaledDeltaTime), MaxDeltaStepSeconds);
            bool recentDeviceReset = _recentDeviceResetFrames > 0;
            if (_recentDeviceResetFrames > 0)
            {
                _recentDeviceResetFrames--;
            }

            bool anyStuck = false;
            bool shiftStuck = false;
            bool tabStuck = false;
            bool shift = ReadModifierHeld(kb, Key.LeftShift, Key.RightShift, KeyCode.LeftShift, KeyCode.RightShift, VkShift, dt, ref _shiftUnverifiedHeldSeconds, ref shiftStuck);
            if (shiftStuck) anyStuck = true;
            // If physical Shift is still genuinely held across a Steam Overlay / ResetDevice transition
            // (so Unity lost LeftShift/RightShift state until release), honor physical OS/hook Shift state!
            if (!shift && (externalShiftHeld || (TryIsOsKeyDown(VkShift, out bool osShiftDown) && osShiftDown)))
            {
                shift = true;
            }
            ShiftHeld = shift;
            bool ctrl = ReadModifierHeld(kb, Key.LeftCtrl, Key.RightCtrl, KeyCode.LeftControl, KeyCode.RightControl, VkControl, dt, ref _ctrlUnverifiedHeldSeconds, ref anyStuck);
            bool alt = ReadModifierHeld(kb, Key.LeftAlt, Key.RightAlt, KeyCode.LeftAlt, KeyCode.RightAlt, VkMenu, dt, ref _altUnverifiedHeldSeconds, ref anyStuck);
            CheckStuckSingleKey(kb, Key.Tab, VkTab, dt, ref _tabUnverifiedHeldSeconds, ref tabStuck);
            if (tabStuck) anyStuck = true;
            CheckStuckSingleKey(kb, Key.Escape, VkEscape, dt, ref _escapeUnverifiedHeldSeconds, ref anyStuck);

            if (_verifyModifiersAfterFocusRegain && !anyStuck)
            {
                _verifyModifiersAfterFocusRegain = false;
            }

            // Suppress OS shortcuts (Alt+Tab, Alt+Shift+Tab, Alt+Enter, Alt+F4, Alt+F1..F7)
            // Preserve unverified modifier timers so even a stuck Alt key self-heals cleanly.
            if (alt)
            {
                bool altOsTabKnown = TryIsOsKeyDown(VkTab, out bool altOsTabDown);
                _tabRecovery.SyncPhysicalTabState(altOsTabKnown, altOsTabDown);
                _tabBurst.Discard();
                ClearButtonsOnly();
                ClearPendingText();
                if (anyStuck)
                {
                    ResetInputDevicesSafe();
                    _tabBurst.ForgetModifiers();
                    _recentDeviceResetFrames = 2;
                }
                return;
            }

            // Left & Right Stick navigation with independent X/Y repeat timers (prevents diagonal re-pulse)
            int stickX = 0;
            int stickY = 0;
            bool stickLeftPulse = false, stickRightPulse = false, stickUpPulse = false, stickDownPulse = false;
            bool rLeftPulse = false, rRightPulse = false, rUpPulse = false, rDownPulse = false;
            bool ltHeld = false;
            bool rtHeld = false;
            bool ltRising = false;
            bool rtRising = false;
            bool lsRising = false;
            bool rsRising = false;
            if (gp != null)
            {
                Vector2 ls = gp.leftStick.ReadValue();
                if (ls.x <= -StickDeadzone) stickX = -1;
                else if (ls.x >= StickDeadzone) stickX = 1;
                if (ls.y >= StickDeadzone) stickY = 1;
                else if (ls.y <= -StickDeadzone) stickY = -1;

                StepStickAxis(stickX, ref _lastStickX, ref _stickNavTimerX, dt, out stickLeftPulse, out stickRightPulse);
                StepStickAxis(stickY, ref _lastStickY, ref _stickNavTimerY, dt, out stickDownPulse, out stickUpPulse);

                int rStickX = 0;
                int rStickY = 0;
                Vector2 rs = gp.rightStick.ReadValue();
                if (rs.x <= -StickDeadzone) rStickX = -1;
                else if (rs.x >= StickDeadzone) rStickX = 1;
                if (rs.y >= StickDeadzone) rStickY = 1;
                else if (rs.y <= -StickDeadzone) rStickY = -1;

                StepStickAxis(rStickX, ref _lastRStickX, ref _rStickNavTimerX, dt, out rLeftPulse, out rRightPulse);
                StepStickAxis(rStickY, ref _lastRStickY, ref _rStickNavTimerY, dt, out rDownPulse, out rUpPulse);

                ltHeld = gp.leftTrigger.ReadValue() > 0.5f;
                rtHeld = gp.rightTrigger.ReadValue() > 0.5f;
                ltRising = ltHeld && !_prevLeftTriggerHeld;
                rtRising = rtHeld && !_prevRightTriggerHeld;
                _prevLeftTriggerHeld = ltHeld;
                _prevRightTriggerHeld = rtHeld;

                bool lsActive = ls.magnitude >= StickDeadzone;
                bool rsActive = rs.magnitude >= StickDeadzone;
                lsRising = lsActive && !_prevLeftStickActive;
                rsRising = rsActive && !_prevRightStickActive;
                _prevLeftStickActive = lsActive;
                _prevRightStickActive = rsActive;
            }
            else
            {
                _lastStickX = 0;
                _lastStickY = 0;
                _stickNavTimerX = 0f;
                _stickNavTimerY = 0f;
                _lastRStickX = 0;
                _lastRStickY = 0;
                _rStickNavTimerX = 0f;
                _rStickNavTimerY = 0f;
                _prevLeftTriggerHeld = false;
                _prevRightTriggerHeld = false;
                _prevLeftStickActive = false;
                _prevRightStickActive = false;
            }

            // Global F-keys, Ctrl & Gamepad global shortcuts
            bool f1 = WasPressed(kb, Key.F1, KeyCode.F1);
            bool gpSelect = gp != null && gp.selectButton.wasPressedThisFrame;
            bool gpStart = gp != null && gp.startButton.wasPressedThisFrame;
            bool gpL3 = gp != null && gp.leftStickButton.wasPressedThisFrame;
            bool gpR3 = gp != null && gp.rightStickButton.wasPressedThisFrame;
            bool gpHelp = (!ltHeld && !rtHeld && gpSelect) || (gp != null && gp.leftStickButton.isPressed && gpR3);
            bool gpShiftHelp = ltHeld && !rtHeld && gpSelect;
            bool gpModSettings = rtHeld && !ltHeld && gpSelect;
            bool gpRepeat = gpR3 && (gp == null || !gp.leftStickButton.isPressed);
            bool gpStopSpeech = gpL3;

            ShiftF1 = (f1 && shift && !ctrl) || gpShiftHelp;
            HelpF1 = (f1 && !shift && !ctrl) || gpHelp;
            RepeatF2 = (!ctrl && WasPressed(kb, Key.F2, KeyCode.F2)) || gpRepeat;
            LanguageF4 = !ctrl && WasPressed(kb, Key.F4, KeyCode.F4);
            ReconnectF5 = !ctrl && WasPressed(kb, Key.F5, KeyCode.F5);
            ModSettingsF6 = (!ctrl && WasPressed(kb, Key.F6, KeyCode.F6)) || gpModSettings;
            WorldScannerF7 = !ctrl && WasPressed(kb, Key.F7, KeyCode.F7);
            bool osF8Known = TryIsOsKeyDown(VkF8, out bool osF8Down);
            UnityReceivedF8 = WasPressed(kb, Key.F8, KeyCode.F8);
            F8ReleasedAfterOverlayClose = false;
            if (_ignoreF8Seconds > 0f)
            {
                _ignoreF8Seconds -= dt;
            }
            if (_awaitF8Release && _ignoreF8Seconds <= 0f && !(osF8Known && osF8Down))
            {
                _awaitF8Release = false;
                F8ReleasedAfterOverlayClose = osF8Known;
            }
            CloseOverlayF8 = _f8Latch.Accept(!ctrl && !shift && UnityReceivedF8, osF8Known, osF8Down, ignore: _ignoreF8Seconds > 0f);
            bool f9 = WasPressed(kb, Key.F9, KeyCode.F9);
            ShiftF9 = f9 && shift && !ctrl;
            DebugF9 = f9 && !shift && !ctrl;
            StopSpeechCtrl = WasPressed(kb, Key.LeftCtrl, KeyCode.LeftControl) || WasPressed(kb, Key.RightCtrl, KeyCode.RightControl) || gpStopSpeech;

            bool dpadUp = gp != null && gp.dpad.up.wasPressedThisFrame;
            bool dpadDown = gp != null && gp.dpad.down.wasPressedThisFrame;
            bool dpadLeft = gp != null && gp.dpad.left.wasPressedThisFrame;
            bool dpadRight = gp != null && gp.dpad.right.wasPressedThisFrame;

            bool arrowLeft = WasPressed(kb, Key.LeftArrow, KeyCode.LeftArrow);
            bool arrowRight = WasPressed(kb, Key.RightArrow, KeyCode.RightArrow);
            Up = WasPressed(kb, Key.UpArrow, KeyCode.UpArrow) || dpadUp || stickUpPulse;
            Down = WasPressed(kb, Key.DownArrow, KeyCode.DownArrow) || dpadDown || stickDownPulse;
            Left = arrowLeft || dpadLeft || stickLeftPulse;
            Right = arrowRight || dpadRight || stickRightPulse;

            bool unityTabPressed = WasPressed(kb, Key.Tab, KeyCode.Tab);
            bool unityTabStuckHeld = kb != null && kb.tabKey != null && kb.tabKey.isPressed && !unityTabPressed;
            bool osTabKnown = TryIsOsKeyDown(VkTab, out bool osTabDownNow);
            // Resetting the keyboard after the overlay closed can also look like a release.
            bool unityTabReleased = kb != null && kb.tabKey != null && kb.tabKey.wasReleasedThisFrame
                && !recentDeviceReset
                && !_tabRecovery.IsInPostOverlayOsSettle;
            // Unity can miss the release. Windows then says that Tab is up; Shift still being down shows that Steam is not
            // hiding the keys at that moment.
            TabReleased = (unityTabReleased && !(osTabKnown && osTabDownNow))
                || (tabStuck && TryIsOsKeyDown(VkShift, out bool osShiftStillDown) && osShiftStillDown);
            bool tabRaw = _tabRecovery.EvaluateTabPress(
                unityTabPressed,
                unityTabStuckHeld,
                osTabKnown,
                osTabDownNow,
                allowOsRisingFallback: !ctrl && !alt,
                dtSeconds: dt,
                out bool recoveredTabViaOsEdge,
                unityTabReleased: unityTabReleased);

            bool shiftPressedThisFrame = kb != null
                && ((kb.leftShiftKey != null && kb.leftShiftKey.wasPressedThisFrame)
                    || (kb.rightShiftKey != null && kb.rightShiftKey.wasPressedThisFrame));
            bool shiftReleasedThisFrame = kb != null
                && ((kb.leftShiftKey != null && kb.leftShiftKey.wasReleasedThisFrame)
                    || (kb.rightShiftKey != null && kb.rightShiftKey.wasReleasedThisFrame));
            bool shiftForTab = TabKeyRecoveryTracker.ResolveShiftForTabChord(
                shiftHeld: shift,
                shiftPressedThisFrame: shiftPressedThisFrame,
                shiftReleasedThisFrame: shiftReleasedThisFrame,
                shiftStuckClearedThisFrame: shiftStuck,
                recentDeviceReset: recentDeviceReset);

            if (recoveredTabViaOsEdge)
            {
                MilkiDeliveryAccessPlugin.LogDebug(
                    $"ModInput: Recovered Tab press via OS edge (shift={shiftForTab}, unityTabHeld={kb != null && kb.tabKey != null && kb.tabKey.isPressed}).");
            }

            TabBurstKeys keys = _tabBurst.NextFrame(new TabBurstKeys
            {
                Tab = tabRaw,
                Shift = shiftForTab,
                Ctrl = ctrl,
                Enter = WasPressed(kb, Key.Enter, KeyCode.Return),
                NumpadEnter = WasPressed(kb, Key.NumpadEnter, KeyCode.KeypadEnter),
                Space = WasPressed(kb, Key.Space, KeyCode.Space)
            });

            if (keys.Tab && AcceptUnityTab != null)
            {
                keys.Tab = AcceptUnityTab(out bool withShift);
                keys.Shift |= withShift;
            }

            CtrlTab = keys.Tab && keys.Ctrl;
            ShiftTab = enableShiftTabNavigation && ((keys.Tab && keys.Shift && !keys.Ctrl) || injectLowLevelShiftTab);
            Tab = (keys.Tab && !keys.Shift && !keys.Ctrl) || (!injectLowLevelShiftTab && injectLowLevelForwardTab);

            PageUp = WasPressed(kb, Key.PageUp, KeyCode.PageUp);
            PageDown = WasPressed(kb, Key.PageDown, KeyCode.PageDown);
            Home = WasPressed(kb, Key.Home, KeyCode.Home);
            End = WasPressed(kb, Key.End, KeyCode.End);

            NumpadEnter = keys.NumpadEnter;
            Enter = keys.Enter || NumpadEnter;
            Space = keys.Space;

            GamepadSouth = gp != null && gp.buttonSouth.wasPressedThisFrame;
            GamepadEast = gp != null && gp.buttonEast.wasPressedThisFrame;
            GamepadWest = gp != null && gp.buttonWest.wasPressedThisFrame;
            GamepadNorth = gp != null && gp.buttonNorth.wasPressedThisFrame;
            GamepadStart = gpStart;

            GamepadScannerToggle = GamepadWest && !ltHeld && !rtHeld;
            GamepadBeaconToggle = GamepadWest && ltHeld && !rtHeld;
            GamepadTent = GamepadWest && rtHeld && !ltHeld;
            GamepadHudStatus = GamepadNorth && !ltHeld && !rtHeld;
            GamepadLocationBrief = GamepadNorth && ltHeld && !rtHeld;
            GamepadSignpost = GamepadNorth && rtHeld && !ltHeld;

            Cancel = (!suppressEscape && WasPressed(kb, Key.Escape, KeyCode.Escape)) || GamepadEast;

            bool lb = gp != null && gp.leftShoulder.wasPressedThisFrame;
            bool rb = gp != null && gp.rightShoulder.wasPressedThisFrame;
            GamepadLeftShoulder = lb;
            GamepadRightShoulder = rb;
            bool lBracketPressed = WasPressed(kb, Key.LeftBracket, KeyCode.LeftBracket);
            bool rBracketPressed = WasPressed(kb, Key.RightBracket, KeyCode.RightBracket);
            bool lBracketRaw = !ctrl && lBracketPressed;
            bool rBracketRaw = !ctrl && rBracketPressed;
            // Ctrl+[ and Ctrl+] always switch tabs, so layouts where [ and ] type letters keep both directions.
            bool tabPrevAnyLayout = lb || (ctrl && lBracketPressed);
            bool tabNextAnyLayout = rb || CtrlTab || (ctrl && rBracketPressed);
            TabPrev = (lBracketRaw && !shift) || tabPrevAnyLayout;
            TabNext = (rBracketRaw && !shift) || tabNextAnyLayout;
            // World-stop target cycling: Arrow Left/Right, D-Pad Left/Right, Tab/Shift+Tab, Gamepad LB/RB
            // (deliberately excludes Left Stick X so Gamepad Left Stick can ride the bike manually without cycling targets!)
            WorldTargetPrev = arrowLeft || dpadLeft || ShiftTab || lb;
            WorldTargetNext = arrowRight || dpadRight || Tab || rb;

            // Contextual single-letter & punctuation keys (ignore when Ctrl held so OS/mod shortcuts don't misfire)
            bool commaRaw = false;
            bool periodRaw = false;
            if (!ctrl)
            {
                commaRaw = WasPressed(kb, Key.Comma, KeyCode.Comma);
                periodRaw = WasPressed(kb, Key.Period, KeyCode.Period);
                Comma = commaRaw && !shift;
                Period = periodRaw && !shift;
                KeyB = WasPressed(kb, Key.B, KeyCode.B);
                KeyH = WasPressed(kb, Key.H, KeyCode.H);
                KeyT = WasPressed(kb, Key.T, KeyCode.T);
                KeyG = WasPressed(kb, Key.G, KeyCode.G);
                KeyI = WasPressed(kb, Key.I, KeyCode.I);
                KeyM = WasPressed(kb, Key.M, KeyCode.M);
                KeyQ = WasPressed(kb, Key.Q, KeyCode.Q);
                KeyN = WasPressed(kb, Key.N, KeyCode.N);
                KeyP = WasPressed(kb, Key.P, KeyCode.P);
                KeyC = WasPressed(kb, Key.C, KeyCode.C);
                KeyR = WasPressed(kb, Key.R, KeyCode.R);
                KeyE = WasPressed(kb, Key.E, KeyCode.E);
                KeyX = WasPressed(kb, Key.X, KeyCode.X);
                KeyDelete = WasPressed(kb, Key.Delete, KeyCode.Delete);
                Key1 = WasPressed(kb, Key.Digit1, KeyCode.Alpha1) || WasPressed(kb, Key.Numpad1, KeyCode.Keypad1);
                Key2 = WasPressed(kb, Key.Digit2, KeyCode.Alpha2) || WasPressed(kb, Key.Numpad2, KeyCode.Keypad2);
                Key3 = WasPressed(kb, Key.Digit3, KeyCode.Alpha3) || WasPressed(kb, Key.Numpad3, KeyCode.Keypad3);
                bool numpadPlus = WasPressed(kb, Key.NumpadPlus, KeyCode.KeypadPlus);
                bool numpadMinus = WasPressed(kb, Key.NumpadMinus, KeyCode.KeypadMinus);
                KeyPlus = WasPressed(kb, Key.Equals, KeyCode.Equals) || numpadPlus;
                KeyMinus = WasPressed(kb, Key.Minus, KeyCode.Minus) || numpadMinus;
                CtrlKeyB = CtrlKeyC = CtrlKeyH = CtrlKeyP = CtrlKeyX = false;
                DrainPendingTextIntoTypedChars();

                // Where these keys type a letter (Thai: [ ] - = are บ ล ข ช), the letter belongs to first-letter search.
                if (firstLetterNavigation)
                {
                    if (lBracketRaw && TypesLetter(ScanLeftBracket)) TabPrev = tabPrevAnyLayout;
                    if (rBracketRaw && TypesLetter(ScanRightBracket)) TabNext = tabNextAnyLayout;
                    if (KeyPlus && !numpadPlus && TypesLetter(ScanEquals)) KeyPlus = false;
                    if (KeyMinus && !numpadMinus && TypesLetter(ScanMinus)) KeyMinus = false;
                }
            }
            else
            {
                Comma = Period = false;
                KeyB = KeyH = KeyT = KeyG = KeyI = KeyM = KeyQ = KeyN = KeyP = KeyC = KeyR = KeyE = KeyX = false;
                KeyDelete = Key1 = Key2 = Key3 = false;
                // With Ctrl these work on every keyboard layout, like Ctrl+[ and Ctrl+].
                KeyPlus = WasPressed(kb, Key.Equals, KeyCode.Equals) || WasPressed(kb, Key.NumpadPlus, KeyCode.KeypadPlus);
                KeyMinus = WasPressed(kb, Key.Minus, KeyCode.Minus) || WasPressed(kb, Key.NumpadMinus, KeyCode.KeypadMinus);
                CtrlKeyB = WasPressed(kb, Key.B, KeyCode.B);
                CtrlKeyC = WasPressed(kb, Key.C, KeyCode.C);
                CtrlKeyH = WasPressed(kb, Key.H, KeyCode.H);
                CtrlKeyP = WasPressed(kb, Key.P, KeyCode.P);
                CtrlKeyX = WasPressed(kb, Key.X, KeyCode.X);
                _typedChars.Clear();
                ClearPendingText();
            }

            // Gameplay-only Message Buffer navigation (Keyboard ,/. & [/] + Shift; Gamepad Right Stick + LT)
            BufferPrevMsg = (commaRaw && !shift) || (rUpPulse && !ltHeld);
            BufferNextMsg = (periodRaw && !shift) || (rDownPulse && !ltHeld);
            BufferFirstMsg = (commaRaw && shift) || (rUpPulse && ltHeld);
            BufferLastMsg = (periodRaw && shift) || (rDownPulse && ltHeld);
            BufferPrevCat = (lBracketRaw && !shift) || (rLeftPulse && !ltHeld);
            BufferNextCat = (rBracketRaw && !shift) || (rRightPulse && !ltHeld);
            BufferFirstCat = (lBracketRaw && shift) || (rLeftPulse && ltHeld);
            BufferLastCat = (rBracketRaw && shift) || (rRightPulse && ltHeld);

            // Continuous bike ride axis (A / D or Left Stick X)
            float ride = 0f;
            if (!ctrl)
            {
                if (IsHeld(kb, Key.A, KeyCode.A)) ride -= 1f;
                if (IsHeld(kb, Key.D, KeyCode.D)) ride += 1f;
            }
            if (gp != null)
            {
                float gx = gp.leftStick.ReadValue().x;
                if (Mathf.Abs(gx) > 0.25f) ride = gx;
            }
            BikeRideAxis = Mathf.Clamp(ride, -1f, 1f);

            // Automatic Controller vs. Keyboard adaptive prompt mode detection (updated BEFORE controllers run this frame).
            // Any keyboard key switches immediately back to Keyboard; deliberate (drift-safe) controller input switches to Controller.
            bool anyControllerInput = gp != null && (
                GamepadSouth || GamepadEast || GamepadWest || GamepadNorth
                || dpadUp || dpadDown || dpadLeft || dpadRight
                || lb || rb || gpSelect || gpStart || gpL3 || gpR3
                || ltRising || rtRising
                || lsRising || rsRising
                || stickLeftPulse || stickRightPulse || stickUpPulse || stickDownPulse
                || rLeftPulse || rRightPulse || rUpPulse || rDownPulse);
            bool anyKeyboardInput = HasAnyKeyboardKeyPressed(kb, anyControllerInput)
                || _typedChars.Count > 0
                || injectLowLevelShiftTab
                || injectLowLevelForwardTab
                || recoveredTabViaOsEdge;

            if (anyKeyboardInput)
            {
                _modeTracker.NotifyKeyboardInput();
            }
            else if (anyControllerInput)
            {
                _modeTracker.NotifyControllerInput();
            }

            // Apply at most one queued synthetic debug input (only populated when EnableDebugCommands is active)
            ApplyPendingSynthetic();
            if (_syntheticRideFrames > 0)
            {
                _syntheticRideFrames--;
                BikeRideAxis = _syntheticRideAxis;
            }
            if (!enableShiftTabNavigation)
            {
                if (ShiftTab)
                {
                    ShiftTab = false;
                    WorldTargetPrev = arrowLeft || dpadLeft || lb;
                }
            }

            // Defer resetting stuck keyboard/gamepad state until AFTER polling this frame's keys
            // so a key pressed on the recovery frame (e.g. Tab/Escape right after closing Steam Overlay) is never lost.
            if (anyStuck)
            {
                MilkiDeliveryAccessPlugin.LogDebug($"ModInput: Resetting stuck keyboard state (shiftStuck={shiftStuck}, tabStuck={tabStuck}).");
                ResetInputDevicesSafe();
                _tabBurst.ForgetModifiers();
                _recentDeviceResetFrames = 2;
            }
        }

        private float _syntheticRideAxis;
        private int _syntheticRideFrames;

        public void SetSyntheticRideForDebug(float axis, int frames)
        {
            _syntheticRideAxis = Mathf.Clamp(axis, -1f, 1f);
            _syntheticRideFrames = Mathf.Max(0, frames);
        }

        private static void StepStickAxis(int axis, ref int lastAxis, ref float timer, float dt, out bool negPulse, out bool posPulse)
        {
            negPulse = false;
            posPulse = false;

            if (axis != lastAxis)
            {
                negPulse = axis < 0;
                posPulse = axis > 0;
                timer = axis != 0 ? RepeatInitialDelay : 0f;
                lastAxis = axis;
            }
            else if (axis != 0)
            {
                timer -= dt;
                if (timer <= 0f)
                {
                    negPulse = axis < 0;
                    posPulse = axis > 0;
                    timer = RepeatInterval;
                }
            }
            else
            {
                timer = 0f;
            }
        }

        private bool ReadModifierHeld(
            Keyboard? kb,
            Key leftKey,
            Key rightKey,
            KeyCode legacyLeft,
            KeyCode legacyRight,
            int virtualKey,
            float dt,
            ref float unverifiedHeldSeconds,
            ref bool anyStuck)
        {
            bool pressed;
            bool pressedThisFrame = false;

            if (kb != null)
            {
                var lc = kb[leftKey];
                var rc = kb[rightKey];
                pressed = (lc != null && lc.isPressed) || (rc != null && rc.isPressed);
                pressedThisFrame = (lc != null && lc.wasPressedThisFrame) || (rc != null && rc.wasPressedThisFrame);
            }
            else
            {
                pressed = UnityEngine.Input.GetKey(legacyLeft) || UnityEngine.Input.GetKey(legacyRight);
                pressedThisFrame = UnityEngine.Input.GetKeyDown(legacyLeft) || UnityEngine.Input.GetKeyDown(legacyRight);
            }

            if (!pressed)
            {
                unverifiedHeldSeconds = 0f;
                return false;
            }

            // Allow synthetic QueueStateEvent presses on their press frame (and below timeout) without OS rejection.
            if (pressedThisFrame)
            {
                unverifiedHeldSeconds = 0f;
                return true;
            }

            if (TryIsOsKeyDown(virtualKey, out bool osDown))
            {
                if (osDown)
                {
                    unverifiedHeldSeconds = 0f;
                    return true;
                }

                // Immediately recover modifiers left stuck across Steam Overlay / Alt-Tab focus transitions,
                // or whenever physical Shift is already released at the OS level so plain Tab after Shift+Tab
                // is never misread as Shift+Tab.
                if (_verifyModifiersAfterFocusRegain || virtualKey == VkShift)
                {
                    // Unity gets keys once per frame, so during a long frame Windows is ahead: after a quick Shift+Tab, Shift
                    // can already be up there while Unity is only now getting the Tab. It is stuck if the next frame agrees.
                    if (!_verifyModifiersAfterFocusRegain && unverifiedHeldSeconds <= 0f)
                    {
                        unverifiedHeldSeconds = Mathf.Max(dt, 0.001f);
                        return true;
                    }

                    unverifiedHeldSeconds = 0f;
                    anyStuck = true;
                    return false;
                }

                // Recover modifiers stuck by in-process overlays (e.g. Steam Overlay swallowing WM_KEYUP without losing focus).
                unverifiedHeldSeconds += dt;
                if (unverifiedHeldSeconds >= StuckModifierTimeoutSeconds)
                {
                    unverifiedHeldSeconds = 0f;
                    anyStuck = true;
                    return false;
                }
            }
            else
            {
                unverifiedHeldSeconds = 0f;
            }

            return true;
        }

        internal static bool IsAltHeldSafe()
        {
            var kb = Keyboard.current;
            bool pressed = kb != null
                ? (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed)
                : (UnityEngine.Input.GetKey(KeyCode.LeftAlt) || UnityEngine.Input.GetKey(KeyCode.RightAlt));
            if (!pressed)
            {
                return false;
            }
            return !TryIsOsKeyDown(VkMenu, out bool osDown) || osDown;
        }

        private void CheckStuckSingleKey(
            Keyboard? kb,
            Key key,
            int virtualKey,
            float dt,
            ref float unverifiedHeldSeconds,
            ref bool anyStuck)
        {
            if (kb == null)
            {
                unverifiedHeldSeconds = 0f;
                return;
            }

            var ctrl = kb[key];
            if (ctrl == null || !ctrl.isPressed)
            {
                unverifiedHeldSeconds = 0f;
                return;
            }

            if (ctrl.wasPressedThisFrame)
            {
                unverifiedHeldSeconds = 0f;
                return;
            }

            if (TryIsOsKeyDown(virtualKey, out bool osDown))
            {
                if (osDown)
                {
                    unverifiedHeldSeconds = 0f;
                    return;
                }

                // Immediately clear stuck Tab whenever the OS confirms Tab is physically released
                // so the very next Tab or Shift+Tab press is never eaten by Unity InputSystem.
                if (_verifyModifiersAfterFocusRegain || virtualKey == VkTab)
                {
                    unverifiedHeldSeconds = 0f;
                    anyStuck = true;
                    return;
                }

                unverifiedHeldSeconds += dt;
                if (unverifiedHeldSeconds >= StuckModifierTimeoutSeconds)
                {
                    unverifiedHeldSeconds = 0f;
                    anyStuck = true;
                }
            }
            else
            {
                unverifiedHeldSeconds = 0f;
            }
        }

        private static bool TryIsOsKeyDown(int virtualKey, out bool isDown)
        {
            isDown = false;
            if (!IsWindows)
            {
                return false;
            }

            try
            {
                isDown = (GetAsyncKeyState(virtualKey) & 0x8000) != 0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasAnyKeyboardKeyPressed(Keyboard? kb, bool anyControllerInput)
        {
            if (kb != null)
            {
                var anyKey = kb.anyKey;
                if (anyKey != null)
                {
                    if (anyKey.wasPressedThisFrame)
                    {
                        return true;
                    }

                    // Catch newly pressed keys while another key (e.g. Shift/Ctrl) is already held down.
                    if (anyKey.isPressed)
                    {
                        var allKeys = kb.allKeys;
                        for (int i = 0; i < allKeys.Count; i++)
                        {
                            if (allKeys[i].wasPressedThisFrame)
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            // Fallback for virtual / accessibility keyboard events that arrive via Win32 WM_KEYDOWN without raw scan codes,
            // strictly gated so gamepad/mouse button presses never falsely trigger Keyboard mode.
            if (anyControllerInput || AnyGamepadUpdatedThisFrame())
            {
                return false;
            }

            return UnityEngine.Input.anyKeyDown
                && !UnityEngine.Input.GetMouseButtonDown(0)
                && !UnityEngine.Input.GetMouseButtonDown(1)
                && !UnityEngine.Input.GetMouseButtonDown(2)
                && !UnityEngine.Input.GetMouseButtonDown(3)
                && !UnityEngine.Input.GetMouseButtonDown(4)
                && !UnityEngine.Input.GetMouseButtonDown(5)
                && !UnityEngine.Input.GetMouseButtonDown(6);
        }

        private static bool AnyGamepadUpdatedThisFrame()
        {
            try
            {
                var all = Gamepad.all;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && all[i].wasUpdatedThisFrame)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Ignore InputSystem enumeration errors
            }

            return false;
        }

        private static bool WasPressed(Keyboard? kb, Key newKey, KeyCode legacyKey)
        {
            if (kb != null)
            {
                var ctrl = kb[newKey];
                if (ctrl != null)
                {
                    return ctrl.wasPressedThisFrame;
                }
            }
            return UnityEngine.Input.GetKeyDown(legacyKey);
        }

        private static bool IsHeld(Keyboard? kb, Key newKey, KeyCode legacyKey)
        {
            if (kb != null)
            {
                var ctrl = kb[newKey];
                if (ctrl != null)
                {
                    return ctrl.isPressed;
                }
            }
            return UnityEngine.Input.GetKey(legacyKey);
        }
    }
}
