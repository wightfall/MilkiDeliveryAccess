using System;
using System.Collections.Generic;
using System.Text;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Demo.Patches;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Audio
{
    /// <summary>
    /// Procedural stereo audio beacon + peak-normalized synthesized UI feedback cues (7 mod cues) +
    /// dedicated unscaled-time sound cue preview player for all 25 ESoundName game cues (32 cues total).
    /// Handles Unity's <c>m_PreloadAudioData = false</c> clips via <see cref="AudioClip.LoadAudioData"/>
    /// and peak-normalizes quiet game SFX clips so every cue is crisp and audible even at low game SFX levels.
    /// </summary>
    internal sealed class AudioBeaconSystem : IDisposable
    {
        private const int SampleRate = 44100;
        private const float TargetGamePeak = 0.90f;
        private const float MinGameNormGain = 0.50f;
        private const float MaxGameNormGain = 2.00f;
        private const int MaxPeakScanFrames = SampleRate * 4;

        private readonly GameObject _host;
        private readonly ModSettingsData _settings;
        private readonly AudioSource _beaconSource;
        private readonly AudioSource _uiSource;
        private readonly AudioSource _previewSource;
        private readonly Dictionary<int, float> _clipPeakCache = new Dictionary<int, float>();

        private readonly AudioClip _clipBeaconPulse;
        private readonly AudioClip _clipBeaconArrival;
        private readonly AudioClip _clipUiBoundary;
        private readonly AudioClip _clipNotificationPing;
        private readonly AudioClip _clipUiWrap;
        private readonly AudioClip _clipUiActivate;
        private readonly AudioClip _clipUiClose;

        private float _beaconTimer;
        private bool _wasHere;

        /// <summary>
        /// True while <see cref="PlayGameCuePreview"/> calls into <see cref="SoundsManager.PlaySound"/>
        /// as a fallback so our Harmony game-SFX counter never double-counts mod previews.
        /// </summary>
        internal static bool IsInternalPreview { get; private set; }

        public AudioBeaconSystem(GameObject host, ModSettingsData settings)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));

            _beaconSource = CreateConfiguredSource(_host);
            _uiSource = CreateConfiguredSource(_host);
            _previewSource = CreateConfiguredSource(_host);

            // Peak-normalized synthesized clips (0.90-0.92 peak) with rich harmonics so every cue
            // cuts clearly through background music and screen reader speech even on laptop speakers.
            _clipBeaconPulse = CreateBeaconPulseClip("MDAccess_BeaconPulse", 440f, 0.105f, targetPeak: 0.92f);
            _clipBeaconArrival = CreateChimeClip("MDAccess_BeaconArrival", new[] { 523.25f, 659.25f, 783.99f }, 0.095f, targetPeak: 0.92f);
            _clipUiBoundary = CreateBoundaryTickClip("MDAccess_UiBoundary", 320f, 220f, 0.085f, targetPeak: 0.92f);
            _clipNotificationPing = CreateChimeClip("MDAccess_NotificationPing", new[] { 783.99f, 1046.50f }, 0.095f, targetPeak: 0.92f);
            _clipUiWrap = CreateChimeClip("MDAccess_UiWrap", new[] { 480f, 720f }, 0.048f, targetPeak: 0.92f);
            _clipUiActivate = CreateGlideChirpClip("MDAccess_UiActivate", 660f, 880f, 0.065f, attackSec: 0.003f, targetPeak: 0.90f);
            _clipUiClose = CreateGlideChirpClip("MDAccess_UiClose", 587.33f, 392.00f, 0.075f, attackSec: 0.004f, targetPeak: 0.90f);
        }

        private static AudioSource CreateConfiguredSource(GameObject host)
        {
            var src = host.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 0f;
            src.volume = 1f;
            src.priority = 0;
            src.ignoreListenerPause = true;
            src.ignoreListenerVolume = true;
            src.bypassEffects = true;
            src.bypassListenerEffects = true;
            src.bypassReverbZones = true;
            src.outputAudioMixerGroup = null;
            return src;
        }

        public void ResetTargetTracking()
        {
            _beaconTimer = 0f;
            _wasHere = false;
        }

        /// <summary>
        /// Executes <paramref name="action"/> and plays <paramref name="fallbackCue"/> ONLY if
        /// the game did not synchronously play a sound effect via <see cref="SoundsManager.PlaySound"/>.
        /// Eliminates double-played audio when activating buttons that already carry <c>ClickedAudio</c>
        /// or closing menus via <c>UIManager</c>.
        /// </summary>
        public void RunWithCueFallback(Action action, ModAudioCue fallbackCue)
        {
            if (action == null) return;
            int before = GameplayPatches.GameSoundPlayCount;
            action();
            if (fallbackCue != ModAudioCue.None && GameplayPatches.GameSoundPlayCount == before)
            {
                PlayModCue(fallbackCue);
            }
        }

        /// <summary>
        /// Updates the live stereo audio beacon pointing from playerX toward targetX.
        /// Plays a gentle arrival chime once Neha enters the target's "here" zone.
        /// Automatically pauses while the game window is unfocused (Alt-Tab / Steam Overlay).
        /// </summary>
        public void UpdateBeacon(float playerX, float targetX, float deltaTime)
        {
            if (!Application.isFocused || !_settings.BeaconEnabled)
            {
                return;
            }

            var dir = NavigationMath.ComputeDirection(playerX, targetX);
            if (dir == RelativeDirection.Here)
            {
                if (!_wasHere)
                {
                    _wasHere = true;
                    PlayModCue(ModAudioCue.BeaconArrival, pan: 0f);
                }
                return;
            }

            _wasHere = false;
            float pulseVol = _settings.GetEffectiveCueVolume(ModAudioCue.BeaconTarget);
            if (pulseVol <= 0.001f)
            {
                return;
            }

            _beaconTimer -= deltaTime;
            if (_beaconTimer > 0f)
            {
                return;
            }

            float pan = NavigationMath.ComputeStereoPan(playerX, targetX);
            float hz = NavigationMath.ComputeBeaconPitchHz(playerX, targetX);
            float interval = NavigationMath.ComputeBeaconPulseIntervalSeconds(playerX, targetX);

            if (_beaconSource == null || _clipBeaconPulse == null)
            {
                return;
            }

            _beaconSource.panStereo = pan;
            _beaconSource.pitch = Mathf.Clamp(hz / 440f, 0.5f, 2.5f);
            _beaconSource.PlayOneShot(_clipBeaconPulse, pulseVol);
            _beaconTimer = interval;
        }

        public void PlayModCue(ModAudioCue cue, float pan = 0f, bool ignoreDisabledToggle = false)
        {
            if (cue == ModAudioCue.None)
            {
                return;
            }

            if (!Application.isFocused && !ignoreDisabledToggle)
            {
                return;
            }

            float vol = ignoreDisabledToggle
                ? GetRawPreviewVolume(cue)
                : _settings.GetEffectiveCueVolume(cue);

            if (vol <= 0.001f)
            {
                return;
            }

            AudioClip? clip = GetModClip(cue);
            if (clip == null)
            {
                return;
            }

            bool isShortUiCue = cue == ModAudioCue.UiBoundary
                || cue == ModAudioCue.UiWrap
                || cue == ModAudioCue.UiActivate
                || cue == ModAudioCue.UiClose;

            // Dedicated _uiSource prevents short UI cues from cutting off NotificationPing,
            // BeaconArrival, or Shift+F1 previews; BeaconArrival uses _beaconSource when live so it never
            // mutates pan/pitch on _previewSource; explicit previews use _previewSource so
            // triggering a new preview cleanly stops the prior one (e.g. 24s EndOfDay_Jingle).
            AudioSource? targetSource = ignoreDisabledToggle
                ? _previewSource
                : (isShortUiCue ? _uiSource : (cue == ModAudioCue.BeaconArrival ? _beaconSource : _previewSource));
            if (targetSource == null)
            {
                return;
            }
            if (ignoreDisabledToggle && _previewSource != null)
            {
                _previewSource.Stop();
            }

            targetSource.panStereo = Mathf.Clamp(pan, -1f, 1f);
            targetSource.pitch = cue == ModAudioCue.BeaconTarget ? 1.25f : 1f;
            targetSource.PlayOneShot(clip, vol);
        }

        /// <summary>
        /// Plays any SoundCueInfo (game ESoundName or mod ModAudioCue) cleanly on demand —
        /// works reliably even when Time.timeScale == 0 during the Shift+F1 Reference Browser.
        /// </summary>
        public void PlayReferenceCue(SoundCueInfo cue)
        {
            if (cue == null) return;

            if (cue.IsModCue)
            {
                PlayModCue(cue.ModCue, cue.ModCue == ModAudioCue.BeaconTarget ? 0.45f : 0f, ignoreDisabledToggle: true);
                return;
            }

            PlayGameCuePreview((ESoundName)cue.SoundNameId);
        }

        public void PlayGameCuePreview(ESoundName soundName)
        {
            float vol = _settings.GetEffectiveGameCuePreviewVolume();
            if (vol <= 0.001f)
            {
                return;
            }

            if (TryPlayGameClipDirect(soundName, vol))
            {
                return;
            }

            // Fallback to game's SoundsManager (clearing per-frame dedupe list first)
            IsInternalPreview = true;
            try
            {
                var played = GameReflection.GetSoundsPlayedThisFrame();
                played?.Remove(soundName);
                SoundsManager.PlaySound(soundName, vol, 1f, EAudioMixer.Sounds);
            }
            catch
            {
                // Ignore if SoundsManager is not yet initialized
            }
            finally
            {
                IsInternalPreview = false;
            }
        }

        /// <summary>
        /// Inspects all 32 catalog cues (25 game + 7 mod), ensures unloaded game clips call
        /// <see cref="AudioClip.LoadAudioData"/>, measures raw PCM peaks, normalized gains,
        /// and effective volumes. Returns a concise spoken summary and fills <paramref name="fullReport"/>.
        /// </summary>
        public string AuditAllCues(out string fullReport)
        {
            var sb = new StringBuilder(2048);
            var dict = GameReflection.GetSoundsDict();
            int total = SoundCueInfo.AllCues.Count;
            int loadedOk = 0;
            int unloaded = 0;
            int missing = 0;
            int silent = 0;

            sb.AppendLine($"=== Sound Cue Audit ({total} cues, Master={ModSettingsData.ToPercent(_settings.MasterCueVolume)}%, GamePreview={ModSettingsData.ToPercent(_settings.GameCuePreviewVolume)}%) ===");

            for (int i = 0; i < total; i++)
            {
                var info = SoundCueInfo.AllCues[i];
                if (info.IsModCue)
                {
                    var clip = GetModClip(info.ModCue);
                    float eff = _settings.GetEffectiveCueVolume(info.ModCue);
                    float rawPeak = clip != null ? GetOrComputeClipPeak(clip) : 0f;
                    float dur = clip != null ? clip.length : 0f;
                    var state = clip != null ? clip.loadState : AudioDataLoadState.Failed;
                    if (clip == null || state == AudioDataLoadState.Failed)
                    {
                        missing++;
                    }
                    else
                    {
                        loadedOk++;
                        if (rawPeak <= 0.005f || eff <= 0.001f) silent++;
                    }
                    sb.AppendLine($"  [MOD ] {info.Id,-20} state={state,-8} dur={dur:0.000}s peak={rawPeak:0.000} effVol={eff:0.000}");
                }
                else
                {
                    var es = (ESoundName)info.SoundNameId;
                    float previewGain = _settings.GetEffectiveGameCuePreviewVolume();
                    if (dict == null || !dict.TryGetValue(es, out List<SoundDataObject>? list) || list == null || list.Count == 0 || list[0] == null || list[0].Clip == null)
                    {
                        missing++;
                        sb.AppendLine($"  [GAME] {info.Id,-20} MISSING in SoundsManager._soundsDict");
                        continue;
                    }

                    var sdo = list[0];
                    var clip = sdo.Clip;
                    EnsureClipLoaded(clip);
                    var state = clip.loadState;
                    float rawPeak = state == AudioDataLoadState.Loaded ? GetOrComputeClipPeak(clip) : -1f;
                    float normGain = ComputeNormalizedGameGain(rawPeak);
                    float eff = normGain * previewGain;
                    if (state == AudioDataLoadState.Loaded)
                    {
                        loadedOk++;
                        if (eff <= 0.001f || (rawPeak >= 0f && rawPeak <= 0.005f)) silent++;
                    }
                    else if (state == AudioDataLoadState.Unloaded || state == AudioDataLoadState.Loading)
                    {
                        unloaded++;
                    }
                    else
                    {
                        missing++;
                    }

                    sb.AppendLine($"  [GAME] {info.Id,-20} variants={list.Count} state={state,-8} dur={clip.length:0.000}s sdoVol={sdo.Volume:0.000} peak={rawPeak:0.000} normGain={normGain:0.00} effVol={eff:0.000}");
                }
            }

            string summary = $"Cue audit: {loadedOk}/{total} loaded, {unloaded} unloaded, {missing} missing, {silent} muted/silent.";
            sb.AppendLine(summary);
            fullReport = sb.ToString();
            MilkiDeliveryAccessPlugin.Log?.LogInfo(fullReport);
            return summary;
        }

        private AudioClip? GetModClip(ModAudioCue cue) => cue switch
        {
            ModAudioCue.BeaconTarget => _clipBeaconPulse,
            ModAudioCue.BeaconArrival => _clipBeaconArrival,
            ModAudioCue.UiBoundary => _clipUiBoundary,
            ModAudioCue.NotificationPing => _clipNotificationPing,
            ModAudioCue.UiWrap => _clipUiWrap,
            ModAudioCue.UiActivate => _clipUiActivate,
            ModAudioCue.UiClose => _clipUiClose,
            _ => null
        };

        private float GetRawPreviewVolume(ModAudioCue cue)
        {
            float master = ModSettingsData.Clamp01(_settings.MasterCueVolume);
            return cue switch
            {
                ModAudioCue.BeaconTarget => master * ModSettingsData.Clamp01(_settings.BeaconTargetVolume),
                ModAudioCue.BeaconArrival => master * ModSettingsData.Clamp01(_settings.BeaconArrivalVolume),
                ModAudioCue.UiBoundary => master * ModSettingsData.Clamp01(_settings.UiBoundaryVolume),
                ModAudioCue.UiWrap => master * ModSettingsData.Clamp01(_settings.UiWrapVolume),
                ModAudioCue.UiActivate => master * ModSettingsData.Clamp01(_settings.UiActivateVolume),
                ModAudioCue.UiClose => master * ModSettingsData.Clamp01(_settings.UiCloseVolume),
                ModAudioCue.NotificationPing => master * ModSettingsData.Clamp01(_settings.NotificationPingVolume),
                _ => 0f
            };
        }

        private bool TryPlayGameClipDirect(ESoundName soundName, float previewGain)
        {
            var dict = GameReflection.GetSoundsDict();
            if (dict == null || !dict.TryGetValue(soundName, out List<SoundDataObject>? list) || list == null || list.Count == 0)
            {
                return false;
            }

            var sdo = list[UnityEngine.Random.Range(0, list.Count)];
            if (sdo == null || sdo.Clip == null)
            {
                return false;
            }

            var clip = sdo.Clip;
            EnsureClipLoaded(clip);
            if (clip.loadState == AudioDataLoadState.Failed)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning($"AudioBeaconSystem: AudioClip '{clip.name}' failed to load.");
                return false;
            }

            // Bypass tiny SoundDataObject._volume (0.08..0.25) and peak-normalize preview gain to ~0.90.
            float rawPeak = clip.loadState == AudioDataLoadState.Loaded ? GetOrComputeClipPeak(clip) : -1f;
            float normGain = ComputeNormalizedGameGain(rawPeak);

            if (_previewSource == null)
            {
                return false;
            }

            _previewSource.Stop();
            _previewSource.panStereo = 0f;
            _previewSource.pitch = 1f;
            _previewSource.PlayOneShot(clip, normGain * previewGain);
            return true;
        }

        private static void EnsureClipLoaded(AudioClip clip)
        {
            try
            {
                if (clip.loadState == AudioDataLoadState.Unloaded)
                {
                    clip.LoadAudioData();
                }
            }
            catch (Exception ex)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning($"AudioBeaconSystem: LoadAudioData failed for '{clip.name}': {ex.Message}");
            }
        }

        private float GetOrComputeClipPeak(AudioClip clip)
        {
            int id = clip.GetInstanceID();
            if (_clipPeakCache.TryGetValue(id, out float cached))
            {
                return cached;
            }

            float peak = -1f;
            try
            {
                if (clip.loadType == AudioClipLoadType.DecompressOnLoad && clip.samples > 0 && clip.channels > 0)
                {
                    int frames = Math.Min(clip.samples, MaxPeakScanFrames);
                    int sampleCount = frames * clip.channels;
                    float[] buffer = new float[sampleCount];
                    if (clip.GetData(buffer, 0))
                    {
                        float maxAbs = 0f;
                        for (int i = 0; i < buffer.Length; i++)
                        {
                            float a = Mathf.Abs(buffer[i]);
                            if (a > maxAbs) maxAbs = a;
                        }
                        peak = maxAbs;
                    }
                }
            }
            catch
            {
                peak = -1f;
            }

            if (peak >= 0f)
            {
                _clipPeakCache[id] = peak;
            }
            return peak;
        }

        private static float ComputeNormalizedGameGain(float rawPeak)
        {
            if (rawPeak <= 0.005f)
            {
                return 1.0f;
            }
            return Mathf.Clamp(TargetGamePeak / rawPeak, MinGameNormGain, MaxGameNormGain);
        }

        public void StopPreview()
        {
            if (_previewSource != null)
            {
                _previewSource.Stop();
            }
        }

        public void StopAll()
        {
            if (_beaconSource != null)
            {
                _beaconSource.Stop();
            }
            if (_uiSource != null)
            {
                _uiSource.Stop();
            }
            if (_previewSource != null)
            {
                _previewSource.Stop();
            }
            ResetTargetTracking();
        }

        public void Dispose()
        {
            StopAll();
            DestroyUnityObj(_clipBeaconPulse);
            DestroyUnityObj(_clipBeaconArrival);
            DestroyUnityObj(_clipUiBoundary);
            DestroyUnityObj(_clipNotificationPing);
            DestroyUnityObj(_clipUiWrap);
            DestroyUnityObj(_clipUiActivate);
            DestroyUnityObj(_clipUiClose);
            DestroyUnityObj(_beaconSource);
            DestroyUnityObj(_uiSource);
            DestroyUnityObj(_previewSource);
        }

        private static void DestroyUnityObj(UnityEngine.Object? obj)
        {
            if (obj != null)
            {
                UnityEngine.Object.Destroy(obj);
            }
        }

        private static AudioClip CreateBeaconPulseClip(string name, float frequencyHz, float durationSeconds, float targetPeak)
        {
            int samples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * durationSeconds));
            float[] data = new float[samples];
            float attackSamples = Mathf.Min(samples * 0.2f, SampleRate * 0.008f);
            float releaseSamples = Mathf.Min(samples * 0.35f, SampleRate * 0.018f);

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / SampleRate;
                float phase = t * frequencyHz;
                float frac = phase - Mathf.Floor(phase);
                float tri = 4f * Mathf.Abs(frac - 0.5f) - 1f;
                float harm2 = Mathf.Sin(2f * Mathf.PI * frequencyHz * 2f * t) * 0.25f;

                float env = 1f;
                if (i < attackSamples) env = i / attackSamples;
                else if (i > samples - releaseSamples) env = (samples - i) / releaseSamples;

                data[i] = (tri + harm2) * env;
            }

            NormalizePeak(data, targetPeak);
            return BuildMonoClip(name, data);
        }

        private static AudioClip CreateBoundaryTickClip(string name, float startHz, float endHz, float durationSeconds, float targetPeak)
        {
            int samples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * durationSeconds));
            float[] data = new float[samples];
            float attackSamples = Mathf.Max(1f, SampleRate * 0.003f);
            double phase = 0.0;

            for (int i = 0; i < samples; i++)
            {
                float progress = (float)i / samples;
                float freq = Mathf.Lerp(startHz, endHz, progress);
                phase += 2.0 * Math.PI * freq / SampleRate;

                // Rich woody 1st + 2nd + 3rd harmonics so laptop speakers reproduce the low tick clearly
                float wave = (float)Math.Sin(phase)
                           + 0.45f * (float)Math.Sin(phase * 2.0)
                           + 0.20f * (float)Math.Sin(phase * 3.0);

                float env = i < attackSamples
                    ? i / attackSamples
                    : Mathf.Exp(-3.2f * progress) * (1f - progress * 0.25f);

                data[i] = wave * env;
            }

            NormalizePeak(data, targetPeak);
            return BuildMonoClip(name, data);
        }

        private static AudioClip CreateGlideChirpClip(string name, float startHz, float endHz, float durationSeconds, float attackSec, float targetPeak)
        {
            int samples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * durationSeconds));
            float[] data = new float[samples];
            float attackSamples = Mathf.Max(1f, SampleRate * attackSec);
            float tailSamples = Mathf.Max(1f, SampleRate * 0.008f);
            double phase = 0.0;

            for (int i = 0; i < samples; i++)
            {
                float progress = (float)i / samples;
                float freq = Mathf.Lerp(startHz, endHz, progress);
                phase += 2.0 * Math.PI * freq / SampleRate;

                float wave = (float)Math.Sin(phase)
                           + 0.30f * (float)Math.Sin(phase * 2.0)
                           + 0.10f * (float)Math.Sin(phase * 3.0);

                float env = i < attackSamples
                    ? i / attackSamples
                    : Mathf.Exp(-2.6f * progress);
                if (i > samples - tailSamples)
                {
                    env *= (samples - i) / tailSamples;
                }

                data[i] = wave * env;
            }

            NormalizePeak(data, targetPeak);
            return BuildMonoClip(name, data);
        }

        private static AudioClip CreateChimeClip(string name, float[] notesHz, float noteDurationSec, float targetPeak)
        {
            int noteSamples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * noteDurationSec));
            int totalSamples = noteSamples * notesHz.Length;
            float[] data = new float[totalSamples];
            float attackSamples = Mathf.Max(1f, Mathf.Min(noteSamples * 0.15f, SampleRate * 0.005f));
            float releaseSamples = Mathf.Max(1f, Mathf.Min(noteSamples * 0.35f, SampleRate * 0.015f));

            for (int n = 0; n < notesHz.Length; n++)
            {
                float freq = notesHz[n];
                int offset = n * noteSamples;
                for (int i = 0; i < noteSamples; i++)
                {
                    float t = (float)i / SampleRate;
                    float progress = (float)i / noteSamples;

                    float env = i < attackSamples
                        ? i / attackSamples
                        : Mathf.Exp(-1.8f * progress);
                    if (i > noteSamples - releaseSamples)
                    {
                        env *= (noteSamples - i) / releaseSamples;
                    }

                    float wave = Mathf.Sin(2f * Mathf.PI * freq * t)
                               + 0.30f * Mathf.Sin(4f * Mathf.PI * freq * t)
                               + 0.10f * Mathf.Sin(6f * Mathf.PI * freq * t);
                    data[offset + i] = wave * env;
                }
            }

            NormalizePeak(data, targetPeak);
            return BuildMonoClip(name, data);
        }

        private static void NormalizePeak(float[] data, float targetPeak)
        {
            float maxAbs = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Mathf.Abs(data[i]);
                if (a > maxAbs) maxAbs = a;
            }

            if (maxAbs <= 1e-6f)
            {
                return;
            }

            float scale = Mathf.Clamp(targetPeak, 0.05f, 0.98f) / maxAbs;
            for (int i = 0; i < data.Length; i++)
            {
                data[i] *= scale;
            }
        }

        private static AudioClip BuildMonoClip(string name, float[] data)
        {
            var clip = AudioClip.Create(name, data.Length, 1, SampleRate, stream: false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
