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
        string? LastSpokenText { get; }

        bool Initialize(string? dllSearchDir = null);
        bool RefreshBackend();
        bool Speak(string text, bool interrupt = true);
        bool Braille(string text);
        bool Output(string text, bool interrupt = true);
        bool Stop();
        bool RepeatLast();
        IReadOnlyList<string> GetHistory();
    }
}
