using System;
using System.Collections;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Serialization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class SimpleJsonTests
    {
        [Fact]
        public void Roundtrip_ComplexObjectWithAllPrimitiveTypes_Succeeds()
        {
            var payload = new Dictionary<string, object?>
            {
                ["name"] = "Milki Delivery",
                ["thai"] = "มิลกี้ เดลิเวอรี — สวัสดี!",
                ["version"] = 1L,
                ["negative"] = -42L,
                ["pi"] = 3.14159,
                ["enabled"] = true,
                ["disabled"] = false,
                ["nothing"] = null,
                ["emptyObj"] = new Dictionary<string, object?>(),
                ["emptyArr"] = new List<object?>(),
                ["nested"] = new Dictionary<string, object?>
                {
                    ["escaped"] = "Line1\nLine2\t\"quoted\"\\slash"
                },
                ["items"] = new List<object?> { 1L, "two", true, null, 2.5 }
            };

            foreach (bool indented in new[] { false, true })
            {
                string json = SimpleJson.Serialize(payload, indented: indented);
                var parsed = SimpleJson.ParseObject(json);

                Assert.Equal("Milki Delivery", parsed["name"]);
                Assert.Equal("มิลกี้ เดลิเวอรี — สวัสดี!", parsed["thai"]);
                Assert.Equal(1L, parsed["version"]);
                Assert.Equal(-42L, parsed["negative"]);
                Assert.Equal(3.14159, Assert.IsType<double>(parsed["pi"]), 5);
                Assert.Equal(true, parsed["enabled"]);
                Assert.Equal(false, parsed["disabled"]);
                Assert.Null(parsed["nothing"]);
                Assert.Empty(Assert.IsType<Dictionary<string, object?>>(parsed["emptyObj"]));
                Assert.Empty(Assert.IsType<List<object?>>(parsed["emptyArr"]));

                var nested = Assert.IsType<Dictionary<string, object?>>(parsed["nested"]);
                Assert.Equal("Line1\nLine2\t\"quoted\"\\slash", nested["escaped"]);

                var items = Assert.IsType<List<object?>>(parsed["items"]);
                Assert.Equal(5, items.Count);
                Assert.Equal(1L, items[0]);
                Assert.Equal("two", items[1]);
                Assert.Equal(true, items[2]);
                Assert.Null(items[3]);
                Assert.Equal(2.5, Assert.IsType<double>(items[4]), 5);
            }
        }

        [Fact]
        public void Parse_UnicodeEscapesAndRawThaiAndBom_DecodesCorrectly()
        {
            // \u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35 = "สวัสดี", surrogate pair \uD83D\uDC04 = cow emoji 🐄
            string json = "\uFEFF{\"escapedThai\":\"\\u0E2A\\u0E27\\u0E31\\u0E2A\\u0E14\\u0E35\",\"rawThai\":\"มิลกี้\",\"emoji\":\"\\uD83D\\uDC04\",\"slash\":\"a\\/b\",\"ctrl\":\"\\b\\f\\r\\n\\t\"}";
            var dict = SimpleJson.ParseStringDictionary(json);

            Assert.Equal("สวัสดี", dict["escapedThai"]);
            Assert.Equal("มิลกี้", dict["rawThai"]);
            Assert.Equal("\U0001F404", dict["emoji"]);
            Assert.Equal("a/b", dict["slash"]);
            Assert.Equal("\b\f\r\n\t", dict["ctrl"]);
        }

        [Fact]
        public void Parse_ScientificNotationAndZero_ReturnsExpectedNumericTypes()
        {
            var obj = SimpleJson.ParseObject("{\"z\":0,\"exp\":1.5e2,\"negExp\":-2.5E-1}");
            Assert.Equal(0L, obj["z"]);
            Assert.Equal(150.0, Assert.IsType<double>(obj["exp"]), 5);
            Assert.Equal(-0.25, Assert.IsType<double>(obj["negExp"]), 5);
        }

        [Fact]
        public void Serialize_StringDictionaryHashtableControlCharsAndNaN_WorksCleanly()
        {
            var strDict = new Dictionary<string, string>
            {
                ["ctrl"] = "a\u0001b",
                ["thai"] = "ไทย"
            };
            string s1 = SimpleJson.Serialize(strDict, indented: true);
            Assert.Contains("\\u0001", s1);
            var back = SimpleJson.ParseStringDictionary(s1);
            Assert.Equal("a\u0001b", back["ctrl"]);
            Assert.Equal("ไทย", back["thai"]);

            var ht = new Hashtable { ["nan"] = double.NaN, ["inf"] = float.PositiveInfinity, ["dec"] = 12.34m };
            string s2 = SimpleJson.Serialize(ht);
            var parsed = SimpleJson.ParseObject(s2);
            Assert.Null(parsed["nan"]);
            Assert.Null(parsed["inf"]);
            Assert.Equal(12.34, Assert.IsType<double>(parsed["dec"]), 4);
        }

        [Fact]
        public void Parse_NullInput_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => SimpleJson.Parse(null!));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("{")]
        [InlineData("{\"a\":1")]
        [InlineData("{\"a\" 1}")]
        [InlineData("{a:1}")]
        [InlineData("{\"a\":1,}")]
        [InlineData("[1, 2")]
        [InlineData("[1 2]")]
        [InlineData("\"unterminated")]
        [InlineData("\"bad\\xescape\"")]
        [InlineData("\"short\\u12\"")]
        [InlineData("\"badhex\\uZZZZ\"")]
        [InlineData("\"raw\nnewline\"")]
        [InlineData("tru")]
        [InlineData("fals")]
        [InlineData("nul")]
        [InlineData("-")]
        [InlineData("1.")]
        [InlineData("1e")]
        [InlineData("1e+")]
        [InlineData("{\"a\":1} trailing")]
        [InlineData("?")]
        public void Parse_MalformedJson_ThrowsFormatException(string badJson)
        {
            Assert.Throws<FormatException>(() => SimpleJson.Parse(badJson));
        }

        [Fact]
        public void ParseObject_NonObjectRoot_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() => SimpleJson.ParseObject("[1, 2, 3]"));
            Assert.Throws<FormatException>(() => SimpleJson.ParseObject("\"hello\""));
        }
    }
}
