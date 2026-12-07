using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Serialization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class LocaleTextFormatTests
    {
        private static string? FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                if (File.Exists(Path.Combine(dir!, "MilkiDeliveryAccess.sln")) &&
                    Directory.Exists(Path.Combine(dir!, "locales")))
                {
                    return dir!;
                }
                dir = Directory.GetParent(dir!)?.FullName;
            }

            const string explicitRoot = @"c:\Users\User\MDAccess-work\MilkiDeliveryAccess";
            return Directory.Exists(Path.Combine(explicitRoot, "locales")) ? explicitRoot : null;
        }

        private static string? FindDocsGameStringsThaiJson()
        {
            string? dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                string candidate = Path.Combine(dir!, "docs", "game-strings-th.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                dir = Directory.GetParent(dir!)?.FullName;
            }

            const string explicitDocs = @"c:\Users\User\MDAccess-work\docs\game-strings-th.json";
            return File.Exists(explicitDocs) ? explicitDocs : null;
        }

        [Theory]
        [InlineData("", "")]
        [InlineData(null, "")]
        [InlineData("plain text with internal spaces", "plain text with internal spaces")]
        [InlineData(@"a\b\c", @"a\\b\\c")]
        [InlineData("line1\nline2", @"line1\nline2")]
        [InlineData("line1\r\nline2", @"line1\r\nline2")]
        [InlineData("col1\tcol2", @"col1\tcol2")]
        [InlineData("a = b = c", @"a \= b \= c")]
        [InlineData("#hashtag #2", @"\#hashtag \#2")]
        [InlineData(" leading", @"\sleading")]
        [InlineData("trailing ", @"trailing\s")]
        [InlineData("  both ends  ", @"\s\sboth ends\s\s")]
        [InlineData("   ", @"\s\s\s")]
        [InlineData(" internal  double  spaces ", @"\sinternal  double  spaces\s")]
        [InlineData(" ไทย\nบรรทัดสอง\t=#\\ ", @"\sไทย\nบรรทัดสอง\t\=\#\\\s")]
        public void EscapeAndUnescape_RoundtripAllCanonicalEscapesAndEdgeSpaces(string? raw, string expectedEscaped)
        {
            string escaped = LocaleTextFormat.Escape(raw);
            Assert.Equal(expectedEscaped, escaped);

            string unescaped = LocaleTextFormat.Unescape(escaped);
            Assert.Equal(raw ?? string.Empty, unescaped);
        }

        [Fact]
        public void SerializeAndParse_RoundtripSpecialCharactersCommentsBlankLinesAndHeader()
        {
            var entries = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("simple.key", "Hello world"),
                new KeyValuePair<string, string>("slashes", @"C:\Games\Milki\nNotNewline"),
                new KeyValuePair<string, string>("multiline", "Line 1\nLine 2\r\nLine 3\rLine 4"),
                new KeyValuePair<string, string>("tabs", "Col1\tCol2\tCol3"),
                new KeyValuePair<string, string>("key=with=equals", "val=with=equals"),
                new KeyValuePair<string, string>("#comment.like.key", "#not a comment # value"),
                new KeyValuePair<string, string>("  padded key  ", "  padded value with internal spaces  "),
                new KeyValuePair<string, string>("only.spaces", "   "),
                new KeyValuePair<string, string>("empty.value", ""),
                new KeyValuePair<string, string>("thai.text", "สวัสดี มิลกี้ เดลิเวอรี — 8:30 น.")
            };

            string header = "Header line 1\n\n# Already prefixed line";
            string serialized = LocaleTextFormat.Serialize(entries, header);

            // Must emit LF-only line endings (no CR)
            Assert.DoesNotContain('\r', serialized);
            Assert.EndsWith("\n", serialized, StringComparison.Ordinal);
            Assert.StartsWith("# Header line 1\n#\n# Already prefixed line\n\n", serialized, StringComparison.Ordinal);

            // Verify internal spaces stay literal in serialized output while edge spaces use \s
            Assert.Contains(@"\s\spadded key\s\s = \s\spadded value with internal spaces\s\s", serialized, StringComparison.Ordinal);

            var parsed = LocaleTextFormat.Parse(serialized, rejectDuplicateKeys: true);
            Assert.Equal(entries.Count, parsed.Count);
            foreach (var kvp in entries)
            {
                Assert.True(parsed.TryGetValue(kvp.Key, out string? actual), $"Missing key '{kvp.Key}'");
                Assert.Equal(kvp.Value, actual);
            }
        }

        [Fact]
        public void Parse_HandlesCommentsBlankLinesBomAndCrlfTolerance()
        {
            string doc = "\uFEFF" +
                "# top comment\r\n" +
                "   # indented comment\r\n" +
                "\t# tab-indented comment\r\n" +
                "\r\n" +
                "   \t  \r\n" +
                "  key.one  =  value one  \r\n" +
                "key.two=\\skeep edge\\s\n" +
                "key\\=three = a = b # c";

            var parsed = LocaleTextFormat.Parse(doc, rejectDuplicateKeys: true);
            Assert.Equal(3, parsed.Count);
            Assert.Equal("value one", parsed["key.one"]);
            Assert.Equal(" keep edge ", parsed["key.two"]);
            Assert.Equal("a = b # c", parsed["key=three"]);
        }

        [Fact]
        public void Parse_EmptyOrNullContent_ReturnsEmptyDictionary()
        {
            Assert.Empty(LocaleTextFormat.Parse(string.Empty));
            Assert.Empty(LocaleTextFormat.Parse(null!));
            Assert.True(LocaleTextFormat.TryParse("# comment only\n\n", out var dict, out string? err));
            Assert.Empty(dict);
            Assert.Null(err);
        }

        [Fact]
        public void Parse_DuplicateKey_RejectsWhenStrictAndOverwritesWhenLenient()
        {
            const string doc = "dup.key = first\nother.key = mid\ndup.key = second\n";

            var lenient = LocaleTextFormat.Parse(doc, rejectDuplicateKeys: false);
            Assert.Equal(2, lenient.Count);
            Assert.Equal("second", lenient["dup.key"]);
            Assert.Equal("mid", lenient["other.key"]);

            var ex = Assert.Throws<FormatException>(() => LocaleTextFormat.Parse(doc, rejectDuplicateKeys: true));
            Assert.Contains("duplicate key", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("line 3", ex.Message, StringComparison.OrdinalIgnoreCase);

            Assert.False(LocaleTextFormat.TryParse(doc, out var failedDict, out string? error, rejectDuplicateKeys: true));
            Assert.Empty(failedDict);
            Assert.NotNull(error);
            Assert.Contains("dup.key", error, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("line without equals")]
        [InlineData(@"escaped\=only")]
        [InlineData(" = missing key")]
        [InlineData("= value")]
        [InlineData(@"key = dangling\")]
        [InlineData(@"key\ = value")]
        [InlineData(@"key = bad \x escape")]
        [InlineData(@"key = bad \u0041 escape")]
        public void Parse_MalformedLines_ThrowsFormatExceptionAndTryParseReturnsFalse(string malformed)
        {
            Assert.Throws<FormatException>(() => LocaleTextFormat.Parse(malformed));
            Assert.False(LocaleTextFormat.TryParse(malformed, out var dict, out string? error));
            Assert.Empty(dict);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        [Fact]
        public void Serialize_InvalidArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => LocaleTextFormat.Serialize(null!));
            Assert.Throws<ArgumentException>(() => LocaleTextFormat.Serialize(new[]
            {
                new KeyValuePair<string, string>("", "value")
            }));
            Assert.Throws<ArgumentException>(() => LocaleTextFormat.Serialize(new[]
            {
                new KeyValuePair<string, string>(null!, "value")
            }));
        }

        [Fact]
        public void Utf8NoBom_HasEmptyPreamble()
        {
            Assert.Empty(LocaleTextFormat.Utf8NoBom.GetPreamble());
        }

        [Fact]
        public void RepoLocalesAndEmbeddedResources_AreUtf8NoBomLfOnly_WithZeroLegacyJsonFiles()
        {
            string? repoRoot = FindRepoRoot();
            Assert.NotNull(repoRoot);

            string localesDir = Path.Combine(repoRoot!, "locales");
            string resourcesDir = Path.Combine(repoRoot!, "src", "MilkiDeliveryAccess.Core", "Resources");

            // Zero old .json files left in locales/ or Core/Resources/
            Assert.Empty(Directory.GetFiles(localesDir, "*.json", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(resourcesDir, "*.json", SearchOption.AllDirectories));

            string[] requiredFiles =
            {
                Path.Combine(localesDir, "mod_en.txt"),
                Path.Combine(localesDir, "mod_th.txt"),
                Path.Combine(localesDir, "game_th.txt"),
                Path.Combine(resourcesDir, "mod_en.txt"),
                Path.Combine(resourcesDir, "mod_th.txt")
            };

            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

            foreach (string path in requiredFiles)
            {
                Assert.True(File.Exists(path), $"Expected canonical locale file: {path}");
                byte[] bytes = File.ReadAllBytes(path);
                Assert.NotEmpty(bytes);

                // Must NOT have UTF-8 BOM (EF BB BF)
                bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                Assert.False(hasBom, $"File must not contain UTF-8 BOM: {path}");

                // Must use LF line endings only (zero CR 0x0D bytes) and end with LF (0x0A)
                Assert.DoesNotContain((byte)'\r', bytes);
                Assert.Equal((byte)'\n', bytes[bytes.Length - 1]);

                // Must be valid UTF-8 and parse strictly with no duplicate keys
                string text = strictUtf8.GetString(bytes);
                var parsed = LocaleTextFormat.Parse(text, rejectDuplicateKeys: true);
                Assert.NotEmpty(parsed);
            }
        }

        [Fact]
        public void GameThTxt_Exact944LosslessRoundtrip_AgainstDocsGameStringsJson_WhenDocsPresent()
        {
            string? repoRoot = FindRepoRoot();
            Assert.NotNull(repoRoot);

            string gameThTxtPath = Path.Combine(repoRoot!, "locales", "game_th.txt");
            Assert.True(File.Exists(gameThTxtPath), $"Expected {gameThTxtPath}");

            string txtContent = File.ReadAllText(gameThTxtPath, LocaleTextFormat.Utf8NoBom);
            var fromTxt = LocaleTextFormat.Parse(txtContent, rejectDuplicateKeys: true);
            Assert.Equal(944, fromTxt.Count);

            // Re-serialize and re-parse losslessly in memory
            string reserialized = LocaleTextFormat.Serialize(fromTxt);
            Assert.DoesNotContain('\r', reserialized);
            var reparsed = LocaleTextFormat.Parse(reserialized, rejectDuplicateKeys: true);
            Assert.Equal(944, reparsed.Count);
            foreach (var kvp in fromTxt)
            {
                Assert.Equal(kvp.Value, reparsed[kvp.Key]);
            }

            // When docs/game-strings-th.json exists in workspace, verify exact 944/944 identity
            string? docsJsonPath = FindDocsGameStringsThaiJson();
            if (docsJsonPath == null)
            {
                return;
            }

            string jsonContent = File.ReadAllText(docsJsonPath, Encoding.UTF8);
            var fromJson = SimpleJson.ParseStringDictionary(jsonContent);
            Assert.Equal(944, fromJson.Count);

            var missingKeys = fromJson.Keys.Except(fromTxt.Keys, StringComparer.Ordinal).ToList();
            var extraKeys = fromTxt.Keys.Except(fromJson.Keys, StringComparer.Ordinal).ToList();
            Assert.Empty(missingKeys);
            Assert.Empty(extraKeys);

            int matched = 0;
            foreach (var kvp in fromJson)
            {
                Assert.True(fromTxt.TryGetValue(kvp.Key, out string? txtVal), $"Missing key in game_th.txt: '{kvp.Key}'");
                Assert.Equal(kvp.Value, txtVal);
                matched++;
            }

            Assert.Equal(944, matched);
        }
    }
}
