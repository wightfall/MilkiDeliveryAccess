using System;

namespace MilkiDeliveryAccess.Core.Localization
{
    public sealed class LanguageInfo : IEquatable<LanguageInfo>
    {
        public string Code { get; }
        public string EnglishName { get; }
        public string NativeName { get; }
        public bool IsBuiltIn { get; }

        public LanguageInfo(string code, string englishName, string nativeName, bool isBuiltIn = false)
        {
            Code = (code ?? throw new ArgumentNullException(nameof(code))).Trim().ToLowerInvariant();
            EnglishName = string.IsNullOrWhiteSpace(englishName) ? Code : englishName.Trim();
            NativeName = string.IsNullOrWhiteSpace(nativeName) ? EnglishName : nativeName.Trim();
            IsBuiltIn = isBuiltIn;
        }

        public bool Equals(LanguageInfo? other) =>
            other != null && string.Equals(Code, other.Code, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => Equals(obj as LanguageInfo);

        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Code);

        public override string ToString() => $"{NativeName} ({Code})";
    }
}
