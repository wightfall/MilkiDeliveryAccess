using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Pure, testable state tracker for connected gamepads and automatic Keyboard vs. Controller
    /// prompt/help switching. Deduplicates paired connect/reconnect and disconnect/remove events
    /// from Unity's <c>InputSystem.onDeviceChange</c> by device ID.
    /// </summary>
    public sealed class InputModeTracker
    {
        private readonly object _gate = new object();
        private readonly Dictionary<int, string> _connectedControllers = new Dictionary<int, string>();
        private InputMode _activeMode = InputMode.Keyboard;

        public event Action<InputMode>? ModeChanged;

        public InputMode ActiveMode
        {
            get
            {
                lock (_gate)
                {
                    return _activeMode;
                }
            }
        }

        public int ConnectedControllerCount
        {
            get
            {
                lock (_gate)
                {
                    return _connectedControllers.Count;
                }
            }
        }

        public bool HasConnectedController => ConnectedControllerCount > 0;

        /// <summary>
        /// Records a controller that was already plugged in at startup without switching away from
        /// Keyboard mode or emitting a hot-plug announcement.
        /// </summary>
        public void SeedConnectedController(int deviceId, string? rawDisplayName, string? rawProduct = null)
        {
            string formatted = FormatControllerName(rawDisplayName, rawProduct);
            lock (_gate)
            {
                _connectedControllers[deviceId] = formatted;
            }
        }

        /// <summary>
        /// Switches active prompt mode back to <see cref="InputMode.Keyboard"/> immediately when any keyboard key is used.
        /// Returns true if the mode changed.
        /// </summary>
        public bool NotifyKeyboardInput()
        {
            return SetMode(InputMode.Keyboard);
        }

        /// <summary>
        /// Switches active prompt mode to <see cref="InputMode.Controller"/> when a deliberate controller input occurs.
        /// Returns true if the mode changed.
        /// </summary>
        public bool NotifyControllerInput()
        {
            return SetMode(InputMode.Controller);
        }

        /// <summary>
        /// Explicitly sets the active input mode and raises <see cref="ModeChanged"/> if it changed.
        /// </summary>
        public bool SetMode(InputMode mode)
        {
            bool changed;
            lock (_gate)
            {
                changed = _activeMode != mode;
                if (changed)
                {
                    _activeMode = mode;
                }
            }

            if (changed)
            {
                ModeChanged?.Invoke(mode);
            }

            return changed;
        }

        /// <summary>
        /// Handles a controller Added or Reconnected event. Returns true only when transitioning from
        /// disconnected to connected (deduplicating back-to-back Added/Reconnected callbacks for the same device ID).
        /// Also switches active prompts to <see cref="InputMode.Controller"/> on hot-plug.
        /// </summary>
        public bool TryHandleControllerConnected(int deviceId, string? rawDisplayName, string? rawProduct, out string formattedName)
        {
            formattedName = FormatControllerName(rawDisplayName, rawProduct);
            bool newlyConnected;
            bool modeChanged = false;

            lock (_gate)
            {
                if (_connectedControllers.ContainsKey(deviceId))
                {
                    // Already tracked — update cached name if a better one arrived, but suppress duplicate announcement.
                    if (!string.IsNullOrEmpty(formattedName) && string.IsNullOrEmpty(_connectedControllers[deviceId]))
                    {
                        _connectedControllers[deviceId] = formattedName;
                    }
                    newlyConnected = false;
                }
                else
                {
                    _connectedControllers[deviceId] = formattedName;
                    newlyConnected = true;
                    if (_activeMode != InputMode.Controller)
                    {
                        _activeMode = InputMode.Controller;
                        modeChanged = true;
                    }
                }
            }

            if (modeChanged)
            {
                ModeChanged?.Invoke(InputMode.Controller);
            }

            return newlyConnected;
        }

        /// <summary>
        /// Handles a controller Disconnected or Removed event. Returns true only when transitioning from
        /// connected to disconnected (deduplicating back-to-back Disconnected/Removed callbacks for the same device ID).
        /// Automatically returns to <see cref="InputMode.Keyboard"/> when the last controller disconnects.
        /// </summary>
        public bool TryHandleControllerDisconnected(int deviceId, string? rawDisplayName, string? rawProduct, out string formattedName)
        {
            string incomingName = FormatControllerName(rawDisplayName, rawProduct);
            formattedName = incomingName;
            bool newlyDisconnected;
            bool modeChanged = false;

            lock (_gate)
            {
                if (_connectedControllers.TryGetValue(deviceId, out string? cached))
                {
                    _connectedControllers.Remove(deviceId);
                    if (string.IsNullOrEmpty(formattedName) && !string.IsNullOrEmpty(cached))
                    {
                        formattedName = cached;
                    }
                    newlyDisconnected = true;

                    if (_connectedControllers.Count == 0 && _activeMode != InputMode.Keyboard)
                    {
                        _activeMode = InputMode.Keyboard;
                        modeChanged = true;
                    }
                }
                else
                {
                    newlyDisconnected = false;
                }
            }

            if (modeChanged)
            {
                ModeChanged?.Invoke(InputMode.Keyboard);
            }

            return newlyDisconnected;
        }

        /// <summary>
        /// Cleans raw Unity InputSystem display/product names into natural screen-reader-friendly controller labels.
        /// Returns <see cref="string.Empty"/> for generic placeholders like "Gamepad" or "Controller" so callers
        /// emit the clean generic announcement instead of "Controller connected: Controller".
        /// </summary>
        public static string FormatControllerName(string? displayName, string? product = null)
        {
            string candidate = TextSanitizer.Sanitize(displayName, collapseNewlines: true);
            if (candidate.Length == 0 || IsGenericPlaceholder(candidate))
            {
                string prod = TextSanitizer.Sanitize(product, collapseNewlines: true);
                if (prod.Length > 0 && !IsGenericPlaceholder(prod))
                {
                    candidate = prod;
                }
            }

            if (candidate.Length == 0 || IsGenericPlaceholder(candidate))
            {
                return string.Empty;
            }

            return candidate switch
            {
                "XInputControllerWindows" or "XInputController" => "Xbox Controller",
                "DualSenseGamepadHID" => "DualSense Controller",
                "DualShock4GamepadHID" => "DualShock 4 Controller",
                "DualShock3GamepadHID" => "DualShock 3 Controller",
                "SwitchProControllerHID" => "Switch Pro Controller",
                _ => candidate
            };
        }

        /// <summary>
        /// Formats the localized plug/unplug speech announcement for a controller device change.
        /// </summary>
        public static string FormatConnectionAnnouncement(LocalizationManager loc, bool connected, string? controllerName)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            string cleanName = FormatControllerName(controllerName);
            string raw = string.IsNullOrEmpty(cleanName)
                ? loc.T(connected ? "mod.controller.connected_generic" : "mod.controller.disconnected_generic")
                : loc.T(connected ? "mod.controller.connected" : "mod.controller.disconnected", cleanName);

            return TextSanitizer.NormalizeForSpeech(raw, loc.CurrentLanguage);
        }

        private static bool IsGenericPlaceholder(string name)
        {
            return string.Equals(name, "Gamepad", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Controller", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Joystick", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "HID", StringComparison.OrdinalIgnoreCase);
        }
    }
}
