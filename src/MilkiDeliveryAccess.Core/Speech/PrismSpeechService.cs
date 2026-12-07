using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// Thread-safe managed wrapper around Prism v0.18.4 (prism.dll).
    /// Handles automatic screen reader selection, Windows Narrator (UIA) explicit probing,
    /// OneCore/SAPI fallback, runtime recovery on screen reader restart, and utterance history.
    /// Gracefully degrades to a no-op when prism.dll is absent (e.g. headless CI).
    /// </summary>
    public sealed class PrismSpeechService : ISpeechBackend
    {
        public const int DefaultHistoryCapacity = 30;

        private readonly object _sync = new object();
        private readonly LinkedList<string> _history = new LinkedList<string>();
        private readonly int _historyCapacity;
        private readonly Action<string>? _log;

        private IntPtr _context = IntPtr.Zero;
        private IntPtr _backend = IntPtr.Zero;
        private PrismBackendFeature _features = PrismBackendFeature.None;
        private string _activeBackendName = "None";
        private string? _dllSearchDir;
        private bool _disposed;

        public PrismSpeechService(int historyCapacity = DefaultHistoryCapacity, Action<string>? log = null)
        {
            _historyCapacity = historyCapacity > 0 ? historyCapacity : DefaultHistoryCapacity;
            _log = log;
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
                    return (_features & PrismBackendFeature.IsScreenReader) != 0;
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

                FreeBackendLocked();
                return AcquireBestBackendLocked();
            }
        }

        public bool Output(string text, bool interrupt = true)
        {
            string cleaned = TextSanitizer.Sanitize(text, collapseNewlines: true);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_sync)
            {
                RecordHistoryLocked(cleaned);

                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                byte[] utf8 = PrismNative.ToUtf8NullTerminated(cleaned);
                PrismError err = InvokeOutputOrSpeakLocked(utf8, interrupt);

                if (ShouldRecover(err))
                {
                    _log?.Invoke($"PrismSpeechService: backend error {err}; re-acquiring backend.");
                    FreeBackendLocked();
                    if (AcquireBestBackendLocked())
                    {
                        err = InvokeOutputOrSpeakLocked(utf8, interrupt);
                    }
                }

                return err == PrismError.Ok;
            }
        }

        public bool Speak(string text, bool interrupt = true)
        {
            string cleaned = TextSanitizer.Sanitize(text, collapseNewlines: true);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_sync)
            {
                RecordHistoryLocked(cleaned);

                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                byte[] utf8 = PrismNative.ToUtf8NullTerminated(cleaned);
                PrismError err = PrismNative.prism_backend_speak(_backend, utf8, interrupt);

                if (ShouldRecover(err))
                {
                    FreeBackendLocked();
                    if (AcquireBestBackendLocked())
                    {
                        err = PrismNative.prism_backend_speak(_backend, utf8, interrupt);
                    }
                }

                return err == PrismError.Ok;
            }
        }

        public bool Braille(string text)
        {
            string cleaned = TextSanitizer.Sanitize(text, collapseNewlines: true);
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
            lock (_sync)
            {
                if (_disposed || _backend == IntPtr.Zero)
                {
                    return false;
                }

                PrismError err = PrismNative.prism_backend_stop(_backend);
                if (ShouldRecover(err))
                {
                    FreeBackendLocked();
                    AcquireBestBackendLocked();
                    return false;
                }

                return err == PrismError.Ok || err == PrismError.NotImplemented || err == PrismError.NotSpeaking;
            }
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

            return Output(last!, interrupt: true);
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

        private PrismError InvokeOutputOrSpeakLocked(byte[] utf8, bool interrupt)
        {
            if ((_features & PrismBackendFeature.SupportsOutput) != 0)
            {
                PrismError err = PrismNative.prism_backend_output(_backend, utf8, interrupt);
                if (err != PrismError.NotImplemented)
                {
                    return err;
                }
            }

            return PrismNative.prism_backend_speak(_backend, utf8, interrupt);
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
                if ((bestFeatures & PrismBackendFeature.IsScreenReader) != 0)
                {
                    SetActiveBackendLocked(best, bestFeatures);
                    return true;
                }
            }

            // 2. Explicitly probe UIA for Windows Narrator (prism_registry_create_best skips UIA).
            IntPtr uia = TryCreateAndInitExplicitLocked(PrismNative.BackendUia, requireRuntimeSupported: true);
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

        private static bool ShouldRecover(PrismError err)
        {
            return err == PrismError.BackendNotAvailable ||
                   err == PrismError.NotInitialized ||
                   err == PrismError.BackendEnteredUndefinedState;
        }
    }
}
