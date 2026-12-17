using System;
using System.Collections.Generic;
using System.Diagnostics;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// Speech dispatch priority levels for <see cref="SpeechQueue"/> and <see cref="ISpeechBackend"/>.
    /// </summary>
    public enum SpeechPriority
    {
        /// <summary>
        /// Queues the utterance without interrupting current speech.
        /// Consecutive <see cref="Queued"/> utterances arriving in the same burst/frame are combined
        /// cleanly using language-aware sentence joining when flushed so important startup, transition,
        /// and popup speech is never cut off.
        /// </summary>
        Queued = 0,

        /// <summary>
        /// Clears any pending queued utterances and speaks immediately with interrupt.
        /// Intended for responsive user navigation and standard hotkey feedback.
        /// </summary>
        Interrupt = 1,

        /// <summary>
        /// Urgent/high-priority announcement: clears pending queued items, bypasses rapid-duplicate
        /// suppression, and speaks immediately with interrupt.
        /// </summary>
        High = 2
    }

    /// <summary>
    /// Thread-safe, language-aware speech queue that coalesces same-frame queued bursts,
    /// prevents startup/transition/popup speech cut-offs, suppresses rapid identical duplicates,
    /// and cleanly cancels pending utterances on Interrupt, High, ClearQueue, or Stop.
    /// </summary>
    public sealed class SpeechQueue
    {
        public const int DefaultDuplicateSuppressionMs = 250;
        public const int DefaultMaxPendingItems = 32;

        private readonly object _lock = new object();
        private readonly List<string> _pending = new List<string>();
        private readonly Func<string, bool, bool> _emit;
        private readonly Func<bool>? _stop;
        private readonly Func<string>? _languageCodeProvider;
        private readonly Func<long> _clockMsProvider;
        private readonly int _maxPendingItems;

        private string _languageCode = "en";
        private int _duplicateSuppressionMs;
        private string? _lastDispatchedText;
        private long _lastDispatchedTimestampMs = long.MinValue;
        private bool _holdEmission;
        private string? _heldInterruptText;

        public SpeechQueue(
            Func<string, bool, bool> emit,
            Func<bool>? stop = null,
            Func<string>? languageCodeProvider = null,
            Func<long>? clockMsProvider = null,
            int duplicateSuppressionMs = DefaultDuplicateSuppressionMs,
            int maxPendingItems = DefaultMaxPendingItems)
        {
            _emit = emit ?? throw new ArgumentNullException(nameof(emit));
            _stop = stop;
            _languageCodeProvider = languageCodeProvider;
            _clockMsProvider = clockMsProvider ?? DefaultClockMs;
            _duplicateSuppressionMs = duplicateSuppressionMs >= 0 ? duplicateSuppressionMs : DefaultDuplicateSuppressionMs;
            _maxPendingItems = maxPendingItems > 0 ? maxPendingItems : DefaultMaxPendingItems;
        }

        public int PendingCount
        {
            get
            {
                lock (_lock)
                {
                    return _pending.Count;
                }
            }
        }

        public string? LastDispatchedText
        {
            get
            {
                lock (_lock)
                {
                    return _lastDispatchedText;
                }
            }
        }

        public bool IsEmissionHeld
        {
            get
            {
                lock (_lock)
                {
                    return _holdEmission;
                }
            }
        }

        public bool HasHeldUtterance
        {
            get
            {
                lock (_lock)
                {
                    return !string.IsNullOrEmpty(_heldInterruptText) || _pending.Count > 0;
                }
            }
        }

        public int DuplicateSuppressionMs
        {
            get
            {
                lock (_lock)
                {
                    return _duplicateSuppressionMs;
                }
            }
            set
            {
                lock (_lock)
                {
                    _duplicateSuppressionMs = value >= 0 ? value : 0;
                }
            }
        }

        public string LanguageCode
        {
            get
            {
                Func<string?>? provider;
                string fallback;
                lock (_lock)
                {
                    provider = _languageCodeProvider;
                    fallback = _languageCode;
                }
                return provider != null ? (provider() ?? fallback) : fallback;
            }
            set
            {
                lock (_lock)
                {
                    _languageCode = string.IsNullOrWhiteSpace(value) ? "en" : value.Trim();
                }
            }
        }

        /// <summary>
        /// Enqueues or immediately dispatches an utterance according to <paramref name="priority"/>.
        /// For <see cref="SpeechPriority.Queued"/>, returns true when accepted into the pending queue.
        /// For <see cref="SpeechPriority.Interrupt"/> and <see cref="SpeechPriority.High"/>, clears the queue
        /// and emits immediately, returning the emit result.
        /// </summary>
        public bool Enqueue(string? text, SpeechPriority priority = SpeechPriority.Queued, string? langCode = null, bool allowDuplicate = false)
        {
            string lang = ResolveLanguageCode(langCode);
            string cleaned = TextSanitizer.NormalizeForSpeech(text, lang);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_lock)
            {
                long nowMs = _clockMsProvider();

                if (priority == SpeechPriority.Queued)
                {
                    if (!allowDuplicate)
                    {
                        if (_pending.Count > 0 &&
                            string.Equals(_pending[_pending.Count - 1], cleaned, StringComparison.Ordinal))
                        {
                            return false;
                        }

                        if (_pending.Count == 0 && string.IsNullOrEmpty(_heldInterruptText) && IsRapidDuplicateLocked(cleaned, nowMs))
                        {
                            return false;
                        }
                    }

                    if (_pending.Count >= _maxPendingItems)
                    {
                        _pending.RemoveAt(0);
                    }

                    _pending.Add(cleaned);
                    return true;
                }

                // Interrupt or High: clear any pending queued items so stale speech never plays after.
                _pending.Clear();

                if (priority == SpeechPriority.Interrupt && !allowDuplicate)
                {
                    if (_holdEmission && string.Equals(_heldInterruptText, cleaned, StringComparison.Ordinal))
                    {
                        return false;
                    }
                    if (!_holdEmission && IsRapidDuplicateLocked(cleaned, nowMs))
                    {
                        return false;
                    }
                }

                if (_holdEmission)
                {
                    _heldInterruptText = cleaned;
                    return true;
                }

                _heldInterruptText = null;
                return EmitLocked(cleaned, interrupt: true, nowMs);
            }
        }

        /// <summary>
        /// Direct output helper matching <see cref="ISpeechBackend.Output(string, bool)"/>.
        /// When <paramref name="interrupt"/> is true, clears pending items and speaks immediately.
        /// When <paramref name="interrupt"/> is false, joins any pending queued items with this utterance
        /// and speaks immediately without interrupting current speech.
        /// </summary>
        public bool Output(string? text, bool interrupt = true, string? langCode = null, bool allowDuplicate = false)
        {
            if (interrupt)
            {
                return Enqueue(text, allowDuplicate ? SpeechPriority.High : SpeechPriority.Interrupt, langCode, allowDuplicate);
            }

            string lang = ResolveLanguageCode(langCode);
            string cleaned = TextSanitizer.NormalizeForSpeech(text, lang);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_lock)
            {
                long nowMs = _clockMsProvider();

                if (_holdEmission)
                {
                    if (!allowDuplicate && _pending.Count > 0 &&
                        string.Equals(_pending[_pending.Count - 1], cleaned, StringComparison.Ordinal))
                    {
                        return false;
                    }
                    if (_pending.Count >= _maxPendingItems)
                    {
                        _pending.RemoveAt(0);
                    }
                    _pending.Add(cleaned);
                    return true;
                }

                if (_pending.Count > 0)
                {
                    if (allowDuplicate || !string.Equals(_pending[_pending.Count - 1], cleaned, StringComparison.Ordinal))
                    {
                        if (_pending.Count >= _maxPendingItems)
                        {
                            _pending.RemoveAt(0);
                        }
                        _pending.Add(cleaned);
                    }

                    return FlushPendingLocked(lang, nowMs);
                }

                if (!allowDuplicate && IsRapidDuplicateLocked(cleaned, nowMs))
                {
                    return false;
                }

                return EmitLocked(cleaned, interrupt: false, nowMs);
            }
        }

        /// <summary>
        /// Temporarily holds native speech emission (for example, across a brief synthetic Escape
        /// auto-dismiss of Steam Overlay) so screen readers do not cancel in-flight navigation speech.
        /// While held, Interrupt/High calls keep only the newest utterance and Queued items wait until
        /// <see cref="EndEmissionHold"/> releases them cleanly.
        /// </summary>
        public void BeginEmissionHold()
        {
            lock (_lock)
            {
                _holdEmission = true;
            }
        }

        /// <summary>
        /// Releases an active emission hold and dispatches any held Interrupt/High and/or Queued
        /// utterances cleanly.
        /// </summary>
        public bool EndEmissionHold(string? langCode = null)
        {
            string lang = ResolveLanguageCode(langCode);
            lock (_lock)
            {
                _holdEmission = false;
                long nowMs = _clockMsProvider();
                bool emitted = false;

                if (!string.IsNullOrEmpty(_heldInterruptText))
                {
                    string held = _heldInterruptText!;
                    _heldInterruptText = null;
                    emitted = EmitLocked(held, interrupt: true, nowMs);
                }

                if (_pending.Count > 0)
                {
                    if (FlushPendingLocked(lang, nowMs))
                    {
                        emitted = true;
                    }
                }

                return emitted;
            }
        }

        /// <summary>
        /// Returns the most recently dispatched utterance if it was emitted within
        /// <paramref name="maxAgeMs"/> milliseconds; otherwise returns null.
        /// </summary>
        public string? GetRecentDispatchedText(long maxAgeMs)
        {
            if (maxAgeMs < 0)
            {
                return null;
            }

            lock (_lock)
            {
                if (string.IsNullOrEmpty(_lastDispatchedText) || _lastDispatchedTimestampMs == long.MinValue)
                {
                    return null;
                }

                long elapsed = _clockMsProvider() - _lastDispatchedTimestampMs;
                if (elapsed >= 0 && elapsed <= maxAgeMs)
                {
                    return _lastDispatchedText;
                }

                return null;
            }
        }

        /// <summary>
        /// Stages an interrupted utterance for replay when <see cref="EndEmissionHold"/> completes,
        /// only if emission is currently held and no newer utterance is already waiting.
        /// </summary>
        public bool StageReplayDuringHold(string? text, string? langCode = null)
        {
            string lang = ResolveLanguageCode(langCode);
            string cleaned = TextSanitizer.NormalizeForSpeech(text, lang);
            if (cleaned.Length == 0)
            {
                return false;
            }

            lock (_lock)
            {
                if (!_holdEmission || !string.IsNullOrEmpty(_heldInterruptText) || _pending.Count > 0)
                {
                    return false;
                }

                _heldInterruptText = cleaned;
                return true;
            }
        }

        /// <summary>
        /// Combines all pending <see cref="SpeechPriority.Queued"/> items using language-aware sentence joining
        /// and emits them as a single non-interrupting utterance.
        /// </summary>
        public bool FlushPending(string? langCode = null)
        {
            string lang = ResolveLanguageCode(langCode);
            lock (_lock)
            {
                if (_holdEmission || _pending.Count == 0)
                {
                    return false;
                }

                long nowMs = _clockMsProvider();
                return FlushPendingLocked(lang, nowMs);
            }
        }

        /// <summary>
        /// Discards all pending queued utterances without stopping currently playing speech.
        /// </summary>
        public void ClearQueue()
        {
            lock (_lock)
            {
                _pending.Clear();
                _heldInterruptText = null;
            }
        }

        /// <summary>
        /// Immediately clears all pending queued utterances, resets duplicate suppression state,
        /// and invokes the underlying speech stop delegate.
        /// </summary>
        public bool Stop()
        {
            lock (_lock)
            {
                _pending.Clear();
                _heldInterruptText = null;
                _holdEmission = false;
                _lastDispatchedText = null;
                _lastDispatchedTimestampMs = long.MinValue;
                return _stop != null && _stop();
            }
        }

        private bool FlushPendingLocked(string lang, long nowMs)
        {
            if (_pending.Count == 0)
            {
                return false;
            }

            string[] batch = _pending.ToArray();
            _pending.Clear();

            string combined = TextSanitizer.JoinSentences(lang, batch);
            if (combined.Length == 0)
            {
                return false;
            }

            return EmitLocked(combined, interrupt: false, nowMs);
        }

        private bool EmitLocked(string text, bool interrupt, long nowMs)
        {
            _lastDispatchedText = text;
            _lastDispatchedTimestampMs = nowMs;
            return _emit(text, interrupt);
        }

        private bool IsRapidDuplicateLocked(string text, long nowMs)
        {
            if (_duplicateSuppressionMs <= 0 || _lastDispatchedText == null || _lastDispatchedTimestampMs == long.MinValue)
            {
                return false;
            }

            if (!string.Equals(_lastDispatchedText, text, StringComparison.Ordinal))
            {
                return false;
            }

            long elapsed = nowMs - _lastDispatchedTimestampMs;
            return elapsed >= 0 && elapsed < _duplicateSuppressionMs;
        }

        private string ResolveLanguageCode(string? overrideLangCode = null)
        {
            if (!string.IsNullOrWhiteSpace(overrideLangCode))
            {
                return overrideLangCode!.Trim();
            }

            if (_languageCodeProvider != null)
            {
                string? provided = _languageCodeProvider();
                if (!string.IsNullOrWhiteSpace(provided))
                {
                    return provided!;
                }
            }

            lock (_lock)
            {
                return _languageCode;
            }
        }

        private static long DefaultClockMs()
        {
            return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        }
    }
}
