using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Playnite.Libraries
{
    /// <summary>
    /// Minimal reader for Valve's text KeyValues format (libraryfolders.vdf,
    /// appmanifest_*.acf, localconfig.vdf). Keys are case-insensitive, as in Steam.
    /// </summary>
    public sealed class VdfNode
    {
        public string Value { get; }
        public Dictionary<string, VdfNode> Children { get; }

        private VdfNode(string value, Dictionary<string, VdfNode> children)
        {
            Value = value;
            Children = children;
        }

        public VdfNode this[string key] => Children != null && Children.TryGetValue(key, out var node) ? node : null;

        public string GetString(string key) => this[key]?.Value;

        public long GetLong(string key) => long.TryParse(GetString(key), out var value) ? value : 0;

        /// <summary>Follows a path of keys; null when any of them is missing.</summary>
        public VdfNode Get(params string[] path)
        {
            var node = this;
            foreach (var key in path)
            {
                node = node?[key];
            }

            return node;
        }

        public static VdfNode ParseFile(string path) => Parse(File.ReadAllText(path));

        /// <summary>
        /// Binary KeyValues, as in shortcuts.vdf: a type byte, a null-terminated key,
        /// then the value; 0x08 closes a map. Numbers are stored as their text.
        /// </summary>
        public static VdfNode ParseBinary(byte[] data)
        {
            var pos = 0;
            return new VdfNode(null, ReadBinaryObject(data, ref pos));
        }

        private static Dictionary<string, VdfNode> ReadBinaryObject(byte[] data, ref int pos)
        {
            var result = new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);
            while (pos < data.Length)
            {
                var type = data[pos++];
                if (type == 0x08)
                {
                    return result;
                }

                var key = ReadCString(data, ref pos);
                switch (type)
                {
                    case 0x00:
                        result[key] = new VdfNode(null, ReadBinaryObject(data, ref pos));
                        break;
                    case 0x01:
                        result[key] = new VdfNode(ReadCString(data, ref pos), null);
                        break;
                    case 0x02: // int32, but Steam app ids are unsigned
                        Need(data, pos, 4);
                        result[key] = new VdfNode(BitConverter.ToUInt32(data, pos).ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                        pos += 4;
                        break;
                    case 0x03:
                        Need(data, pos, 4);
                        result[key] = new VdfNode(BitConverter.ToSingle(data, pos).ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                        pos += 4;
                        break;
                    case 0x07:
                        Need(data, pos, 8);
                        result[key] = new VdfNode(BitConverter.ToUInt64(data, pos).ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                        pos += 8;
                        break;
                    default:
                        throw new FormatException($"Unknown binary VDF type 0x{type:x2} at {pos - 1}.");
                }
            }

            return result;
        }

        private static void Need(byte[] data, int pos, int count)
        {
            if (pos + count > data.Length)
            {
                throw new FormatException("Unexpected end of binary VDF data.");
            }
        }

        private static string ReadCString(byte[] data, ref int pos)
        {
            var end = Array.IndexOf(data, (byte)0, pos);
            if (end < 0)
            {
                throw new FormatException("Unterminated string in binary VDF data.");
            }

            var value = Encoding.UTF8.GetString(data, pos, end - pos);
            pos = end + 1;
            return value;
        }

        public static VdfNode Parse(string text)
        {
            var pos = 0;
            return new VdfNode(null, ReadObject(text, ref pos, true));
        }

        private static Dictionary<string, VdfNode> ReadObject(string text, ref int pos, bool root)
        {
            var result = new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                var token = ReadToken(text, ref pos, out var quoted);
                if (token == null)
                {
                    if (root)
                    {
                        return result;
                    }

                    throw new FormatException("Unexpected end of VDF data.");
                }

                if (!quoted && token == "}")
                {
                    if (root)
                    {
                        throw new FormatException($"Unexpected '}}' at {pos}.");
                    }

                    return result;
                }

                var value = ReadToken(text, ref pos, out var valueQuoted) ?? throw new FormatException($"Missing value for '{token}'.");
                // Later duplicates win, as in Steam's own parser.
                result[token] = !valueQuoted && value == "{"
                    ? new VdfNode(null, ReadObject(text, ref pos, false))
                    : new VdfNode(value, null);
            }
        }

        private static string ReadToken(string text, ref int pos, out bool quoted)
        {
            quoted = false;
            while (pos < text.Length)
            {
                var c = text[pos];
                if (char.IsWhiteSpace(c))
                {
                    pos++;
                }
                else if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
                {
                    while (pos < text.Length && text[pos] != '\n')
                    {
                        pos++;
                    }
                }
                else if (c == '[')
                {
                    // Conditionals such as [$WIN32]: not used in the files we read.
                    while (pos < text.Length && text[pos] != ']')
                    {
                        pos++;
                    }

                    pos++;
                }
                else
                {
                    break;
                }
            }

            if (pos >= text.Length)
            {
                return null;
            }

            if (text[pos] == '{' || text[pos] == '}')
            {
                return text[pos++].ToString();
            }

            var sb = new StringBuilder();
            if (text[pos] == '"')
            {
                quoted = true;
                pos++;
                while (pos < text.Length && text[pos] != '"')
                {
                    if (text[pos] == '\\' && pos + 1 < text.Length)
                    {
                        pos++;
                        sb.Append(text[pos] switch { 'n' => '\n', 't' => '\t', _ => text[pos] });
                    }
                    else
                    {
                        sb.Append(text[pos]);
                    }

                    pos++;
                }

                pos++; // closing quote
                return sb.ToString();
            }

            while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] != '{' && text[pos] != '}' && text[pos] != '"')
            {
                sb.Append(text[pos++]);
            }

            return sb.ToString();
        }
    }
}
