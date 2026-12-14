using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MilkiDeliveryAccess.Core.Updating
{
    /// <summary>
    /// Strict Semantic Versioning 2.0.0 parser and comparator (accepts optional leading 'v').
    /// </summary>
    public readonly struct SemVer : IComparable<SemVer>, IEquatable<SemVer>
    {
        private static readonly Regex SemVerRegex = new Regex(
            @"^[vV]?(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<pre>(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+(?<build>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$",
            RegexOptions.Compiled);

        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }
        public string PreRelease { get; }
        public string BuildMetadata { get; }

        public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

        public SemVer(int major, int minor, int patch, string? preRelease = null, string? buildMetadata = null)
        {
            if (major < 0) throw new ArgumentOutOfRangeException(nameof(major));
            if (minor < 0) throw new ArgumentOutOfRangeException(nameof(minor));
            if (patch < 0) throw new ArgumentOutOfRangeException(nameof(patch));

            Major = major;
            Minor = minor;
            Patch = patch;
            PreRelease = preRelease ?? string.Empty;
            BuildMetadata = buildMetadata ?? string.Empty;
        }

        public static bool TryParse(string? input, out SemVer version)
        {
            version = default;
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            var match = SemVerRegex.Match(input!.Trim());
            if (!match.Success)
            {
                return false;
            }

            if (!int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
                !int.TryParse(match.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ||
                !int.TryParse(match.Groups["patch"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
            {
                return false;
            }

            string pre = match.Groups["pre"].Success ? match.Groups["pre"].Value : string.Empty;
            string build = match.Groups["build"].Success ? match.Groups["build"].Value : string.Empty;
            version = new SemVer(major, minor, patch, pre, build);
            return true;
        }

        public static SemVer Parse(string input)
        {
            if (!TryParse(input, out var version))
            {
                throw new FormatException($"Invalid semantic version: '{input}'.");
            }
            return version;
        }

        public int CompareTo(SemVer other)
        {
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            if (c != 0) return c;
            c = Patch.CompareTo(other.Patch);
            if (c != 0) return c;

            bool thisPre = IsPreRelease;
            bool otherPre = other.IsPreRelease;
            if (!thisPre && !otherPre) return 0;
            if (!thisPre && otherPre) return 1;  // 1.0.0 > 1.0.0-alpha
            if (thisPre && !otherPre) return -1; // 1.0.0-alpha < 1.0.0

            string[] aParts = PreRelease.Split('.');
            string[] bParts = other.PreRelease.Split('.');
            int len = Math.Min(aParts.Length, bParts.Length);
            for (int i = 0; i < len; i++)
            {
                bool aNum = long.TryParse(aParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out long aVal);
                bool bNum = long.TryParse(bParts[i], NumberStyles.None, CultureInfo.InvariantCulture, out long bVal);

                if (aNum && bNum)
                {
                    int numCmp = aVal.CompareTo(bVal);
                    if (numCmp != 0) return numCmp;
                }
                else if (aNum && !bNum)
                {
                    return -1; // Numeric identifiers always have lower precedence than non-numeric
                }
                else if (!aNum && bNum)
                {
                    return 1;
                }
                else
                {
                    int strCmp = string.CompareOrdinal(aParts[i], bParts[i]);
                    if (strCmp != 0) return strCmp;
                }
            }

            return aParts.Length.CompareTo(bParts.Length);
        }

        public bool Equals(SemVer other) => CompareTo(other) == 0;

        public override bool Equals(object? obj) => obj is SemVer other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, PreRelease ?? string.Empty);

        public override string ToString()
        {
            string core = $"{Major}.{Minor}.{Patch}";
            if (!string.IsNullOrEmpty(PreRelease)) core += "-" + PreRelease;
            if (!string.IsNullOrEmpty(BuildMetadata)) core += "+" + BuildMetadata;
            return core;
        }

        public static bool operator ==(SemVer left, SemVer right) => left.Equals(right);
        public static bool operator !=(SemVer left, SemVer right) => !left.Equals(right);
        public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
        public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
        public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;
        public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;
    }
}
