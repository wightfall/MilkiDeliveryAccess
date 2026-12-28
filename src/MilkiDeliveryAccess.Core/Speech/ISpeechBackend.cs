using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// High-level screen reader and TTS speech abstraction implemented by PrismSpeechService
    /// and mockable in automated unit tests.
    /// </summary>
    public interface ISpeechBackend : IDisposable
    {
        string ActiveBackendName { get; }
        bool IsAvailable { get; }
        bool IsScreenReaderBackend { get; }

        /// <summary>
        /// True when a screen reader reads windows and controls by itself, also when it cannot read the mod's messages and
        /// they use the Windows voice, as with Narrator.
        /// </summary>
        bool IsScreenReaderRunning { get; }

        string? LastSpokenText { get; }

        bool Initialize(string? dllSearchDir = null);
        bool RefreshBackend();
        bool RefreshBackend(bool onlyIfUnavailableOrFallback);
        bool Speak(string text, bool interrupt = true);
        bool Braille(string text);
        bool Output(string text, bool interrupt = true);
        bool Enqueue(string text, SpeechPriority priority = SpeechPriority.Queued, string? langCode = null);
        bool FlushPending(string? langCode = null);
        void ClearQueue();
        bool Stop();
        bool RepeatLast();
        IReadOnlyList<string> GetHistory();
    }
}
