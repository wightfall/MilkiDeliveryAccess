using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Serialization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class LocalizationTests
    {
        private static readonly Regex FormatPlaceholderRegex = new Regex(@"\{(\d+)(?:[^}]*)\}", RegexOptions.Compiled);

        private static Dictionary<string, string> LoadEmbeddedCatalog(string resourceName)
        {
            Assembly asm = typeof(LocalizationManager).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream!, Encoding.UTF8);
            return SimpleJson.ParseStringDictionary(reader.ReadToEnd());
        }

        private static string? FindGameStringsThaiJson()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                string localesCandidate = Path.Combine(dir!, "locales", "game_th.json");
                if (File.Exists(localesCandidate))
                {
                    return localesCandidate;
                }

                string docsCandidate = Path.Combine(dir!, "docs", "game-strings-th.json");
                if (File.Exists(docsCandidate))
                {
                    return docsCandidate;
                }

                dir = Directory.GetParent(dir!)?.FullName;
            }

            const string explicitLocales = @"c:\Users\User\MDAccess-work\MilkiDeliveryAccess\locales\game_th.json";
            if (File.Exists(explicitLocales)) return explicitLocales;

            const string explicitDocs = @"c:\Users\User\MDAccess-work\docs\game-strings-th.json";
            return File.Exists(explicitDocs) ? explicitDocs : null;
        }

        [Fact]
        public void EmbeddedModLocales_EnAndTh_HaveIdenticalKeysNonEmptyValuesAndMatchingPlaceholders()
        {
            var en = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_en.json");
            var th = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_th.json");

            Assert.NotEmpty(en);
            Assert.Equal(en.Count, th.Count);

            var missingInTh = en.Keys.Except(th.Keys, StringComparer.Ordinal).ToList();
            var extraInTh = th.Keys.Except(en.Keys, StringComparer.Ordinal).ToList();
            Assert.Empty(missingInTh);
            Assert.Empty(extraInTh);

            foreach (var kvp in en)
            {
                string key = kvp.Key;
                string enVal = kvp.Value;
                string thVal = th[key];

                Assert.False(string.IsNullOrWhiteSpace(enVal), $"EN value empty for key '{key}'");
                Assert.False(string.IsNullOrWhiteSpace(thVal), $"TH value empty for key '{key}'");

                var enPlaceholders = ExtractPlaceholderIndices(enVal);
                var thPlaceholders = ExtractPlaceholderIndices(thVal);
                Assert.True(
                    enPlaceholders.SetEquals(thPlaceholders),
                    $"Format placeholder mismatch for key '{key}': EN=[{string.Join(",", enPlaceholders)}] vs TH=[{string.Join(",", thPlaceholders)}]");
            }
        }

        [Fact]
        public void T_FormattingFallbackAndLanguageSwitching_WorkCorrectly()
        {
            var loc = new LocalizationManager();
            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Equal("English", loc.CurrentLanguageInfo.EnglishName);
            Assert.Equal(2, loc.AvailableLanguages.Count);

            // Formatting in English
            Assert.Equal("Day 3", loc.T("pattern.day", 3));
            Assert.Equal("Language switched to Thai.", loc.T("lang.switched", "Thai"));

            // Empty key & missing key fallback
            Assert.Equal(string.Empty, loc.T(""));
            Assert.Equal("nonexistent.key.xyz", loc.T("nonexistent.key.xyz"));

            // LanguageChanged event tracking
            var changedEvents = new List<string>();
            loc.LanguageChanged += code => changedEvents.Add(code);

            // Setting same language does not re-fire event
            Assert.True(loc.SetLanguage("EN"));
            Assert.Empty(changedEvents);

            // Setting unknown language fails cleanly
            Assert.False(loc.SetLanguage("zz"));
            Assert.False(loc.SetLanguage(""));
            Assert.Empty(changedEvents);

            // CycleLanguage: en -> th -> en
            Assert.Equal("th", loc.CycleLanguage());
            Assert.Equal("th", loc.CurrentLanguage);
            Assert.Equal("ไทย", loc.CurrentLanguageInfo.NativeName);
            Assert.Equal("วันที่ 3", loc.T("pattern.day", 3));

            // Fallback to English when active language lacks a key
            loc.LoadModCatalog("en", new Dictionary<string, string> { ["test.en_only"] = "English Only {0}" });
            Assert.Equal("English Only 7", loc.T("test.en_only", 7));

            // Invalid format string does not throw
            loc.LoadModCatalog("th", new Dictionary<string, string> { ["test.bad_fmt"] = "Broken {0" });
            Assert.Equal("Broken {0", loc.T("test.bad_fmt", 1));

            Assert.Equal("en", loc.CycleLanguage());
            Assert.Equal(new[] { "th", "en" }, changedEvents);
        }

        [Fact]
        public void LoadExternalLocales_DynamicallyDiscoversNewLanguageForFutureExtensibility()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "mdaccess-locales-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var mockFrMod = new Dictionary<string, string>
                {
                    ["lang.english_name"] = "French",
                    ["lang.native_name"] = "Français",
                    ["pattern.day"] = "Jour {0}",
                    ["help.browser.closed"] = "Navigateur d'aide fermé."
                };
                var mockFrGame = new Dictionary<string, string>
                {
                    ["Play"] = "Jouer",
                    ["Settings"] = "Paramètres",
                    ["I’m Yoyo"] = "Je suis Yoyo"
                };

                File.WriteAllText(
                    Path.Combine(tempDir, "mod_fr.json"),
                    SimpleJson.Serialize(mockFrMod, indented: true),
                    new UTF8Encoding(false));
                File.WriteAllText(
                    Path.Combine(tempDir, "game_fr.json"),
                    SimpleJson.Serialize(mockFrGame, indented: true),
                    new UTF8Encoding(false));

                // Also drop a malformed json file to verify resilience
                File.WriteAllText(Path.Combine(tempDir, "mod_broken.json"), "{invalid json", Encoding.UTF8);

                var loc = new LocalizationManager();
                int loaded = loc.LoadExternalLocales(tempDir);
                Assert.Equal(2, loaded);

                var frInfo = loc.AvailableLanguages.FirstOrDefault(l => l.Code == "fr");
                Assert.NotNull(frInfo);
                Assert.Equal("French", frInfo!.EnglishName);
                Assert.Equal("Français", frInfo.NativeName);
                Assert.False(frInfo.IsBuiltIn);
                Assert.True(loc.HasGameCatalog("fr"));
                Assert.True(loc.GetGameCatalogCount("fr") >= 3);

                // Cycle through en -> th -> fr -> en
                Assert.Equal("th", loc.CycleLanguage());
                Assert.Equal("fr", loc.CycleLanguage());
                Assert.Equal("Jour 4", loc.T("pattern.day", 4));
                Assert.Equal("Navigateur d'aide fermé.", loc.T("help.browser.closed"));
                // Missing key in fr falls back to en
                Assert.Equal("Main Menu", loc.T("screen.MainMenu.name"));
                // Game text translation in fr (exact + smart quote normalized)
                Assert.Equal("Jouer", loc.TranslateGameText("Play"));
                Assert.Equal("Paramètres", loc.TranslateGameText("<b>Settings</b>"));
                Assert.Equal("Je suis Yoyo", loc.TranslateGameText("I'm Yoyo"));

                Assert.Equal("en", loc.CycleLanguage());
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Fact]
        public void TranslateGameText_ExactNormalizedMultilineColonAndDynamicPatterns_WorkInThai()
        {
            var loc = new LocalizationManager();
            loc.LoadGameCatalog("th", new Dictionary<string, string>
            {
                ["Play"] = "เล่นเกม",
                ["Settings"] = "ตั้งค่า",
                ["I’m <b>Yoyo</b>!"] = "ฉันชื่อโยโย่!",
                ["Energy"] = "พลังงาน",
                ["Welcome to your new home!"] = "ยินดีต้อนรับสู่บ้านใหม่ของเธอ!",
                ["Last save: 3 minutes ago."] = "บันทึกล่าสุด: 3 นาทีที่แล้ว"
            });

            // English mode returns sanitized English without translating
            Assert.Equal("Play", loc.TranslateGameText("<b>Play</b>"));
            Assert.Equal(string.Empty, loc.TranslateGameText("   "));

            Assert.True(loc.SetLanguage("th"));

            // Exact & smart-quote/whitespace/tag normalization
            Assert.Equal("เล่นเกม", loc.TranslateGameText("Play"));
            Assert.Equal("ตั้งค่า", loc.TranslateGameText("  <b>Settings</b>  "));
            Assert.Equal("ฉันชื่อโยโย่!", loc.TranslateGameText("I'm Yoyo!"));

            // Dynamic patterns
            Assert.Equal("วันที่ 3", loc.TranslateGameText("DAY  3"));
            Assert.Equal("120 เมตร", loc.TranslateGameText("120m"));
            Assert.Equal("12.5 เมตร", loc.TranslateGameText("12.5 m"));
            Assert.Equal("จำนวน 10", loc.TranslateGameText("x10"));
            Assert.Equal("3 จาก 5", loc.TranslateGameText("3 / 5"));
            Assert.Equal("8:30 น. เช้า", loc.TranslateGameText("8:30 AM"));
            Assert.Equal("2:15 น. บ่าย", loc.TranslateGameText("2:15 PM"));
            Assert.Equal("บันทึกล่าสุด: 5 นาทีที่แล้ว", loc.TranslateGameText("Last save: 5 minutes ago"));
            Assert.Equal("บันทึกล่าสุด: 5 นาทีที่แล้ว", loc.TranslateGameText("Last save: 5 minutes ago."));
            Assert.Equal("บันทึกล่าสุด: 10 วินาทีที่แล้ว", loc.TranslateGameText("Last save: 10 seconds ago"));
            Assert.Equal("บันทึกล่าสุด: 30 วินาทีที่แล้ว", loc.TranslateGameText("Last save: 30 seconds ago."));
            Assert.Equal("บันทึกล่าสุด: 2 ชั่วโมงที่แล้ว", loc.TranslateGameText("Last save: 2 hours ago"));
            Assert.Equal("บันทึกล่าสุด: 1 ชั่วโมงที่แล้ว", loc.TranslateGameText("Last save: 1 hour ago."));
            Assert.Equal("บันทึกล่าสุด: เมื่อสักครู่", loc.TranslateGameText("Last save: just now"));
            Assert.Equal("บันทึกล่าสุด: เมื่อสักครู่", loc.TranslateGameText("Last save: just now."));
            Assert.Equal("บันทึกล่าสุด: ยังไม่เคยบันทึก", loc.TranslateGameText("Last save: never"));
            Assert.Equal("บันทึกล่าสุด: ยังไม่เคยบันทึก", loc.TranslateGameText("Last save: never."));
            // Exact catalog entry with period also works
            Assert.Equal("บันทึกล่าสุด: 3 นาทีที่แล้ว", loc.TranslateGameText("Last save: 3 minutes ago."));

            // Colon-separated "Label: Value" with dynamic right-hand side
            Assert.Equal("พลังงาน: 3 จาก 5", loc.TranslateGameText("Energy: 3 / 5"));

            // Multi-line translation
            string multi = loc.TranslateGameText("Welcome to your new home!\nDAY  2");
            Assert.Equal("ยินดีต้อนรับสู่บ้านใหม่ของเธอ!\nวันที่ 2", multi);
        }

        [Fact]
        public void All944ThaiGameStrings_LoadAndTranslateCleanlyWithoutExceptions()
        {
            string? path = FindGameStringsThaiJson();
            Assert.NotNull(path);

            string json = File.ReadAllText(path!, Encoding.UTF8);
            var rawEntries = SimpleJson.ParseStringDictionary(json);
            Assert.Equal(944, rawEntries.Count);

            var loc = new LocalizationManager();
            loc.LoadGameCatalog("th", rawEntries);
            Assert.True(loc.HasGameCatalog("th"));
            Assert.True(loc.GetGameCatalogCount("th") >= 944);
            Assert.True(loc.SetLanguage("th"));

            int translatedCount = 0;
            foreach (var kvp in rawEntries)
            {
                Assert.False(string.IsNullOrWhiteSpace(kvp.Key));
                Assert.False(string.IsNullOrWhiteSpace(kvp.Value), $"Empty Thai translation for key: '{kvp.Key}'");

                string result = loc.TranslateGameText(kvp.Key);
                Assert.False(string.IsNullOrWhiteSpace(result), $"TranslateGameText returned empty for key: '{kvp.Key}'");
                Assert.Equal(kvp.Value, result);
                translatedCount++;
            }

            Assert.Equal(944, translatedCount);
        }

        [Fact]
        public void ExternalRepoModLocales_MatchEmbeddedResources_WhenPresent()
        {
            string? gameThPath = FindGameStringsThaiJson();
            if (gameThPath == null) return;
            string? localesDir = Path.GetDirectoryName(gameThPath);
            if (localesDir == null) return;

            string extEnPath = Path.Combine(localesDir, "mod_en.json");
            string extThPath = Path.Combine(localesDir, "mod_th.json");
            if (!File.Exists(extEnPath) || !File.Exists(extThPath))
            {
                return;
            }

            var embEn = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_en.json");
            var embTh = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_th.json");
            var extEn = SimpleJson.ParseStringDictionary(File.ReadAllText(extEnPath, Encoding.UTF8));
            var extTh = SimpleJson.ParseStringDictionary(File.ReadAllText(extThPath, Encoding.UTF8));

            Assert.Equal(embEn.Count, extEn.Count);
            Assert.Equal(embTh.Count, extTh.Count);
            foreach (var kvp in embEn)
            {
                Assert.True(extEn.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"External mod_en.json out of sync on '{kvp.Key}'");
            }
            foreach (var kvp in embTh)
            {
                Assert.True(extTh.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"External mod_th.json out of sync on '{kvp.Key}'");
            }
        }

        [Fact]
        public void LanguageInfo_EqualityAndFormatting_WorkCaseInsensitively()
        {
            var a = new LanguageInfo("TH", "Thai", "ไทย", isBuiltIn: true);
            var b = new LanguageInfo("th", "Thai", "ไทย", isBuiltIn: false);
            var c = new LanguageInfo("en", "English", "English", isBuiltIn: true);

            Assert.Equal("th", a.Code);
            Assert.Equal(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.NotEqual(a, c);
            Assert.Equal("ไทย (th)", a.ToString());
        }

        private static HashSet<int> ExtractPlaceholderIndices(string template)
        {
            var indices = new HashSet<int>();
            foreach (Match m in FormatPlaceholderRegex.Matches(template))
            {
                if (int.TryParse(m.Groups[1].Value, out int idx))
                {
                    indices.Add(idx);
                }
            }
            return indices;
        }
    }
}
