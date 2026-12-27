using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// Thread-safe managed wrapper around Prism v0.18.4 (prism.dll) backed by <see cref="SpeechQueue"/>.
    /// Handles automatic screen reader selection, explicit probing of the general Windows route (UIA),
    /// OneCore/SAPI fallback, runtime recovery on screen reader restart, language-aware speech queuing,
    /// and utterance history. Gracefully degrades to a no-op when prism.dll is absent (e.g. headless CI).
    /// </summary>
    public sealed class PrismSpeechService : ISpeechBackend
    {
        public const int DefaultHistoryCapacity = 30;
        private const long UpgradeReplayWindowMs = 5000;

        private static readonly string[] DedicatedScreenReaderBackendNames =
        {
            "NVDA",
            "JAWS",
            "UIA",
            "Narrator",
            "ZoomText",
            "BoyPCReader",
            "PCTalker",
            "ZDSR",
            "SystemAccess",
            "WindowEyes",
            "SenseReader",
            "VoiceOver",
            "Orca",
            "Spiel"
        };

        private readonly object _sync = new object();
        private readonly LinkedList<string> _history = new LinkedList<string>();
        private readonly int _historyCapacity;
        private readonly Action<string>? _log;
        private readonly SpeechQueue _queue;

        private IntPtr _context = IntPtr.Zero;
        private IntPtr _backend = IntPtr.Zero;
        private PrismBackendFeature _features = PrismBackendFeature.None;
        private string _activeBackendName = "None";
        private string _languageCode = "en";
        private string? _dllSearchDir;
        private string? _lastNativeEmittedText;
        private long _lastNativeEmitTimestampMs = long.MinValue;
        private bool _disposed;

        public PrismSpeechService(
            int historyCapacity = DefaultHistoryCapacity,
            Action<string>? log = null,
            int duplicateSuppressionMs = SpeechQueue.DefaultDuplicateSuppressionMs)
        {
            _historyCapacity = historyCapacity > 0 ? historyCapacity : DefaultHistoryCapacity;
            _log = log;
            _queue = new SpeechQueue(
                emit: EmitOutputToNative,
                stop: StopNativeOnly,
                languageCodeProvider: () => LanguageCode,
                duplicateSuppressionMs: duplicateSuppressionMs);
        }

        public string ActiveBackendName
        {
            get
            {
                lock (_sync)
                {
                    return _activeBackendName;
                }
            }
        }

        public bool IsAvailable
        {
            get
            {
                lock (_sync)
                {
                    return !_disposed && _backend != IntPtr.Zero;
                }
            }
        }

        public bool IsScreenReaderBackend
        {
            get
            {
                lock (_sync)
                {
                    return IsScreenReaderBackendLocked();
                }
            }
        }

        public bool IsScreenReaderRunning
        {
            get
            {
                lock (_sync)
                {
                    return IsScreenReaderBackendLocked() || IsNarratorRunning() || IsAnyScreenReaderListeningLocked();
                }
            }
        }

        public string? LastSpokenText
        {
            get
            {
                lock (_sync)
                {
                    return _history.Last?.Value;
                }
            }
        }

        /// <summary>
        /// Active language code (e.g. "en", "th") used by the speech queue for language-aware punctuation
        /// and sentence joining.
        /// </summary>
        public string LanguageCode
        {
            get
            {
                lock (_sync)
                {
                    return _languageCode;
                }
            }
            set
            {
                string normalized = string.IsNullOrWhiteSpace(value) ? "en" : value.Trim();
                lock (_sync)
                {
                    _languageCode = normalized;
                }
                _queue.LanguageCode = normalized;
            }
        }

        public int PendingQueueCount => _queue.PendingCount;
        public bool IsEmissionHeld => _queue.IsEmissionHeld;
        public bool HasHeldUtterance => _queue.HasHeldUtterance;

        public bool Initialize(string? dllSearchDir = null)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return false;
                }

                _dllSearchDir = dllSearchDir;

                if (!PrismNative.TryPreloadLibrary(dllSearchDir, out string? loadedPath))
                {
                    _log?.Invoke("PrismSpeechService: prism.dll not found; running in silent no-op mode.");
                    return false;
                }

                try
                {
                    if (_context == IntPtr.Zero)
                    {
                        _context = PrismNative.prism_init(IntPtr.Zero);
                        if (_context == IntPtr.Zero)
                        {
                            _log?.Invoke("PrismSpeechService: prism_init returned NULL.");
                            return false;
                        }
                    }

                    FreeBackendLocked();
                    bool ok = AcquireBestBackendLocked();
                    string ver = PrismNative.PtrToUtf8String(PrismNative.prism_version_string());
                    _log?.Invoke($"PrismSpeechService: Prism {ver} loaded ({loadedPath ?? "preloaded"}), backend='{_activeBackendName}', available={ok}.");
                    return ok;
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
                {
                    _log?.Invoke($"PrismSpeechService: native load error: {ex.Message}");
                    CleanupNativeLocked();
                    return false;
                }
            }
        }

        public bool RefreshBackend()
        {
            return RefreshBackend(onlyIfUnavailableOrFallback: false);
        }

        /// <summary>
        /// Refreshes the active Prism speech backend.
        /// When <paramref name="onlyIfUnavailableOrFallback"/> is true (recommended on scene loads),
        /// an already-active dedicated screen reader backend is left untouched without calling
        /// <c>prism_backend_stop</c>, and a fallback speech engine (e.g. OneCore/SAPI) is only replaced
        /// if a dedicated screen reader has become available—preventing ongoing speech cut-offs.
        /// </summary>
        public bool RefreshBackend(bool onlyIfUnavailableOrFallback)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return false;
                }

                if (_context == IntPtr.Zero)
                {
                    return Initialize(_dllSearchDir);
                }

                if (onlyIfUnavailableOrFallback && _backend != IntPtr.Zero)
                {
                    if (IsGeneralScreenReaderRouteLocked())
                    {
                        if (!TryMoveFromUiaToDirectScreenReaderLocked())
                        {
                            LeaveUiaIfNobodyListensLocked();
                        }
                        return _backend != IntPtr.Zero;
                    }

                    if (IsScreenReaderBackendLocked())
                    {
                        return true;
                    }

                    // Currently on a fallback engine (e.g. OneCore/SAPI): probe for a newly available
                    // dedicated screen reader WITHOUT stopping the active fallback backend first.
                    if (TryUpgradeToScreenReaderWithoutStoppingLocked())
                    {
                        return true;
                    }

                    // Keep the active fallback backend uninterrupted.
                    return true;
                }

                FreeBackendLocked();
                return AcquireBestBackendLocked();
            }
        }

        public bool Enqueue(string text, SpeechPriority priority = SpeechPriority.Queued, string? langCode = null)
        {
            return _queue.Enqueue(text, priority, langCode);
        }

        public bool Enqueue(string text, SpeechPriority priority, string? langCode, bool allowDuplicate)
        {
            return _queue.Enqueue(text, priority, langCode, allowDuplicate);
        }

        public void BeginEmissionHold()
        {
            _queue.BeginEmissionHold();
        }

        public bool EndEmissionHold(string? langCode = null)
        {
            return _queue.EndEmissionHold(langCode);
        }

        public string? GetRecentDispatchedText(long maxAgeMs)
        {
            return _queue.GetRecentDispatchedText(maxAgeMs);
        }

        public bool StageReplayDuringHold(string? text, string? langCode = null)
        {
            return _queue.StageReplayDuringHold(text, langCode);
        }

        public bool FlushPending(string? langCode = null)
        {
            return _queue.FlushPending(langCode);
        }

        public void ClearQueue()
        {
            _queue.ClearQueue();
        }

        public bool Output(string text, bool interrupt = true)
        {
            return _queue.Output(text, interrupt);
        }

        public bool Speak(string text, bool interrupt = true)
        {
            string cleaned = TextSanitizer.NormalizeForSpeech(text, LanguageCode);
            if (cleaned.Length == 0)
            {
                return false;
            }

            if (interrupt)
            {
                _queue.ClearQueue();
            }

            lock (_sync)
            {
                RecordHistoryLocked(cleaned);
                LeaveUiaIfNobodyListensLocked();

                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                byte[] utf8 = PrismNative.ToUtf8NullTerminated(cleaned);
                PrismError err = PrismNative.prism_backend_speak(_backend, utf8, interrupt);

                if (ShouldRecoverLocked(err))
                {
                    FreeBackendLocked();
                    if (AcquireBestBackendLocked())
                    {
                        err = PrismNative.prism_backend_speak(_backend, utf8, interrupt);
                    }
                }

                if (err == PrismError.Ok)
                {
                    _lastNativeEmittedText = cleaned;
                    _lastNativeEmitTimestampMs = CurrentClockMs();
                }

                return err == PrismError.Ok;
            }
        }

        public bool Braille(string text)
        {
            string cleaned = TextSanitizer.NormalizeForSpeech(text, LanguageCode);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_sync)
            {
                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                if ((_features & PrismBackendFeature.SupportsBraille) == 0)
                {
                    return false;
                }

                byte[] utf8 = PrismNative.ToUtf8NullTerminated(cleaned);
                PrismError err = PrismNative.prism_backend_braille(_backend, utf8);
                return err == PrismError.Ok;
            }
        }

        public bool Stop()
        {
            return _queue.Stop();
        }

        public bool RepeatLast()
        {
            string? last;
            lock (_sync)
            {
                last = _history.Last?.Value;
            }

            if (string.IsNullOrEmpty(last))
            {
                return false;
            }

            return _queue.Enqueue(last!, SpeechPriority.High, langCode: null, allowDuplicate: true);
        }

        public IReadOnlyList<string> GetHistory()
        {
            lock (_sync)
            {
                var list = new List<string>(_history.Count);
                foreach (string item in _history)
                {
                    list.Add(item);
                }
                return list;
            }
        }

        public void Dispose()
        {
            _queue.ClearQueue();
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                CleanupNativeLocked();
            }
        }

        private bool EmitOutputToNative(string cleaned, bool interrupt)
        {
            lock (_sync)
            {
                RecordHistoryLocked(cleaned);
                LeaveUiaIfNobodyListensLocked();

                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                byte[] utf8 = PrismNative.ToUtf8NullTerminated(cleaned);
                PrismError err = InvokeOutputOrSpeakLocked(utf8, interrupt);

                if (ShouldRecoverLocked(err))
                {
                    _log?.Invoke($"PrismSpeechService: backend error {err}; re-acquiring backend.");
                    FreeBackendLocked();
                    if (AcquireBestBackendLocked())
                    {
                        err = InvokeOutputOrSpeakLocked(utf8, interrupt);
                    }
                }

                if (err == PrismError.Ok)
                {
                    _lastNativeEmittedText = cleaned;
                    _lastNativeEmitTimestampMs = CurrentClockMs();
                }

                return err == PrismError.Ok;
            }
        }

        private bool StopNativeOnly()
        {
            lock (_sync)
            {
                _lastNativeEmittedText = null;
                _lastNativeEmitTimestampMs = long.MinValue;

                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                PrismError err = PrismNative.prism_backend_stop(_backend);
                if (ShouldRecoverLocked(err))
                {
                    FreeBackendLocked();
                    AcquireBestBackendLocked();
                    return false;
                }

                return err == PrismError.Ok || err == PrismError.NotImplemented || err == PrismError.NotSpeaking;
            }
        }

        private PrismError InvokeOutputOrSpeakLocked(byte[] utf8, bool interrupt)
        {
            return InvokeOutputOrSpeakLocked(_backend, _features, utf8, interrupt);
        }

        private static PrismError InvokeOutputOrSpeakLocked(
            IntPtr backend, PrismBackendFeature features, byte[] utf8, bool interrupt)
        {
            if ((features & PrismBackendFeature.SupportsOutput) != 0)
            {
                PrismError err = PrismNative.prism_backend_output(backend, utf8, interrupt);
                if (err != PrismError.NotImplemented)
                {
                    return err;
                }
            }

            return PrismNative.prism_backend_speak(backend, utf8, interrupt);
        }

        private bool AcquireBestBackendLocked()
        {
            if (_context == IntPtr.Zero)
            {
                return false;
            }

            // 1. Try Prism's automatic priority order (NVDA, JAWS, ZoomText, etc., then OneCore/SAPI).
            IntPtr best = PrismNative.prism_registry_create_best(_context);
            PrismBackendFeature bestFeatures = PrismBackendFeature.None;
            if (best != IntPtr.Zero)
            {
                bestFeatures = (PrismBackendFeature)PrismNative.prism_backend_get_features(best);
                string bestName = PrismNative.PtrToUtf8String(PrismNative.prism_backend_name(best));
                if ((bestFeatures & PrismBackendFeature.IsScreenReader) != 0 || IsKnownScreenReaderName(bestName))
                {
                    SetActiveBackendLocked(best, bestFeatures);
                    return true;
                }
            }

            // 2. Explicitly probe UIA (prism_registry_create_best skips it).
            IntPtr uia = TryCreateUiaLocked();
            if (uia != IntPtr.Zero)
            {
                if (best != IntPtr.Zero)
                {
                    PrismNative.prism_backend_free(best);
                }

                var uiaFeatures = (PrismBackendFeature)PrismNative.prism_backend_get_features(uia);
                SetActiveBackendLocked(uia, uiaFeatures);
                return true;
            }

            // 3. Keep best speech engine if create_best found one (e.g. OneCore or SAPI) and it's not NoSpeech/Clipboard.
            if (best != IntPtr.Zero &&
                (bestFeatures & (PrismBackendFeature.IsSpeechEngine | PrismBackendFeature.SupportsSpeak)) != 0)
            {
                SetActiveBackendLocked(best, bestFeatures);
                return true;
            }

            if (best != IntPtr.Zero)
            {
                PrismNative.prism_backend_free(best);
            }

            // 4. Explicit fallback to OneCore then SAPI.
            IntPtr oneCore = TryCreateAndInitExplicitLocked(PrismNative.BackendOneCore, requireRuntimeSupported: false);
            if (oneCore != IntPtr.Zero)
            {
                SetActiveBackendLocked(oneCore, (PrismBackendFeature)PrismNative.prism_backend_get_features(oneCore));
                return true;
            }

            IntPtr sapi = TryCreateAndInitExplicitLocked(PrismNative.BackendSapi, requireRuntimeSupported: false);
            if (sapi != IntPtr.Zero)
            {
                SetActiveBackendLocked(sapi, (PrismBackendFeature)PrismNative.prism_backend_get_features(sapi));
                return true;
            }

            _backend = IntPtr.Zero;
            _features = PrismBackendFeature.None;
            _activeBackendName = "None";
            return false;
        }

        private IntPtr TryCreateAndInitExplicitLocked(ulong backendId, bool requireRuntimeSupported)
        {
            if (!PrismNative.prism_registry_exists(_context, backendId))
            {
                return IntPtr.Zero;
            }

            IntPtr candidate = PrismNative.prism_registry_create(_context, backendId);
            if (candidate == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            if (requireRuntimeSupported)
            {
                var features = (PrismBackendFeature)PrismNative.prism_backend_get_features(candidate);
                if ((features & PrismBackendFeature.IsSupportedAtRuntime) == 0)
                {
                    PrismNative.prism_backend_free(candidate);
                    return IntPtr.Zero;
                }
            }

            PrismError err = PrismNative.prism_backend_initialize(candidate);
            if (err == PrismError.Ok || err == PrismError.AlreadyInitialized)
            {
                return candidate;
            }

            PrismNative.prism_backend_free(candidate);
            return IntPtr.Zero;
        }

        private IntPtr TryCreateUiaLocked()
        {
            if (!UiaRoute.IsReadOnThisWindows()) return IntPtr.Zero;

            IntPtr uia = TryCreateAndInitExplicitLocked(PrismNative.BackendUia, requireRuntimeSupported: true);
            if (uia != IntPtr.Zero) UiaRoute.ShowMessageWindow();
            return uia;
        }

        /// <summary>Narrator does not report itself to Windows as a screen reader, but it holds this mutex.</summary>
        private static bool IsNarratorRunning()
        {
            try
            {
                if (!Mutex.TryOpenExisting("NarratorRunning", out Mutex? narrator)) return false;
                narrator.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>Prism reports UIA as supported while Windows knows of a screen reader and someone listens.</summary>
        private bool IsAnyScreenReaderListeningLocked()
        {
            if (_context == IntPtr.Zero || !PrismNative.prism_registry_exists(_context, PrismNative.BackendUia)) return false;

            IntPtr uia = PrismNative.prism_registry_create(_context, PrismNative.BackendUia);
            if (uia == IntPtr.Zero) return false;

            var features = (PrismBackendFeature)PrismNative.prism_backend_get_features(uia);
            PrismNative.prism_backend_free(uia);
            return (features & PrismBackendFeature.IsSupportedAtRuntime) != 0;
        }

        private void SetActiveBackendLocked(IntPtr backend, PrismBackendFeature features)
        {
            _backend = backend;
            _features = features;
            _activeBackendName = PrismNative.PtrToUtf8String(PrismNative.prism_backend_name(backend));
            if (string.IsNullOrEmpty(_activeBackendName))
            {
                _activeBackendName = "Unknown";
            }
        }

        private void FreeBackendLocked()
        {
            if (_backend != IntPtr.Zero)
            {
                try
                {
                    PrismNative.prism_backend_stop(_backend);
                }
                catch
                {
                    // Ignore stop failures during teardown
                }

                PrismNative.prism_backend_free(_backend);
                _backend = IntPtr.Zero;
                _features = PrismBackendFeature.None;
                _activeBackendName = "None";
            }
        }

        private void CleanupNativeLocked()
        {
            _lastNativeEmittedText = null;
            _lastNativeEmitTimestampMs = long.MinValue;
            FreeBackendLocked();
            if (_context != IntPtr.Zero)
            {
                PrismNative.prism_shutdown(_context);
                _context = IntPtr.Zero;
            }
        }

        private void RecordHistoryLocked(string utterance)
        {
            if (_history.Last != null && string.Equals(_history.Last.Value, utterance, StringComparison.Ordinal))
            {
                return;
            }

            _history.AddLast(utterance);
            while (_history.Count > _historyCapacity)
            {
                _history.RemoveFirst();
            }
        }

        private bool IsActiveBackendSupportedNowLocked()
        {
            var features = (PrismBackendFeature)PrismNative.prism_backend_get_features(_backend);
            return (features & PrismBackendFeature.IsSupportedAtRuntime) != 0;
        }

        private bool IsScreenReaderBackendLocked()
        {
            if (_backend == IntPtr.Zero)
            {
                return false;
            }

            if ((_features & PrismBackendFeature.IsScreenReader) != 0)
            {
                return true;
            }

            return IsKnownScreenReaderName(_activeBackendName);
        }

        /// <summary>
        /// True while speech goes through UIA, the general route. Windows already reports a screen reader while NVDA or
        /// JAWS is still starting, so UIA may only be a stop on the way to them.
        /// </summary>
        public bool IsGeneralScreenReaderRoute
        {
            get
            {
                lock (_sync)
                {
                    return IsGeneralScreenReaderRouteLocked();
                }
            }
        }

        private bool IsGeneralScreenReaderRouteLocked()
        {
            return _backend != IntPtr.Zero && string.Equals(_activeBackendName, "UIA", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// UIA takes a message without an error even when nobody listens, for example after the screen reader was closed.
        /// So look before each message, and use the Windows voice again when nobody does.
        /// </summary>
        private void LeaveUiaIfNobodyListensLocked()
        {
            if (!IsGeneralScreenReaderRouteLocked() || IsActiveBackendSupportedNowLocked()) return;

            _log?.Invoke("PrismSpeechService: no screen reader listens on UIA any more; choosing the voice again.");
            FreeBackendLocked();
            AcquireBestBackendLocked();
        }

        private bool TryMoveFromUiaToDirectScreenReaderLocked()
        {
            foreach (ulong id in new[] { PrismNative.BackendNvda, PrismNative.BackendJaws })
            {
                IntPtr direct = TryCreateAndInitExplicitLocked(id, requireRuntimeSupported: true);
                if (direct == IntPtr.Zero)
                {
                    continue;
                }

                var features = (PrismBackendFeature)PrismNative.prism_backend_get_features(direct);
                string? inFlight = CaptureInFlightUtteranceLocked();
                if (!string.IsNullOrEmpty(inFlight))
                {
                    // Interrupt, so that text the screen reader may already be reading through UIA is not read twice.
                    PrismError err = InvokeOutputOrSpeakLocked(
                        direct, features, PrismNative.ToUtf8NullTerminated(inFlight!), interrupt: true);
                    if (err != PrismError.Ok)
                    {
                        // It answers but cannot speak yet. Stay on UIA and look again in a few seconds.
                        PrismNative.prism_backend_free(direct);
                        continue;
                    }
                }

                FreeBackendLocked();
                SetActiveBackendLocked(direct, features);
                _log?.Invoke($"PrismSpeechService: moved from UIA to '{_activeBackendName}'.");
                return true;
            }

            return false;
        }

        private static bool IsKnownScreenReaderName(string? backendName)
        {
            if (string.IsNullOrWhiteSpace(backendName))
            {
                return false;
            }

            for (int i = 0; i < DedicatedScreenReaderBackendNames.Length; i++)
            {
                if (backendName!.IndexOf(DedicatedScreenReaderBackendNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryUpgradeToScreenReaderWithoutStoppingLocked()
        {
            if (_context == IntPtr.Zero)
            {
                return false;
            }

            IntPtr candidate = PrismNative.prism_registry_create_best(_context);
            if (candidate != IntPtr.Zero)
            {
                var features = (PrismBackendFeature)PrismNative.prism_backend_get_features(candidate);
                string name = PrismNative.PtrToUtf8String(PrismNative.prism_backend_name(candidate));
                if ((features & PrismBackendFeature.IsScreenReader) != 0 || IsKnownScreenReaderName(name))
                {
                    SwapAndReplayIfInterruptedLocked(candidate, features, "screen reader");
                    return true;
                }

                PrismNative.prism_backend_free(candidate);
            }

            IntPtr uia = TryCreateUiaLocked();
            if (uia != IntPtr.Zero)
            {
                var uiaFeatures = (PrismBackendFeature)PrismNative.prism_backend_get_features(uia);
                SwapAndReplayIfInterruptedLocked(uia, uiaFeatures, "UIA screen reader");
                return true;
            }

            return false;
        }

        private void SwapAndReplayIfInterruptedLocked(IntPtr newBackend, PrismBackendFeature newFeatures, string kindLabel)
        {
            string? inFlight = CaptureInFlightUtteranceLocked();
            FreeBackendLocked();
            SetActiveBackendLocked(newBackend, newFeatures);
            _log?.Invoke($"PrismSpeechService: upgraded fallback backend to {kindLabel} '{_activeBackendName}'.");

            if (!string.IsNullOrEmpty(inFlight))
            {
                byte[] utf8 = PrismNative.ToUtf8NullTerminated(inFlight!);
                PrismError err = InvokeOutputOrSpeakLocked(utf8, interrupt: false);
                if (err == PrismError.Ok)
                {
                    _lastNativeEmittedText = inFlight;
                    _lastNativeEmitTimestampMs = CurrentClockMs();
                }
                _log?.Invoke($"PrismSpeechService: replayed in-flight utterance on upgraded backend '{_activeBackendName}' (result={err}).");
            }
        }

        private string? CaptureInFlightUtteranceLocked()
        {
            if (string.IsNullOrEmpty(_lastNativeEmittedText) || _backend == IntPtr.Zero)
            {
                return null;
            }

            if ((_features & PrismBackendFeature.SupportsIsSpeaking) != 0)
            {
                try
                {
                    if (PrismNative.prism_backend_is_speaking(_backend, out bool speaking) == PrismError.Ok && speaking)
                    {
                        return _lastNativeEmittedText;
                    }
                }
                catch
                {
                    // Fall through to timestamp check.
                }
            }

            if (_lastNativeEmitTimestampMs != long.MinValue)
            {
                long elapsed = CurrentClockMs() - _lastNativeEmitTimestampMs;
                if (elapsed >= 0 && elapsed <= UpgradeReplayWindowMs)
                {
                    return _lastNativeEmittedText;
                }
            }

            return null;
        }

        private static long CurrentClockMs()
        {
            return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        }

        private const long UnclearErrorRetryMs = 3000;
        private long _lastUnclearErrorRecoveryMs = -UnclearErrorRetryMs;

        private bool ShouldRecoverLocked(PrismError err)
        {
            if (err == PrismError.BackendNotAvailable ||
                err == PrismError.NotInitialized ||
                err == PrismError.BackendEnteredUndefinedState)
            {
                return true;
            }

            // These do not say whether the screen reader is gone, so look for a working voice again, but not on every message.
            if (err != PrismError.SpeakFailure && err != PrismError.Internal && err != PrismError.Unknown)
            {
                return false;
            }

            long now = CurrentClockMs();
            if (now - _lastUnclearErrorRecoveryMs < UnclearErrorRetryMs) return false;
            _lastUnclearErrorRecoveryMs = now;
            return true;
        }
    }
}
