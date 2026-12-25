using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Localization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class LocalizationKeyAuditTests
    {
        private const int ExpectedModKeyCount = 761;
        private const int ExpectedGameThKeyCount = 944;

        // Matches static string literals passed as the complete first argument to .T("..."), T("..."), .L("..."), or L("...").
        // Requires a closing ',' or ')' after the literal so dynamic concatenations like T("mod.daystate." + state) are excluded.
        private static readonly Regex StaticKeyCallRegex = new Regex(
            @"(?:\.|(?<![\w.]))(?:T|L)\(\s*""([^""\r\n]+)""\s*(?:,|\))",
            RegexOptions.Compiled);

        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(
            @"(?<!\.)\.\.(?!\.)",
            RegexOptions.Compiled);

        private static Dictionary<string, string> LoadEmbeddedCatalog(string resourceName)
        {
            Assembly asm = typeof(LocalizationManager).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream!, Encoding.UTF8);
            return LocaleTextFormat.Parse(reader.ReadToEnd(), rejectDuplicateKeys: true);
        }

        private static string? FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                if (File.Exists(Path.Combine(dir!, "MilkiDeliveryAccess.sln")) &&
                    Directory.Exists(Path.Combine(dir!, "src")))
                {
                    return dir!;
                }
                dir = Directory.GetParent(dir!)?.FullName;
            }

            const string explicitRoot = @"c:\Users\User\MDAccess-work\MilkiDeliveryAccess";
            return Directory.Exists(Path.Combine(explicitRoot, "src")) ? explicitRoot : null;
        }

        [Theory]
        [InlineData("README.md")]
        [InlineData("README.th.md")]
        public void Readme_StatesTheCurrentCounts(string file)
        {
            string text = File.ReadAllText(Path.Combine(FindRepoRoot()!, file));
            Assert.Contains($"**{ExpectedModKeyCount}**", text);

            // The Shift+F1 list gives the number of shortcuts in each of the four key groups, as "1. ... *(9 ".
            var groups = new MilkiDeliveryAccess.Core.Help.ReferenceBrowserModel().Groups;
            for (int i = 0; i < 4; i++)
            {
                Assert.Matches($@"(?m)^{i + 1}\. .*\*\({groups[i].Entries.Count} ", text);
            }
        }

        [Fact]
        public void AllStaticLocalizationKeysReferencedInSource_ExistInEmbeddedAndExternalTxtLocales()
        {
            string? repoRoot = FindRepoRoot();
            Assert.NotNull(repoRoot);

            var embEn = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_en.txt");
            var embTh = LoadEmbeddedCatalog("MilkiDeliveryAccess.Core.Resources.mod_th.txt");
            Assert.Equal(ExpectedModKeyCount, embEn.Count);
            Assert.Equal(ExpectedModKeyCount, embTh.Count);

            string[] projectDirs =
            {
                Path.Combine(repoRoot!, "src", "MilkiDeliveryAccess.Core"),
                Path.Combine(repoRoot!, "src", "MilkiDeliveryAccess.Demo"),
                Path.Combine(repoRoot!, "src", "MilkiDeliveryAccess.Installer")
            };

            var referencedKeys = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            int filesScanned = 0;

            foreach (string projectDir in projectDirs)
            {
                Assert.True(Directory.Exists(projectDir), $"Expected source directory to exist: {projectDir}");
                foreach (string file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
                {
                    string normalized = file.Replace('/', '\\');
                    if (normalized.IndexOf(@"\bin\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        normalized.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    filesScanned++;
                    string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                    for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
                    {
                        string line = StripLineComment(lines[lineIdx]);
                        foreach (Match match in StaticKeyCallRegex.Matches(line))
                        {
                            string key = match.Groups[1].Value;
                            if (!referencedKeys.TryGetValue(key, out var sites))
                            {
                                sites = new List<string>();
                                referencedKeys[key] = sites;
                            }
                            sites.Add($"{Path.GetFileName(file)}:{lineIdx + 1}");
                        }
                    }
                }
            }

            Assert.True(filesScanned >= 15, $"Expected to scan at least 15 source files, scanned {filesScanned}.");
            Assert.True(referencedKeys.Count >= 50, $"Expected to audit at least 50 distinct localization keys, found {referencedKeys.Count}.");

            var missingInEn = new List<string>();
            var missingInTh = new List<string>();

            foreach (var kvp in referencedKeys.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string key = kvp.Key;
                string locations = string.Join(", ", kvp.Value.Take(3));

                if (!embEn.TryGetValue(key, out string? enVal) || string.IsNullOrWhiteSpace(enVal))
                {
                    missingInEn.Add($"'{key}' (at {locations})");
                }
                if (!embTh.TryGetValue(key, out string? thVal) || string.IsNullOrWhiteSpace(thVal))
                {
                    missingInTh.Add($"'{key}' (at {locations})");
                }
            }

            Assert.True(missingInEn.Count == 0, "Missing or empty keys in embedded mod_en.txt:\n" + string.Join("\n", missingInEn));
            Assert.True(missingInTh.Count == 0, "Missing or empty keys in embedded mod_th.txt:\n" + string.Join("\n", missingInTh));

            // Verify external canonical locales/mod_en.txt, locales/mod_th.txt, and locales/game_th.txt stay 100% synced.
            string localesDir = Path.Combine(repoRoot!, "locales");
            string extEnPath = Path.Combine(localesDir, "mod_en.txt");
            string extThPath = Path.Combine(localesDir, "mod_th.txt");
            string extGameThPath = Path.Combine(localesDir, "game_th.txt");
            Assert.True(File.Exists(extEnPath), $"Expected external locale file: {extEnPath}");
            Assert.True(File.Exists(extThPath), $"Expected external locale file: {extThPath}");
            Assert.True(File.Exists(extGameThPath), $"Expected external locale file: {extGameThPath}");

            var extEn = LocaleTextFormat.Parse(File.ReadAllText(extEnPath, LocaleTextFormat.Utf8NoBom), rejectDuplicateKeys: true);
            var extTh = LocaleTextFormat.Parse(File.ReadAllText(extThPath, LocaleTextFormat.Utf8NoBom), rejectDuplicateKeys: true);
            var extGameTh = LocaleTextFormat.Parse(File.ReadAllText(extGameThPath, LocaleTextFormat.Utf8NoBom), rejectDuplicateKeys: true);

            Assert.Equal(ExpectedModKeyCount, extEn.Count);
            Assert.Equal(ExpectedModKeyCount, extTh.Count);
            Assert.Equal(ExpectedGameThKeyCount, extGameTh.Count);

            foreach (var kvp in embEn)
            {
                Assert.True(extEn.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"locales/mod_en.txt mismatch on '{kvp.Key}'");
                Assert.False(AccidentalDoublePeriodRegex.IsMatch(kvp.Value), $"Accidental double period in mod_en.txt key '{kvp.Key}': '{kvp.Value}'");
            }
            foreach (var kvp in embTh)
            {
                Assert.True(extTh.TryGetValue(kvp.Key, out string? v) && v == kvp.Value, $"locales/mod_th.txt mismatch on '{kvp.Key}'");
                Assert.False(AccidentalDoublePeriodRegex.IsMatch(kvp.Value), $"Accidental double period in mod_th.txt key '{kvp.Key}': '{kvp.Value}'");
            }

            // Every .gamepad adaptive key must have a valid base key in both EN and TH (catches typos / orphaned suffixes).
            var enGamepadKeys = embEn.Keys.Where(k => k.EndsWith(LocalizationManager.GamepadKeySuffix, StringComparison.Ordinal)).ToList();
            var thGamepadKeys = embTh.Keys.Where(k => k.EndsWith(LocalizationManager.GamepadKeySuffix, StringComparison.Ordinal)).ToList();
            Assert.True(enGamepadKeys.Count >= 80, $"Expected at least 80 .gamepad keys, found {enGamepadKeys.Count}");
            Assert.Equal(enGamepadKeys.OrderBy(k => k, StringComparer.Ordinal), thGamepadKeys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (string gpKey in enGamepadKeys)
            {
                string baseKey = gpKey.Substring(0, gpKey.Length - LocalizationManager.GamepadKeySuffix.Length);
                Assert.True(embEn.ContainsKey(baseKey), $"Orphaned EN .gamepad key '{gpKey}' has no base key '{baseKey}'");
                Assert.True(embTh.ContainsKey(baseKey), $"Orphaned TH .gamepad key '{gpKey}' has no base key '{baseKey}'");
            }
        }

        [Theory]
        [InlineData("mod.daystate.morning", "Morning", "ตอนเช้า")]
        [InlineData("mod.daystate.day", "Day", "กลางวัน")]
        [InlineData("mod.daystate.sunset", "Sunset", "ตอนเย็น")]
        [InlineData("mod.daystate.night", "Night", "กลางคืน")]
        public void DayStateKeys_TranslateCorrectlyInEnglishAndThai(string key, string expectedEn, string expectedTh)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage("en"));
            Assert.Equal(expectedEn, loc.T(key));

            Assert.True(loc.SetLanguage("th"));
            Assert.Equal(expectedTh, loc.T(key));
        }

        private static string StripLineComment(string line)
        {
            bool inString = false;
            for (int i = 0; i < line.Length - 1; i++)
            {
                char c = line[i];
                if (c == '\\' && inString)
                {
                    i++;
                    continue;
                }
                if (c == '"')
                {
                    inString = !inString;
                }
                else if (!inString && c == '/' && line[i + 1] == '/')
                {
                    return line.Substring(0, i);
                }
            }
            return line;
        }
    }
}
