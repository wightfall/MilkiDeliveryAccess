using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Input;
using MilkiDeliveryAccess.Core.Serialization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Localization
{
    /// <summary>
    /// Bilingual (EN + TH built-in) and extensible localization manager for both mod UI text
    /// and runtime game text translation (with exact, normalized, multi-line, and dynamic pattern matching).
    /// </summary>
    public sealed class LocalizationManager
    {
        public const string DefaultLanguage = "en";
        public const string GamepadKeySuffix = ".gamepad";

        private static readonly Regex DayPattern = new Regex(@"^DAY\s+(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DistancePattern = new Regex(@"^(\d+(?:\.\d+)?)\s*m$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex QuantityPrefixPattern = new Regex(@"^x\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RatioPattern = new Regex(@"^(\d+)\s*/\s*(\d+)$", RegexOptions.Compiled);
        /// <summary>Thai clock times are read from 0:00 to 23:59, without morning or afternoon.</summary>
        private static bool Uses24HourClock(string lang) => string.Equals(lang, "th", StringComparison.OrdinalIgnoreCase);

        private static readonly Regex TimeAmPmPattern = new Regex(@"^(\d{1,2}):(\d{2})\s*(AM|PM)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LastSaveMinutesPattern = new Regex(@"^Last save:\s*(\d+)\s*minute(?:s)?\s*ago\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LastSaveSecondsPattern = new Regex(@"^Last save:\s*(\d+)\s*second(?:s)?\s*ago\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LastSaveHoursPattern = new Regex(@"^Last save:\s*(\d+)\s*hour(?:s)?\s*ago\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LastSaveJustNowPattern = new Regex(@"^Last save:\s*(?:just now|< ?1 minute ago|less than a minute ago)\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LastSaveNeverPattern = new Regex(@"^Last save:\s*(?:never|none|-)\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DeliverFreshMilkPattern = new Regex(@"^Deliver\s+(\d+)\s+fresh\s+milk\.?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TrailingProgressCounterPattern = new Regex(@"^(.*?)(\s*\(\d+\s*/\s*\d+\))$", RegexOptions.Compiled);

        private readonly Dictionary<string, LanguageInfo> _languages = new Dictionary<string, LanguageInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _languageOrder = new List<string>();
        private readonly Dictionary<string, Dictionary<string, string>> _modCatalogs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> _gameCatalogsExact = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> _gameCatalogsNormalized = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private string _currentLanguage = DefaultLanguage;

        public event Action<string>? LanguageChanged;

        public string CurrentLanguage => _currentLanguage;

        /// <summary>
        /// Active input mode used by <see cref="T(string, object[])"/> to automatically prefer
        /// <c>&lt;key&gt;.gamepad</c> prompts and help strings while using a controller.
        /// </summary>
        public InputMode ActiveInputMode { get; set; } = InputMode.Keyboard;

        public LanguageInfo CurrentLanguageInfo =>
            _languages.TryGetValue(_currentLanguage, out var info)
                ? info
                : new LanguageInfo(_currentLanguage, _currentLanguage, _currentLanguage);

        public IReadOnlyList<LanguageInfo> AvailableLanguages
        {
            get
            {
                var list = new List<LanguageInfo>(_languageOrder.Count);
                for (int i = 0; i < _languageOrder.Count; i++)
                {
                    if (_languages.TryGetValue(_languageOrder[i], out var info))
                    {
                        list.Add(info);
                    }
                }
                return list;
            }
        }

        public LocalizationManager(bool loadEmbeddedResources = true)
        {
            RegisterLanguage(new LanguageInfo("en", "English", "English", isBuiltIn: true));
            RegisterLanguage(new LanguageInfo("th", "Thai", "ไทย", isBuiltIn: true));

            if (loadEmbeddedResources)
            {
                LoadEmbeddedModCatalog("en", "MilkiDeliveryAccess.Core.Resources.mod_en.txt");
                LoadEmbeddedModCatalog("th", "MilkiDeliveryAccess.Core.Resources.mod_th.txt");
            }
        }

        public void RegisterLanguage(LanguageInfo info)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            if (!_languages.ContainsKey(info.Code))
            {
                _languageOrder.Add(info.Code);
            }
            _languages[info.Code] = info;
        }

        public void LoadModCatalog(string langCode, IDictionary<string, string> catalog)
        {
            if (string.IsNullOrWhiteSpace(langCode)) throw new ArgumentException("Language code cannot be empty.", nameof(langCode));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));

            string normalized = NormalizeLangCode(langCode);
            EnsureLanguageRegistered(normalized, catalog);

            if (!_modCatalogs.TryGetValue(normalized, out var target))
            {
                target = new Dictionary<string, string>(StringComparer.Ordinal);
                _modCatalogs[normalized] = target;
            }

            foreach (var kvp in catalog)
            {
                if (!string.IsNullOrEmpty(kvp.Key))
                {
                    target[kvp.Key] = kvp.Value ?? string.Empty;
                }
            }
        }

        public void LoadGameCatalog(string langCode, IDictionary<string, string> catalog)
        {
            if (string.IsNullOrWhiteSpace(langCode)) throw new ArgumentException("Language code cannot be empty.", nameof(langCode));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));

            string normalized = NormalizeLangCode(langCode);
            EnsureLanguageRegistered(normalized, null);

            if (!_gameCatalogsExact.TryGetValue(normalized, out var exact))
            {
                exact = new Dictionary<string, string>(StringComparer.Ordinal);
                _gameCatalogsExact[normalized] = exact;
            }

            if (!_gameCatalogsNormalized.TryGetValue(normalized, out var norm))
            {
                norm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _gameCatalogsNormalized[normalized] = norm;
            }

            foreach (var kvp in catalog)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                {
                    continue;
                }

                string val = kvp.Value ?? string.Empty;
                exact[kvp.Key] = val;

                string sanitizedKey = TextSanitizer.Sanitize(kvp.Key, collapseNewlines: false);
                if (sanitizedKey.Length > 0 && !exact.ContainsKey(sanitizedKey))
                {
                    exact[sanitizedKey] = val;
                }

                string normKey = TextSanitizer.NormalizeForLookup(kvp.Key);
                if (normKey.Length > 0)
                {
                    norm[normKey] = val;
                }
            }
        }

        /// <summary>
        /// Dynamically discovers and loads external <c>locales/mod_&lt;code&gt;.txt</c> and <c>locales/game_&lt;code&gt;.txt</c>
        /// canonical plain-text locale files. Falls back read-only to legacy <c>.json</c> files for any language code
        /// that does not have a matching <c>.txt</c> file in <paramref name="localesDirectory"/>.
        /// Returns the number of locale files loaded.
        /// </summary>
        public int LoadExternalLocales(string localesDirectory)
        {
            if (string.IsNullOrWhiteSpace(localesDirectory) || !Directory.Exists(localesDirectory))
            {
                return 0;
            }

            int loaded = 0;
            var loadedModTxtCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loadedGameTxtCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] txtFiles = Directory.GetFiles(localesDirectory, "*.txt", SearchOption.TopDirectoryOnly);
            Array.Sort(txtFiles, StringComparer.OrdinalIgnoreCase);

            // 1. Canonical mod_*.txt first so language metadata (lang.english_name / lang.native_name) registers first.
            for (int i = 0; i < txtFiles.Length; i++)
            {
                string filePath = txtFiles[i];
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (!string.IsNullOrEmpty(fileName) && fileName.StartsWith("mod_", StringComparison.OrdinalIgnoreCase))
                {
                    string code = NormalizeLangCode(fileName.Substring(4));
                    if (code.Length > 0 && TryLoadTextLocaleFile(filePath, out var dict))
                    {
                        LoadModCatalog(code, dict);
                        loadedModTxtCodes.Add(code);
                        loaded++;
                    }
                }
            }

            // 2. Legacy read-only mod_*.json fallback when no matching mod_<code>.txt exists.
            string[] jsonFiles = Directory.GetFiles(localesDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(jsonFiles, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < jsonFiles.Length; i++)
            {
                string filePath = jsonFiles[i];
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (!string.IsNullOrEmpty(fileName) && fileName.StartsWith("mod_", StringComparison.OrdinalIgnoreCase))
                {
                    string code = NormalizeLangCode(fileName.Substring(4));
                    if (code.Length > 0 && !loadedModTxtCodes.Contains(code) && TryLoadJsonFile(filePath, out var dict))
                    {
                        LoadModCatalog(code, dict);
                        loaded++;
                    }
                }
            }

            // 3. Canonical game_*.txt catalogs.
            for (int i = 0; i < txtFiles.Length; i++)
            {
                string filePath = txtFiles[i];
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (!string.IsNullOrEmpty(fileName) && fileName.StartsWith("game_", StringComparison.OrdinalIgnoreCase))
                {
                    string code = NormalizeLangCode(fileName.Substring(5));
                    if (code.Length > 0 && TryLoadTextLocaleFile(filePath, out var dict))
                    {
                        LoadGameCatalog(code, dict);
                        loadedGameTxtCodes.Add(code);
                        loaded++;
                    }
                }
            }

            // 4. Legacy read-only game_*.json fallback when no matching game_<code>.txt exists.
            for (int i = 0; i < jsonFiles.Length; i++)
            {
                string filePath = jsonFiles[i];
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (!string.IsNullOrEmpty(fileName) && fileName.StartsWith("game_", StringComparison.OrdinalIgnoreCase))
                {
                    string code = NormalizeLangCode(fileName.Substring(5));
                    if (code.Length > 0 && !loadedGameTxtCodes.Contains(code) && TryLoadJsonFile(filePath, out var dict))
                    {
                        LoadGameCatalog(code, dict);
                        loaded++;
                    }
                }
            }

            return loaded;
        }

        public bool SetLanguage(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return false;
            }

            string normalized = NormalizeLangCode(code);
            if (!_languages.ContainsKey(normalized))
            {
                return false;
            }

            if (string.Equals(_currentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            _currentLanguage = normalized;
            LanguageChanged?.Invoke(_currentLanguage);
            return true;
        }

        public string CycleLanguage()
        {
            if (_languageOrder.Count == 0)
            {
                return _currentLanguage;
            }

            int currentIndex = _languageOrder.FindIndex(c => string.Equals(c, _currentLanguage, StringComparison.OrdinalIgnoreCase));
            int nextIndex = (currentIndex + 1) % _languageOrder.Count;
            string nextCode = _languageOrder[nextIndex];
            SetLanguage(nextCode);
            return _currentLanguage;
        }

        /// <summary>
        /// Looks up a localized mod UI string by key (adapting automatically to <see cref="ActiveInputMode"/>
        /// when a <c>.gamepad</c> variant exists), falling back to English then the raw key.
        /// </summary>
        public string T(string key, params object[] args)
        {
            return TForMode(ActiveInputMode, key, args);
        }

        /// <summary>
        /// Looks up a localized mod UI string by key for an explicit <see cref="InputMode"/>.
        /// When <paramref name="mode"/> is <see cref="InputMode.Controller"/>, prefers <c>&lt;key&gt;.gamepad</c>
        /// in the active language before falling back to the base key in the active language, then English.
        /// </summary>
        public string TForMode(InputMode mode, string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            string template = ResolveModTemplate(mode, key);

            if (args == null || args.Length == 0)
            {
                return template;
            }

            try
            {
                string formatted = string.Format(CultureInfo.InvariantCulture, template, args);
                return TextSanitizer.NormalizeForSpeech(formatted, _currentLanguage);
            }
            catch (FormatException)
            {
                return template;
            }
        }

        private string ResolveModTemplate(InputMode mode, string key)
        {
            if (mode == InputMode.Controller && !key.EndsWith(GamepadKeySuffix, StringComparison.Ordinal))
            {
                string gamepadKey = key + GamepadKeySuffix;
                string? localizedGamepad = LookupModString(_currentLanguage, gamepadKey);
                if (localizedGamepad != null)
                {
                    return localizedGamepad;
                }

                // Preserve active language's base string (e.g. community locale without .gamepad keys)
                // rather than falling back to English mid-session.
                if (!string.Equals(_currentLanguage, DefaultLanguage, StringComparison.OrdinalIgnoreCase))
                {
                    string? localizedBase = LookupModString(_currentLanguage, key);
                    if (localizedBase != null)
                    {
                        return localizedBase;
                    }

                    string? defaultGamepad = LookupModString(DefaultLanguage, gamepadKey);
                    if (defaultGamepad != null)
                    {
                        return defaultGamepad;
                    }
                }
            }

            return LookupModString(_currentLanguage, key)
                ?? LookupModString(DefaultLanguage, key)
                ?? key;
        }

        /// <summary>
        /// Joins speech fragments using language-aware sentence punctuation for <see cref="CurrentLanguage"/>.
        /// </summary>
        public string JoinSentences(params string?[]? parts)
        {
            return TextSanitizer.JoinSentences(_currentLanguage, parts);
        }

        /// <summary>
        /// Formats a duration in minutes using localized hour/minute phrases (never "H:MM minutes").
        /// </summary>
        public string FormatDurationMinutes(int totalMinutes)
        {
            if (totalMinutes < 0)
            {
                totalMinutes = 0;
            }

            int hours = totalMinutes / 60;
            int mins = totalMinutes % 60;
            if (hours == 0)
            {
                return T("mod.time.minutes", mins);
            }
            if (mins == 0)
            {
                return hours == 1 ? T("mod.time.hour_singular") : T("mod.time.hours", hours);
            }
            return hours == 1
                ? T("mod.time.hour_singular_minutes", mins)
                : T("mod.time.hours_minutes", hours, mins);
        }

        /// <summary>
        /// Normalizes speech punctuation for <see cref="CurrentLanguage"/> (collapsing accidental <c>..</c>
        /// while preserving <c>...</c>, eliminating <c>!.</c>/<c>?.</c>/<c>:.</c>, and removing stray ASCII periods in Thai).
        /// </summary>
        public string NormalizeForSpeech(string? text)
        {
            return TextSanitizer.NormalizeForSpeech(text, _currentLanguage);
        }

        /// <summary>
        /// Translates raw English game text into the active language using exact, normalized,
        /// multi-line, and dynamic runtime pattern matching. Returns cleaned English when language is "en"
        /// or when no translation exists.
        /// </summary>
        public string TranslateGameText(string? rawEnglish)
        {
            string sanitized = TextSanitizer.Sanitize(rawEnglish, collapseNewlines: false);
            if (sanitized.Length == 0)
            {
                return string.Empty;
            }

            if (string.Equals(_currentLanguage, DefaultLanguage, StringComparison.OrdinalIgnoreCase))
            {
                return sanitized;
            }

            if (TryLookupGameTranslation(_currentLanguage, rawEnglish!, sanitized, out string direct))
            {
                return direct;
            }

            // Try dynamic runtime patterns (DAY N, Last save: ..., 12m, x3, 2 / 5, 8:00 AM, Label: Value)
            if (TryTranslateDynamicPattern(sanitized, out string dynamicResult))
            {
                return dynamicResult;
            }

            // Try line-by-line translation for multi-line game text
            if (sanitized.IndexOf('\n') >= 0)
            {
                string[] lines = sanitized.Split('\n');
                bool anyTranslated = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length == 0) continue;

                    if (TryLookupGameTranslation(_currentLanguage, line, line, out string translatedLine) ||
                        TryTranslateDynamicPattern(line, out translatedLine))
                    {
                        lines[i] = translatedLine;
                        anyTranslated = true;
                    }
                }

                if (anyTranslated)
                {
                    return string.Join("\n", lines);
                }
            }

            return sanitized;
        }

        public bool HasGameCatalog(string langCode)
        {
            string normalized = NormalizeLangCode(langCode);
            return _gameCatalogsExact.TryGetValue(normalized, out var map) && map.Count > 0;
        }

        public int GetGameCatalogCount(string langCode)
        {
            string normalized = NormalizeLangCode(langCode);
            return _gameCatalogsExact.TryGetValue(normalized, out var map) ? map.Count : 0;
        }

        private bool TryLookupGameTranslation(string langCode, string raw, string sanitized, out string translated)
        {
            translated = string.Empty;
            if (_gameCatalogsExact.TryGetValue(langCode, out var exact))
            {
                if (exact.TryGetValue(raw, out string? v1) && !string.IsNullOrEmpty(v1))
                {
                    translated = v1;
                    return true;
                }

                if (exact.TryGetValue(sanitized, out string? v2) && !string.IsNullOrEmpty(v2))
                {
                    translated = v2;
                    return true;
                }
            }

            if (_gameCatalogsNormalized.TryGetValue(langCode, out var norm))
            {
                string normKey = TextSanitizer.NormalizeForLookup(sanitized);
                if (norm.TryGetValue(normKey, out string? v3) && !string.IsNullOrEmpty(v3))
                {
                    translated = v3;
                    return true;
                }
            }

            return false;
        }

        private bool TryTranslateDynamicPattern(string text, out string translated)
        {
            translated = string.Empty;

            var dayMatch = DayPattern.Match(text);
            if (dayMatch.Success)
            {
                translated = T("pattern.day", dayMatch.Groups[1].Value);
                return true;
            }

            var distMatch = DistancePattern.Match(text);
            if (distMatch.Success)
            {
                translated = T("pattern.meters", distMatch.Groups[1].Value);
                return true;
            }

            var qtyMatch = QuantityPrefixPattern.Match(text);
            if (qtyMatch.Success)
            {
                translated = T("pattern.quantity", qtyMatch.Groups[1].Value);
                return true;
            }

            var ratioMatch = RatioPattern.Match(text);
            if (ratioMatch.Success)
            {
                translated = T("pattern.ratio", ratioMatch.Groups[1].Value, ratioMatch.Groups[2].Value);
                return true;
            }

            var timeMatch = TimeAmPmPattern.Match(text);
            if (timeMatch.Success)
            {
                string hour = timeMatch.Groups[1].Value;
                string minute = timeMatch.Groups[2].Value;
                bool isPm = string.Equals(timeMatch.Groups[3].Value, "PM", StringComparison.OrdinalIgnoreCase);
                if (Uses24HourClock(CurrentLanguage) && int.TryParse(hour, out int hour12))
                {
                    hour = (hour12 % 12 + (isPm ? 12 : 0)).ToString(CultureInfo.InvariantCulture);
                }
                translated = T(isPm ? "pattern.time_pm" : "pattern.time_am", hour, minute);
                return true;
            }

            var saveMinMatch = LastSaveMinutesPattern.Match(text);
            if (saveMinMatch.Success)
            {
                translated = T("pattern.last_save_minutes", saveMinMatch.Groups[1].Value);
                return true;
            }

            var saveSecMatch = LastSaveSecondsPattern.Match(text);
            if (saveSecMatch.Success)
            {
                translated = T("pattern.last_save_seconds", saveSecMatch.Groups[1].Value);
                return true;
            }

            var saveHrMatch = LastSaveHoursPattern.Match(text);
            if (saveHrMatch.Success)
            {
                translated = T("pattern.last_save_hours", saveHrMatch.Groups[1].Value);
                return true;
            }

            if (LastSaveJustNowPattern.IsMatch(text))
            {
                translated = T("pattern.last_save_just_now");
                return true;
            }

            if (LastSaveNeverPattern.IsMatch(text))
            {
                translated = T("pattern.last_save_never");
                return true;
            }

            var deliverMilkMatch = DeliverFreshMilkPattern.Match(text);
            if (deliverMilkMatch.Success)
            {
                translated = T("mod.delivery.request", deliverMilkMatch.Groups[1].Value);
                return true;
            }

            var counterMatch = TrailingProgressCounterPattern.Match(text);
            if (counterMatch.Success)
            {
                string baseText = counterMatch.Groups[1].Value.Trim();
                string counterSuffix = counterMatch.Groups[2].Value;
                if (baseText.Length > 0 && TryLookupGameTranslation(_currentLanguage, baseText, baseText, out string baseTranslated))
                {
                    translated = baseTranslated + counterSuffix;
                    return true;
                }
            }

            // Colon-separated "Label: Value" where either side is known
            int colonIdx = text.IndexOf(':');
            if (colonIdx > 0 && colonIdx < text.Length - 1 && text.IndexOf('\n') < 0)
            {
                string left = text.Substring(0, colonIdx).Trim();
                string right = text.Substring(colonIdx + 1).Trim();
                bool leftFound = TryLookupGameTranslation(_currentLanguage, left, left, out string leftT);
                bool rightFound = TryLookupGameTranslation(_currentLanguage, right, right, out string rightT) ||
                                  TryTranslateDynamicPattern(right, out rightT);

                if (leftFound || rightFound)
                {
                    translated = $"{(leftFound ? leftT : left)}: {(rightFound ? rightT : right)}";
                    return true;
                }
            }

            return false;
        }

        private string? LookupModString(string langCode, string key)
        {
            if (_modCatalogs.TryGetValue(langCode, out var dict) && dict.TryGetValue(key, out string? value))
            {
                return value;
            }
            return null;
        }

        private void EnsureLanguageRegistered(string normalizedCode, IDictionary<string, string>? modCatalog)
        {
            string? enFromCatalog = null;
            string? natFromCatalog = null;
            if (modCatalog != null)
            {
                if (modCatalog.TryGetValue("lang.english_name", out string? en) && !string.IsNullOrWhiteSpace(en))
                {
                    enFromCatalog = en.Trim();
                }
                if (modCatalog.TryGetValue("lang.native_name", out string? nat) && !string.IsNullOrWhiteSpace(nat))
                {
                    natFromCatalog = nat.Trim();
                }
            }

            if (_languages.TryGetValue(normalizedCode, out var existing))
            {
                if (enFromCatalog != null || natFromCatalog != null)
                {
                    string updatedEn = enFromCatalog ?? existing.EnglishName;
                    string updatedNat = natFromCatalog ?? existing.NativeName;
                    RegisterLanguage(new LanguageInfo(normalizedCode, updatedEn, updatedNat, existing.IsBuiltIn));
                }
                return;
            }

            string englishName = enFromCatalog ?? normalizedCode;
            string nativeName = natFromCatalog ?? englishName;
            RegisterLanguage(new LanguageInfo(normalizedCode, englishName, nativeName, isBuiltIn: false));
        }

        private void LoadEmbeddedModCatalog(string langCode, string resourceName)
        {
            Assembly asm = typeof(LocalizationManager).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            string content = reader.ReadToEnd();
            var dict = resourceName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                ? LocaleTextFormat.Parse(content)
                : SimpleJson.ParseStringDictionary(content);
            LoadModCatalog(langCode, dict);
        }

        private static bool TryLoadTextLocaleFile(string path, out Dictionary<string, string> result)
        {
            result = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string content = File.ReadAllText(path, Encoding.UTF8);
                return LocaleTextFormat.TryParse(content, out result, out _);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryLoadJsonFile(string path, out Dictionary<string, string> result)
        {
            result = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                result = SimpleJson.ParseStringDictionary(json);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string NormalizeLangCode(string code) => code.Trim().ToLowerInvariant();
    }
}
