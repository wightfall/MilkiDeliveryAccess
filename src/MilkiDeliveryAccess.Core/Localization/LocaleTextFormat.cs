using System;
using System.Collections.Generic;
using System.Text;

namespace MilkiDeliveryAccess.Core.Localization
{
    /// <summary>
    /// Parser and serializer for the canonical MilkiDeliveryAccess plain-text (<c>.txt</c>) localization format:
    /// <list type="bullet">
    ///   <item>UTF-8 without BOM, LF (<c>\n</c>) line endings.</item>
    ///   <item>Blank lines and lines whose trimmed start is <c>#</c> are comments (ignored).</item>
    ///   <item>Entries are formatted as <c>&lt;escaped-key&gt; = &lt;escaped-value&gt;</c>.</item>
    ///   <item>Escape sequences: <c>\\</c>, <c>\n</c>, <c>\r</c>, <c>\t</c>, <c>\=</c>, <c>\#</c>, and <c>\s</c> (emitted only for leading/trailing ASCII spaces).</item>
    /// </list>
    /// </summary>
    public static class LocaleTextFormat
    {
        public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        /// <summary>
        /// Parses a canonical <c>.txt</c> localization document into an ordered-insertion dictionary.
        /// Throws <see cref="FormatException"/> on malformed lines, invalid escape sequences, empty keys,
        /// or duplicate keys (when <paramref name="rejectDuplicateKeys"/> is true).
        /// </summary>
        public static Dictionary<string, string> Parse(string content, bool rejectDuplicateKeys = false)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(content))
            {
                return result;
            }

            int start = content[0] == '\uFEFF' ? 1 : 0;
            int lineNumber = 0;
            int pos = start;

            while (pos <= content.Length)
            {
                int nlIdx = content.IndexOf('\n', pos);
                string line;
                if (nlIdx < 0)
                {
                    line = pos < content.Length ? content.Substring(pos) : string.Empty;
                    pos = content.Length + 1;
                }
                else
                {
                    int len = nlIdx - pos;
                    if (len > 0 && content[nlIdx - 1] == '\r')
                    {
                        len--;
                    }
                    line = content.Substring(pos, len);
                    pos = nlIdx + 1;
                }

                lineNumber++;

                string trimmedStart = TrimAsciiEdgeSpacesStart(line);
                if (trimmedStart.Length == 0 || trimmedStart[0] == '#')
                {
                    continue;
                }

                int eqIdx = FindFirstUnescapedEquals(line);
                if (eqIdx < 0)
                {
                    throw new FormatException($"Locale line {lineNumber}: missing unescaped '=' separator.");
                }

                string rawKey = TrimAsciiEdgeSpaces(line.Substring(0, eqIdx));
                string rawValue = TrimAsciiEdgeSpaces(line.Substring(eqIdx + 1));

                string key = Unescape(rawKey, lineNumber);
                if (key.Length == 0)
                {
                    throw new FormatException($"Locale line {lineNumber}: key cannot be empty.");
                }

                string value = Unescape(rawValue, lineNumber);

                if (rejectDuplicateKeys && result.ContainsKey(key))
                {
                    throw new FormatException($"Locale line {lineNumber}: duplicate key '{key}'.");
                }

                result[key] = value;
            }

            return result;
        }

        /// <summary>
        /// Attempts to parse a canonical <c>.txt</c> localization document without throwing.
        /// </summary>
        public static bool TryParse(
            string content,
            out Dictionary<string, string> result,
            out string? error,
            bool rejectDuplicateKeys = false)
        {
            try
            {
                result = Parse(content, rejectDuplicateKeys);
                error = null;
                return true;
            }
            catch (FormatException ex)
            {
                result = new Dictionary<string, string>(StringComparer.Ordinal);
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Serializes key/value pairs into the canonical <c>.txt</c> format with LF line endings.
        /// </summary>
        public static string Serialize(IEnumerable<KeyValuePair<string, string>> entries, string? headerComment = null)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(headerComment))
            {
                string[] commentLines = headerComment!.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                for (int i = 0; i < commentLines.Length; i++)
                {
                    string cl = commentLines[i];
                    if (cl.Length == 0)
                    {
                        sb.Append("#\n");
                    }
                    else if (cl[0] == '#')
                    {
                        sb.Append(cl).Append('\n');
                    }
                    else
                    {
                        sb.Append("# ").Append(cl).Append('\n');
                    }
                }
                sb.Append('\n');
            }

            foreach (var kvp in entries)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                {
                    throw new ArgumentException("Locale entry key cannot be null or empty.", nameof(entries));
                }

                sb.Append(Escape(kvp.Key));
                sb.Append(" = ");
                sb.Append(Escape(kvp.Value ?? string.Empty));
                sb.Append('\n');
            }

            return sb.ToString();
        }

        /// <summary>
        /// Escapes a key or value string for the canonical <c>.txt</c> format.
        /// Escapes <c>\</c>, <c>\n</c>, <c>\r</c>, <c>\t</c>, <c>=</c>, <c>#</c>,
        /// and emits <c>\s</c> ONLY for leading or trailing literal ASCII spaces.
        /// </summary>
        public static string Escape(string? raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            string text = raw!;
            int len = text.Length;
            int firstNonSpace = 0;
            while (firstNonSpace < len && text[firstNonSpace] == ' ')
            {
                firstNonSpace++;
            }

            int lastNonSpace = len - 1;
            while (lastNonSpace >= firstNonSpace && text[lastNonSpace] == ' ')
            {
                lastNonSpace--;
            }

            var sb = new StringBuilder(len + 8);
            for (int i = 0; i < len; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\\':
                        sb.Append(@"\\");
                        break;
                    case '\n':
                        sb.Append(@"\n");
                        break;
                    case '\r':
                        sb.Append(@"\r");
                        break;
                    case '\t':
                        sb.Append(@"\t");
                        break;
                    case '=':
                        sb.Append(@"\=");
                        break;
                    case '#':
                        sb.Append(@"\#");
                        break;
                    case ' ':
                        if (i < firstNonSpace || i > lastNonSpace)
                        {
                            sb.Append(@"\s");
                        }
                        else
                        {
                            sb.Append(' ');
                        }
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Unescapes a single trimmed key or value slice from the canonical <c>.txt</c> format.
        /// </summary>
        public static string Unescape(string escaped, int lineNumber = 0)
        {
            if (string.IsNullOrEmpty(escaped) || escaped.IndexOf('\\') < 0)
            {
                return escaped ?? string.Empty;
            }

            var sb = new StringBuilder(escaped.Length);
            for (int i = 0; i < escaped.Length; i++)
            {
                char c = escaped[i];
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (i + 1 >= escaped.Length)
                {
                    string prefix = lineNumber > 0 ? $"Locale line {lineNumber}: " : string.Empty;
                    throw new FormatException($"{prefix}dangling trailing backslash.");
                }

                char next = escaped[++i];
                switch (next)
                {
                    case '\\':
                        sb.Append('\\');
                        break;
                    case 'n':
                        sb.Append('\n');
                        break;
                    case 'r':
                        sb.Append('\r');
                        break;
                    case 't':
                        sb.Append('\t');
                        break;
                    case '=':
                        sb.Append('=');
                        break;
                    case '#':
                        sb.Append('#');
                        break;
                    case 's':
                        sb.Append(' ');
                        break;
                    default:
                    {
                        string prefix = lineNumber > 0 ? $"Locale line {lineNumber}: " : string.Empty;
                        throw new FormatException($"{prefix}unknown escape sequence '\\{next}'.");
                    }
                }
            }

            return sb.ToString();
        }

        private static int FindFirstUnescapedEquals(string line)
        {
            bool escaped = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }

                if (c == '\\')
                {
                    escaped = true;
                    continue;
                }

                if (c == '=')
                {
                    return i;
                }
            }

            return -1;
        }

        private static string TrimAsciiEdgeSpacesStart(string s)
        {
            int i = 0;
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            {
                i++;
            }
            return i == 0 ? s : s.Substring(i);
        }

        private static string TrimAsciiEdgeSpaces(string s)
        {
            int start = 0;
            int end = s.Length - 1;
            while (start <= end && (s[start] == ' ' || s[start] == '\t'))
            {
                start++;
            }
            while (end >= start && (s[end] == ' ' || s[end] == '\t'))
            {
                end--;
            }
            if (start == 0 && end == s.Length - 1)
            {
                return s;
            }
            return start > end ? string.Empty : s.Substring(start, end - start + 1);
        }
    }
}
