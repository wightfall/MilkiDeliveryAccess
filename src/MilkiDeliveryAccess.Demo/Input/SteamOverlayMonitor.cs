using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MilkiDeliveryAccess.Core.Input;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Input
{
    /// <summary>
    /// Detects Steam's injected <c>GameOverlayRenderer64.dll</c> in real time, monitors Steam Overlay
    /// open/close transitions via <c>&lt;SteamDir&gt;\logs\gameoverlay_ui.txt</c>, intercepts <c>Shift+Tab</c>
    /// on a dedicated background Win32 <c>WH_KEYBOARD_LL</c> thread when <c>EnableShiftTabNavigation</c>
    /// is enabled (auto-dismissing Steam Overlay immediately if Windows Raw Input <c>WM_INPUT</c> still opens it),
    /// and catches <c>F8</c> even while Steam Overlay is swallowing Unity input so the mod can close
    /// Steam Overlay cleanly via synthetic <c>SendInput</c> (<c>Shift+Tab</c> with <c>Escape</c> fallback).
    /// </summary>
    internal sealed class SteamOverlayMonitor : IDisposable
    {
        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const uint WmQuit = 0x0012;

        private const int VkTab = 0x09;
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const int VkEscape = 0x1B;
        private const int VkInsert = 0x2D;
        private const int VkLWin = 0x5B;
        private const int VkRWin = 0x5C;
        private const int VkF8 = 0x77;
        private const int VkLShift = 0xA0;
        private const int VkRShift = 0xA1;
        private const int VkLControl = 0xA2;
        private const int VkRControl = 0xA3;
        private const int VkLMenu = 0xA4;
        private const int VkRMenu = 0xA5;

        private const uint LlkhfAltDown = 0x20;
        private const uint InputKeyboard = 1;
        private const uint KeyEventFKeyUp = 0x0002;
        private const uint MapVkToVsc = 0;

        // Unique marker on our synthetic SendInput events so our WH_KEYBOARD_LL hook passes them through untouched.
        private static readonly IntPtr ModSyntheticExtraInfo = new IntPtr(0x4D444131);

        private const float ModuleCheckIntervalSeconds = 1.0f;
        private const float LogPollIntervalSeconds = 0.02f;
        private const double FastLogPollWindowSeconds = 0.5;
        private const int InitialLogTailBytes = 65536;
        private const float RendererLogSearchSeconds = 3f;
        private const int RendererLogSearches = 10;
        private const float SwallowedF8DetectSeconds = 0.16f;
        private const double ManualCloseCooldownSeconds = 0.35;
        private const double AutoDismissCooldownSeconds = 0.02;
        private const double AutoDismissRetryIntervalSeconds = 0.065;
        private const double AutoDismissWindowSeconds = 1.5;
        private const double AutoDismissShiftHeldWindowSeconds = 0.85;
        private const double AutoDismissFallbackAnnounceSeconds = 1.5;
        private const double SyntheticEscapeCancelGuardSeconds = 0.22;
        private const double PostSyntheticKeyUpSpeechSettleSeconds = 0.005;
        private const int MaxPendingLowLevelTabs = 4;

        private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct Win32Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
            public uint lPrivate;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string? lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetModuleFileNameW(IntPtr hModule, StringBuilder lpFilename, uint nSize);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetMessageW(out Win32Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

        private readonly int _currentProcessId;
        private readonly DateTime _gameStartedUtc = DateTime.MinValue.AddDays(1);
        private float _overlayProcessTimer;
        private readonly OverlayProcessWatch _overlayProcess = new OverlayProcessWatch();
        private int _overlayProcessChecking;
        private int _overlayProcessResult; // Written by the checking thread: 0 = nothing new, 1 = running, 2 = not running.
        private readonly SteamOverlayTracker _tracker;
        private readonly Action<string>? _log;
        private readonly Action<string>? _logDebug;
        private readonly LowLevelKeyboardProc _hookProc;
        private readonly byte[] _readBuffer = new byte[8192];
        private readonly StringBuilder _partialLine = new StringBuilder(256);
        private readonly ManualResetEventSlim _hookReadyEvent = new ManualResetEventSlim(false);
        private readonly object _closeLock = new object();

        private Thread? _hookThread;
        private volatile uint _hookThreadId;
        private volatile bool _hookInstalled;
        private volatile bool _disposed;
        private volatile bool _enableShiftTabNavigation;
        private volatile bool _isOverlayOpen;
        private volatile bool _isSteamOverlayLoaded;

        private long _gameWindowHwndRaw;
        private string? _overlayLogPath;
        private bool _readWholeLog;
        private float _rendererLogSearchTimer;
        private int _rendererLogSearchesLeft = RendererLogSearches;
        private bool _logInitialized;
        private long _lastLogOffset;
        private float _moduleCheckTimer;
        private float _logPollTimer;
        private const float OverlayProcessCheckSeconds = 3f;

        // Hook-thread-tracked physical modifier & key state (updated globally on all real WH_KEYBOARD_LL events,
        // completely immune to GameOverlayRenderer64.dll's hooked GetAsyncKeyState).
        private volatile bool _lShiftDown;
        private volatile bool _rShiftDown;
        private volatile bool _lCtrlDown;
        private volatile bool _rCtrlDown;
        private volatile bool _lAltDown;
        private volatile bool _rAltDown;
        private volatile bool _lWinDown;
        private volatile bool _rWinDown;
        private volatile bool _insertDown;
        private volatile bool _tabPhysicalDown;
        private volatile bool _f8PhysicalDown;
        private volatile bool _swallowNextTabUp;
        private volatile bool _swallowNextF8Up;

        // Cross-thread lock-free queues/counters/flags (true = Shift+Tab backward, false = plain Tab forward)
        private readonly ConcurrentQueue<bool> _pendingLowLevelTabs = new ConcurrentQueue<bool>();
        private int _closeOverlayRequestedFlag;
        private int _hookObservedF8UnconsumedFlag;
        private int _hookTotalKeyDownCount;
        private int _hookShiftDownCount;
        private int _hookTabDownCount;
        private long _lastConsumedShiftTabTimestamp;
        private long _lastShiftOrTabTimestamp;
        private long _lastUnityShiftHeldTimestamp;
        // Shift as Unity last saw it before the overlay opened. The hook never sees that key go down, only its release.
        private volatile bool _unityShiftHeld;
        private long _lastUnityShiftTabTimestamp;
        private long _lastTabUpTimestamp;
        private bool _unityShiftWasHeld;

        // While the overlay opens, neither Unity nor the hook sees the keys for a moment, longer when the game freezes then.
        // After each Shift+Tab a thread therefore watches the real key state for a short time and notes Tab presses here.
        private readonly MissedTabTracker _missedTabs = new MissedTabTracker();
        private readonly ManualResetEventSlim _keyWatchWanted = new ManualResetEventSlim(false);
        private Thread? _keyWatchThread;
        private long _keyWatchUntilTimestamp;

        // Only one worker may close the overlay at a time: a second Shift+Tab from another one would open it again.
        private bool _closeWorkerRunning;
        private volatile int _overlayLogPollCount;
        private float _autoDismissFrameTime;

        // Frame time since backward navigation ran, with long frames cut short. The clock is no help here: opening the
        // overlay can freeze the game for a second.
        private float _frameTimeSinceShiftTabDelivered = float.MaxValue;
        private long _suppressCancelUntilTimestamp;
        private string? _pendingHookTraceMessage;

        // Auto-dismiss state when Windows Raw Input (WM_INPUT) still opens Steam Overlay during Shift+Tab navigation
        private volatile bool _autoDismissInProgress;
        private long _autoDismissStartedTimestamp;
        private volatile bool _sendingAutoDismissClose;
        private long _lastAutoDismissKeyUpTimestamp;
        private int _autoDismissObservedCount;
        private int _consecutiveNoOverlayShiftTabCount;
        private bool _shiftReleasedSinceLastAutoDismiss = true;
        private int _hookExceptionLoggedFlag;

        // Fallback detection if Steam Overlay swallows F8 before log tracking attaches
        private float _awaitingUnityF8Timer;
        private long _lastCloseSendTimestamp;

        // Debug simulation transition queue
        private SteamOverlayTransition _pendingDebugTransition = SteamOverlayTransition.None;

        public bool IsSteamOverlayLoaded => _isSteamOverlayLoaded;
        public bool IsOverlayOpen => _isOverlayOpen;
        public bool IsLowLevelHookInstalled => _hookInstalled;
        public bool MatchedCurrentPid => _tracker.MatchedCurrentPid;
        public bool IsShiftPhysicallyHeld => _lShiftDown || _rShiftDown;

        /// <summary>True when Tab was let go before the overlay closed. Set on the frame on which it closed.</summary>
        public bool TabReleasedWhileOpen { get; private set; }

        public bool IsAutoDismissActive => _autoDismissInProgress || _sendingAutoDismissClose;
        public bool ShouldPreHoldShiftTabSpeech =>
            _isSteamOverlayLoaded
            && _enableShiftTabNavigation
            && _shiftReleasedSinceLastAutoDismiss
            && (_autoDismissObservedCount > 0 || _consecutiveNoOverlayShiftTabCount < 2);
        public bool ShouldHoldSpeechAfterAutoDismiss
        {
            get
            {
                long keyUpTs = Interlocked.Read(ref _lastAutoDismissKeyUpTimestamp);
                double secSinceKeyUp = keyUpTs > 0
                    ? (double)(Stopwatch.GetTimestamp() - keyUpTs) / Stopwatch.Frequency
                    : -1.0;
                return SteamOverlayTracker.ShouldHoldSpeechForAutoDismiss(
                    _autoDismissInProgress,
                    _sendingAutoDismissClose,
                    secSinceKeyUp,
                    PostSyntheticKeyUpSpeechSettleSeconds);
            }
        }
        public bool ShouldSuppressCancel
        {
            get
            {
                long until = Interlocked.Read(ref _suppressCancelUntilTimestamp);
                return until > 0 && Stopwatch.GetTimestamp() < until;
            }
        }

        public SteamOverlayMonitor(Action<string>? log = null, Action<string>? logDebug = null)
        {
            _log = log;
            _logDebug = logDebug ?? log;
            using (Process game = Process.GetCurrentProcess())
            {
                _currentProcessId = game.Id;
                try
                {
                    _gameStartedUtc = game.StartTime.ToUniversalTime();
                }
                catch (Exception)
                {
                    // Then the newest matching log is used, whatever its age.
                }
            }
            _tracker = new SteamOverlayTracker(_currentProcessId);
            _hookProc = HookCallback;

            if (IsWindows)
            {
                RefreshGameWindowHandle();
                TryDetectSteamOverlay();
            }
        }

        public void Update(
            bool enableShiftTabNavigation,
            out bool openedThisFrame,
            out bool closedThisFrame,
            out bool silentRecoveredThisFrame,
            out bool autoDismissStartedThisFrame,
            out bool closeRequested,
            out bool lowLevelShiftTab,
            out bool lowLevelForwardTab)
        {
            openedThisFrame = false;
            closedThisFrame = false;
            silentRecoveredThisFrame = false;
            autoDismissStartedThisFrame = false;
            closeRequested = false;
            lowLevelShiftTab = false;
            lowLevelForwardTab = false;

            if (_disposed)
            {
                return;
            }

            _enableShiftTabNavigation = enableShiftTabNavigation;

            // Flush any lock-free diagnostic trace queued from HookCallback safely on Unity's main thread
            string? traceMsg = Interlocked.Exchange(ref _pendingHookTraceMessage, null);
            if (!string.IsNullOrEmpty(traceMsg))
            {
                _logDebug?.Invoke(traceMsg!);
            }

            float dt = Mathf.Min(Mathf.Max(0f, Time.unscaledDeltaTime), 0.25f);
            bool rawOpened = false;
            bool rawClosed = false;
            if (_frameTimeSinceShiftTabDelivered < 10f)
            {
                _frameTimeSinceShiftTabDelivered += Mathf.Min(dt, 0.033f);
            }

            // Apply any queued debug simulation transition first
            if (_pendingDebugTransition != SteamOverlayTransition.None)
            {
                var tr = _pendingDebugTransition;
                _pendingDebugTransition = SteamOverlayTransition.None;
                _isOverlayOpen = _tracker.IsOverlayOpen;
                if (tr == SteamOverlayTransition.Opened) rawOpened = true;
                else if (tr == SteamOverlayTransition.Closed) rawClosed = true;
            }

            if (IsWindows)
            {
                if (Application.isFocused)
                {
                    RefreshGameWindowHandle();
                }

                if (!_isSteamOverlayLoaded)
                {
                    _moduleCheckTimer += dt;
                    if (_moduleCheckTimer >= ModuleCheckIntervalSeconds)
                    {
                        _moduleCheckTimer = 0f;
                        TryDetectSteamOverlay();
                    }
                }
                else
                {
                    LookForRendererLogAgain(dt);

                    bool fastPoll = _autoDismissInProgress || _sendingAutoDismissClose;
                    if (!fastPoll && enableShiftTabNavigation)
                    {
                        long recentShiftTabTs = Math.Max(
                            Interlocked.Read(ref _lastConsumedShiftTabTimestamp),
                            Interlocked.Read(ref _lastShiftOrTabTimestamp));
                        if (recentShiftTabTs > 0)
                        {
                            double sec = (double)(Stopwatch.GetTimestamp() - recentShiftTabTs) / Stopwatch.Frequency;
                            if (sec >= 0.0 && sec <= FastLogPollWindowSeconds)
                            {
                                fastPoll = true;
                            }
                        }
                    }

                    _logPollTimer += dt;
                    if (fastPoll || _logPollTimer >= LogPollIntervalSeconds)
                    {
                        _logPollTimer = 0f;
                        PollSteamOverlayLog(ref rawOpened, ref rawClosed);
                        _overlayLogPollCount++;
                    }

                    if (!_isOverlayOpen)
                    {
                        _overlayProcessTimer = 0f;
                        _overlayProcess.Reset();
                        Volatile.Write(ref _overlayProcessResult, 0);
                    }
                    else if (_readWholeLog && !rawOpened && IsOverlayProcessGone(dt))
                    {
                        _log?.Invoke("SteamOverlayMonitor: Steam's overlay process ended while the overlay was open; treating it as closed.");
                        _tracker.Reset(preserveMatchedPid: true);
                        _isOverlayOpen = false;
                        rawClosed = true;
                    }
                }
            }

            // Reconcile raw Steam Overlay transitions against Shift+Tab RawInput auto-dismiss
            if (rawOpened)
            {
                long nowTs = Stopwatch.GetTimestamp();
                long consumedTs = Interlocked.Read(ref _lastConsumedShiftTabTimestamp);
                long shiftTabKeyTs = Interlocked.Read(ref _lastShiftOrTabTimestamp);
                long unityShiftTs = Interlocked.Read(ref _lastUnityShiftHeldTimestamp);
                long bestTs = Math.Max(consumedTs, shiftTabKeyTs);
                double secSinceShiftTab = bestTs > 0
                    ? (double)(nowTs - bestTs) / Stopwatch.Frequency
                    : -1.0;
                double secSinceShiftHeld = unityShiftTs > 0
                    ? (double)(nowTs - unityShiftTs) / Stopwatch.Frequency
                    : -1.0;

                bool triggeredByShiftTab =
                    SteamOverlayTracker.ShouldAutoDismissOverlay(enableShiftTabNavigation, secSinceShiftTab, AutoDismissWindowSeconds)
                    || SteamOverlayTracker.ShouldAutoDismissOverlay(enableShiftTabNavigation, secSinceShiftHeld, AutoDismissShiftHeldWindowSeconds);

                if (triggeredByShiftTab)
                {
                    _autoDismissInProgress = true;
                    _autoDismissStartedTimestamp = nowTs;
                    _autoDismissFrameTime = 0f;
                    _autoDismissObservedCount++;
                    _consecutiveNoOverlayShiftTabCount = 0;
                    _shiftReleasedSinceLastAutoDismiss = false;
                    autoDismissStartedThisFrame = true;

                    // If backward navigation was not already delivered for this Shift+Tab press (e.g. RawInput beat Unity),
                    // enqueue 1 pulse so backward navigation still runs right after Steam Overlay finishes closing.
                    List<bool> missed = _missedTabs.TakeMissed(NowSeconds);
                    if (_frameTimeSinceShiftTabDelivered > 0.25f && _pendingLowLevelTabs.IsEmpty && !missed.Contains(true))
                    {
                        EnqueueLowLevelTab(isShiftTab: true);
                    }
                    foreach (bool withShift in missed)
                    {
                        EnqueueLowLevelTab(withShift);
                    }

                    double refMs = secSinceShiftTab >= 0 ? secSinceShiftTab * 1000.0 : secSinceShiftHeld * 1000.0;
                    _logDebug?.Invoke(
                        $"SteamOverlayMonitor: Auto-dismissing Steam Overlay ({refMs:0} ms after Shift+Tab; hookKeys={Volatile.Read(ref _hookTotalKeyDownCount)}, hookShift={Volatile.Read(ref _hookShiftDownCount)}, hookTab={Volatile.Read(ref _hookTabDownCount)}).");

                    // Fire an immediate atomic Escape down+up pulse (0 ms ThreadPool/Sleep latency).
                    // If an inner Steam panel stays open beyond AutoDismissRetryIntervalSeconds, Update() retries via worker.
                    if (!SendInstantEscapePulse() && _isSteamOverlayLoaded)
                    {
                        TriggerCloseOverlayAsync(preferEscapeFirst: true);
                    }
                }
                else
                {
                    _autoDismissInProgress = false;
                    openedThisFrame = true;
                }
            }
            else if (rawClosed)
            {
                long lastShiftTab = Math.Max(
                    Interlocked.Read(ref _lastUnityShiftTabTimestamp),
                    Interlocked.Read(ref _lastConsumedShiftTabTimestamp));
                TabReleasedWhileOpen = !_tabPhysicalDown && Interlocked.Read(ref _lastTabUpTimestamp) > lastShiftTab;

                // Clear hook-tracked modifier/swallow flags when overlay closes so a Shift or Tab key-up
                // that happens after Steam Overlay closes can never leave HookCallback state stale.
                ResetHookTrackedState();

                if (_autoDismissInProgress)
                {
                    _autoDismissInProgress = false;
                    silentRecoveredThisFrame = true;
                    _logDebug?.Invoke("SteamOverlayMonitor: Auto-dismissed Steam Overlay cleanly after Shift+Tab navigation.");
                }
                else
                {
                    closedThisFrame = true;
                }
            }
            else if (_autoDismissInProgress && _isOverlayOpen)
            {
                double elapsed = (double)(Stopwatch.GetTimestamp() - _autoDismissStartedTimestamp) / Stopwatch.Frequency;

                // Long frames count only in part: Steam closes the overlay while the game draws frames.
                _autoDismissFrameTime += Mathf.Min(dt, 0.05f);
                if (_autoDismissFrameTime >= AutoDismissFallbackAnnounceSeconds)
                {
                    _autoDismissInProgress = false;
                    openedThisFrame = true;
                    _log?.Invoke("SteamOverlayMonitor: Auto-dismiss timed out; announcing Steam Overlay open so player can close it.");
                }
                else if (_isSteamOverlayLoaded && !_sendingAutoDismissClose && elapsed >= AutoDismissRetryIntervalSeconds)
                {
                    // Fallback if the instant Escape pulse only closed an inner Steam panel or overlay re-opened:
                    // run spaced Escape + Shift+Tab worker retry.
                    TriggerCloseOverlayAsync(preferEscapeFirst: true);
                }
            }

            if (_autoDismissInProgress || silentRecoveredThisFrame)
            {
                foreach (bool withShift in _missedTabs.TakeMissed(NowSeconds))
                {
                    EnqueueLowLevelTab(withShift);
                }
            }

            // Deliver one queued low-level Tab / Shift+Tab pulse per frame as soon as auto-dismiss completes
            // (including on silentRecoveredThisFrame for zero wasted frame latency).
            if (!_pendingLowLevelTabs.IsEmpty)
            {
                if (!enableShiftTabNavigation || (!Application.isFocused && !_autoDismissInProgress))
                {
                    ClearLowLevelTabs();
                }
                else if (!_isOverlayOpen && !_autoDismissInProgress && !closedThisFrame && Application.isFocused)
                {
                    if (_pendingLowLevelTabs.TryDequeue(out bool isShiftTab))
                    {
                        if (isShiftTab)
                        {
                            lowLevelShiftTab = true;
                            _frameTimeSinceShiftTabDelivered = 0f;
                            _logDebug?.Invoke("SteamOverlayMonitor: Delivered queued Shift+Tab backward navigation to mod.");
                        }
                        else
                        {
                            lowLevelForwardTab = true;
                            _logDebug?.Invoke("SteamOverlayMonitor: Delivered queued plain Tab forward navigation to mod.");
                        }
                    }
                }
                else if (_isOverlayOpen && !_autoDismissInProgress)
                {
                    ClearLowLevelTabs();
                }
            }

            if (Interlocked.Exchange(ref _closeOverlayRequestedFlag, 0) != 0)
            {
                _autoDismissInProgress = false;
                closeRequested = true;
            }

            // Fallback detector: if the low-level hook saw F8 on the focused game window while
            // Steam Overlay was NOT yet detected from gameoverlay_ui.txt, give Unity a brief window
            // to receive F8 normally. If Unity never receives F8, Steam Overlay is swallowing input!
            if (Interlocked.Exchange(ref _hookObservedF8UnconsumedFlag, 0) != 0)
            {
                // Start counting on the next frame, so that one long frame cannot use up the whole window
                // before Unity's own key poll has run.
                _awaitingUnityF8Timer = SwallowedF8DetectSeconds;
            }
            else if (_awaitingUnityF8Timer > 0f)
            {
                if (!Application.isFocused || _isOverlayOpen)
                {
                    _awaitingUnityF8Timer = 0f;
                }
                else
                {
                    _awaitingUnityF8Timer -= dt;
                    if (_awaitingUnityF8Timer <= 0f)
                    {
                        _awaitingUnityF8Timer = 0f;
                        closeRequested = true;
                        _log?.Invoke("SteamOverlayMonitor: F8 was swallowed by an in-process overlay; requesting Steam Overlay close.");
                    }
                }
            }
        }

        /// <summary>
        /// Called when Unity's InputSystem receives <c>F8</c> normally, confirming Steam Overlay is
        /// NOT swallowing keyboard input and canceling the swallowed-F8 fallback timer.
        /// </summary>
        public void NotifyUnityObservedF8()
        {
            _awaitingUnityF8Timer = 0f;
            Interlocked.Exchange(ref _hookObservedF8UnconsumedFlag, 0);
        }

        /// <summary>
        /// F8 closed the overlay and was released after that, which the hook does not see. Without this the next F8
        /// would look like a key that is still held.
        /// </summary>
        public void NotifyF8ReleasedAfterClose()
        {
            _f8PhysicalDown = false;
        }

        /// <summary>
        /// Called when Unity's InputSystem observes <c>Shift+Tab</c> directly so auto-dismiss knows
        /// backward navigation already executed for this press.
        /// </summary>
        /// <param name="unityTabDown">Whether Unity still says that Tab is down.</param>
        public void NotifyUnityShiftTab(bool unityTabDown)
        {
            long now = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _lastShiftOrTabTimestamp, now);
            _frameTimeSinceShiftTabDelivered = 0f;
            Interlocked.Exchange(ref _lastUnityShiftTabTimestamp, now);
            StartKeyWatch(unityTabDown);
        }

        private static double NowSeconds => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        /// <summary>
        /// Call when Unity got a Tab press. Returns false when the mod itself pressed this Tab to close the overlay;
        /// <paramref name="withShift"/> is true when Shift was really held, even if Unity has forgotten it.
        /// </summary>
        public bool AcceptUnityTab(out bool withShift)
        {
            withShift = false;
            return !_keyWatchWanted.IsSet || _missedTabs.AcceptUnityTab(NowSeconds, out withShift);
        }

        private void StartKeyWatch(bool unityTabDown)
        {
            if (!_isSteamOverlayLoaded || !_enableShiftTabNavigation || !PhysicalKeys.TryIsDown(VkTab, out bool tabDown))
            {
                return;
            }

            Interlocked.Exchange(
                ref _keyWatchUntilTimestamp,
                Stopwatch.GetTimestamp() + (long)(AutoDismissWindowSeconds * Stopwatch.Frequency));
            if (_keyWatchWanted.IsSet) return;

            // Down, but Unity does not know it: pressed again since Unity last looked.
            _missedTabs.Start(tabDown && unityTabDown);
            if (_keyWatchThread == null)
            {
                _keyWatchThread = new Thread(KeyWatchMain) { IsBackground = true, Name = "MDAccess-KeyWatch" };
                _keyWatchThread.Start();
            }
            _keyWatchWanted.Set();
        }

        private void KeyWatchMain()
        {
            try
            {
                while (!_disposed)
                {
                    _keyWatchWanted.Wait();
                    if (_disposed) return;

                    long now = Stopwatch.GetTimestamp();
                    if (now > Interlocked.Read(ref _keyWatchUntilTimestamp) && !_autoDismissInProgress)
                    {
                        _keyWatchWanted.Reset();
                        continue;
                    }

                    WatchKeysOnce(now);
                    Thread.Sleep(2);
                }
            }
            catch (Exception ex)
            {
                _keyWatchWanted.Reset();
                Interlocked.Exchange(ref _pendingHookTraceMessage, $"SteamOverlayMonitor: key watch stopped: {ex.Message}");
            }
        }

        private void WatchKeysOnce(long now)
        {
            if (!PhysicalKeys.TryIsDown(VkTab, out bool tabDown) || !PhysicalKeys.TryIsDown(VkShift, out bool shiftDown))
            {
                return;
            }

            bool mayCount = tabDown && !_swallowNextTabUp && IsGameWindowForeground()
                && !IsPhysicallyDown(VkControl) && !IsPhysicallyDown(VkMenu);
            if (_missedTabs.Observe((double)now / Stopwatch.Frequency, tabDown, shiftDown, mayCount))
            {
                Interlocked.Exchange(ref _lastTabUpTimestamp, now);
            }
        }

        private static bool IsPhysicallyDown(int virtualKey) => PhysicalKeys.TryIsDown(virtualKey, out bool down) && down;

        /// <summary>
        /// The hook does not see a key released while the game has focus. While the overlay is opening or open, Unity's
        /// key state is not reliable, so a release counts only before that.
        /// </summary>
        public void NotifyUnityTabReleased()
        {
            if (!_isOverlayOpen && !_autoDismissInProgress)
            {
                Interlocked.Exchange(ref _lastTabUpTimestamp, Stopwatch.GetTimestamp());
            }
        }

        /// <summary>
        /// Shift was let go on the frame on which the overlay may be noticed. Without this a quick Tab after that would
        /// still count as Shift+Tab.
        /// </summary>
        public void NotifyUnityShiftReleased()
        {
            if (!_isOverlayOpen && !_autoDismissInProgress)
            {
                _unityShiftHeld = false;
            }
        }

        public void NotifyUnityShiftState(bool shiftHeld)
        {
            // Once the overlay has the keyboard, Unity misses the release and keeps saying "held", while the hook sees it.
            // So only a new press sets the state here.
            if (!shiftHeld || !_unityShiftWasHeld)
            {
                _unityShiftHeld = shiftHeld;
            }
            _unityShiftWasHeld = shiftHeld;
            if (shiftHeld)
            {
                Interlocked.Exchange(ref _lastUnityShiftHeldTimestamp, Stopwatch.GetTimestamp());
            }
            else if (!_isOverlayOpen && !_autoDismissInProgress)
            {
                long started = _autoDismissStartedTimestamp;
                if (started == 0 || (double)(Stopwatch.GetTimestamp() - started) / Stopwatch.Frequency >= 0.085)
                {
                    _shiftReleasedSinceLastAutoDismiss = true;
                }
            }
        }

        public void NotifyShiftTabNoOverlayObserved()
        {
            if (_autoDismissObservedCount == 0 && _consecutiveNoOverlayShiftTabCount < 10)
            {
                _consecutiveNoOverlayShiftTabCount++;
            }
        }

        public bool SimulateOverlayStateForDebug(bool open)
        {
            var tr = _tracker.SetOverlayOpenForDebug(open);
            _isOverlayOpen = _tracker.IsOverlayOpen;
            if (tr != SteamOverlayTransition.None)
            {
                _pendingDebugTransition = tr;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Sends a clean synthetic close sequence via Win32 <c>SendInput</c> on a background
        /// thread-pool worker so <c>GameOverlayRenderer64.dll</c> closes Steam Overlay cleanly.
        /// For Shift+Tab RawInput auto-dismiss (<paramref name="preferEscapeFirst"/> = true), sends
        /// <c>Escape</c> immediately (triggering Steam's zero-debounce <c>ESC</c> close handler in ~40 ms)
        /// with a short <see cref="ShouldSuppressCancel"/> guard so <c>Escape</c> never leaks into game menus.
        /// For manual <c>F8</c>, tries <c>Shift+Tab</c> first with <c>Escape</c> fallback.
        /// </summary>
        public bool TriggerCloseOverlayAsync(bool preferEscapeFirst = false)
        {
            if (_disposed || !IsWindows)
            {
                return false;
            }

            double cooldown = preferEscapeFirst ? AutoDismissCooldownSeconds : ManualCloseCooldownSeconds;
            long nowTicks = Stopwatch.GetTimestamp();
            lock (_closeLock)
            {
                if (_closeWorkerRunning)
                {
                    return !preferEscapeFirst;
                }
                if (_lastCloseSendTimestamp != 0)
                {
                    double elapsedSec = (double)(nowTicks - _lastCloseSendTimestamp) / Stopwatch.Frequency;
                    if (elapsedSec < cooldown)
                    {
                        return false;
                    }
                }
                _lastCloseSendTimestamp = nowTicks;
                _closeWorkerRunning = true;
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    SendSyntheticCloseWorker(preferEscapeFirst);
                }
                finally
                {
                    lock (_closeLock)
                    {
                        _closeWorkerRunning = false;
                    }
                }
            });
            return true;
        }

        private bool SendInstantEscapePulse()
        {
            if (_disposed || !IsWindows || !_isSteamOverlayLoaded || !IsGameWindowForeground())
            {
                return false;
            }

            try
            {
                ushort escScan = (ushort)MapVirtualKeyW((uint)VkEscape, MapVkToVsc);
                var inputs = new[]
                {
                    new INPUT
                    {
                        type = InputKeyboard,
                        u = new InputUnion
                        {
                            ki = new KEYBDINPUT
                            {
                                wVk = (ushort)VkEscape,
                                wScan = escScan,
                                dwFlags = 0u,
                                time = 0,
                                dwExtraInfo = ModSyntheticExtraInfo
                            }
                        }
                    },
                    new INPUT
                    {
                        type = InputKeyboard,
                        u = new InputUnion
                        {
                            ki = new KEYBDINPUT
                            {
                                wVk = (ushort)VkEscape,
                                wScan = escScan,
                                dwFlags = KeyEventFKeyUp,
                                time = 0,
                                dwExtraInfo = ModSyntheticExtraInfo
                            }
                        }
                    }
                };

                ArmCancelSuppressGuard();
                uint sent = SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                Interlocked.Exchange(ref _lastAutoDismissKeyUpTimestamp, Stopwatch.GetTimestamp());
                ArmCancelSuppressGuard();
                return sent == 2;
            }
            catch
            {
                return false;
            }
        }

        private void ArmCancelSuppressGuard()
        {
            long until = Stopwatch.GetTimestamp() + (long)(SyntheticEscapeCancelGuardSeconds * Stopwatch.Frequency);
            Interlocked.Exchange(ref _suppressCancelUntilTimestamp, until);
        }

        private void SendSyntheticCloseWorker(bool preferEscapeFirst)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (_disposed || !IsGameWindowForeground())
                {
                    return;
                }

                // If overlay already closed while queued, do not send any keys!
                if (_logInitialized && _tracker.MatchedCurrentPid && !_isOverlayOpen)
                {
                    return;
                }

                if (preferEscapeFirst)
                {
                    _sendingAutoDismissClose = true;
                    try
                    {
                        // Instant path for Shift+Tab RawInput auto-dismiss:
                        // GameOverlayRenderer64's ESC handler closes Steam Overlay immediately with no post-open debounce.
                        ushort escScan = (ushort)MapVirtualKeyW((uint)VkEscape, MapVkToVsc);
                        ArmCancelSuppressGuard();
                        SendSingleKey((ushort)VkEscape, escScan, keyUp: false);
                        Thread.Sleep(5);
                        SendSingleKey((ushort)VkEscape, escScan, keyUp: true);
                        Interlocked.Exchange(ref _lastAutoDismissKeyUpTimestamp, Stopwatch.GetTimestamp());
                        ArmCancelSuppressGuard();
                        _sendingAutoDismissClose = false;

                        if (WaitForOverlayClose(160))
                        {
                            return;
                        }

                        // Second Escape if first closed an inner Steam panel
                        if (!_disposed && _isOverlayOpen && IsGameWindowForeground())
                        {
                            _sendingAutoDismissClose = true;
                            ArmCancelSuppressGuard();
                            SendSingleKey((ushort)VkEscape, escScan, keyUp: false);
                            Thread.Sleep(5);
                            SendSingleKey((ushort)VkEscape, escScan, keyUp: true);
                            Interlocked.Exchange(ref _lastAutoDismissKeyUpTimestamp, Stopwatch.GetTimestamp());
                            ArmCancelSuppressGuard();
                            _sendingAutoDismissClose = false;
                            if (WaitForOverlayClose(180))
                            {
                                return;
                            }
                        }

                        // Final fallback to synthetic Shift+Tab
                        if (!_disposed && _isOverlayOpen && IsGameWindowForeground())
                        {
                            _sendingAutoDismissClose = true;
                            SendSyntheticShiftTabChord();
                            Interlocked.Exchange(ref _lastAutoDismissKeyUpTimestamp, Stopwatch.GetTimestamp());
                            _sendingAutoDismissClose = false;
                            WaitForOverlayClose(240);
                        }
                        return;
                    }
                    finally
                    {
                        _sendingAutoDismissClose = false;
                    }
                }

                // Manual F8 path: wait briefly for physical F8 release, then send Shift+Tab with Escape fallback.
                int waited = 0;
                while (!_disposed && waited < 120 && _f8PhysicalDown)
                {
                    Thread.Sleep(15);
                    waited += 15;
                }

                if (_disposed || !IsGameWindowForeground())
                {
                    return;
                }
                if (_logInitialized && _tracker.MatchedCurrentPid && !_isOverlayOpen)
                {
                    return;
                }

                SendSyntheticShiftTabChord();

                // Wait up to 300 ms for Steam Overlay to report closed before trying Escape fallback
                if (WaitForOverlayClose(300))
                {
                    _log?.Invoke("SteamOverlayMonitor: Steam Overlay closed cleanly via synthetic Shift+Tab.");
                    return;
                }

                // Fallback: synthetic Escape (covers users who rebound Steam Overlay's shortcut away from Shift+Tab)
                if (!_disposed && _isOverlayOpen && IsGameWindowForeground())
                {
                    _log?.Invoke("SteamOverlayMonitor: Steam Overlay still open after synthetic Shift+Tab; sending Escape fallback.");
                    ushort escScan = (ushort)MapVirtualKeyW((uint)VkEscape, MapVkToVsc);
                    ArmCancelSuppressGuard();
                    SendSingleKey((ushort)VkEscape, escScan, keyUp: false);
                    Thread.Sleep(30);
                    SendSingleKey((ushort)VkEscape, escScan, keyUp: true);
                    ArmCancelSuppressGuard();

                    if (WaitForOverlayClose(300))
                    {
                        _log?.Invoke("SteamOverlayMonitor: Steam Overlay closed via synthetic Escape fallback.");
                        return;
                    }

                    if (!_disposed && _isOverlayOpen && IsGameWindowForeground())
                    {
                        ArmCancelSuppressGuard();
                        SendSingleKey((ushort)VkEscape, escScan, keyUp: false);
                        Thread.Sleep(30);
                        SendSingleKey((ushort)VkEscape, escScan, keyUp: true);
                        ArmCancelSuppressGuard();
                        if (WaitForOverlayClose(300))
                        {
                            _log?.Invoke("SteamOverlayMonitor: Steam Overlay closed via second synthetic Escape.");
                        }
                        else if (_isOverlayOpen)
                        {
                            _log?.Invoke("SteamOverlayMonitor: Steam Overlay remained open after synthetic Shift+Tab and Escape attempts.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke($"SteamOverlayMonitor: SendInput close failed: {ex.Message}");
            }
        }

        private void SendSyntheticShiftTabChord()
        {
            try
            {
                SendSyntheticShiftTabKeys();
            }
            finally
            {
                _missedTabs.EndOwnTab(NowSeconds);
            }
        }

        private void SendSyntheticShiftTabKeys()
        {
            ushort shiftScan = (ushort)MapVirtualKeyW((uint)VkLShift, MapVkToVsc);
            ushort tabScan = (ushort)MapVirtualKeyW((uint)VkTab, MapVkToVsc);
            bool userHoldingShift = _lShiftDown || _rShiftDown;

            if (!userHoldingShift)
            {
                SendSingleKey((ushort)VkLShift, shiftScan, keyUp: false);
                Thread.Sleep(25);
            }

            bool alreadyClosed = _logInitialized && _tracker.MatchedCurrentPid && !_isOverlayOpen;
            if (_disposed || alreadyClosed || !IsGameWindowForeground())
            {
                if (!userHoldingShift)
                {
                    SendSingleKey((ushort)VkLShift, shiftScan, keyUp: true);
                }
                return;
            }

            _missedTabs.BeginOwnTab();
            SendSingleKey((ushort)VkTab, tabScan, keyUp: false);
            Thread.Sleep(35);
            SendSingleKey((ushort)VkTab, tabScan, keyUp: true);

            if (!userHoldingShift)
            {
                Thread.Sleep(25);
                SendSingleKey((ushort)VkLShift, shiftScan, keyUp: true);
            }
        }

        private bool WaitForOverlayClose(int maxWaitMs)
        {
            // Whether the overlay is still open is only known after the game has read Steam's log again, and a frozen game
            // reads nothing. Another key sent too early could open the overlay again.
            int elapsed = 0;
            int firstPoll = _overlayLogPollCount;
            while (!_disposed
                && (elapsed < maxWaitMs || (_overlayLogPollCount - firstPoll < 3 && elapsed < maxWaitMs + 1000)))
            {
                if (!_isOverlayOpen)
                {
                    return true;
                }
                Thread.Sleep(5);
                elapsed += 5;
            }
            return !_isOverlayOpen;
        }

        private void EnqueueHookTab(bool isShiftTab)
        {
            _missedTabs.NotifyHookTab(NowSeconds);
            EnqueueLowLevelTab(isShiftTab);
        }

        private void EnqueueLowLevelTab(bool isShiftTab)
        {
            if (_pendingLowLevelTabs.Count < MaxPendingLowLevelTabs)
            {
                _pendingLowLevelTabs.Enqueue(isShiftTab);
            }
        }

        private void ClearLowLevelTabs()
        {
            while (_pendingLowLevelTabs.TryDequeue(out _))
            {
            }
        }

        private void ResetHookTrackedState()
        {
            _lShiftDown = false;
            _rShiftDown = false;
            _lCtrlDown = false;
            _rCtrlDown = false;
            _lAltDown = false;
            _rAltDown = false;
            _lWinDown = false;
            _rWinDown = false;
            _insertDown = false;
            _tabPhysicalDown = false;
            _swallowNextTabUp = false;
            _swallowNextF8Up = false;
        }

        /// <summary>
        /// Windows does not pass key events to the hook while the game itself has focus, so a key released there would
        /// stay "held" here. Start clean on every focus change.
        /// </summary>
        public void OnFocusChanged()
        {
            ResetHookTrackedState();
            _f8PhysicalDown = false;
        }

        private void SendSingleKey(ushort vk, ushort scan, bool keyUp)
        {
            var inputs = new[]
            {
                new INPUT
                {
                    type = InputKeyboard,
                    u = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = vk,
                            wScan = scan,
                            dwFlags = keyUp ? KeyEventFKeyUp : 0u,
                            time = 0,
                            dwExtraInfo = ModSyntheticExtraInfo
                        }
                    }
                }
            };

            uint sent = SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent == 0)
            {
                int err = Marshal.GetLastWin32Error();
                _log?.Invoke($"SteamOverlayMonitor: SendInput(vk=0x{vk:X2}, up={keyUp}) returned 0 (Win32 error {err}).");
            }
        }

        /// <summary>
        /// When Steam's overlay process ends while the overlay is open, Steam gives the keys back to the game by itself after
        /// about five seconds and writes that to its log. This is for the case that it never does: the mod would then ignore
        /// its keys for good.
        /// </summary>
        private bool IsOverlayProcessGone(float dt)
        {
            _overlayProcessTimer += dt;
            if (_overlayProcessTimer < OverlayProcessCheckSeconds) return false;
            _overlayProcessTimer = 0f;

            int result = Interlocked.Exchange(ref _overlayProcessResult, 0);
            if (result != 0 && _overlayProcess.Report(isRunning: result == 1)) return true;

            // Looking through all processes takes about 40 ms, so the game does not wait for it.
            if (Interlocked.Exchange(ref _overlayProcessChecking, 1) == 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Volatile.Write(ref _overlayProcessResult, IsOverlayProcessRunning() ? 1 : 2);
                    }
                    catch (Exception)
                    {
                        // Unknown, so nothing is reported.
                    }
                    finally
                    {
                        Volatile.Write(ref _overlayProcessChecking, 0);
                    }
                });
            }
            return false;
        }

        private static bool IsOverlayProcessRunning()
        {
            foreach (string name in new[] { "gameoverlayui64", "gameoverlayui" })
            {
                Process[] found = Process.GetProcessesByName(name);
                foreach (Process process in found) process.Dispose();
                if (found.Length > 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Finds the <c>gameoverlay_renderer*.txt</c> log that Steam writes for this process alone, or <c>null</c> on
        /// Steam versions without one; then the log shared by all games is used.
        /// </summary>
        private string? FindRendererLog(string logsDir)
        {
            try
            {
                if (!Directory.Exists(logsDir)) return null;

                string? newest = null;
                DateTime newestWritten = _gameStartedUtc.AddSeconds(-10);
                foreach (string file in Directory.GetFiles(logsDir, "gameoverlay_renderer*.txt"))
                {
                    if (file.EndsWith(".previous.txt", StringComparison.OrdinalIgnoreCase)) continue;

                    try
                    {
                        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        int read = fs.Read(_readBuffer, 0, 512);
                        string firstLine = SteamOverlayTracker.DecodeAsciiSafe(_readBuffer, read).Split('\n')[0];
                        if (SteamOverlayTracker.TryParseRendererPid(firstLine, out int pid) && pid == _currentProcessId)
                        {
                            // Windows uses process numbers again, so an old log can name the same one.
                            DateTime written = File.GetLastWriteTimeUtc(file);
                            if (written >= newestWritten)
                            {
                                newest = file;
                                newestWritten = written;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // Another game's log may be locked; ours can still be in the list.
                        _logDebug?.Invoke($"SteamOverlayMonitor: cannot read {Path.GetFileName(file)}: {ex.Message}");
                    }
                }
                return newest;
            }
            catch (Exception ex)
            {
                _logDebug?.Invoke($"SteamOverlayMonitor: renderer log not usable: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// Another program can have this game's log open just when the game starts. Quick presses after Shift+Tab are
        /// less reliable with the shared log, so the mod does not stay with it for the whole game.
        /// </summary>
        private void LookForRendererLogAgain(float dt)
        {
            if (_readWholeLog || _rendererLogSearchesLeft <= 0 || string.IsNullOrEmpty(_overlayLogPath)
                || _isOverlayOpen || _autoDismissInProgress || _sendingAutoDismissClose)
            {
                return;
            }

            _rendererLogSearchTimer += dt;
            if (_rendererLogSearchTimer < RendererLogSearchSeconds) return;
            _rendererLogSearchTimer = 0f;
            _rendererLogSearchesLeft--;

            string? rendererLog = FindRendererLog(Path.GetDirectoryName(_overlayLogPath!)!);
            if (rendererLog == null) return;

            _overlayLogPath = rendererLog;
            _readWholeLog = true;
            _logInitialized = false;
            _tracker.Reset(preserveMatchedPid: false);
            _log?.Invoke($"SteamOverlayMonitor: the log of this game can be read now ('{rendererLog}').");
        }

        private void TryDetectSteamOverlay()
        {
            if (!IsWindows || _isSteamOverlayLoaded)
            {
                return;
            }

            try
            {
                IntPtr mod = GetModuleHandleW("GameOverlayRenderer64.dll");
                if (mod == IntPtr.Zero)
                {
                    mod = GetModuleHandleW("GameOverlayRenderer.dll");
                }
                if (mod == IntPtr.Zero)
                {
                    return;
                }

                _isSteamOverlayLoaded = true;

                var pathBuf = new StringBuilder(1024);
                uint len = GetModuleFileNameW(mod, pathBuf, (uint)pathBuf.Capacity);
                if (len > 0)
                {
                    string? steamDir = Path.GetDirectoryName(pathBuf.ToString());
                    if (!string.IsNullOrEmpty(steamDir))
                    {
                        string logsDir = Path.Combine(steamDir!, "logs");
                        string? rendererLog = FindRendererLog(logsDir);
                        _readWholeLog = rendererLog != null;
                        _overlayLogPath = rendererLog ?? Path.Combine(logsDir, "gameoverlay_ui.txt");
                    }
                }

                StartHookThread();
                _logPollTimer = LogPollIntervalSeconds;
                _log?.Invoke(
                    $"SteamOverlayMonitor: Steam Overlay detected (pid={_currentProcessId}, hookInstalled={_hookInstalled}, log='{_overlayLogPath ?? "none"}').");
            }
            catch (Exception ex)
            {
                _log?.Invoke($"SteamOverlayMonitor: detection warning: {ex.Message}");
            }
        }

        private void StartHookThread()
        {
            if (_disposed || _hookThread != null || !IsWindows)
            {
                return;
            }

            _hookReadyEvent.Reset();
            _hookThread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "MDAccess-SteamOverlayHook"
            };
            _hookThread.Start();
            _hookReadyEvent.Wait(500);
        }

        private void HookThreadMain()
        {
            IntPtr hookHandle = IntPtr.Zero;
            try
            {
                _hookThreadId = GetCurrentThreadId();

                // Pre-JIT pure decision helpers BEFORE installing WH_KEYBOARD_LL so the very first keystroke
                // never risks exceeding Windows LowLevelHooksTimeout.
                SteamOverlayTracker.ShouldConsumeShiftTab(false, false, false, false, false, false, false, false, false, false);
                SteamOverlayTracker.ShouldConsumeForwardTabDuringAutoDismiss(false, false, false, false, false, false, false, false, false, false);
                SteamOverlayTracker.ShouldConsumeCloseOverlayHotkey(false, false, false, false, false, false, false);
                SteamOverlayTracker.ShouldWatchForSwallowedCloseHotkey(false, false, false, false, false);
                EnqueueLowLevelTab(false);
                ClearLowLevelTabs();
                UpdateTrackedKeyState(0, false);
                IsGameWindowForeground();
                PhysicalKeys.TryIsDown(VkTab, out _);

                IntPtr moduleHandle = GetModuleHandleW(null);
                hookHandle = SetWindowsHookExW(WhKeyboardLl, _hookProc, moduleHandle, 0);
                _hookInstalled = hookHandle != IntPtr.Zero;

                if (!_hookInstalled)
                {
                    int err = Marshal.GetLastWin32Error();
                    _log?.Invoke($"SteamOverlayMonitor: SetWindowsHookEx(WH_KEYBOARD_LL) failed (Win32 error {err}).");
                }

                _hookReadyEvent.Set();

                if (!_hookInstalled)
                {
                    return;
                }

                while (!_disposed && GetMessageW(out _, IntPtr.Zero, 0, 0) > 0)
                {
                    // Low-level keyboard hook executes during GetMessageW dispatch; no window messages to translate.
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke($"SteamOverlayMonitor: hook thread exception: {ex.Message}");
                _hookReadyEvent.Set();
            }
            finally
            {
                if (hookHandle != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(hookHandle);
                }
                _hookInstalled = false;
                _hookThreadId = 0;
                if (!_disposed)
                {
                    _log?.Invoke("SteamOverlayMonitor: Hook thread exited unexpectedly.");
                }
                GC.KeepAlive(_hookProc);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && !_disposed)
            {
                try
                {
                    int msg = wParam.ToInt32();
                    bool isKeyDown = msg == WmKeyDown || msg == WmSysKeyDown;
                    bool isKeyUp = msg == WmKeyUp || msg == WmSysKeyUp;

                    if (isKeyDown || isKeyUp)
                    {
                        int vk = Marshal.ReadInt32(lParam, 0);
                        uint flags = unchecked((uint)Marshal.ReadInt32(lParam, 8));
                        IntPtr extraInfo = Marshal.ReadIntPtr(lParam, 16);
                        bool isSynthetic = extraInfo == ModSyntheticExtraInfo;

                        // Track physical modifier state globally across all real key events so Shift/Ctrl/Alt
                        // held before focus or across overlay transitions are always accurate without GetAsyncKeyState.
                        bool f8WasDown = _f8PhysicalDown;
                        if (!isSynthetic)
                        {
                            UpdateTrackedKeyState(vk, isKeyDown);
                            if (isKeyDown)
                            {
                                Interlocked.Increment(ref _hookTotalKeyDownCount);
                                if (vk == VkLShift || vk == VkRShift || vk == VkShift)
                                {
                                    Interlocked.Increment(ref _hookShiftDownCount);
                                }
                                else if (vk == VkTab)
                                {
                                    Interlocked.Increment(ref _hookTabDownCount);
                                }
                            }
                        }

                        bool isGameFg = IsGameWindowForeground();
                        if (!isGameFg)
                        {
                            _swallowNextTabUp = false;
                            _swallowNextF8Up = false;
                            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                        }

                        if (!isSynthetic && isKeyDown && (vk == VkLShift || vk == VkRShift || vk == VkShift || vk == VkTab))
                        {
                            if (vk == VkTab && (_lShiftDown || _rShiftDown))
                            {
                                Interlocked.Exchange(ref _lastShiftOrTabTimestamp, Stopwatch.GetTimestamp());
                            }
                        }

                        if (vk == VkTab)
                        {
                            if (isKeyUp && _swallowNextTabUp)
                            {
                                _swallowNextTabUp = false;
                                return (IntPtr)1;
                            }

                            if (isKeyDown)
                            {
                                bool shiftHeld = _lShiftDown || _rShiftDown;
                                bool ctrlHeld = _lCtrlDown || _rCtrlDown;
                                bool altHeld = _lAltDown || _rAltDown || (flags & LlkhfAltDown) != 0;
                                bool winHeld = _lWinDown || _rWinDown;
                                bool insertHeld = _insertDown;

                                bool autoDismiss = _autoDismissInProgress;
                                bool consumeShiftTab = SteamOverlayTracker.ShouldConsumeShiftTab(
                                    isGameForeground: true,
                                    enableShiftTabNavigation: _enableShiftTabNavigation,
                                    isOverlayOpen: _isOverlayOpen,
                                    isSynthetic: isSynthetic,
                                    shiftHeld: shiftHeld,
                                    ctrlHeld: ctrlHeld,
                                    altHeld: altHeld,
                                    winHeld: winHeld,
                                    insertHeld: insertHeld,
                                    autoDismissInProgress: autoDismiss);

                                bool consumeForwardTab = !consumeShiftTab && SteamOverlayTracker.ShouldConsumeForwardTabDuringAutoDismiss(
                                    isGameForeground: true,
                                    enableShiftTabNavigation: _enableShiftTabNavigation,
                                    isOverlayOpen: _isOverlayOpen,
                                    autoDismissInProgress: autoDismiss,
                                    isSynthetic: isSynthetic,
                                    shiftHeld: shiftHeld,
                                    ctrlHeld: ctrlHeld,
                                    altHeld: altHeld,
                                    winHeld: winHeld,
                                    insertHeld: insertHeld);

                                if (_enableShiftTabNavigation && !isSynthetic && (shiftHeld || consumeForwardTab))
                                {
                                    Interlocked.Exchange(
                                        ref _pendingHookTraceMessage,
                                        $"SteamOverlayMonitor: Hook Tab (shift={shiftHeld}, consumeShiftTab={consumeShiftTab}, consumeForwardTab={consumeForwardTab}, overlayOpen={_isOverlayOpen}, autoDismiss={autoDismiss}).");
                                }

                                if (consumeShiftTab)
                                {
                                    // Emit once per press edge; suppress OS key repeats while held and queue backward step.
                                    if (!_swallowNextTabUp)
                                    {
                                        _swallowNextTabUp = true;
                                        long nowTs = Stopwatch.GetTimestamp();
                                        Interlocked.Exchange(ref _lastConsumedShiftTabTimestamp, nowTs);
                                        Interlocked.Exchange(ref _lastShiftOrTabTimestamp, nowTs);
                                        EnqueueHookTab(isShiftTab: true);
                                    }
                                    return (IntPtr)1;
                                }

                                if (consumeForwardTab && IsHeldShiftTabRepeat())
                                {
                                    return (IntPtr)1;
                                }

                                if (consumeForwardTab)
                                {
                                    // Catch a rapid Tab (or Tab again with Shift still held) tapped while auto-dismiss is closing the overlay so it is never lost.
                                    if (!_swallowNextTabUp)
                                    {
                                        _swallowNextTabUp = true;
                                        EnqueueHookTab(isShiftTab: PhysicalKeys.TryIsDown(VkShift, out bool shiftDown) ? shiftDown : _unityShiftHeld);
                                    }
                                    return (IntPtr)1;
                                }
                            }
                        }
                        else if (vk == VkF8)
                        {
                            if (isKeyUp && _swallowNextF8Up)
                            {
                                _swallowNextF8Up = false;
                                return (IntPtr)1;
                            }

                            if (isKeyDown && !isSynthetic)
                            {
                                bool shiftHeld = _lShiftDown || _rShiftDown;
                                bool ctrlHeld = _lCtrlDown || _rCtrlDown;
                                bool altHeld = _lAltDown || _rAltDown || (flags & LlkhfAltDown) != 0;
                                bool winHeld = _lWinDown || _rWinDown;

                                if (SteamOverlayTracker.ShouldConsumeCloseOverlayHotkey(
                                    isGameForeground: true,
                                    isOverlayOpen: _isOverlayOpen,
                                    isSynthetic: false,
                                    shiftHeld: shiftHeld,
                                    ctrlHeld: ctrlHeld,
                                    altHeld: altHeld,
                                    winHeld: winHeld))
                                {
                                    if (!_swallowNextF8Up)
                                    {
                                        _swallowNextF8Up = true;
                                        Interlocked.Exchange(ref _closeOverlayRequestedFlag, 1);
                                    }
                                    return (IntPtr)1;
                                }

                                // Fallback marker when overlay wasn't yet reported open by gameoverlay_ui.txt
                                if (SteamOverlayTracker.ShouldWatchForSwallowedCloseHotkey(f8WasDown, shiftHeld, ctrlHeld, altHeld, winHeld))
                                {
                                    Interlocked.Exchange(ref _hookObservedF8UnconsumedFlag, 1);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Never allow managed exceptions to escape a Win32 WH_KEYBOARD_LL hook callback.
                    if (Interlocked.Exchange(ref _hookExceptionLoggedFlag, 1) == 0)
                    {
                        Interlocked.Exchange(ref _pendingHookTraceMessage, $"SteamOverlayMonitor: HookCallback exception: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }

            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        /// <summary>
        /// The hook does not see Shift+Tab go down while the game has focus, so the key repeats of a held Shift+Tab look
        /// like plain Tab presses here.
        /// </summary>
        private bool IsHeldShiftTabRepeat()
        {
            // Windows updates the key state after the hook, so "down" here means that Tab was down before this event.
            if (PhysicalKeys.TryIsDown(VkTab, out bool alreadyDown)) return alreadyDown;

            long pressed = Interlocked.Read(ref _lastUnityShiftTabTimestamp);
            if (pressed == 0) return false;

            return SteamOverlayTracker.IsHeldShiftTabRepeat(
                (double)(Stopwatch.GetTimestamp() - pressed) / Stopwatch.Frequency,
                tabReleasedSincePress: Interlocked.Read(ref _lastTabUpTimestamp) > pressed);
        }

        private void UpdateTrackedKeyState(int vk, bool isDown)
        {
            if (!isDown && (vk == VkLShift || vk == VkRShift || vk == VkShift))
            {
                _unityShiftHeld = false;
            }

            switch (vk)
            {
                case VkLShift: _lShiftDown = isDown; break;
                case VkRShift: _rShiftDown = isDown; break;
                case VkShift:
                    _lShiftDown = isDown;
                    if (!isDown) _rShiftDown = false;
                    break;
                case VkLControl: _lCtrlDown = isDown; break;
                case VkRControl: _rCtrlDown = isDown; break;
                case VkControl:
                    _lCtrlDown = isDown;
                    if (!isDown) _rCtrlDown = false;
                    break;
                case VkLMenu: _lAltDown = isDown; break;
                case VkRMenu: _rAltDown = isDown; break;
                case VkMenu:
                    _lAltDown = isDown;
                    if (!isDown) _rAltDown = false;
                    break;
                case VkLWin: _lWinDown = isDown; break;
                case VkRWin: _rWinDown = isDown; break;
                case VkInsert: _insertDown = isDown; break;
                case VkTab:
                    _tabPhysicalDown = isDown;
                    if (!isDown) Interlocked.Exchange(ref _lastTabUpTimestamp, Stopwatch.GetTimestamp());
                    break;
                case VkF8: _f8PhysicalDown = isDown; break;
            }
        }

        private void PollSteamOverlayLog(ref bool openedThisFrame, ref bool closedThisFrame)
        {
            if (string.IsNullOrEmpty(_overlayLogPath))
            {
                return;
            }

            try
            {
                if (!File.Exists(_overlayLogPath))
                {
                    return;
                }

                using var fs = new FileStream(_overlayLogPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long fileLength = fs.Length;

                if (!_logInitialized)
                {
                    _logInitialized = true;
                    _lastLogOffset = _readWholeLog ? 0L : Math.Max(0L, fileLength - InitialLogTailBytes);
                    _partialLine.Clear();
                }
                else if (fileLength < _lastLogOffset)
                {
                    // Log was truncated or rotated by Steam
                    _lastLogOffset = 0L;
                    _partialLine.Clear();
                    _tracker.Reset(preserveMatchedPid: false);
                }

                if (fileLength == _lastLogOffset)
                {
                    if (_isOverlayOpen && !_tracker.IsOverlayOpen)
                    {
                        _isOverlayOpen = false;
                        closedThisFrame = true;
                    }
                    return;
                }

                fs.Seek(_lastLogOffset, SeekOrigin.Begin);
                int bytesRead;
                bool wasOpenBeforePoll = _isOverlayOpen;

                while ((bytesRead = fs.Read(_readBuffer, 0, _readBuffer.Length)) > 0)
                {
                    _lastLogOffset += bytesRead;
                    string chunk = SteamOverlayTracker.DecodeAsciiSafe(_readBuffer, bytesRead);
                    FeedChunk(chunk);
                }

                bool isOpenAfterPoll = _tracker.IsOverlayOpen;
                _isOverlayOpen = isOpenAfterPoll;

                if (!wasOpenBeforePoll && isOpenAfterPoll)
                {
                    openedThisFrame = true;
                }
                else if (wasOpenBeforePoll && !isOpenAfterPoll)
                {
                    closedThisFrame = true;
                }
            }
            catch
            {
                // Ignore transient file sharing or IO errors while Steam writes the log
            }
        }

        private void FeedChunk(string chunk)
        {
            if (string.IsNullOrEmpty(chunk))
            {
                return;
            }

            int start = 0;
            for (int i = 0; i < chunk.Length; i++)
            {
                if (chunk[i] == '\n')
                {
                    int segLen = i - start;
                    if (segLen > 0)
                    {
                        _partialLine.Append(chunk, start, segLen);
                    }

                    string line = _partialLine.ToString().TrimEnd('\r');
                    _partialLine.Clear();
                    _tracker.ProcessLine(line);
                    start = i + 1;
                }
            }

            if (start < chunk.Length)
            {
                // Cap partial line length so corrupt/binary data can never grow unbounded
                int rem = chunk.Length - start;
                if (_partialLine.Length + rem <= 4096)
                {
                    _partialLine.Append(chunk, start, rem);
                }
                else
                {
                    _partialLine.Clear();
                }
            }
        }

        private void RefreshGameWindowHandle()
        {
            try
            {
                IntPtr candidate = GetForegroundWindow();
                if (candidate != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(candidate, out uint pid);
                    if (pid == (uint)_currentProcessId)
                    {
                        Interlocked.Exchange(ref _gameWindowHwndRaw, candidate.ToInt64());
                        return;
                    }
                }

                IntPtr active = GetActiveWindow();
                if (active != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(active, out uint pid);
                    if (pid == (uint)_currentProcessId)
                    {
                        Interlocked.Exchange(ref _gameWindowHwndRaw, active.ToInt64());
                        return;
                    }
                }

                if (Interlocked.Read(ref _gameWindowHwndRaw) == 0)
                {
                    IntPtr main = Process.GetCurrentProcess().MainWindowHandle;
                    if (main != IntPtr.Zero)
                    {
                        Interlocked.Exchange(ref _gameWindowHwndRaw, main.ToInt64());
                    }
                }
            }
            catch
            {
                // Ignore Win32 window queries during early init
            }
        }

        private bool IsGameWindowForeground()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero)
            {
                return false;
            }

            long hwndRaw = Interlocked.Read(ref _gameWindowHwndRaw);
            if (hwndRaw != 0)
            {
                return fg.ToInt64() == hwndRaw;
            }

            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)_currentProcessId)
            {
                Interlocked.Exchange(ref _gameWindowHwndRaw, fg.ToInt64());
                return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _keyWatchWanted.Set();

            try
            {
                uint tid = _hookThreadId;
                if (tid != 0 && IsWindows)
                {
                    PostThreadMessageW(tid, WmQuit, IntPtr.Zero, IntPtr.Zero);
                }

                var thread = _hookThread;
                _hookThread = null;
                if (thread != null && thread.IsAlive)
                {
                    thread.Join(500);
                }
            }
            catch
            {
                // Ignore teardown errors
            }
            finally
            {
                _hookReadyEvent.Dispose();
            }
        }
    }
}
