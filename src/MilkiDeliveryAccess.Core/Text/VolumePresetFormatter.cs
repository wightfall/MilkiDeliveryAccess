using System;
using MilkiDeliveryAccess.Core.Localization;

namespace MilkiDeliveryAccess.Core.Text
{
    /// <summary>
    /// Natural discrete volume preset levels mapped from integer step sliders/bars.
    /// </summary>
    public enum VolumePresetLevel
    {
        Muted = 0,
        VeryLow = 1,
        Low = 2,
        Normal = 3,
        High = 4,
        Loud = 5,
        Maximum = 6
    }

    /// <summary>
    /// Localized formatter mapping discrete integer volume steps <c>(current, max)</c>
    /// to natural preset names (e.g. Muted / Very Low / Low / Normal / High / Loud / Maximum
    /// and Thai equivalents) plus percentage and optional step readout (<c>X of Y</c>).
    /// </summary>
    public static class VolumePresetFormatter
    {
        /// <summary>
        /// Maps a discrete integer volume step into a natural <see cref="VolumePresetLevel"/>.
        /// Specifically for 3-step controls (<paramref name="max"/> == 3):
        /// 0 = <see cref="VolumePresetLevel.Muted"/>, 1 = <see cref="VolumePresetLevel.Low"/>,
        /// 2 = <see cref="VolumePresetLevel.Normal"/>, 3 = <see cref="VolumePresetLevel.Loud"/>.
        /// Handles any <paramref name="max"/> cleanly, clamping out-of-range inputs.
        /// </summary>
        public static VolumePresetLevel GetPresetLevel(int current, int max)
        {
            if (max <= 0 || current <= 0)
            {
                return VolumePresetLevel.Muted;
            }

            if (current > max)
            {
                current = max;
            }

            switch (max)
            {
                case 1:
                    return VolumePresetLevel.Maximum;

                case 2:
                    return current == 1 ? VolumePresetLevel.Normal : VolumePresetLevel.Maximum;

                case 3:
                    return current switch
                    {
                        1 => VolumePresetLevel.Low,
                        2 => VolumePresetLevel.Normal,
                        _ => VolumePresetLevel.Loud
                    };

                case 4:
                    return current switch
                    {
                        1 => VolumePresetLevel.Low,
                        2 => VolumePresetLevel.Normal,
                        3 => VolumePresetLevel.High,
                        _ => VolumePresetLevel.Maximum
                    };

                case 5:
                    return current switch
                    {
                        1 => VolumePresetLevel.VeryLow,
                        2 => VolumePresetLevel.Low,
                        3 => VolumePresetLevel.Normal,
                        4 => VolumePresetLevel.Loud,
                        _ => VolumePresetLevel.Maximum
                    };

                case 6:
                    return current switch
                    {
                        1 => VolumePresetLevel.VeryLow,
                        2 => VolumePresetLevel.Low,
                        3 => VolumePresetLevel.Normal,
                        4 => VolumePresetLevel.High,
                        5 => VolumePresetLevel.Loud,
                        _ => VolumePresetLevel.Maximum
                    };

                default:
                {
                    if (current >= max)
                    {
                        return VolumePresetLevel.Maximum;
                    }

                    double ratio = (double)current / max;
                    if (ratio <= 0.20) return VolumePresetLevel.VeryLow;
                    if (ratio <= 0.40) return VolumePresetLevel.Low;
                    if (ratio <= 0.60) return VolumePresetLevel.Normal;
                    if (ratio <= 0.75) return VolumePresetLevel.High;
                    return VolumePresetLevel.Loud;
                }
            }
        }

        /// <summary>
        /// Converts a discrete step <c>(current, max)</c> into a rounded integer percentage in <c>[0, 100]</c>.
        /// </summary>
        public static int ToPercent(int current, int max)
        {
            if (max <= 0 || current <= 0)
            {
                return 0;
            }

            if (current >= max)
            {
                return 100;
            }

            return (int)Math.Round(current * 100.0 / max, MidpointRounding.AwayFromZero);
        }

        public static string GetPresetKey(VolumePresetLevel level) => level switch
        {
            VolumePresetLevel.Muted => "volume.preset.muted",
            VolumePresetLevel.VeryLow => "volume.preset.very_low",
            VolumePresetLevel.Low => "volume.preset.low",
            VolumePresetLevel.Normal => "volume.preset.normal",
            VolumePresetLevel.High => "volume.preset.high",
            VolumePresetLevel.Loud => "volume.preset.loud",
            VolumePresetLevel.Maximum => "volume.preset.maximum",
            _ => "volume.preset.muted"
        };

        public static string GetPresetName(VolumePresetLevel level, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return TextSanitizer.NormalizeForSpeech(loc.T(GetPresetKey(level)), loc.CurrentLanguage);
        }

        public static string GetPresetName(int current, int max, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return GetPresetName(GetPresetLevel(current, max), loc);
        }

        /// <summary>
        /// Formats a discrete volume bar step for speech using the active locale.
        /// Example for <c>(2, 3)</c> in English:
        /// - <c>announcePosition=true, includePercent=true</c>: <c>"Normal, 67%, 2 of 3"</c>
        /// - <c>announcePosition=false, includePercent=true</c>: <c>"Normal, 67%"</c>
        /// - <c>announcePosition=true, includePercent=false</c>: <c>"Normal, 2 of 3"</c>
        /// - <c>announcePosition=false, includePercent=false</c>: <c>"Normal"</c>
        /// </summary>
        public static string Format(
            int current,
            int max,
            LocalizationManager loc,
            bool announcePosition = true,
            bool includePercent = true)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));

            int safeMax = max < 0 ? 0 : max;
            int safeCurrent = safeMax == 0 ? 0 : Math.Max(0, Math.Min(current, safeMax));

            string preset = GetPresetName(safeCurrent, safeMax, loc);
            int percent = ToPercent(safeCurrent, safeMax);
            bool showStep = announcePosition && safeMax > 0;

            string raw;
            if (includePercent && showStep)
            {
                raw = loc.T("volume.format.full", preset, percent, safeCurrent, safeMax);
            }
            else if (includePercent)
            {
                raw = loc.T("volume.format.percent", preset, percent);
            }
            else if (showStep)
            {
                raw = loc.T("volume.format.step", preset, safeCurrent, safeMax);
            }
            else
            {
                raw = preset;
            }

            return TextSanitizer.NormalizeForSpeech(raw, loc.CurrentLanguage);
        }
    }
}
