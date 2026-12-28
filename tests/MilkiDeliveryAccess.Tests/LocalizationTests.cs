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
        private const int ExpectedModKeyCount = 766;
        private const int ExpectedGameThKeyCount = 944;

        private static readonly Regex FormatPlaceholderRegex = new Regex(@"\{(\d+)(?:[^}]*)\}", RegexOptions.Compiled);
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        private static Dictionary<string, string> LoadEmbeddedCatalog(string resourceName)
        {
            Assembly asm = typeof(LocalizationManager).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream!, Encoding.UTF8);
            return LocaleTextFormat.Parse(reader.ReadToEnd(), rejectDuplicateKeys: true);
        }

        private static string? FindRepoLocalesDirectory()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                string candidate = Path.Combine(dir!, "locales");
                if (File.Exists(Path.Combine(candidate, "game_th.txt")))
                {
                    return candidate;
                }
                dir = Directory.GetParent(dir!)?.FullName;
            }

            return null;
        }

        [Fact]
        public void EmbeddedModLocales_EnAndTh_HaveIdenticalKeysMatchingPlaceholdersAndCleanPunctuation()
        {
            var en = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_en.txt");
            var th = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_th.txt");

            Assert.Equal(ExpectedModKeyCount, en.Count);
            Assert.Equal(ExpectedModKeyCount, th.Count);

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

                // Zero accidental double periods (..) in mod_en.txt and mod_th.txt (ellipses ... allowed)
                Assert.False(AccidentalDoublePeriodRegex.IsMatch(enVal), $"Accidental '..' in mod_en.txt key '{key}': '{enVal}'");
                Assert.False(AccidentalDoublePeriodRegex.IsMatch(thVal), $"Accidental '..' in mod_th.txt key '{key}': '{thVal}'");

                // Zero stray sentence-ending ASCII periods in mod_th.txt (preserves น., MilkiDelivery.exe, ...)
                Assert.False(StrayThaiPeriodRegex.IsMatch(thVal), $"Stray ASCII '.' in mod_th.txt key '{key}': '{thVal}'");

                // Zero leftover F3 30-message speech history keys or mentions
                Assert.False(key.StartsWith("key.f3", StringComparison.Ordinal), $"Legacy F3 key still present: '{key}'");
                Assert.False(key.StartsWith("mod.history", StringComparison.Ordinal), $"Legacy history key still present: '{key}'");
                Assert.DoesNotMatch(@"\bF3\b", enVal);
                Assert.DoesNotMatch(@"\bF3\b", thVal);

                var enPlaceholders = ExtractPlaceholderIndices(enVal);
                var thPlaceholders = ExtractPlaceholderIndices(thVal);
                Assert.True(
                    enPlaceholders.SetEquals(thPlaceholders),
                    $"Format placeholder mismatch for key '{key}': EN=[{string.Join(",", enPlaceholders)}] vs TH=[{string.Join(",", thPlaceholders)}]");
            }
        }

        [Fact]
        public void T_FormattingFallbackSpeechHelpersAndLanguageSwitching_WorkCorrectly()
        {
            var loc = new LocalizationManager();
            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Equal("English", loc.CurrentLanguageInfo.EnglishName);
            Assert.Equal(2, loc.AvailableLanguages.Count);

            // Formatting in English (and automatic punctuation normalization on formatted args!)
            Assert.Equal("Day 3", loc.T("pattern.day", 3));
            Assert.Equal("Language switched to Thai.", loc.T("lang.switched", "Thai"));
            Assert.Equal("Language switched to Thai.", loc.T("lang.switched", "Thai."));
            Assert.Equal("Main Menu. Play", loc.JoinSentences("Main Menu.", "Play"));
            Assert.Equal("Ready. Loading...", loc.NormalizeForSpeech("Ready.. Loading..."));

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
            Assert.Equal("เมนูหลัก เล่นเกม", loc.JoinSentences("เมนูหลัก.", "เล่นเกม."));
            Assert.Equal("เวลา 8:30 น.", loc.NormalizeForSpeech("เวลา 8:30 น."));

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
        public void LoadExternalLocales_LoadsCanonicalTxtCommunityLocaleAndIgnoresMalformedTxt()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "mdaccess-locales-txt-" + Guid.NewGuid().ToString("N"));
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
                    ["I’m Yoyo"] = "Je suis Yoyo",
                    ["Line 1\nLine 2"] = "Ligne 1\nLigne 2"
                };

                File.WriteAllText(
                    Path.Combine(tempDir, "mod_fr.txt"),
                    LocaleTextFormat.Serialize(mockFrMod, "French community mod locale"),
                    LocaleTextFormat.Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(tempDir, "game_fr.txt"),
                    LocaleTextFormat.Serialize(mockFrGame, "French community game locale"),
                    LocaleTextFormat.Utf8NoBom);

                // Malformed .txt file should be skipped gracefully without crashing
                File.WriteAllText(Path.Combine(tempDir, "mod_broken.txt"), "not a valid key value line\n", LocaleTextFormat.Utf8NoBom);

                var loc = new LocalizationManager();
                int loaded = loc.LoadExternalLocales(tempDir);
                Assert.Equal(2, loaded);

                var frInfo = loc.AvailableLanguages.FirstOrDefault(l => l.Code == "fr");
                Assert.NotNull(frInfo);
                Assert.Equal("French", frInfo!.EnglishName);
                Assert.Equal("Français", frInfo.NativeName);
                Assert.False(frInfo.IsBuiltIn);
                Assert.True(loc.HasGameCatalog("fr"));
                Assert.True(loc.GetGameCatalogCount("fr") >= 4);

                // Cycle through en -> th -> fr -> en
                Assert.Equal("th", loc.CycleLanguage());
                Assert.Equal("fr", loc.CycleLanguage());
                Assert.Equal("Jour 4", loc.T("pattern.day", 4));
                Assert.Equal("Navigateur d'aide fermé.", loc.T("help.browser.closed"));
                // Missing key in fr falls back to en
                Assert.Equal("Main Menu", loc.T("screen.MainMenu.name"));
                // Game text translation in fr (exact, tag-stripped, smart quote normalized, multiline)
                Assert.Equal("Jouer", loc.TranslateGameText("Play"));
                Assert.Equal("Paramètres", loc.TranslateGameText("<b>Settings</b>"));
                Assert.Equal("Je suis Yoyo", loc.TranslateGameText("I'm Yoyo"));
                Assert.Equal("Ligne 1\nLigne 2", loc.TranslateGameText("Line 1\nLine 2"));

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
        public void LoadExternalLocales_LegacyJsonFallbackWorks_AndCanonicalTxtTakesPrecedenceOverJson()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "mdaccess-locales-prec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1. Legacy .json-only language ("de") MUST still load as read-only fallback
                File.WriteAllText(
                    Path.Combine(tempDir, "mod_de.json"),
                    SimpleJson.Serialize(new Dictionary<string, string>
                    {
                        ["lang.english_name"] = "German",
                        ["lang.native_name"] = "Deutsch",
                        ["pattern.day"] = "Tag {0}"
                    }, indented: true),
                    LocaleTextFormat.Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(tempDir, "game_de.json"),
                    SimpleJson.Serialize(new Dictionary<string, string>
                    {
                        ["Play"] = "Spielen"
                    }, indented: true),
                    LocaleTextFormat.Utf8NoBom);

                // 2. Language with BOTH .txt and .json ("es"): canonical .txt MUST win and .json MUST be skipped!
                File.WriteAllText(
                    Path.Combine(tempDir, "mod_es.txt"),
                    LocaleTextFormat.Serialize(new Dictionary<string, string>
                    {
                        ["lang.english_name"] = "Spanish",
                        ["lang.native_name"] = "Español",
                        ["pattern.day"] = "Día {0} (txt)"
                    }),
                    LocaleTextFormat.Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(tempDir, "mod_es.json"),
                    SimpleJson.Serialize(new Dictionary<string, string>
                    {
                        ["lang.english_name"] = "Spanish JSON",
                        ["lang.native_name"] = "Español JSON",
                        ["pattern.day"] = "Día {0} (json)",
                        ["json.only.key"] = "Should NOT be loaded when mod_es.txt exists"
                    }, indented: true),
                    LocaleTextFormat.Utf8NoBom);

                File.WriteAllText(
                    Path.Combine(tempDir, "game_es.txt"),
                    LocaleTextFormat.Serialize(new Dictionary<string, string>
                    {
                        ["Play"] = "Jugar (txt)"
                    }),
                    LocaleTextFormat.Utf8NoBom);
                File.WriteAllText(
                    Path.Combine(tempDir, "game_es.json"),
                    SimpleJson.Serialize(new Dictionary<string, string>
                    {
                        ["Play"] = "Jugar (json)",
                        ["Quit"] = "Salir (json only)"
                    }, indented: true),
                    LocaleTextFormat.Utf8NoBom);

                // Also drop a malformed legacy .json to ensure resilience
                File.WriteAllText(Path.Combine(tempDir, "mod_bad.json"), "{invalid json", Encoding.UTF8);

                var loc = new LocalizationManager();
                int loaded = loc.LoadExternalLocales(tempDir);
                // Expected: mod_de.json + game_de.json + mod_es.txt + game_es.txt = 4 (mod_es.json & game_es.json skipped!)
                Assert.Equal(4, loaded);

                // Verify legacy JSON fallback ("de")
                Assert.True(loc.SetLanguage("de"));
                Assert.Equal("Deutsch", loc.CurrentLanguageInfo.NativeName);
                Assert.Equal("Tag 5", loc.T("pattern.day", 5));
                Assert.Equal("Spielen", loc.TranslateGameText("Play"));

                // Verify .txt precedence over .json ("es")
                Assert.True(loc.SetLanguage("es"));
                Assert.Equal("Spanish", loc.CurrentLanguageInfo.EnglishName);
                Assert.Equal("Español", loc.CurrentLanguageInfo.NativeName);
                Assert.Equal("Día 2 (txt)", loc.T("pattern.day", 2));
                Assert.Equal("json.only.key", loc.T("json.only.key")); // not merged from mod_es.json
                Assert.Equal("Jugar (txt)", loc.TranslateGameText("Play"));
                Assert.Equal("Quit", loc.TranslateGameText("Quit")); // not merged from game_es.json
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        // "Rock" is the name of a road type and of an item, and "Basic" also names tires, so the game text is the bare word
        // and only the road line adds "road" to it.
        [Theory]
        [InlineData("Basic", "ธรรมดา", "ทางธรรมดา")]
        [InlineData("Dirt", "ดิน", "ทางดิน")]
        [InlineData("Rock", "หิน", "ทางหิน")]
        [InlineData("Sand", "ทราย", "ทางทราย")]
        public void ThaiRoadTypeNames_AreBareWords_AndTheRoadLineAddsRoad(string gameText, string bareName, string roadName)
        {
            string? localesDir = FindRepoLocalesDirectory();
            Assert.NotNull(localesDir);
            var loc = new LocalizationManager();
            loc.LoadExternalLocales(localesDir!);
            Assert.True(loc.SetLanguage("th"));

            Assert.Equal(bareName, loc.TranslateGameText(gameText));
            Assert.Equal(roadName, loc.T("mod.map.road_type", loc.TranslateGameText(gameText)));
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
            Assert.Equal("8:30 น.", loc.TranslateGameText("8:30 AM"));
            Assert.Equal("14:15 น.", loc.TranslateGameText("2:15 PM"));
            Assert.Equal("20:00 น.", loc.TranslateGameText("8:00 PM"));
            Assert.Equal("12:00 น.", loc.TranslateGameText("12:00 PM"));
            Assert.Equal("0:00 น.", loc.TranslateGameText("0:00 AM"));
            Assert.Equal("0:00 น.", loc.TranslateGameText("12:00 AM"));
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
        public void All944ThaiGameStrings_FromCanonicalGameThTxt_LoadAndTranslateCleanly()
        {
            string? localesDir = FindRepoLocalesDirectory();
            Assert.NotNull(localesDir);

            string gameThPath = Path.Combine(localesDir!, "game_th.txt");
            Assert.True(File.Exists(gameThPath));

            string content = File.ReadAllText(gameThPath, LocaleTextFormat.Utf8NoBom);
            var rawEntries = LocaleTextFormat.Parse(content, rejectDuplicateKeys: true);
            Assert.Equal(ExpectedGameThKeyCount, rawEntries.Count);

            var loc = new LocalizationManager();
            int loaded = loc.LoadExternalLocales(localesDir!);
            Assert.Equal(3, loaded); // mod_en.txt, mod_th.txt, game_th.txt
            Assert.True(loc.HasGameCatalog("th"));
            Assert.True(loc.GetGameCatalogCount("th") >= ExpectedGameThKeyCount);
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

            Assert.Equal(ExpectedGameThKeyCount, translatedCount);
        }

        [Fact]
        public void ExternalRepoModLocales_MatchEmbeddedTxtResources_100Percent()
        {
            string? localesDir = FindRepoLocalesDirectory();
            Assert.NotNull(localesDir);

            string extEnPath = Path.Combine(localesDir!, "mod_en.txt");
            string extThPath = Path.Combine(localesDir!, "mod_th.txt");
            Assert.True(File.Exists(extEnPath), $"Expected {extEnPath}");
            Assert.True(File.Exists(extThPath), $"Expected {extThPath}");

            var embEn = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_en.txt");
            var embTh = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_th.txt");
            var extEn = LocaleTextFormat.Parse(File.ReadAllText(extEnPath, LocaleTextFormat.Utf8NoBom), rejectDuplicateKeys: true);
            var extTh = LocaleTextFormat.Parse(File.ReadAllText(extThPath, LocaleTextFormat.Utf8NoBom), rejectDuplicateKeys: true);

            Assert.Equal(ExpectedModKeyCount, embEn.Count);
            Assert.Equal(ExpectedModKeyCount, embTh.Count);
            Assert.Equal(embEn.Count, extEn.Count);
            Assert.Equal(embTh.Count, extTh.Count);

            foreach (var kvp in embEn)
            {
                Assert.True(extEn.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"External mod_en.txt out of sync on '{kvp.Key}'");
            }
            foreach (var kvp in embTh)
            {
                Assert.True(extTh.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"External mod_th.txt out of sync on '{kvp.Key}'");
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

        [Fact]
        public void FormatDurationMinutes_AndNewDynamicGamePatterns_WorkInEnglishAndThai()
        {
            var loc = new LocalizationManager();
            loc.LoadGameCatalog("th", new Dictionary<string, string>
            {
                ["Restock the vending Machines."] = "เติมของในตู้กดอัตโนมัติ"
            });

            // English durations
            Assert.Equal("12 minutes", loc.FormatDurationMinutes(12));
            Assert.Equal("1 hour", loc.FormatDurationMinutes(60));
            Assert.Equal("1 hour 15 minutes", loc.FormatDurationMinutes(75));
            Assert.Equal("2 hours", loc.FormatDurationMinutes(120));
            Assert.Equal("2 hours 30 minutes", loc.FormatDurationMinutes(150));

            // Thai durations + new dynamic game patterns
            Assert.True(loc.SetLanguage("th"));
            Assert.Equal("12 นาที", loc.FormatDurationMinutes(12));
            Assert.Equal("1 ชั่วโมง", loc.FormatDurationMinutes(60));
            Assert.Equal("1 ชั่วโมง 15 นาที", loc.FormatDurationMinutes(75));
            Assert.Equal("2 ชั่วโมง", loc.FormatDurationMinutes(120));
            Assert.Equal("2 ชั่วโมง 30 นาที", loc.FormatDurationMinutes(150));

            Assert.Equal("ส่งนมสด 5 ขวด", loc.TranslateGameText("Deliver 5 fresh milk"));
            Assert.Equal("เติมของในตู้กดอัตโนมัติ (1/3)", loc.TranslateGameText("Restock the vending Machines. (1/3)"));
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
