using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MilkiDeliveryAccess.Core.Speech;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace MilkiDeliveryAccess.Tests
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class TestPriorityAttribute : Attribute
    {
        public int Priority { get; }
        public TestPriorityAttribute(int priority) => Priority = priority;
    }

    public sealed class PriorityOrderer : ITestCaseOrderer
    {
        public IEnumerable<TTestCase> OrderTestCases<TTestCase>(IEnumerable<TTestCase> testCases)
            where TTestCase : ITestCase
        {
            string assemblyName = typeof(TestPriorityAttribute).AssemblyQualifiedName!;
            return testCases.OrderBy(tc =>
            {
                var attr = tc.TestMethod.Method.GetCustomAttributes(assemblyName).FirstOrDefault();
                return attr?.GetNamedArgument<int>(nameof(TestPriorityAttribute.Priority)) ?? 0;
            }).ThenBy(tc => tc.TestMethod.Method.Name, StringComparer.Ordinal);
        }
    }

    [CollectionDefinition("PrismNative", DisableParallelization = true)]
    public sealed class PrismNativeCollectionDefinition
    {
    }

    public sealed class PrismAbiTests
    {
        [Fact]
        public void PrismConfig_Layout_MatchesWin64AbiSpec()
        {
            if (IntPtr.Size != 8)
            {
                // Struct layout is explicitly specified for Windows x64 (64-bit pointers).
                return;
            }

            Assert.Equal(56, Marshal.SizeOf<PrismConfig>());
            Assert.Equal(0, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.Version)).ToInt32());
            Assert.Equal(8, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.Registry)).ToInt32());
            Assert.Equal(16, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityCallback)).ToInt32());
            Assert.Equal(24, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityUserdata)).ToInt32());
            Assert.Equal(32, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityPollIntervalMs)).ToInt32());
            Assert.Equal(36, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityDebounceSamples)).ToInt32());
            Assert.Equal(40, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityBackoffMaxMs)).ToInt32());
            Assert.Equal(44, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityAutoPowerManage)).ToInt32());
            Assert.Equal(48, Marshal.OffsetOf<PrismConfig>(nameof(PrismConfig.AvailabilityBaselineCallback)).ToInt32());
            Assert.Equal((byte)4, PrismNative.ConfigVersion);
            Assert.Equal("prism", PrismNative.DllName);
        }

        [Fact]
        public void PrismError_EnumValues_MatchPrism0184Header()
        {
            Assert.Equal(0, (int)PrismError.Ok);
            Assert.Equal(1, (int)PrismError.NotInitialized);
            Assert.Equal(2, (int)PrismError.InvalidParam);
            Assert.Equal(3, (int)PrismError.NotImplemented);
            Assert.Equal(4, (int)PrismError.NoVoices);
            Assert.Equal(5, (int)PrismError.VoiceNotFound);
            Assert.Equal(6, (int)PrismError.SpeakFailure);
            Assert.Equal(7, (int)PrismError.MemoryFailure);
            Assert.Equal(8, (int)PrismError.RangeOutOfBounds);
            Assert.Equal(9, (int)PrismError.Internal);
            Assert.Equal(10, (int)PrismError.NotSpeaking);
            Assert.Equal(11, (int)PrismError.NotPaused);
            Assert.Equal(12, (int)PrismError.AlreadyPaused);
            Assert.Equal(13, (int)PrismError.InvalidUtf8);
            Assert.Equal(14, (int)PrismError.InvalidOperation);
            Assert.Equal(15, (int)PrismError.AlreadyInitialized);
            Assert.Equal(16, (int)PrismError.BackendNotAvailable);
            Assert.Equal(17, (int)PrismError.Unknown);
            Assert.Equal(18, (int)PrismError.InvalidAudioFormat);
            Assert.Equal(19, (int)PrismError.InternalBackendLimitExceeded);
            Assert.Equal(20, (int)PrismError.BackendEnteredUndefinedState);
            Assert.Equal(21, (int)PrismError.LibraryLoadFailed);
            Assert.Equal(22, (int)PrismError.LibraryInvalid);
            Assert.Equal(23, (int)PrismError.IncompatibleAbi);
            Assert.Equal(24, (int)PrismError.Count);
            Assert.Equal(25, Enum.GetValues(typeof(PrismError)).Length);
        }

        [Fact]
        public void PrismLogLevel_EnumValues_MatchPrism0184Header()
        {
            Assert.Equal(0, (int)PrismLogLevel.Trace);
            Assert.Equal(1, (int)PrismLogLevel.Debug);
            Assert.Equal(2, (int)PrismLogLevel.Info);
            Assert.Equal(3, (int)PrismLogLevel.Warn);
            Assert.Equal(4, (int)PrismLogLevel.Error);
            Assert.Equal(5, (int)PrismLogLevel.None);
            Assert.Equal(6, Enum.GetValues(typeof(PrismLogLevel)).Length);
        }

        [Fact]
        public void PrismBackendFeature_Bitmasks_MatchPrism0184Header()
        {
            Assert.Equal(0UL, (ulong)PrismBackendFeature.None);
            Assert.Equal(1UL << 0, (ulong)PrismBackendFeature.IsSupportedAtRuntime);
            // Bit 1 is reserved in Prism v0.18.4
            Assert.Equal(1UL << 2, (ulong)PrismBackendFeature.SupportsSpeak);
            Assert.Equal(1UL << 3, (ulong)PrismBackendFeature.SupportsSpeakToMemory);
            Assert.Equal(1UL << 4, (ulong)PrismBackendFeature.SupportsBraille);
            Assert.Equal(1UL << 5, (ulong)PrismBackendFeature.SupportsOutput);
            Assert.Equal(1UL << 6, (ulong)PrismBackendFeature.SupportsIsSpeaking);
            Assert.Equal(1UL << 7, (ulong)PrismBackendFeature.SupportsStop);
            Assert.Equal(1UL << 8, (ulong)PrismBackendFeature.SupportsPause);
            Assert.Equal(1UL << 9, (ulong)PrismBackendFeature.SupportsResume);
            Assert.Equal(1UL << 10, (ulong)PrismBackendFeature.SupportsSetVolume);
            Assert.Equal(1UL << 11, (ulong)PrismBackendFeature.SupportsGetVolume);
            Assert.Equal(1UL << 12, (ulong)PrismBackendFeature.SupportsSetRate);
            Assert.Equal(1UL << 13, (ulong)PrismBackendFeature.SupportsGetRate);
            Assert.Equal(1UL << 14, (ulong)PrismBackendFeature.SupportsSetPitch);
            Assert.Equal(1UL << 15, (ulong)PrismBackendFeature.SupportsGetPitch);
            Assert.Equal(1UL << 16, (ulong)PrismBackendFeature.SupportsRefreshVoices);
            Assert.Equal(1UL << 17, (ulong)PrismBackendFeature.SupportsCountVoices);
            Assert.Equal(1UL << 18, (ulong)PrismBackendFeature.SupportsGetVoiceName);
            Assert.Equal(1UL << 19, (ulong)PrismBackendFeature.SupportsGetVoiceLanguage);
            Assert.Equal(1UL << 20, (ulong)PrismBackendFeature.SupportsGetVoice);
            Assert.Equal(1UL << 21, (ulong)PrismBackendFeature.SupportsSetVoice);
            Assert.Equal(1UL << 22, (ulong)PrismBackendFeature.SupportsGetChannels);
            Assert.Equal(1UL << 23, (ulong)PrismBackendFeature.SupportsGetSampleRate);
            Assert.Equal(1UL << 24, (ulong)PrismBackendFeature.SupportsGetBitDepth);
            Assert.Equal(1UL << 25, (ulong)PrismBackendFeature.PerformsSilenceTrimmingOnSpeak);
            Assert.Equal(1UL << 26, (ulong)PrismBackendFeature.PerformsSilenceTrimmingOnSpeakToMemory);
            Assert.Equal(1UL << 27, (ulong)PrismBackendFeature.SupportsSpeakSsml);
            Assert.Equal(1UL << 28, (ulong)PrismBackendFeature.SupportsSpeakToMemorySsml);
            Assert.Equal(1UL << 56, (ulong)PrismBackendFeature.IsScreenReader);
            Assert.Equal(1UL << 57, (ulong)PrismBackendFeature.IsSpeechEngine);
            Assert.Equal(1UL << 58, (ulong)PrismBackendFeature.RequiresExplicitSelection);
            Assert.Equal(1UL << 63, (ulong)PrismBackendFeature.MaxBit);
        }

        [Fact]
        public void PrismBackendIds_MatchPrism0184Header()
        {
            Assert.Equal(0UL, PrismNative.BackendInvalid);
            Assert.Equal(0x1D6DF72422CEEE66UL, PrismNative.BackendSapi);
            Assert.Equal(0x28E3429577805C24UL, PrismNative.BackendAvSpeech);
            Assert.Equal(0xCB4897961A754BCBUL, PrismNative.BackendVoiceOver);
            Assert.Equal(0xE3D6F895D949EBFEUL, PrismNative.BackendSpeechDispatcher);
            Assert.Equal(0x89CC19C5C4AC1A56UL, PrismNative.BackendNvda);
            Assert.Equal(0xAC3D60E9BD84B53EUL, PrismNative.BackendJaws);
            Assert.Equal(0x6797D32F0D994CB4UL, PrismNative.BackendOneCore);
            Assert.Equal(0x10AA1FC05A17F96CUL, PrismNative.BackendOrca);
            Assert.Equal(0xD199C175AEEC494BUL, PrismNative.BackendAndroidScreenReader);
            Assert.Equal(0xBC175831BFE4E5CCUL, PrismNative.BackendAndroidTts);
            Assert.Equal(0x3572538D44D44A8FUL, PrismNative.BackendWebSpeech);
            Assert.Equal(0x6238F019DB678F8EUL, PrismNative.BackendUia);
            Assert.Equal(0x3D93C56C9E7F2A2EUL, PrismNative.BackendZdsr);
            Assert.Equal(0xAE439D62DC7B1479UL, PrismNative.BackendZoomText);
            Assert.Equal(0x285ABA1C16F3300FUL, PrismNative.BackendBoyPcReader);
            Assert.Equal(0x344B951962E3B835UL, PrismNative.BackendPcTalker);
            Assert.Equal(0xED4760890B55C2F2UL, PrismNative.BackendSenseReader);
            Assert.Equal(0x8380F2A37B2C3EB6UL, PrismNative.BackendSystemAccess);
            Assert.Equal(0x9120D89908785C13UL, PrismNative.BackendWindowEyes);
            Assert.Equal(0x478B44F14AD3D89CUL, PrismNative.BackendSpiel);
            Assert.Equal(0xD39D872349416B11UL, PrismNative.BackendGdkSpeech);
            Assert.Equal(0x7056908DE8F9F991UL, PrismNative.BackendClipboard);
            Assert.Equal(0xC2C0EAB0BF97A5F0UL, PrismNative.BackendNoSpeech);
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("Hello Milki Delivery!", "Hello Milki Delivery!")]
        [InlineData("สวัสดี มิลกี้ เดลิเวอรี — วันที่ 1", "สวัสดี มิลกี้ เดลิเวอรี — วันที่ 1")]
        public void Utf8MarshalingHelpers_RoundtripEnglishAndThai(string? input, string expected)
        {
            byte[] bytes = PrismNative.ToUtf8NullTerminated(input);
            Assert.NotEmpty(bytes);
            Assert.Equal((byte)0, bytes[bytes.Length - 1]);

            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                string decoded = PrismNative.PtrToUtf8String(ptr);
                Assert.Equal(expected, decoded);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        [Fact]
        public void PtrToUtf8String_ZeroPointer_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, PrismNative.PtrToUtf8String(IntPtr.Zero));
        }
    }

    public sealed class SpeechQueueTests
    {
        [Fact]
        public void Constructor_NullEmit_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new SpeechQueue(null!));
        }

        [Fact]
        public void QueuedBurst_CoalescesViaJoinSentences_InEnglishAndThai_WithZeroStartupCutoff()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            long clockMs = 1000;
            string currentLang = "en";

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                stop: () => true,
                languageCodeProvider: () => currentLang,
                clockMsProvider: () => clockMs);

            // Simulate startup burst in English: mod loaded + demo popup + focus button
            Assert.True(queue.Enqueue("Milki Delivery Access loaded.", SpeechPriority.Queued));
            Assert.True(queue.Enqueue("Demo Notice", SpeechPriority.Queued));
            Assert.True(queue.Enqueue("Welcome to the demo!", SpeechPriority.Queued));
            Assert.Equal(3, queue.PendingCount);
            Assert.Empty(emitted); // Not emitted until FlushPending

            Assert.True(queue.FlushPending());
            Assert.Equal(0, queue.PendingCount);
            Assert.Single(emitted);
            Assert.False(emitted[0].Interrupt); // Non-interrupting! Zero startup cutoff!
            Assert.Equal("Milki Delivery Access loaded. Demo Notice. Welcome to the demo!", emitted[0].Text);
            Assert.Equal(emitted[0].Text, queue.LastDispatchedText);

            // Second flush on empty queue returns false
            Assert.False(queue.FlushPending());

            // Simulate startup burst in Thai: joined with spaces and ZERO ASCII periods!
            currentLang = "th";
            clockMs += 500;
            Assert.True(queue.Enqueue("โหลดม็อดเรียบร้อยแล้ว.", SpeechPriority.Queued));
            Assert.True(queue.Enqueue("จดหมายแจ้งข่าวเดโม.", SpeechPriority.Queued));
            Assert.True(queue.Enqueue("เวลา 8:30 น.", SpeechPriority.Queued));
            Assert.Equal(3, queue.PendingCount);

            Assert.True(queue.FlushPending());
            Assert.Equal(2, emitted.Count);
            Assert.False(emitted[1].Interrupt);
            Assert.Equal("โหลดม็อดเรียบร้อยแล้ว จดหมายแจ้งข่าวเดโม เวลา 8:30 น.", emitted[1].Text);
        }

        [Fact]
        public void Interrupt_ClearsPendingQueueAndSpeaksImmediately_WithDuplicateSuppression()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            long clockMs = 2000;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                clockMsProvider: () => clockMs,
                duplicateSuppressionMs: 250);

            Assert.True(queue.Enqueue("Stale queued line 1", SpeechPriority.Queued));
            Assert.True(queue.Enqueue("Stale queued line 2", SpeechPriority.Queued));
            Assert.Equal(2, queue.PendingCount);

            // Interrupt discards pending queued items and speaks immediately with interrupt=true
            Assert.True(queue.Enqueue("Play, button, 1 of 5", SpeechPriority.Interrupt));
            Assert.Equal(0, queue.PendingCount);
            Assert.Single(emitted);
            Assert.Equal(("Play, button, 1 of 5", true), emitted[0]);

            // Rapid duplicate within 250ms is suppressed
            clockMs += 100;
            Assert.False(queue.Enqueue("Play, button, 1 of 5", SpeechPriority.Interrupt));
            Assert.Single(emitted);

            // Rapid duplicate Queued when queue is empty is also suppressed
            clockMs += 50; // elapsed = 150ms < 250ms
            Assert.False(queue.Enqueue("Play, button, 1 of 5", SpeechPriority.Queued));
            Assert.Equal(0, queue.PendingCount);

            // Once window expires (>= 250ms), same line is spoken again
            clockMs += 100; // elapsed = 250ms
            Assert.True(queue.Enqueue("Play, button, 1 of 5", SpeechPriority.Interrupt));
            Assert.Equal(2, emitted.Count);
        }

        [Fact]
        public void HighPriority_ClearsPendingQueueAndBypassesDuplicateSuppression()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            long clockMs = 5000;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                clockMsProvider: () => clockMs,
                duplicateSuppressionMs: 500);

            Assert.True(queue.Enqueue("Alert!", SpeechPriority.Interrupt));
            Assert.Single(emitted);

            // Enqueue pending item, then fire identical text at High priority at elapsed 0ms
            Assert.True(queue.Enqueue("Background item", SpeechPriority.Queued));
            Assert.Equal(1, queue.PendingCount);

            Assert.True(queue.Enqueue("Alert!", SpeechPriority.High));
            Assert.Equal(0, queue.PendingCount);
            Assert.Equal(2, emitted.Count);
            Assert.Equal(("Alert!", true), emitted[1]);

            // allowDuplicate: true on Queued also bypasses suppression
            Assert.True(queue.Enqueue("Repeat me", SpeechPriority.Queued));
            Assert.False(queue.Enqueue("Repeat me", SpeechPriority.Queued)); // consecutive dedup
            Assert.True(queue.Enqueue("Repeat me", SpeechPriority.Queued, allowDuplicate: true));
            Assert.Equal(2, queue.PendingCount);
        }

        [Fact]
        public void ClearQueueAndStop_BehaveDistinctlyAndResetDuplicateSuppressionOnStop()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            int stopCalls = 0;
            long clockMs = 100;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                stop: () => { stopCalls++; return true; },
                clockMsProvider: () => clockMs,
                duplicateSuppressionMs: 1000);

            queue.Enqueue("Pending A", SpeechPriority.Queued);
            queue.ClearQueue();
            Assert.Equal(0, queue.PendingCount);
            Assert.Equal(0, stopCalls); // ClearQueue does NOT call backend Stop!

            Assert.True(queue.Enqueue("Same phrase", SpeechPriority.Interrupt));
            Assert.False(queue.Enqueue("Same phrase", SpeechPriority.Interrupt)); // suppressed

            queue.Enqueue("Pending B", SpeechPriority.Queued);
            Assert.True(queue.Stop());
            Assert.Equal(0, queue.PendingCount);
            Assert.Equal(1, stopCalls);
            Assert.Null(queue.LastDispatchedText);

            // Stop cleared duplicate suppression state, so identical phrase emits immediately at elapsed 0ms
            Assert.True(queue.Enqueue("Same phrase", SpeechPriority.Interrupt));
            Assert.Equal(2, emitted.Count);
        }

        [Fact]
        public void Output_EmptyWhitespaceTagOnlyAndMaxPendingCap_AreHandledCleanly()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            long clockMs = 0;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                clockMsProvider: () => clockMs,
                maxPendingItems: 3);

            foreach (string? blank in new[] { null, "", "   ", "\t\r\n", "<b></b><color=#0000></color>" })
            {
                Assert.False(queue.Enqueue(blank, SpeechPriority.Queued));
                Assert.False(queue.Enqueue(blank, SpeechPriority.Interrupt));
                Assert.False(queue.Enqueue(blank, SpeechPriority.High));
                Assert.False(queue.Output(blank, interrupt: true));
                Assert.False(queue.Output(blank, interrupt: false));
            }
            Assert.Empty(emitted);
            Assert.Equal(0, queue.PendingCount);

            // Cap at maxPendingItems = 3 drops oldest
            queue.Enqueue("One", SpeechPriority.Queued);
            queue.Enqueue("Two", SpeechPriority.Queued);
            queue.Enqueue("Three", SpeechPriority.Queued);
            queue.Enqueue("Four", SpeechPriority.Queued);
            Assert.Equal(3, queue.PendingCount);

            // Output(interrupt: false) joins pending queued items with the new text and flushes immediately
            Assert.True(queue.Output("Five", interrupt: false));
            Assert.Equal(0, queue.PendingCount);
            Assert.Single(emitted);
            Assert.False(emitted[0].Interrupt);
            Assert.Equal("Three. Four. Five", emitted[0].Text);

            // DuplicateSuppressionMs clamps negative values to 0
            queue.DuplicateSuppressionMs = -50;
            Assert.Equal(0, queue.DuplicateSuppressionMs);
            Assert.True(queue.Output("Direct", interrupt: false));
            Assert.True(queue.Output("Direct", interrupt: false));
            Assert.Equal(3, emitted.Count);

            // LanguageCode property normalization & explicit override
            queue.LanguageCode = "  th  ";
            Assert.Equal("th", queue.LanguageCode);
            queue.Enqueue("หนึ่ง.", SpeechPriority.Queued);
            queue.Enqueue("สอง.", SpeechPriority.Queued);
            queue.FlushPending();
            Assert.Equal("หนึ่ง สอง", emitted[3].Text);

            queue.Enqueue("First", SpeechPriority.Queued, langCode: "en");
            queue.Enqueue("Second", SpeechPriority.Queued, langCode: "en");
            queue.FlushPending(langCode: "en");
            Assert.Equal("First. Second", emitted[4].Text);
        }

        [Fact]
        public void EmissionHold_DefersInterruptAndQueuedAndKeepsNewestUtteranceUntilReleased()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            long clockMs = 1000;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                clockMsProvider: () => clockMs,
                duplicateSuppressionMs: 250);

            queue.BeginEmissionHold();
            Assert.True(queue.IsEmissionHeld);
            Assert.False(queue.HasHeldUtterance);

            // While held, Interrupt replaces older held utterance and does NOT emit natively yet
            Assert.True(queue.Enqueue("Wishlist, button, 5 of 5", SpeechPriority.Interrupt));
            Assert.True(queue.HasHeldUtterance);
            Assert.Empty(emitted);

            Assert.True(queue.Enqueue("Quit, button, 4 of 5", SpeechPriority.Interrupt));
            Assert.Empty(emitted);

            // Queued items also wait across FlushPending while held
            Assert.True(queue.Enqueue("Tooltip details", SpeechPriority.Queued));
            Assert.False(queue.FlushPending());
            Assert.Empty(emitted);

            // Releasing emits newest Interrupt followed by any Queued items cleanly
            Assert.True(queue.EndEmissionHold());
            Assert.False(queue.IsEmissionHeld);
            Assert.False(queue.HasHeldUtterance);
            Assert.Equal(2, emitted.Count);
            Assert.Equal(("Quit, button, 4 of 5", true), emitted[0]);
            Assert.Equal(("Tooltip details", false), emitted[1]);
        }

        [Fact]
        public void StageReplayDuringHold_ReplaysRecentInterruptedUtteranceUnlessSupersededOrStopped()
        {
            var emitted = new List<(string Text, bool Interrupt)>();
            int stopCalls = 0;
            long clockMs = 2000;

            var queue = new SpeechQueue(
                emit: (text, interrupt) => { emitted.Add((text, interrupt)); return true; },
                stop: () => { stopCalls++; return true; },
                clockMsProvider: () => clockMs,
                duplicateSuppressionMs: 250);

            Assert.True(queue.Enqueue("Credits, button, 3 of 5", SpeechPriority.Interrupt));
            Assert.Single(emitted);

            clockMs += 35;
            string? recent = queue.GetRecentDispatchedText(maxAgeMs: 500);
            Assert.Equal("Credits, button, 3 of 5", recent);

            // Replay staged during hold emits cleanly after hold ends (even inside duplicateSuppressionMs!)
            queue.BeginEmissionHold();
            Assert.True(queue.StageReplayDuringHold(recent));
            Assert.Single(emitted);

            clockMs += 60;
            Assert.True(queue.EndEmissionHold());
            Assert.Equal(2, emitted.Count);
            Assert.Equal(("Credits, button, 3 of 5", true), emitted[1]);

            // Staged replay does NOT overwrite a newer utterance already waiting in the hold
            queue.BeginEmissionHold();
            Assert.True(queue.Enqueue("Settings, button, 2 of 5", SpeechPriority.Interrupt));
            Assert.False(queue.StageReplayDuringHold("Credits, button, 3 of 5"));
            Assert.True(queue.EndEmissionHold());
            Assert.Equal(3, emitted.Count);
            Assert.Equal(("Settings, button, 2 of 5", true), emitted[2]);

            // Stop immediately clears an active hold and discards held speech
            queue.BeginEmissionHold();
            Assert.True(queue.Enqueue("Play, button, 1 of 5", SpeechPriority.Interrupt));
            Assert.True(queue.Stop());
            Assert.Equal(1, stopCalls);
            Assert.False(queue.IsEmissionHeld);
            Assert.False(queue.HasHeldUtterance);
            Assert.False(queue.EndEmissionHold());
            Assert.Equal(3, emitted.Count);

            // Expired recent text returns null
            Assert.True(queue.Enqueue("Old text", SpeechPriority.Interrupt));
            clockMs += 600;
            Assert.Null(queue.GetRecentDispatchedText(maxAgeMs: 500));
        }

        [Fact]
        public async Task MultiThreadedConcurrencyStress_NeverThrowsOrCorruptsState()
        {
            int emitCount = 0;
            int stopCount = 0;
            var queue = new SpeechQueue(
                emit: (text, _) =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(text));
                    Interlocked.Increment(ref emitCount);
                    return true;
                },
                stop: () =>
                {
                    Interlocked.Increment(ref stopCount);
                    return true;
                },
                duplicateSuppressionMs: 10,
                maxPendingItems: 16);

            const int workerCount = 8;
            const int iterationsPerWorker = 400;
            var barrier = new Barrier(workerCount);
            var tasks = new Task[workerCount];

            for (int w = 0; w < workerCount; w++)
            {
                int workerId = w;
                tasks[w] = Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    for (int i = 0; i < iterationsPerWorker; i++)
                    {
                        int op = (workerId + i) % 8;
                        switch (op)
                        {
                            case 0:
                            case 1:
                                queue.Enqueue($"Worker {workerId} queued {i}", SpeechPriority.Queued, (i & 1) == 0 ? "en" : "th");
                                break;
                            case 2:
                                queue.Enqueue($"Worker {workerId} interrupt {i}", SpeechPriority.Interrupt);
                                break;
                            case 3:
                                queue.Enqueue($"Worker {workerId} high {i}", SpeechPriority.High);
                                break;
                            case 4:
                                queue.Output($"Worker {workerId} out {i}", interrupt: (i & 1) == 0);
                                break;
                            case 5:
                                queue.FlushPending((i & 1) == 0 ? "en" : "th");
                                break;
                            case 6:
                                queue.ClearQueue();
                                break;
                            case 7:
                                if (i % 16 == 0)
                                {
                                    queue.Stop();
                                }
                                else
                                {
                                    _ = queue.PendingCount;
                                    _ = queue.LastDispatchedText;
                                }
                                break;
                        }
                    }
                });
            }

            await Task.WhenAll(tasks);

            Assert.True(emitCount > 0);
            Assert.True(stopCount > 0);
            Assert.True(queue.Stop());
            Assert.Equal(0, queue.PendingCount);
            Assert.Null(queue.LastDispatchedText);
        }
    }

    public sealed class FakeSpeechBackendTests
    {
        private sealed class FakeSpeechBackend : ISpeechBackend
        {
            private readonly List<string> _history = new List<string>();
            private readonly SpeechQueue _queue;
            private bool _disposed;

            public string ActiveBackendName { get; set; } = "NVDA";
            public bool IsAvailable { get; set; }
            public bool IsScreenReaderBackend { get; set; } = true;
            public bool IsScreenReaderRunning => IsScreenReaderBackend;
            public bool ScreenReaderAvailableForUpgrade { get; set; }
            public string? LastSpokenText => _history.Count > 0 ? _history[_history.Count - 1] : null;
            public List<string> BrailleLog { get; } = new List<string>();
            public int StopCount { get; private set; }
            public int RefreshCount { get; private set; }
            public int RecreateCount { get; private set; }
            public int PendingCount => _queue.PendingCount;

            public FakeSpeechBackend()
            {
                _queue = new SpeechQueue(
                    emit: (text, _) =>
                    {
                        if (_disposed || !IsAvailable) return false;
                        _history.Add(text);
                        return true;
                    },
                    stop: () =>
                    {
                        if (_disposed || !IsAvailable) return false;
                        StopCount++;
                        return true;
                    },
                    duplicateSuppressionMs: 0);
            }

            public bool Initialize(string? dllSearchDir = null)
            {
                if (_disposed) return false;
                IsAvailable = true;
                return true;
            }

            public bool RefreshBackend() => RefreshBackend(onlyIfUnavailableOrFallback: false);

            public bool RefreshBackend(bool onlyIfUnavailableOrFallback)
            {
                if (_disposed) return false;
                RefreshCount++;

                if (onlyIfUnavailableOrFallback && IsAvailable)
                {
                    if (IsScreenReaderBackend)
                    {
                        // Leave active dedicated screen reader completely untouched without calling Stop!
                        return true;
                    }

                    if (!ScreenReaderAvailableForUpgrade)
                    {
                        // Keep fallback engine active without interrupting ongoing speech.
                        return true;
                    }

                    StopCount++;
                    RecreateCount++;
                    ActiveBackendName = "NVDA";
                    IsScreenReaderBackend = true;
                    return true;
                }

                if (IsAvailable)
                {
                    StopCount++;
                }
                RecreateCount++;
                IsAvailable = true;
                return true;
            }

            public bool Speak(string text, bool interrupt = true) => Output(text, interrupt);

            public bool Braille(string text)
            {
                if (_disposed || !IsAvailable || string.IsNullOrWhiteSpace(text)) return false;
                BrailleLog.Add(text);
                return true;
            }

            public bool Output(string text, bool interrupt = true) => _queue.Output(text, interrupt);

            public bool Enqueue(string text, SpeechPriority priority = SpeechPriority.Queued, string? langCode = null)
                => _queue.Enqueue(text, priority, langCode);

            public bool FlushPending(string? langCode = null) => _queue.FlushPending(langCode);

            public void ClearQueue() => _queue.ClearQueue();

            public bool Stop() => _queue.Stop();

            public bool RepeatLast()
            {
                string? last = LastSpokenText;
                return last != null && _queue.Enqueue(last, SpeechPriority.High, allowDuplicate: true);
            }

            public IReadOnlyList<string> GetHistory() => _history.AsReadOnly();

            public void Dispose()
            {
                _queue.ClearQueue();
                _disposed = true;
                IsAvailable = false;
                ActiveBackendName = "None";
            }
        }

        [Fact]
        public void FakeISpeechBackend_SupportsFullV110LifecycleAndQueueContract()
        {
            using var fake = new FakeSpeechBackend();
            ISpeechBackend speech = fake;

            Assert.False(speech.IsAvailable);
            Assert.True(speech.Initialize());
            Assert.True(speech.IsAvailable);
            Assert.True(speech.IsScreenReaderBackend);
            Assert.Equal("NVDA", speech.ActiveBackendName);

            Assert.True(speech.Output("Main Menu"));
            Assert.True(speech.Speak("สวัสดีชาวบ้าน"));
            Assert.True(speech.Braille("Day 1"));
            Assert.Equal("สวัสดีชาวบ้าน", speech.LastSpokenText);
            Assert.True(speech.RepeatLast());

            // Queue burst + flush
            Assert.True(speech.Enqueue("Mod loaded.", SpeechPriority.Queued, "en"));
            Assert.True(speech.Enqueue("Demo Notice", SpeechPriority.Queued, "en"));
            Assert.Equal(2, fake.PendingCount);
            Assert.True(speech.FlushPending("en"));
            Assert.Equal(0, fake.PendingCount);
            Assert.Equal("Mod loaded. Demo Notice", speech.LastSpokenText);

            // ClearQueue discards pending without stopping backend
            int stopsBeforeClear = fake.StopCount;
            Assert.True(speech.Enqueue("Will discard", SpeechPriority.Queued, "en"));
            speech.ClearQueue();
            Assert.Equal(0, fake.PendingCount);
            Assert.Equal(stopsBeforeClear, fake.StopCount);

            // Stop clears pending AND stops backend
            Assert.True(speech.Enqueue("Will stop", SpeechPriority.Queued, "en"));
            Assert.True(speech.Stop());
            Assert.Equal(0, fake.PendingCount);
            Assert.Equal(stopsBeforeClear + 1, fake.StopCount);

            Assert.Equal(4, speech.GetHistory().Count);

            speech.Dispose();
            Assert.False(speech.IsAvailable);
            Assert.False(speech.Output("After dispose"));
            Assert.False(speech.RefreshBackend(onlyIfUnavailableOrFallback: true));
        }

        [Fact]
        public void RefreshBackend_OnlyIfUnavailableOrFallback_DoesNotStopActiveDedicatedScreenReader()
        {
            using var fake = new FakeSpeechBackend { ActiveBackendName = "NVDA", IsScreenReaderBackend = true };
            Assert.True(fake.Initialize());

            // Active dedicated screen reader: must NOT stop or recreate!
            Assert.True(fake.RefreshBackend(onlyIfUnavailableOrFallback: true));
            Assert.Equal(0, fake.StopCount);
            Assert.Equal(0, fake.RecreateCount);
            Assert.Equal("NVDA", fake.ActiveBackendName);

            // Explicit unconditional RefreshBackend() DOES stop & recreate (e.g. F5 manual reconnect)
            Assert.True(fake.RefreshBackend(onlyIfUnavailableOrFallback: false));
            Assert.Equal(1, fake.StopCount);
            Assert.Equal(1, fake.RecreateCount);

            // Fallback engine (e.g. OneCore): without new SR available, stays uninterrupted
            fake.ActiveBackendName = "OneCore";
            fake.IsScreenReaderBackend = false;
            fake.ScreenReaderAvailableForUpgrade = false;
            Assert.True(fake.RefreshBackend(onlyIfUnavailableOrFallback: true));
            Assert.Equal(1, fake.StopCount);
            Assert.Equal(1, fake.RecreateCount);

            // Fallback engine: when dedicated SR becomes available, upgrades cleanly
            fake.ScreenReaderAvailableForUpgrade = true;
            Assert.True(fake.RefreshBackend(onlyIfUnavailableOrFallback: true));
            Assert.True(fake.IsScreenReaderBackend);
            Assert.Equal("NVDA", fake.ActiveBackendName);
            Assert.Equal(2, fake.RecreateCount);
        }

        [Fact]
        public void PrismSpeechService_RefreshBackend_GuardLeavesActiveDedicatedScreenReaderUntouched()
        {
            // Verify PrismSpeechService's internal screen-reader guard directly without triggering native calls:
            // When _context != 0, _backend != 0, and IsScreenReader is set, RefreshBackend(true) must return true
            // immediately without touching prism_backend_stop or freeing _backend.
            using var service = new PrismSpeechService();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            IntPtr sentinelContext = new IntPtr(0x1234);
            IntPtr sentinelBackend = new IntPtr(0x5678);

            typeof(PrismSpeechService).GetField("_context", flags)!.SetValue(service, sentinelContext);
            typeof(PrismSpeechService).GetField("_backend", flags)!.SetValue(service, sentinelBackend);
            typeof(PrismSpeechService).GetField("_features", flags)!.SetValue(service, PrismBackendFeature.IsScreenReader);
            typeof(PrismSpeechService).GetField("_activeBackendName", flags)!.SetValue(service, "NVDA");

            try
            {
                Assert.True(service.IsAvailable);
                Assert.True(service.IsScreenReaderBackend);

                // If RefreshBackend(true) tried to call prism_backend_stop on sentinelBackend, it would throw/crash.
                Assert.True(service.RefreshBackend(onlyIfUnavailableOrFallback: true));
                Assert.Equal(sentinelBackend, (IntPtr)typeof(PrismSpeechService).GetField("_backend", flags)!.GetValue(service)!);
                Assert.Equal("NVDA", service.ActiveBackendName);

                // Also verify name-based dedicated screen reader detection (when feature bit is absent, e.g. UIA/Narrator)
                typeof(PrismSpeechService).GetField("_features", flags)!.SetValue(service, PrismBackendFeature.None);
                typeof(PrismSpeechService).GetField("_activeBackendName", flags)!.SetValue(service, "UIA (Narrator)");
                Assert.True(service.IsScreenReaderBackend);
                Assert.True(service.RefreshBackend(onlyIfUnavailableOrFallback: true));
                Assert.Equal(sentinelBackend, (IntPtr)typeof(PrismSpeechService).GetField("_backend", flags)!.GetValue(service)!);
            }
            finally
            {
                // Zero sentinel pointers before Dispose so CleanupNativeLocked does not call native free.
                typeof(PrismSpeechService).GetField("_backend", flags)!.SetValue(service, IntPtr.Zero);
                typeof(PrismSpeechService).GetField("_context", flags)!.SetValue(service, IntPtr.Zero);
            }
        }
    }

    [Collection("PrismNative")]
    [TestCaseOrderer("MilkiDeliveryAccess.Tests.PriorityOrderer", "MilkiDeliveryAccess.Tests")]
    public sealed class PrismSpeechServiceTests
    {
        [Theory]
        [InlineData("UIA", true)]
        [InlineData("NVDA", false)]
        [InlineData("JAWS", false)]
        [InlineData("OneCore", false)]
        public void IsGeneralScreenReaderRoute_OnlyForUia(string backendName, bool expected)
        {
            using var service = new PrismSpeechService();
            Assert.False(service.IsGeneralScreenReaderRoute);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PrismSpeechService).GetField("_backend", flags)!.SetValue(service, new IntPtr(0x5678));
            typeof(PrismSpeechService).GetField("_activeBackendName", flags)!.SetValue(service, backendName);
            try
            {
                Assert.Equal(expected, service.IsGeneralScreenReaderRoute);
            }
            finally
            {
                typeof(PrismSpeechService).GetField("_backend", flags)!.SetValue(service, IntPtr.Zero);
            }
        }

        [Fact]
        [TestPriority(1)]
        public void Initialize_WithMissingDllDirectory_FallsBackGracefullyToSilentMode()
        {
            var logs = new List<string>();
            string missingDir = Path.Combine(Path.GetTempPath(), "mdaccess-no-prism-" + Guid.NewGuid().ToString("N"));

            using var service = new PrismSpeechService(historyCapacity: 30, log: logs.Add);
            bool initialized = service.Initialize(missingDir);

            // Only guaranteed false before any live prism.dll has been preloaded into this process.
            Assert.False(initialized);
            Assert.False(service.IsAvailable);
            Assert.False(service.IsScreenReaderBackend);
            Assert.Equal("None", service.ActiveBackendName);
            Assert.NotEmpty(logs);

            // Speech calls must never throw and must still sanitize + record history.
            Assert.False(service.Output("<b>Welcome</b> to <color=#0000>Nodoka Fields</color>!"));
            Assert.Equal("Welcome to Nodoka Fields!", service.LastSpokenText);
            Assert.False(service.Speak("สวัสดี"));
            Assert.Equal("สวัสดี", service.LastSpokenText);
            Assert.False(service.Braille("Braille test"));
            Assert.False(service.Stop());
            Assert.False(service.RepeatLast());

            // Enqueue / FlushPending / ClearQueue work safely even without native DLL
            service.LanguageCode = "en";
            Assert.True(service.Enqueue("First part.", SpeechPriority.Queued));
            Assert.True(service.Enqueue("Second part.", SpeechPriority.Queued));
            Assert.Equal(2, service.PendingQueueCount);
            Assert.False(service.FlushPending()); // emit returns false without native backend, still records coalesced history
            Assert.Equal(0, service.PendingQueueCount);
            Assert.Equal("First part. Second part.", service.LastSpokenText);

            service.LanguageCode = "th";
            Assert.True(service.Enqueue("เมนูหลัก.", SpeechPriority.Queued));
            Assert.True(service.Enqueue("เล่นเกม.", SpeechPriority.Queued));
            service.FlushPending();
            Assert.Equal("เมนูหลัก เล่นเกม", service.LastSpokenText);

            Assert.True(service.Enqueue("To discard", SpeechPriority.Queued));
            service.ClearQueue();
            Assert.Equal(0, service.PendingQueueCount);

            var history = service.GetHistory();
            Assert.Equal(4, history.Count);
            Assert.Equal("Welcome to Nodoka Fields!", history[0]);
            Assert.Equal("สวัสดี", history[1]);
            Assert.Equal("First part. Second part.", history[2]);
            Assert.Equal("เมนูหลัก เล่นเกม", history[3]);
        }

        [Fact]
        [TestPriority(2)]
        public void UninitializedService_HistoryRingBuffer_DeduplicatesAndCapsAt30()
        {
            using var service = new PrismSpeechService();

            // Blank / tag-only utterances should be ignored.
            Assert.False(service.Output(""));
            Assert.False(service.Output("   "));
            Assert.False(service.Output("<b></b>"));
            Assert.Null(service.LastSpokenText);
            Assert.Empty(service.GetHistory());
            Assert.False(service.RepeatLast());

            // Consecutive duplicates should not bloat history.
            service.Output("Repeated line");
            service.Output("Repeated line");
            Assert.Single(service.GetHistory());

            // Push 35 distinct utterances; cap must stay at DefaultHistoryCapacity (30).
            for (int i = 1; i <= 35; i++)
            {
                service.Output($"Utterance {i}");
            }

            var history = service.GetHistory();
            Assert.Equal(PrismSpeechService.DefaultHistoryCapacity, history.Count);
            Assert.Equal("Utterance 6", history[0]);
            Assert.Equal("Utterance 35", history[history.Count - 1]);
            Assert.Equal("Utterance 35", service.LastSpokenText);

            // Dispose prevents further initialization and is idempotent.
            service.Dispose();
            service.Dispose();
            Assert.False(service.IsAvailable);
            Assert.False(service.Initialize());
            Assert.False(service.RefreshBackend());
            Assert.False(service.RefreshBackend(onlyIfUnavailableOrFallback: true));
            Assert.False(service.Stop());
        }

        [Fact]
        [TestPriority(3)]
        public void LiveNativePrismDll_ProbesVersionSpeechHistoryAndCleanDispose()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || IntPtr.Size != 8)
            {
                return;
            }

            string? prismDllPath = FindVendorPrismDll();
            if (prismDllPath == null)
            {
                // Gracefully skip on CI environments where vendor\prism\dynamic\release\bin\prism.dll is absent.
                return;
            }

            string prismDir = Path.GetDirectoryName(prismDllPath)!;
            Assert.True(PrismNative.TryPreloadLibrary(prismDir, out _));

            // Verify version API against Prism v0.18.4 spec.
            Assert.Equal(0x00001204u, PrismNative.prism_version());
            string versionString = PrismNative.PtrToUtf8String(PrismNative.prism_version_string());
            Assert.Equal("0.18.4", versionString);

            // Verify PrismConfig ABI init returns ConfigVersion == 4.
            PrismConfig cfg = PrismNative.prism_config_init();
            Assert.Equal(PrismNative.ConfigVersion, cfg.Version);

            // Verify error string helper returns non-empty static UTF-8 string.
            string okText = PrismNative.PtrToUtf8String(PrismNative.prism_error_string(PrismError.Ok));
            Assert.False(string.IsNullOrWhiteSpace(okText));

            var logs = new List<string>();
            using var service = new PrismSpeechService(historyCapacity: PrismSpeechService.DefaultHistoryCapacity, log: logs.Add);
            bool initialized = service.Initialize(prismDir);

            // Even on headless Windows runners without audio devices, Initialize must never crash;
            // on desktop Windows it acquires a screen reader, OneCore, or SAPI backend.
            if (initialized)
            {
                Assert.True(service.IsAvailable);
                Assert.NotEqual("None", service.ActiveBackendName);

                // Safe refresh must preserve an active backend cleanly
                string nameBefore = service.ActiveBackendName;
                bool wasScreenReader = service.IsScreenReaderBackend;
                Assert.True(service.RefreshBackend(onlyIfUnavailableOrFallback: true));
                Assert.True(service.IsAvailable);
                if (wasScreenReader && nameBefore != "UIA")
                {
                    Assert.Equal(nameBefore, service.ActiveBackendName);
                }
            }

            // Exercise English and Thai UTF-8 marshaling + queued coalescing without crash or corruption.
            service.LanguageCode = "en";
            service.Output("Milki Delivery Access live probe.", interrupt: true);
            service.Stop();

            service.LanguageCode = "th";
            service.Output("ทดสอบภาษาไทย มิลกี้ เดลิเวอรี วันที่ 1", interrupt: true);
            service.Stop();
            Assert.Equal("ทดสอบภาษาไทย มิลกี้ เดลิเวอรี วันที่ 1", service.LastSpokenText);

            // Verify RepeatLast works without crashing (High priority bypasses duplicate suppression) and preserves last utterance.
            service.RepeatLast();
            service.Stop();
            Assert.Equal("ทดสอบภาษาไทย มิลกี้ เดลิเวอรี วันที่ 1", service.LastSpokenText);

            // Exercise ring buffer cap of 30 entries cleanly.
            service.LanguageCode = "en";
            for (int i = 1; i <= 32; i++)
            {
                service.Output($"Probe item {i}", interrupt: true);
            }
            service.Stop();

            var history = service.GetHistory();
            Assert.Equal(30, history.Count);
            Assert.Equal("Probe item 3", history[0]);
            Assert.Equal("Probe item 32", history[29]);

            // Verify explicit RefreshBackend and clean Dispose.
            service.RefreshBackend();
            service.Stop();
            service.Dispose();
            Assert.False(service.IsAvailable);
            Assert.Equal("None", service.ActiveBackendName);
            Assert.False(service.Stop());
        }

        [Fact]
        [TestPriority(4)]
        public void LiveNativePrismDll_ScreenReaderThatRefusesToSpeak_IsNotUsed()
        {
            string? prismDllPath = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && IntPtr.Size == 8 ? FindVendorPrismDll() : null;
            using var service = new PrismSpeechService();
            if (prismDllPath == null || !service.Initialize(Path.GetDirectoryName(prismDllPath)!))
            {
                return;
            }

            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
            object? Call(string method, params object?[] arguments) =>
                typeof(PrismSpeechService).GetMethod(method, Flags)!.Invoke(service, arguments);
            var context = (IntPtr)typeof(PrismSpeechService).GetField("_context", Flags)!.GetValue(service)!;

            // The look for a screen reader must neither choose a Windows voice nor the general route.
            object?[] found = { null, null };
            var candidate = (IntPtr)Call("TryCreateScreenReaderLocked", found)!;
            bool screenReaderRuns = candidate != IntPtr.Zero;
            if (screenReaderRuns)
            {
                Assert.True(((PrismBackendFeature)found[0]!).HasFlag(PrismBackendFeature.IsScreenReader));
                Assert.NotEqual("UIA", PrismNative.PtrToUtf8String(PrismNative.prism_backend_name(candidate)));
                PrismNative.prism_backend_free(candidate);
            }

            // Never connected, so it refuses everything, like NVDA in the seconds in which it starts.
            IntPtr refusing = PrismNative.prism_registry_create(context, PrismNative.BackendNvda);
            Assert.NotEqual(IntPtr.Zero, refusing);
            Assert.False((bool)Call("IsReadyToSpeak", refusing)!);

            // A message for it must not stay with it. The build server may have no sound, so do not ask for speech there.
            Call("FreeBackendLocked");
            Call("SetActiveBackendLocked", refusing, PrismBackendFeature.IsScreenReader);
            bool spoken = service.Output("Test of a screen reader that is still starting.");
            Assert.Equal(screenReaderRuns, service.IsScreenReaderBackend);
            Assert.True(spoken || !screenReaderRuns);
            service.Stop();

            // On the Windows voice the look changes the voice only when there is a screen reader.
            if ((bool)Call("TryUseWindowsVoiceLocked")!)
            {
                Assert.False(service.IsScreenReaderBackend);
                Assert.True(service.RefreshBackend(onlyIfUnavailableOrFallback: true));
                Assert.Equal(screenReaderRuns, service.IsScreenReaderBackend);
            }
        }

        private static string? FindVendorPrismDll()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                string candidate = Path.Combine(dir!, "vendor", "prism", "dynamic", "release", "bin", "prism.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                dir = Directory.GetParent(dir!)?.FullName;
            }

            const string explicitPath = @"c:\Users\User\MDAccess-work\vendor\prism\dynamic\release\bin\prism.dll";
            return File.Exists(explicitPath) ? explicitPath : null;
        }
    }
}
