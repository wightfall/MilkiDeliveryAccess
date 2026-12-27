using System;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Pure, deterministic state machine that prevents stuck or dropped <c>Tab</c> and <c>Shift+Tab</c>
    /// presses across Steam Overlay auto-dismiss transitions and Unity <c>InputSystem.ResetDevice</c> calls,
    /// without ever producing phantom double-fires.
    ///
    /// Guarantees:
    /// - Never double-fires when <c>GameOverlayRenderer64.dll</c> briefly returns <c>0</c> from
    ///   <c>GetAsyncKeyState(VK_TAB)</c> right after <c>Overlay disable requested</c> and then snaps
    ///   back to <c>1</c> while the player is still holding the same physical <c>Shift+Tab</c> press.
    /// - Never double-fires when <c>GetAsyncKeyState(VK_TAB)</c> observes a normal keypress one frame
    ///   before Unity's <c>InputSystem</c> dispatches <c>Keyboard.tabKey.wasPressedThisFrame</c>.
    /// - Never double-fires when Unity's keyboard was reset while <c>Tab</c> is still held, so that the next Windows
    ///   key repeat reaches Unity as a new press.
    /// - Immediately honors every genuine Unity <c>Tab</c> press (even during the post-overlay settle window)
    ///   and recovers via OS edge if Unity's <c>tabKey</c> is stuck held or drops a press for 2+ frames.
    /// - Accurately distinguishes rapid tap-and-release <c>Shift+Tab</c> chords (without holding Shift)
    ///   from plain <c>Tab</c> pressed right after releasing <c>Shift+Tab</c>.
    /// </summary>
    public sealed class TabKeyRecoveryTracker
    {
        public const float DefaultPostOverlayOsSettleSeconds = 0.085f;
        public const int DefaultOsConfirmFrames = 2;

        // A new press reaches Unity within a frame or two of the OS key state. A key repeat comes at least 250 ms after
        // the press, so the OS state has then been "down" for longer than both of these.
        private const int RepeatMinDownFrames = 3;
        private const float RepeatMinDownSeconds = 0.06f;

        // How long Windows may say "up" for a key that Unity already reported as pressed, after the overlay closed.
        private const float OsRiseWaitSeconds = 0.1f;

        private readonly int _osConfirmFrames;
        private bool _osTabPrevDown;
        private bool _tabFiredForCurrentPhysicalHold;
        private bool _firedViaOsEdgeForCurrentHold;
        private int _osTabConsecutiveDownFrames;
        private float _postOverlayOsSettleRemaining;
        private int _osDownFrames;
        private float _osDownSeconds;
        private float _awaitingOsRise;

        public TabKeyRecoveryTracker(int osConfirmFrames = DefaultOsConfirmFrames)
        {
            _osConfirmFrames = osConfirmFrames > 0 ? osConfirmFrames : DefaultOsConfirmFrames;
        }

        public bool OsTabPreviouslyDown => _osTabPrevDown;
        public bool IsCurrentPhysicalHoldConsumed => _tabFiredForCurrentPhysicalHold;
        public bool IsInPostOverlayOsSettle => _postOverlayOsSettleRemaining > 0f;

        public void Reset()
        {
            _osTabPrevDown = false;
            _tabFiredForCurrentPhysicalHold = false;
            _firedViaOsEdgeForCurrentHold = false;
            _osTabConsecutiveDownFrames = 0;
            _postOverlayOsSettleRemaining = 0f;
            _osDownFrames = 0;
            _osDownSeconds = 0f;
            _awaitingOsRise = 0f;
        }

        /// <summary>
        /// Called when Steam Overlay silently auto-dismisses after <c>Shift+Tab</c>.
        /// Because <c>GameOverlayRenderer64.dll</c> may continue returning <c>0</c> from
        /// <c>GetAsyncKeyState(VK_TAB)</c> for ~15–45 ms while tearing down the overlay, we hold
        /// OS-edge re-arming for <paramref name="settleSeconds"/> so the un-zeroing snap back to <c>1</c>
        /// on an already-held press can never trigger a phantom second <c>Shift+Tab</c>.
        /// Genuine Unity <c>wasPressedThisFrame</c> presses still fire with 0 ms delay during settle.
        /// </summary>
        /// <param name="tabReleased">True when Tab was let go while the overlay was open. A press after that is a new one,
        /// not the key repeat of the hold from before.</param>
        public void NotifyOverlaySilentClosed(float settleSeconds = DefaultPostOverlayOsSettleSeconds, bool tabReleased = false)
        {
            if (tabReleased)
            {
                _osDownFrames = 0;
                _osDownSeconds = 0f;
            }

            _tabFiredForCurrentPhysicalHold = true;
            _firedViaOsEdgeForCurrentHold = false;
            _osTabConsecutiveDownFrames = 0;
            if (settleSeconds > _postOverlayOsSettleRemaining)
            {
                _postOverlayOsSettleRemaining = settleSeconds;
            }
        }

        /// <summary>
        /// Synchronizes tracked physical <c>Tab</c> state upon full focus regain or <c>Alt+Tab</c>:
        /// - If physical <c>Tab</c> is UP, immediately re-arms so the next <c>Tab</c> or <c>Shift+Tab</c> fires.
        /// - If physical <c>Tab</c> is STILL DOWN, marks the current hold consumed so releasing <c>Alt</c> or
        ///   closing Steam Overlay manually never leaks or double-fires a stray <c>Tab</c>.
        /// </summary>
        public void SyncPhysicalTabState(bool osTabStateKnown, bool osTabDown)
        {
            _firedViaOsEdgeForCurrentHold = false;
            _osTabConsecutiveDownFrames = 0;
            _postOverlayOsSettleRemaining = 0f;

            if (!osTabStateKnown)
            {
                return;
            }

            if (!osTabDown)
            {
                _osTabPrevDown = false;
                _tabFiredForCurrentPhysicalHold = false;
            }
            else
            {
                _osTabPrevDown = true;
                _tabFiredForCurrentPhysicalHold = true;
            }
        }

        /// <summary>
        /// Evaluates whether a <c>Tab</c> press should fire on the current frame by combining Unity's
        /// press edge with physical OS <c>Tab</c> state (<c>GetAsyncKeyState(VK_TAB)</c>).
        /// </summary>
        /// <param name="unityTabReleased">True when Unity also saw Tab released on this frame. Leave out releases that
        /// come from resetting the keyboard.</param>
        public bool EvaluateTabPress(
            bool unityTabPressed,
            bool unityTabStuckHeld,
            bool osTabStateKnown,
            bool osTabDown,
            bool allowOsRisingFallback,
            float dtSeconds,
            out bool recoveredViaOsEdge,
            bool unityTabReleased = false)
        {
            recoveredViaOsEdge = false;

            if (_postOverlayOsSettleRemaining > 0f && dtSeconds > 0f)
            {
                _postOverlayOsSettleRemaining = Math.Max(0f, _postOverlayOsSettleRemaining - dtSeconds);
            }

            if (!osTabStateKnown)
            {
                return unityTabPressed;
            }

            if (_awaitingOsRise > 0f)
            {
                _awaitingOsRise -= Math.Max(0f, dtSeconds);
                if (unityTabReleased)
                {
                    _awaitingOsRise = 0f;
                }
                else if (osTabDown && !unityTabPressed)
                {
                    // Windows only now reports the press that already counted.
                    _awaitingOsRise = 0f;
                    _tabFiredForCurrentPhysicalHold = true;
                }
            }

            if (unityTabReleased)
            {
                // The OS state can still say "down" when Tab was let go and pressed again within one long frame, for
                // example while the game froze for a moment. Unity may report that new press now or on the next frame.
                _osDownFrames = 0;
                _osDownSeconds = 0f;
                if (unityTabPressed)
                {
                    _firedViaOsEdgeForCurrentHold = false;
                }
            }

            bool isKeyRepeat = _tabFiredForCurrentPhysicalHold
                && osTabDown
                && _osDownFrames >= RepeatMinDownFrames
                && _osDownSeconds >= RepeatMinDownSeconds;
            _osDownFrames = osTabDown ? _osDownFrames + 1 : 0;
            _osDownSeconds = osTabDown ? _osDownSeconds + Math.Max(0f, dtSeconds) : 0f;

            if (unityTabPressed && isKeyRepeat)
            {
                _osTabPrevDown = true;
                return false;
            }

            if (unityTabPressed)
            {
                // If OS fallback already fired for this exact physical hold 1 frame earlier,
                // absorb Unity's late press event instead of double-firing.
                if (_firedViaOsEdgeForCurrentHold && osTabDown)
                {
                    _firedViaOsEdgeForCurrentHold = false;
                    _osTabPrevDown = true;
                    _tabFiredForCurrentPhysicalHold = true;
                    return false;
                }

                _osTabPrevDown = osTabDown;
                _tabFiredForCurrentPhysicalHold = osTabDown;
                _firedViaOsEdgeForCurrentHold = false;
                _osTabConsecutiveDownFrames = osTabDown ? _osConfirmFrames : 0;
                _awaitingOsRise = osTabDown || unityTabReleased ? 0f : OsRiseWaitSeconds;
                return true;
            }

            // During post-overlay teardown settle, ignore GetAsyncKeyState(VK_TAB) transitions so
            // GameOverlayRenderer64's temporary 0 -> 1 un-zeroing never triggers a phantom press.
            if (_postOverlayOsSettleRemaining > 0f)
            {
                _osTabPrevDown = osTabDown;
                _osTabConsecutiveDownFrames = 0;
                return false;
            }

            if (!osTabDown)
            {
                _osTabPrevDown = false;
                _tabFiredForCurrentPhysicalHold = false;
                _firedViaOsEdgeForCurrentHold = false;
                _osTabConsecutiveDownFrames = 0;
                return false;
            }

            // Physical Tab is down and settle window has elapsed.
            if (_tabFiredForCurrentPhysicalHold)
            {
                _osTabPrevDown = true;
                return false;
            }

            if (!allowOsRisingFallback)
            {
                _osTabPrevDown = true;
                _osTabConsecutiveDownFrames = 0;
                return false;
            }

            _osTabConsecutiveDownFrames++;
            bool confirmed = unityTabStuckHeld || _osTabConsecutiveDownFrames >= _osConfirmFrames;
            if (confirmed)
            {
                _osTabPrevDown = true;
                _tabFiredForCurrentPhysicalHold = true;
                _firedViaOsEdgeForCurrentHold = true;
                recoveredViaOsEdge = true;
                return true;
            }

            // Wait one frame before firing OS fallback when Unity's tabKey is NOT stuck, so a normal
            // keypress where GetAsyncKeyState beat Unity's InputSystem by 1 frame lets Unity fire cleanly.
            _osTabPrevDown = true;
            return false;
        }

        /// <summary>
        /// Resolves whether <c>Shift</c> belongs to a <c>Tab</c> press on this frame, supporting rapid
        /// tap-and-release <c>Shift+Tab</c> chords (without holding Shift) where Shift was pressed or
        /// released within the same frame as <c>Tab</c>, while ignoring synthetic <c>ResetDevice</c> releases
        /// so plain <c>Tab</c> after <c>Shift+Tab</c> is never misclassified as <c>Shift+Tab</c>.
        /// </summary>
        public static bool ResolveShiftForTabChord(
            bool shiftHeld,
            bool shiftPressedThisFrame,
            bool shiftReleasedThisFrame,
            bool shiftStuckClearedThisFrame,
            bool recentDeviceReset)
        {
            if (shiftHeld)
            {
                return true;
            }

            if (shiftPressedThisFrame)
            {
                return true;
            }

            if (shiftReleasedThisFrame && !shiftStuckClearedThisFrame && !recentDeviceReset)
            {
                return true;
            }

            return false;
        }
    }
}
