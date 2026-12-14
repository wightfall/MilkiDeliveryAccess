using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Navigation
{
    public enum RelativeDirection
    {
        Here = 0,
        Left = 1,
        Right = 2
    }

    /// <summary>
    /// Pure 2D horizontal side-scrolling navigation and audio beacon math for Milki Delivery.
    /// </summary>
    public static class NavigationMath
    {
        /// <summary>
        /// World-unit to human-friendly meters scale factor (1 world unit = 2 meters).
        /// </summary>
        public const float MetersPerUnit = 2.0f;

        /// <summary>
        /// Threshold in world units within which a target is considered "here" (at Neha's bike).
        /// </summary>
        public const float HereThresholdUnits = 0.75f;

        /// <summary>
        /// Horizontal distance at which stereo pan reaches full left (-1) or full right (+1).
        /// </summary>
        public const float MaxPanDistanceUnits = 12.0f;

        public const float MinBeaconPitchHz = 360.0f;
        public const float MaxBeaconPitchHz = 880.0f;
        public const float MinBeaconPulseSeconds = 0.14f;
        public const float MaxBeaconPulseSeconds = 0.85f;
        public const float MaxBeaconRangeUnits = 20.0f;

        public static float ComputeRelativeOffset(float playerX, float targetX) => targetX - playerX;

        public static float ComputeDistanceMeters(float playerX, float targetX) =>
            Math.Abs(targetX - playerX) * MetersPerUnit;

        public static int ComputeRoundedMeters(float playerX, float targetX) =>
            (int)Math.Round(ComputeDistanceMeters(playerX, targetX), MidpointRounding.AwayFromZero);

        public static RelativeDirection ComputeDirection(float playerX, float targetX, float hereThresholdUnits = HereThresholdUnits)
        {
            float dx = targetX - playerX;
            if (Math.Abs(dx) <= hereThresholdUnits)
            {
                return RelativeDirection.Here;
            }
            return dx < 0f ? RelativeDirection.Left : RelativeDirection.Right;
        }

        /// <summary>
        /// Computes stereo pan in [-1.0 (full left), +1.0 (full right)].
        /// </summary>
        public static float ComputeStereoPan(float playerX, float targetX, float maxPanDistanceUnits = MaxPanDistanceUnits)
        {
            if (maxPanDistanceUnits <= 0f)
            {
                return 0f;
            }

            float raw = (targetX - playerX) / maxPanDistanceUnits;
            if (raw < -1f) return -1f;
            if (raw > 1f) return 1f;
            return raw;
        }

        /// <summary>
        /// Computes audio beacon pitch in Hz: higher pitch as player gets closer to target.
        /// </summary>
        public static float ComputeBeaconPitchHz(float playerX, float targetX, float maxRangeUnits = MaxBeaconRangeUnits)
        {
            float proximity = ComputeProximityFactor(playerX, targetX, maxRangeUnits);
            return MinBeaconPitchHz + (MaxBeaconPitchHz - MinBeaconPitchHz) * proximity;
        }

        /// <summary>
        /// Computes audio beacon pulse interval in seconds: faster pulses as player gets closer.
        /// </summary>
        public static float ComputeBeaconPulseIntervalSeconds(float playerX, float targetX, float maxRangeUnits = MaxBeaconRangeUnits)
        {
            float proximity = ComputeProximityFactor(playerX, targetX, maxRangeUnits);
            return MaxBeaconPulseSeconds - (MaxBeaconPulseSeconds - MinBeaconPulseSeconds) * proximity;
        }

        /// <summary>
        /// Sorts world targets strictly left-to-right by world X coordinate, with deterministic tie-breaking.
        /// </summary>
        public static List<T> SortLeftToRight<T>(IEnumerable<T> items, Func<T, float> xSelector, Func<T, string>? tieBreakerSelector = null)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (xSelector == null) throw new ArgumentNullException(nameof(xSelector));

            var list = new List<T>(items);
            list.Sort((a, b) =>
            {
                int cmp = xSelector(a).CompareTo(xSelector(b));
                if (cmp != 0 || tieBreakerSelector == null)
                {
                    return cmp;
                }
                return string.Compare(tieBreakerSelector(a), tieBreakerSelector(b), StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>
        /// Computes a clamped horizontal target X for manual bike riding at a <c>WorldStop</c>
        /// centered around <paramref name="centerX"/> within <c>[centerX - radius, centerX + radius]</c>.
        /// Reports <paramref name="hitEdgeSide"/> = -1 when pushing against the left edge,
        /// +1 when pushing against the right edge, or 0 otherwise.
        /// </summary>
        public static float ComputeManualRideTargetX(
            float currentX,
            float centerX,
            float radius,
            float axis,
            float stepDistance,
            out int hitEdgeSide,
            float edgeTolerance = 0.1f)
        {
            float safeRadius = radius > 0f ? radius : 10f;
            float minX = centerX - safeRadius;
            float maxX = centerX + safeRadius;
            float tol = edgeTolerance >= 0f ? edgeTolerance : 0.1f;

            if (axis < 0f && currentX <= minX + tol)
            {
                hitEdgeSide = -1;
                return minX;
            }

            if (axis > 0f && currentX >= maxX - tol)
            {
                hitEdgeSide = 1;
                return maxX;
            }

            hitEdgeSide = 0;
            float raw = currentX + axis * Math.Abs(stepDistance);
            if (raw < minX) return minX;
            if (raw > maxX) return maxX;
            return raw;
        }

        private static float ComputeProximityFactor(float playerX, float targetX, float maxRangeUnits)
        {
            if (maxRangeUnits <= 0f)
            {
                return 1f;
            }

            float dist = Math.Abs(targetX - playerX);
            float t = 1f - (dist / maxRangeUnits);
            if (t < 0f) return 0f;
            if (t > 1f) return 1f;
            return t;
        }
    }
}
