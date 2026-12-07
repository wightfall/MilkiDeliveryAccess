using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MilkiDeliveryAccess.Core.Speech
{
    /// <summary>
    /// Exact Prism v0.18.4 C ABI error codes (include/prism.h).
    /// </summary>
    public enum PrismError
    {
        Ok = 0,
        NotInitialized = 1,
        InvalidParam = 2,
        NotImplemented = 3,
        NoVoices = 4,
        VoiceNotFound = 5,
        SpeakFailure = 6,
        MemoryFailure = 7,
        RangeOutOfBounds = 8,
        Internal = 9,
        NotSpeaking = 10,
        NotPaused = 11,
        AlreadyPaused = 12,
        InvalidUtf8 = 13,
        InvalidOperation = 14,
        AlreadyInitialized = 15,
        BackendNotAvailable = 16,
        Unknown = 17,
        InvalidAudioFormat = 18,
        InternalBackendLimitExceeded = 19,
        BackendEnteredUndefinedState = 20,
        LibraryLoadFailed = 21,
        LibraryInvalid = 22,
        IncompatibleAbi = 23,
        Count = 24
    }

    /// <summary>
    /// Exact Prism v0.18.4 log levels (include/prism.h).
    /// </summary>
    public enum PrismLogLevel
    {
        Trace = 0,
        Debug = 1,
        Info = 2,
        Warn = 3,
        Error = 4,
        None = 5
    }

    /// <summary>
    /// Exact Prism v0.18.4 backend feature flags (uint64_t bitmask in include/prism.h).
    /// </summary>
    [Flags]
    public enum PrismBackendFeature : ulong
    {
        None = 0UL,
        IsSupportedAtRuntime = 1UL << 0,
        SupportsSpeak = 1UL << 2,
        SupportsSpeakToMemory = 1UL << 3,
        SupportsBraille = 1UL << 4,
        SupportsOutput = 1UL << 5,
        SupportsIsSpeaking = 1UL << 6,
        SupportsStop = 1UL << 7,
        SupportsPause = 1UL << 8,
        SupportsResume = 1UL << 9,
        SupportsSetVolume = 1UL << 10,
        SupportsGetVolume = 1UL << 11,
        SupportsSetRate = 1UL << 12,
        SupportsGetRate = 1UL << 13,
        SupportsSetPitch = 1UL << 14,
        SupportsGetPitch = 1UL << 15,
        SupportsRefreshVoices = 1UL << 16,
        SupportsCountVoices = 1UL << 17,
        SupportsGetVoiceName = 1UL << 18,
        SupportsGetVoiceLanguage = 1UL << 19,
        SupportsGetVoice = 1UL << 20,
        SupportsSetVoice = 1UL << 21,
        SupportsGetChannels = 1UL << 22,
        SupportsGetSampleRate = 1UL << 23,
        SupportsGetBitDepth = 1UL << 24,
        PerformsSilenceTrimmingOnSpeak = 1UL << 25,
        PerformsSilenceTrimmingOnSpeakToMemory = 1UL << 26,
        SupportsSpeakSsml = 1UL << 27,
        SupportsSpeakToMemorySsml = 1UL << 28,
        IsScreenReader = 1UL << 56,
        IsSpeechEngine = 1UL << 57,
        RequiresExplicitSelection = 1UL << 58,
        MaxBit = 1UL << 63
    }

    /// <summary>
    /// Exact Win64 layout for PrismConfig v4 (56 bytes, 8-byte aligned).
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    public struct PrismConfig
    {
        [FieldOffset(0)] public byte Version;
        [FieldOffset(8)] public IntPtr Registry;
        [FieldOffset(16)] public IntPtr AvailabilityCallback;
        [FieldOffset(24)] public IntPtr AvailabilityUserdata;
        [FieldOffset(32)] public uint AvailabilityPollIntervalMs;
        [FieldOffset(36)] public uint AvailabilityDebounceSamples;
        [FieldOffset(40)] public uint AvailabilityBackoffMaxMs;
        [FieldOffset(44)] public byte AvailabilityAutoPowerManage;
        [FieldOffset(48)] public IntPtr AvailabilityBaselineCallback;
    }

    /// <summary>
    /// Exact P/Invoke declarations for Prism v0.18.4 (prism.dll, __cdecl, UTF-8).
    /// </summary>
    public static class PrismNative
    {
        public const string DllName = "prism";
        public const byte ConfigVersion = 4;

        // Exact v0.18.4 backend identifier constants (include/prism.h)
        public const ulong BackendInvalid = 0UL;
        public const ulong BackendSapi = 0x1D6DF72422CEEE66UL;
        public const ulong BackendAvSpeech = 0x28E3429577805C24UL;
        public const ulong BackendVoiceOver = 0xCB4897961A754BCBUL;
        public const ulong BackendSpeechDispatcher = 0xE3D6F895D949EBFEUL;
        public const ulong BackendNvda = 0x89CC19C5C4AC1A56UL;
        public const ulong BackendJaws = 0xAC3D60E9BD84B53EUL;
        public const ulong BackendOneCore = 0x6797D32F0D994CB4UL;
        public const ulong BackendOrca = 0x10AA1FC05A17F96CUL;
        public const ulong BackendAndroidScreenReader = 0xD199C175AEEC494BUL;
        public const ulong BackendAndroidTts = 0xBC175831BFE4E5CCUL;
        public const ulong BackendWebSpeech = 0x3572538D44D44A8FUL;
        public const ulong BackendUia = 0x6238F019DB678F8EUL;
        public const ulong BackendZdsr = 0x3D93C56C9E7F2A2EUL;
        public const ulong BackendZoomText = 0xAE439D62DC7B1479UL;
        public const ulong BackendBoyPcReader = 0x285ABA1C16F3300FUL;
        public const ulong BackendPcTalker = 0x344B951962E3B835UL;
        public const ulong BackendSenseReader = 0xED4760890B55C2F2UL;
        public const ulong BackendSystemAccess = 0x8380F2A37B2C3EB6UL;
        public const ulong BackendWindowEyes = 0x9120D89908785C13UL;
        public const ulong BackendSpiel = 0x478B44F14AD3D89CUL;
        public const ulong BackendGdkSpeech = 0xD39D872349416B11UL;
        public const ulong BackendClipboard = 0x7056908DE8F9F991UL;
        public const ulong BackendNoSpeech = 0xC2C0EAB0BF97A5F0UL;

        private static readonly object LoadLock = new object();
        private static IntPtr _loadedModule = IntPtr.Zero;

        [DllImport("kernel32.dll", EntryPoint = "LoadLibraryW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string lpLibFileName);

        /// <summary>
        /// Pre-loads prism.dll on Windows from explicit search directories before any P/Invoke call.
        /// Returns true if loaded (or already loaded), false if unavailable.
        /// </summary>
        public static bool TryPreloadLibrary(string? searchDir, out string? loadedPath)
        {
            loadedPath = null;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return false;
            }

            lock (LoadLock)
            {
                if (_loadedModule != IntPtr.Zero)
                {
                    return true;
                }

                string[] candidates = BuildCandidatePaths(searchDir);
                for (int i = 0; i < candidates.Length; i++)
                {
                    string candidate = candidates[i];
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        continue;
                    }

                    bool isExplicitPath = candidate.IndexOf(Path.DirectorySeparatorChar) >= 0 ||
                                          candidate.IndexOf(Path.AltDirectorySeparatorChar) >= 0;
                    if (isExplicitPath && !File.Exists(candidate))
                    {
                        continue;
                    }

                    IntPtr handle = LoadLibraryW(candidate);
                    if (handle != IntPtr.Zero)
                    {
                        _loadedModule = handle;
                        loadedPath = candidate;
                        return true;
                    }
                }

                return false;
            }
        }

        private static string[] BuildCandidatePaths(string? searchDir)
        {
            string? asmDir = null;
            try
            {
                string location = typeof(PrismNative).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                {
                    asmDir = Path.GetDirectoryName(location);
                }
            }
            catch
            {
                asmDir = null;
            }

            string baseDir = AppContext.BaseDirectory;
            return new[]
            {
                string.IsNullOrWhiteSpace(searchDir) ? string.Empty : Path.Combine(searchDir!, "prism.dll"),
                string.IsNullOrWhiteSpace(asmDir) ? string.Empty : Path.Combine(asmDir!, "prism.dll"),
                string.IsNullOrWhiteSpace(baseDir) ? string.Empty : Path.Combine(baseDir, "prism.dll"),
                "prism.dll"
            };
        }

        // --- Context & Version ---

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern uint prism_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_version_string();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismConfig prism_config_init();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_init(IntPtr cfg);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void prism_shutdown(IntPtr ctx);

        // --- Registry ---

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern UIntPtr prism_registry_count(IntPtr ctx);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern ulong prism_registry_id_at(IntPtr ctx, UIntPtr index);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern ulong prism_registry_id(IntPtr ctx, byte[] utf8Name);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_registry_name(IntPtr ctx, ulong id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int prism_registry_priority(IntPtr ctx, ulong id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool prism_registry_exists(IntPtr ctx, ulong id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_registry_create(IntPtr ctx, ulong id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_registry_create_best(IntPtr ctx);

        // --- Backend Operations ---

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void prism_backend_free(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_backend_name(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern ulong prism_backend_get_features(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_initialize(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_speak(
            IntPtr backend,
            byte[] utf8Text,
            [MarshalAs(UnmanagedType.I1)] bool interrupt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_braille(IntPtr backend, byte[] utf8Text);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_output(
            IntPtr backend,
            byte[] utf8Text,
            [MarshalAs(UnmanagedType.I1)] bool interrupt);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_stop(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_pause(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_resume(IntPtr backend);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern PrismError prism_backend_is_speaking(
            IntPtr backend,
            [MarshalAs(UnmanagedType.I1)] out bool outSpeaking);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern IntPtr prism_error_string(PrismError error);

        // --- UTF-8 Marshaling Helpers (safe across Unity Mono & .NET 6+) ---

        public static byte[] ToUtf8NullTerminated(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return new byte[] { 0 };
            }

            int byteCount = Encoding.UTF8.GetByteCount(text!);
            byte[] buffer = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(text!, 0, text!.Length, buffer, 0);
            buffer[byteCount] = 0;
            return buffer;
        }

        public static string PtrToUtf8String(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero)
            {
                return string.Empty;
            }

            int length = 0;
            while (Marshal.ReadByte(ptr, length) != 0)
            {
                length++;
            }

            if (length == 0)
            {
                return string.Empty;
            }

            byte[] bytes = new byte[length];
            Marshal.Copy(ptr, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
