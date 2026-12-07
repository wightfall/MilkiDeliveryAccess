using UnityEngine;
using UnityEngine.InputSystem;

namespace MilkiDeliveryAccess.Demo.Input
{
    /// <summary>
    /// Unified Keyboard + Gamepad input polling for Milki Delivery Demo (Unity 6 InputSystem + Legacy fallback).
    /// Application.isFocused-safe (Steam Overlay / Alt-Tab safe) and avoids Shift+Tab conflicts with Steam Overlay
    /// unless explicitly enabled in Mod Settings.
    /// </summary>
    internal sealed class ModInput
    {
        private const float StickDeadzone = 0.55f;
        private const float RepeatInitialDelay = 0.35f;
        private const float RepeatInterval = 0.14f;

        private float _stickNavTimer;
        private int _lastStickX;
        private int _lastStickY;

        public bool Up { get; private set; }
        public bool Down { get; private set; }
        public bool Left { get; private set; }
        public bool Right { get; private set; }
        public bool Tab { get; private set; }
        public bool ShiftTab { get; private set; }
        public bool CtrlTab { get; private set; }
        public bool PageUp { get; private set; }
        public bool PageDown { get; private set; }
        public bool Home { get; private set; }
        public bool End { get; private set; }
        public bool Enter { get; private set; }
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

        // Global mod keys
        public bool HelpF1 { get; private set; }
        public bool ShiftF1 { get; private set; }
        public bool RepeatF2 { get; private set; }
        public bool HistoryF3 { get; private set; }
        public bool LanguageF4 { get; private set; }
        public bool ReconnectF5 { get; private set; }
        public bool ModSettingsF6 { get; private set; }
        public bool WorldScannerF7 { get; private set; }
        public bool StopSpeechCtrl { get; private set; }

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

        // Continuous manual riding axis (A/D or Gamepad Left Stick X)
        public float BikeRideAxis { get; private set; }

        public void Clear()
        {
            Up = Down = Left = Right = false;
            Tab = ShiftTab = CtrlTab = false;
            PageUp = PageDown = Home = End = false;
            Enter = Space = Cancel = false;
            TabPrev = TabNext = Comma = Period = false;
            GamepadSouth = GamepadEast = GamepadWest = GamepadNorth = false;
            HelpF1 = ShiftF1 = RepeatF2 = HistoryF3 = LanguageF4 = ReconnectF5 = false;
            ModSettingsF6 = WorldScannerF7 = StopSpeechCtrl = false;
            KeyB = KeyH = KeyT = KeyG = KeyI = KeyM = KeyQ = KeyN = KeyP = KeyC = KeyR = KeyE = KeyX = false;
            KeyDelete = Key1 = Key2 = Key3 = KeyPlus = KeyMinus = false;
            BikeRideAxis = 0f;
            _lastStickX = 0;
            _lastStickY = 0;
            _stickNavTimer = 0f;
        }

        public void Poll(bool enableShiftTabNavigation = false)
        {
            if (!Application.isFocused)
            {
                Clear();
                return;
            }

            var kb = Keyboard.current;
            var gp = Gamepad.current;

            bool shift = IsShiftHeld(kb);
            bool ctrl = IsCtrlHeld(kb);

            // Global F-keys & Ctrl
            bool f1 = WasPressed(kb, Key.F1, KeyCode.F1);
            bool gpHelp = gp != null && (gp.selectButton.wasPressedThisFrame || (gp.leftStickButton.isPressed && gp.rightStickButton.wasPressedThisFrame));
            ShiftF1 = f1 && shift;
            HelpF1 = (f1 && !shift) || gpHelp;
            RepeatF2 = WasPressed(kb, Key.F2, KeyCode.F2);
            HistoryF3 = WasPressed(kb, Key.F3, KeyCode.F3);
            LanguageF4 = WasPressed(kb, Key.F4, KeyCode.F4);
            ReconnectF5 = WasPressed(kb, Key.F5, KeyCode.F5);
            ModSettingsF6 = WasPressed(kb, Key.F6, KeyCode.F6);
            WorldScannerF7 = WasPressed(kb, Key.F7, KeyCode.F7);
            StopSpeechCtrl = WasPressed(kb, Key.LeftCtrl, KeyCode.LeftControl) || WasPressed(kb, Key.RightCtrl, KeyCode.RightControl);

            // Stick navigation with repeat
            int stickX = 0;
            int stickY = 0;
            bool stickLeftPulse = false, stickRightPulse = false, stickUpPulse = false, stickDownPulse = false;
            if (gp != null)
            {
                Vector2 ls = gp.leftStick.ReadValue();
                if (ls.x <= -StickDeadzone) stickX = -1;
                else if (ls.x >= StickDeadzone) stickX = 1;
                if (ls.y >= StickDeadzone) stickY = 1;
                else if (ls.y <= -StickDeadzone) stickY = -1;

                if (stickX != _lastStickX || stickY != _lastStickY)
                {
                    stickLeftPulse = stickX < 0;
                    stickRightPulse = stickX > 0;
                    stickUpPulse = stickY > 0;
                    stickDownPulse = stickY < 0;
                    _stickNavTimer = RepeatInitialDelay;
                }
                else if (stickX != 0 || stickY != 0)
                {
                    _stickNavTimer -= Time.unscaledDeltaTime;
                    if (_stickNavTimer <= 0f)
                    {
                        stickLeftPulse = stickX < 0;
                        stickRightPulse = stickX > 0;
                        stickUpPulse = stickY > 0;
                        stickDownPulse = stickY < 0;
                        _stickNavTimer = RepeatInterval;
                    }
                }
                else
                {
                    _stickNavTimer = 0f;
                }
                _lastStickX = stickX;
                _lastStickY = stickY;
            }
            else
            {
                _lastStickX = 0;
                _lastStickY = 0;
                _stickNavTimer = 0f;
            }

            bool dpadUp = gp != null && gp.dpad.up.wasPressedThisFrame;
            bool dpadDown = gp != null && gp.dpad.down.wasPressedThisFrame;
            bool dpadLeft = gp != null && gp.dpad.left.wasPressedThisFrame;
            bool dpadRight = gp != null && gp.dpad.right.wasPressedThisFrame;

            Up = WasPressed(kb, Key.UpArrow, KeyCode.UpArrow) || dpadUp || stickUpPulse;
            Down = WasPressed(kb, Key.DownArrow, KeyCode.DownArrow) || dpadDown || stickDownPulse;
            Left = WasPressed(kb, Key.LeftArrow, KeyCode.LeftArrow) || dpadLeft || stickLeftPulse;
            Right = WasPressed(kb, Key.RightArrow, KeyCode.RightArrow) || dpadRight || stickRightPulse;

            bool tabRaw = WasPressed(kb, Key.Tab, KeyCode.Tab);
            CtrlTab = tabRaw && ctrl;
            ShiftTab = enableShiftTabNavigation && tabRaw && shift && !ctrl;
            Tab = tabRaw && !shift && !ctrl;

            PageUp = WasPressed(kb, Key.PageUp, KeyCode.PageUp);
            PageDown = WasPressed(kb, Key.PageDown, KeyCode.PageDown);
            Home = WasPressed(kb, Key.Home, KeyCode.Home);
            End = WasPressed(kb, Key.End, KeyCode.End);

            Enter = WasPressed(kb, Key.Enter, KeyCode.Return) || WasPressed(kb, Key.NumpadEnter, KeyCode.KeypadEnter);
            Space = WasPressed(kb, Key.Space, KeyCode.Space);

            GamepadSouth = gp != null && gp.buttonSouth.wasPressedThisFrame;
            GamepadEast = gp != null && gp.buttonEast.wasPressedThisFrame;
            GamepadWest = gp != null && gp.buttonWest.wasPressedThisFrame;
            GamepadNorth = gp != null && gp.buttonNorth.wasPressedThisFrame;

            Cancel = WasPressed(kb, Key.Escape, KeyCode.Escape) || GamepadEast;

            bool lb = gp != null && gp.leftShoulder.wasPressedThisFrame;
            bool rb = gp != null && gp.rightShoulder.wasPressedThisFrame;
            TabPrev = WasPressed(kb, Key.LeftBracket, KeyCode.LeftBracket) || lb;
            TabNext = WasPressed(kb, Key.RightBracket, KeyCode.RightBracket) || rb || CtrlTab;

            // Contextual single-letter & punctuation keys (ignore when Ctrl held so OS/mod shortcuts don't misfire)
            if (!ctrl)
            {
                Comma = WasPressed(kb, Key.Comma, KeyCode.Comma);
                Period = WasPressed(kb, Key.Period, KeyCode.Period);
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
                KeyPlus = WasPressed(kb, Key.Equals, KeyCode.Equals) || WasPressed(kb, Key.NumpadPlus, KeyCode.KeypadPlus);
                KeyMinus = WasPressed(kb, Key.Minus, KeyCode.Minus) || WasPressed(kb, Key.NumpadMinus, KeyCode.KeypadMinus);
            }
            else
            {
                Comma = Period = false;
                KeyB = KeyH = KeyT = KeyG = KeyI = KeyM = KeyQ = KeyN = KeyP = KeyC = KeyR = KeyE = KeyX = false;
                KeyDelete = Key1 = Key2 = Key3 = KeyPlus = KeyMinus = false;
            }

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
        }

        private static bool IsShiftHeld(Keyboard? kb)
        {
            if (kb != null)
            {
                return kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            }
            return UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
        }

        private static bool IsCtrlHeld(Keyboard? kb)
        {
            if (kb != null)
            {
                return kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            }
            return UnityEngine.Input.GetKey(KeyCode.LeftControl) || UnityEngine.Input.GetKey(KeyCode.RightControl);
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
