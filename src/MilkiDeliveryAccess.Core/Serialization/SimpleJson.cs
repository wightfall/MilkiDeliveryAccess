using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MilkiDeliveryAccess.Core.Serialization
{
    /// <summary>
    /// Compact, zero-dependency UTF-8 JSON parser and serializer for netstandard2.1.
    /// Supports objects, arrays, strings (including \uXXXX and surrogate pairs), numbers, booleans, and null.
    /// </summary>
    public static class SimpleJson
    {
        public static object? Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            var parser = new Parser(json);
            var value = parser.ParseValue();
            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
            {
                throw new FormatException($"Unexpected trailing character '{parser.Peek()}' at index {parser.Position}.");
            }
            return value;
        }

        public static Dictionary<string, object?> ParseObject(string json)
        {
            var result = Parse(json);
            if (result is Dictionary<string, object?> dict)
            {
                return dict;
            }
            throw new FormatException("Expected a JSON object at root.");
        }

        public static Dictionary<string, string> ParseStringDictionary(string json)
        {
            var obj = ParseObject(json);
            var result = new Dictionary<string, string>(obj.Count, StringComparer.Ordinal);
            foreach (var kvp in obj)
            {
                result[kvp.Key] = kvp.Value != null
                    ? Convert.ToString(kvp.Value, CultureInfo.InvariantCulture) ?? string.Empty
                    : string.Empty;
            }
            return result;
        }

        public static string Serialize(object? value, bool indented = false)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, indented, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object? value, bool indented, int depth)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    break;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    break;
                case string s:
                    WriteString(sb, s);
                    break;
                case byte or sbyte or short or ushort or int or uint or long or ulong:
                    sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
                case float f:
                    sb.Append(float.IsNaN(f) || float.IsInfinity(f) ? "null" : f.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case double d:
                    sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case decimal m:
                    sb.Append(m.ToString(CultureInfo.InvariantCulture));
                    break;
                case IDictionary<string, object?> dictObj:
                    WriteObject(sb, dictObj, indented, depth);
                    break;
                case IDictionary<string, string> dictStr:
                    WriteStringObject(sb, dictStr, indented, depth);
                    break;
                case IDictionary genericDict:
                    WriteNonGenericObject(sb, genericDict, indented, depth);
                    break;
                case IEnumerable enumerable:
                    WriteArray(sb, enumerable, indented, depth);
                    break;
                default:
                    WriteString(sb, value.ToString() ?? string.Empty);
                    break;
            }
        }

        private static void WriteObject(StringBuilder sb, IDictionary<string, object?> dict, bool indented, int depth)
        {
            sb.Append('{');
            bool first = true;
            foreach (var kvp in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                if (indented)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteString(sb, kvp.Key);
                sb.Append(indented ? ": " : ":");
                WriteValue(sb, kvp.Value, indented, depth + 1);
            }
            if (!first && indented)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append('}');
        }

        private static void WriteStringObject(StringBuilder sb, IDictionary<string, string> dict, bool indented, int depth)
        {
            sb.Append('{');
            bool first = true;
            foreach (var kvp in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                if (indented)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteString(sb, kvp.Key);
                sb.Append(indented ? ": " : ":");
                WriteString(sb, kvp.Value ?? string.Empty);
            }
            if (!first && indented)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append('}');
        }

        private static void WriteNonGenericObject(StringBuilder sb, IDictionary dict, bool indented, int depth)
        {
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict)
            {
                if (!first) sb.Append(',');
                first = false;
                if (indented)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteString(sb, entry.Key?.ToString() ?? string.Empty);
                sb.Append(indented ? ": " : ":");
                WriteValue(sb, entry.Value, indented, depth + 1);
            }
            if (!first && indented)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable enumerable, bool indented, int depth)
        {
            sb.Append('[');
            bool first = true;
            foreach (var item in enumerable)
            {
                if (!first) sb.Append(',');
                first = false;
                if (indented)
                {
                    sb.Append('\n');
                    AppendIndent(sb, depth + 1);
                }
                WriteValue(sb, item, indented, depth + 1);
            }
            if (!first && indented)
            {
                sb.Append('\n');
                AppendIndent(sb, depth);
            }
            sb.Append(']');
        }

        private static void AppendIndent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth * 2; i++) sb.Append(' ');
        }

        private static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string _json;
            private int _pos;

            public Parser(string json)
            {
                _json = json;
                // Skip UTF-8 BOM if present
                if (_json.Length > 0 && _json[0] == '\uFEFF')
                {
                    _pos = 1;
                }
            }

            public int Position => _pos;
            public bool IsAtEnd => _pos >= _json.Length;
            public char Peek() => _json[_pos];

            public void SkipWhitespace()
            {
                while (_pos < _json.Length)
                {
                    char c = _json[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            public object? ParseValue()
            {
                SkipWhitespace();
                if (IsAtEnd) throw new FormatException("Unexpected end of JSON input.");

                char c = _json[_pos];
                return c switch
                {
                    '{' => ParseObject(),
                    '[' => ParseArray(),
                    '"' => ParseString(),
                    't' => ParseLiteral("true", true),
                    'f' => ParseLiteral("false", false),
                    'n' => ParseLiteral("null", null),
                    '-' or >= '0' and <= '9' => ParseNumber(),
                    _ => throw new FormatException($"Unexpected character '{c}' at index {_pos}.")
                };
            }

            private Dictionary<string, object?> ParseObject()
            {
                _pos++; // '{'
                var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                SkipWhitespace();
                if (!IsAtEnd && _json[_pos] == '}')
                {
                    _pos++;
                    return dict;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (IsAtEnd || _json[_pos] != '"')
                    {
                        throw new FormatException($"Expected string key in JSON object at index {_pos}.");
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    if (IsAtEnd || _json[_pos] != ':')
                    {
                        throw new FormatException($"Expected ':' after object key '{key}' at index {_pos}.");
                    }
                    _pos++; // ':'

                    object? value = ParseValue();
                    dict[key] = value;

                    SkipWhitespace();
                    if (IsAtEnd) throw new FormatException("Unterminated JSON object.");

                    char sep = _json[_pos];
                    if (sep == '}')
                    {
                        _pos++;
                        return dict;
                    }
                    if (sep != ',')
                    {
                        throw new FormatException($"Expected ',' or '}}' in JSON object at index {_pos}.");
                    }
                    _pos++; // ','
                }
            }

            private List<object?> ParseArray()
            {
                _pos++; // '['
                var list = new List<object?>();
                SkipWhitespace();
                if (!IsAtEnd && _json[_pos] == ']')
                {
                    _pos++;
                    return list;
                }

                while (true)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    if (IsAtEnd) throw new FormatException("Unterminated JSON array.");

                    char sep = _json[_pos];
                    if (sep == ']')
                    {
                        _pos++;
                        return list;
                    }
                    if (sep != ',')
                    {
                        throw new FormatException($"Expected ',' or ']' in JSON array at index {_pos}.");
                    }
                    _pos++; // ','
                }
            }

            private string ParseString()
            {
                _pos++; // opening '"'
                var sb = new StringBuilder();
                while (!IsAtEnd)
                {
                    char c = _json[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (IsAtEnd) throw new FormatException("Unterminated escape sequence in JSON string.");
                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _json.Length)
                                {
                                    throw new FormatException($"Incomplete \\uXXXX escape at index {_pos}.");
                                }
                                int codeUnit = ParseHex4(_json, _pos);
                                _pos += 4;
                                sb.Append((char)codeUnit);
                                break;
                            default:
                                throw new FormatException($"Invalid escape '\\{esc}' at index {_pos - 1}.");
                        }
                    }
                    else if (c < 0x20)
                    {
                        throw new FormatException($"Unescaped control character 0x{(int)c:X2} in JSON string at index {_pos - 1}.");
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private static int ParseHex4(string s, int start)
            {
                int val = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = s[start + i];
                    int digit = c switch
                    {
                        >= '0' and <= '9' => c - '0',
                        >= 'a' and <= 'f' => 10 + (c - 'a'),
                        >= 'A' and <= 'F' => 10 + (c - 'A'),
                        _ => throw new FormatException($"Invalid hex digit '{c}' in \\uXXXX escape at index {start + i}.")
                    };
                    val = (val << 4) | digit;
                }
                return val;
            }

            private object? ParseLiteral(string literal, object? result)
            {
                if (_pos + literal.Length > _json.Length ||
                    string.CompareOrdinal(_json, _pos, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException($"Expected '{literal}' at index {_pos}.");
                }
                _pos += literal.Length;
                return result;
            }

            private object ParseNumber()
            {
                int start = _pos;
                bool isFloat = false;

                if (_json[_pos] == '-') _pos++;
                if (IsAtEnd || _json[_pos] < '0' || _json[_pos] > '9')
                {
                    throw new FormatException($"Invalid number at index {start}.");
                }

                if (_json[_pos] == '0')
                {
                    _pos++;
                }
                else
                {
                    while (!IsAtEnd && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                }

                if (!IsAtEnd && _json[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (IsAtEnd || _json[_pos] < '0' || _json[_pos] > '9')
                    {
                        throw new FormatException($"Invalid fractional number at index {start}.");
                    }
                    while (!IsAtEnd && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                }

                if (!IsAtEnd && (_json[_pos] == 'e' || _json[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (!IsAtEnd && (_json[_pos] == '+' || _json[_pos] == '-')) _pos++;
                    if (IsAtEnd || _json[_pos] < '0' || _json[_pos] > '9')
                    {
                        throw new FormatException($"Invalid exponent in number at index {start}.");
                    }
                    while (!IsAtEnd && _json[_pos] >= '0' && _json[_pos] <= '9') _pos++;
                }

                string raw = _json.Substring(start, _pos - start);
                if (!isFloat && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                {
                    return l;
                }
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) &&
                    !double.IsNaN(d) && !double.IsInfinity(d))
                {
                    return d;
                }
                throw new FormatException($"Failed to parse number '{raw}' at index {start}.");
            }
        }
    }
}
