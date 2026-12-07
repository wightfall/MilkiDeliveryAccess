using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Audio
{
    /// <summary>
    /// Procedural stereo audio beacon + synthesized UI feedback cues + dedicated unscaled-time
    /// sound cue preview player for all 25 ESoundName game cues in the Shift+F1 Reference Browser.
    /// </summary>
    internal sealed class AudioBeaconSystem
    {
        private const int SampleRate = 44100;

        private readonly GameObject _host;
        private readonly AudioSource _beaconSource;
        private readonly AudioSource _previewSource;

        private readonly AudioClip _clipBeaconPulse;
        private readonly AudioClip _clipBeaconArrival;
        private readonly AudioClip _clipUiBoundary;
        private readonly AudioClip _clipNotificationPing;

        private float _beaconTimer;
        private bool _wasHere;

        public bool BeaconEnabled { get; set; }
        public float Volume { get; set; } = 0.35f;

        public AudioBeaconSystem(GameObject host, bool enabled, float volume)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            BeaconEnabled = enabled;
            Volume = Mathf.Clamp01(volume);

            _beaconSource = _host.AddComponent<AudioSource>();
            _beaconSource.playOnAwake = false;
            _beaconSource.loop = false;
            _beaconSource.spatialBlend = 0f;
            _beaconSource.ignoreListenerPause = true;

            _previewSource = _host.AddComponent<AudioSource>();
            _previewSource.playOnAwake = false;
            _previewSource.loop = false;
            _previewSource.spatialBlend = 0f;
            _previewSource.ignoreListenerPause = true;

            // Synthesize clean stereo/mono clips at runtime (zero external audio asset files needed)
            _clipBeaconPulse = CreateToneClip("MDAccess_BeaconPulse", 440f, 0.085f, isTriangle: true);
            _clipBeaconArrival = CreateChimeClip("MDAccess_BeaconArrival", new[] { 523.25f, 659.25f, 783.99f }, 0.075f);
            _clipUiBoundary = CreateToneClip("MDAccess_UiBoundary", 210f, 0.055f, isTriangle: false);
            _clipNotificationPing = CreateChimeClip("MDAccess_NotificationPing", new[] { 783.99f, 987.77f }, 0.07f);
        }

        public void ResetTargetTracking()
        {
            _beaconTimer = 0f;
            _wasHere = false;
        }

        /// <summary>
        /// Updates the live stereo audio beacon pointing from playerX toward targetX.
        /// Plays a gentle arrival chime once Neha enters the target's "here" zone.
        /// </summary>
        public void UpdateBeacon(float playerX, float targetX, float deltaTime)
        {
            if (!BeaconEnabled || Volume <= 0.001f)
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
            _beaconTimer -= deltaTime;
            if (_beaconTimer > 0f)
            {
                return;
            }

            float pan = NavigationMath.ComputeStereoPan(playerX, targetX);
            float hz = NavigationMath.ComputeBeaconPitchHz(playerX, targetX);
            float interval = NavigationMath.ComputeBeaconPulseIntervalSeconds(playerX, targetX);

            _beaconSource.panStereo = pan;
            _beaconSource.pitch = Mathf.Clamp(hz / 440f, 0.5f, 2.5f);
            _beaconSource.PlayOneShot(_clipBeaconPulse, Volume);
            _beaconTimer = interval;
        }

        public void PlayModCue(ModAudioCue cue, float pan = 0f)
        {
            float vol = Mathf.Max(0.2f, Volume);
            _previewSource.Stop();
            _previewSource.panStereo = Mathf.Clamp(pan, -1f, 1f);
            _previewSource.pitch = 1f;

            switch (cue)
            {
                case ModAudioCue.BeaconTarget:
                    _previewSource.panStereo = pan;
                    _previewSource.pitch = 1.25f;
                    _previewSource.PlayOneShot(_clipBeaconPulse, vol);
                    break;
                case ModAudioCue.BeaconArrival:
                    _previewSource.PlayOneShot(_clipBeaconArrival, vol);
                    break;
                case ModAudioCue.UiBoundary:
                    _previewSource.PlayOneShot(_clipUiBoundary, vol * 0.85f);
                    break;
                case ModAudioCue.NotificationPing:
                    _previewSource.PlayOneShot(_clipNotificationPing, vol);
                    break;
            }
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
                PlayModCue(cue.ModCue, cue.ModCue == ModAudioCue.BeaconTarget ? 0.45f : 0f);
                return;
            }

            var soundName = (ESoundName)cue.SoundNameId;
            if (TryPlayGameClipDirect(soundName))
            {
                return;
            }

            // Fallback to game's SoundsManager (clearing per-frame dedupe list first)
            try
            {
                var played = GameReflection.GetSoundsPlayedThisFrame();
                played?.Remove(soundName);
                SoundsManager.PlaySound(soundName, 1f, 1f, EAudioMixer.Sounds);
            }
            catch
            {
                // Ignore if SoundsManager is not yet initialized
            }
        }

        private bool TryPlayGameClipDirect(ESoundName soundName)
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

            _previewSource.Stop();
            _previewSource.panStereo = 0f;
            _previewSource.pitch = 1f;
            float vol = Mathf.Clamp(sdo.Volume * 2.5f, 0.25f, 0.9f);
            _previewSource.PlayOneShot(sdo.Clip, vol);
            return true;
        }

        public void StopPreview()
        {
            if (_previewSource != null)
            {
                _previewSource.Stop();
            }
        }

        private static AudioClip CreateToneClip(string name, float frequencyHz, float durationSeconds, bool isTriangle)
        {
            int samples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * durationSeconds));
            float[] data = new float[samples];
            float fadeSamples = Mathf.Min(samples * 0.25f, SampleRate * 0.012f);

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / SampleRate;
                float phase = t * frequencyHz;
                float wave;
                if (isTriangle)
                {
                    float frac = phase - Mathf.Floor(phase);
                    wave = 4f * Mathf.Abs(frac - 0.5f) - 1f;
                }
                else
                {
                    wave = Mathf.Sin(2f * Mathf.PI * phase);
                }

                float env = 1f;
                if (i < fadeSamples) env = i / fadeSamples;
                else if (i > samples - fadeSamples) env = (samples - i) / fadeSamples;

                data[i] = wave * env * 0.55f;
            }

            var clip = AudioClip.Create(name, samples, 1, SampleRate, stream: false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateChimeClip(string name, float[] notesHz, float noteDurationSec)
        {
            int noteSamples = Mathf.Max(64, Mathf.RoundToInt(SampleRate * noteDurationSec));
            int totalSamples = noteSamples * notesHz.Length;
            float[] data = new float[totalSamples];

            for (int n = 0; n < notesHz.Length; n++)
            {
                float freq = notesHz[n];
                int offset = n * noteSamples;
                for (int i = 0; i < noteSamples; i++)
                {
                    float t = (float)i / SampleRate;
                    float progress = (float)i / noteSamples;
                    float env = Mathf.Sin(Mathf.PI * progress);
                    float wave = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.7f
                               + Mathf.Sin(4f * Mathf.PI * freq * t) * 0.2f;
                    data[offset + i] = wave * env * 0.5f;
                }
            }

            var clip = AudioClip.Create(name, totalSamples, 1, SampleRate, stream: false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
