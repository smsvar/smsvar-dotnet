using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Smsvar
{
    /// <summary>Minimal JSON reader: objects become dictionaries, arrays lists and numbers decimal.</summary>
    internal sealed class Json
    {
        private readonly string _text;
        private int _pos;

        private Json(string text)
        {
            _text = text;
        }

        /// <exception cref="FormatException">The text is not valid JSON.</exception>
        public static object? Parse(string text)
        {
            var reader = new Json(text);
            var value = reader.ReadValue(0);
            reader.SkipWhitespace();
            if (reader._pos != text.Length)
            {
                throw new FormatException("Unexpected data after JSON value");
            }
            return value;
        }

        private object? ReadValue(int depth)
        {
            if (depth > 64)
            {
                throw new FormatException("JSON is nested too deeply");
            }
            SkipWhitespace();
            switch (Peek())
            {
                case '{': return ReadObject(depth);
                case '[': return ReadArray(depth);
                case '"': return ReadString();
                case 't': Expect("true"); return true;
                case 'f': Expect("false"); return false;
                case 'n': Expect("null"); return null;
                default: return ReadNumber();
            }
        }

        private Dictionary<string, object?> ReadObject(int depth)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            _pos++;
            SkipWhitespace();
            if (Peek() == '}')
            {
                _pos++;
                return result;
            }
            while (true)
            {
                SkipWhitespace();
                if (Peek() != '"')
                {
                    throw new FormatException("Expected a property name");
                }
                var key = ReadString();
                SkipWhitespace();
                Expect(":");
                result[key] = ReadValue(depth + 1);
                SkipWhitespace();
                var c = Next();
                if (c == '}')
                {
                    return result;
                }
                if (c != ',')
                {
                    throw new FormatException("Expected ',' or '}'");
                }
            }
        }

        private List<object?> ReadArray(int depth)
        {
            var result = new List<object?>();
            _pos++;
            SkipWhitespace();
            if (Peek() == ']')
            {
                _pos++;
                return result;
            }
            while (true)
            {
                result.Add(ReadValue(depth + 1));
                SkipWhitespace();
                var c = Next();
                if (c == ']')
                {
                    return result;
                }
                if (c != ',')
                {
                    throw new FormatException("Expected ',' or ']'");
                }
            }
        }

        private string ReadString()
        {
            _pos++;
            var sb = new StringBuilder();
            while (true)
            {
                var c = Next();
                if (c == '"')
                {
                    return sb.ToString();
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                var e = Next();
                switch (e)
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
                        if (_pos + 4 > _text.Length ||
                            !int.TryParse(_text.Substring(_pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                        {
                            throw new FormatException("Invalid \\u escape");
                        }
                        sb.Append((char)code);
                        _pos += 4;
                        break;
                    default:
                        throw new FormatException("Invalid escape");
                }
            }
        }

        private object ReadNumber()
        {
            var start = _pos;
            while (_pos < _text.Length && ((_text[_pos] >= '0' && _text[_pos] <= '9') || _text[_pos] == '-' || _text[_pos] == '+'
                                           || _text[_pos] == '.' || _text[_pos] == 'e' || _text[_pos] == 'E'))
            {
                _pos++;
            }
            var raw = _text.Substring(start, _pos - start);
            if (raw.Length > 0 && decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            {
                return d;
            }
            if (raw.Length > 0 && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
            {
                return f;
            }
            throw new FormatException("Invalid JSON value");
        }

        private void SkipWhitespace()
        {
            while (_pos < _text.Length && (_text[_pos] == ' ' || _text[_pos] == '\t' || _text[_pos] == '\n' || _text[_pos] == '\r'))
            {
                _pos++;
            }
        }

        private char Peek() => _pos < _text.Length ? _text[_pos] : throw new FormatException("Unexpected end of JSON");

        private char Next()
        {
            var c = Peek();
            _pos++;
            return c;
        }

        private void Expect(string token)
        {
            if (string.CompareOrdinal(_text, _pos, token, 0, token.Length) != 0)
            {
                throw new FormatException("Invalid JSON value");
            }
            _pos += token.Length;
        }
    }

    /// <summary>Lenient conversions of API values (numbers may arrive as strings).</summary>
    internal static class Values
    {
        public static decimal? Decimal(object? value)
        {
            switch (value)
            {
                case decimal d:
                    return d;
                case double f when !double.IsNaN(f) && !double.IsInfinity(f) && Math.Abs(f) < 7.9e28:
                    return (decimal)f;
                case string s when decimal.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                    return parsed;
                default:
                    return null;
            }
        }

        public static long? Long(object? value)
        {
            var d = Decimal(value);
            return d.HasValue && d.Value >= long.MinValue && d.Value <= long.MaxValue ? (long)decimal.Truncate(d.Value) : (long?)null;
        }

        public static int? Int(object? value)
        {
            var l = Long(value);
            return l.HasValue && l.Value >= int.MinValue && l.Value <= int.MaxValue ? (int)l.Value : (int?)null;
        }

        public static string? String(object? value)
        {
            switch (value)
            {
                case string s when s.Length > 0:
                    return s;
                case decimal d:
                    return d.ToString(CultureInfo.InvariantCulture);
                case double f:
                    return f.ToString("R", CultureInfo.InvariantCulture);
                default:
                    return null;
            }
        }

        public static DateTimeOffset? Time(object? value)
        {
            var seconds = Long(value);
            return seconds.HasValue && seconds.Value > 0 && seconds.Value < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value) : (DateTimeOffset?)null;
        }

        public static OrderStatus Status(object? value)
        {
            switch (Long(value))
            {
                case 1: return OrderStatus.Received;
                case -1: return OrderStatus.Cancelled;
                default: return OrderStatus.Waiting;
            }
        }
    }
}
