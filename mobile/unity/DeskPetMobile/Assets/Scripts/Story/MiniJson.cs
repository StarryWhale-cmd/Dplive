using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeskPet.Story
{
    /// <summary>
    /// 极简 JSON 解析器（只依赖 BCL）。
    /// 对象 → Dictionary&lt;string, object&gt;，数组 → List&lt;object&gt;，
    /// 字符串 → string，数字 → double，true/false → bool，null → null。
    /// 用来读 StreamingAssets/stories.json（Unity 的 JsonUtility 不支持字典）。
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            var parser = new Parser(json);
            var value = parser.ParseValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd)
            {
                throw new FormatException("JSON 结尾有多余内容（位置 " + parser.Position + "）");
            }

            return value;
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            return Parse(json) as Dictionary<string, object>;
        }

        // ------------------------------------------------------------------ 工具

        public static Dictionary<string, object> AsObject(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> AsArray(object value)
        {
            return value as List<object>;
        }

        public static string AsString(object value, string fallback = "")
        {
            if (value == null)
            {
                return fallback;
            }

            var s = value as string;
            return s ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public static int AsInt(object value, int fallback = 0)
        {
            if (value == null)
            {
                return fallback;
            }

            if (value is double)
            {
                return (int)Math.Round((double)value);
            }

            int parsed;
            return int.TryParse(AsString(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : fallback;
        }

        public static bool AsBool(object value, bool fallback = false)
        {
            if (value is bool)
            {
                return (bool)value;
            }

            return bool.TryParse(AsString(value), out var b) ? b : fallback;
        }

        // ------------------------------------------------------------------ 解析器

        private sealed class Parser
        {
            private readonly string _text;
            private int _index;

            public Parser(string text)
            {
                _text = text;
            }

            public bool AtEnd
            {
                get { return _index >= _text.Length; }
            }

            public int Position
            {
                get { return _index; }
            }

            public void SkipWhitespace()
            {
                while (_index < _text.Length)
                {
                    var c = _text[_index];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF')
                    {
                        _index++;
                        continue;
                    }

                    break;
                }
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (AtEnd)
                {
                    throw new FormatException("JSON 意外结束");
                }

                var c = _text[_index];
                switch (c)
                {
                    case '{':
                        return ParseObjectValue();
                    case '[':
                        return ParseArray();
                    case '"':
                        return ParseString();
                    case 't':
                        Expect("true");
                        return true;
                    case 'f':
                        Expect("false");
                        return false;
                    case 'n':
                        Expect("null");
                        return null;
                    default:
                        return ParseNumber();
                }
            }

            private Dictionary<string, object> ParseObjectValue()
            {
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                _index++; // {
                SkipWhitespace();

                if (!AtEnd && _text[_index] == '}')
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != '"')
                    {
                        throw new FormatException("JSON 对象需要字符串键（位置 " + _index + "）");
                    }

                    var key = ParseString();
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != ':')
                    {
                        throw new FormatException("JSON 对象缺少冒号（位置 " + _index + "）");
                    }

                    _index++;
                    result[key] = ParseValue();
                    SkipWhitespace();

                    if (AtEnd)
                    {
                        throw new FormatException("JSON 对象没有结束");
                    }

                    if (_text[_index] == ',')
                    {
                        _index++;
                        continue;
                    }

                    if (_text[_index] == '}')
                    {
                        _index++;
                        return result;
                    }

                    throw new FormatException("JSON 对象分隔符不对（位置 " + _index + "）");
                }
            }

            private List<object> ParseArray()
            {
                var result = new List<object>();
                _index++; // [
                SkipWhitespace();

                if (!AtEnd && _text[_index] == ']')
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhitespace();

                    if (AtEnd)
                    {
                        throw new FormatException("JSON 数组没有结束");
                    }

                    if (_text[_index] == ',')
                    {
                        _index++;
                        continue;
                    }

                    if (_text[_index] == ']')
                    {
                        _index++;
                        return result;
                    }

                    throw new FormatException("JSON 数组分隔符不对（位置 " + _index + "）");
                }
            }

            private string ParseString()
            {
                var builder = new StringBuilder();
                _index++; // "

                while (!AtEnd)
                {
                    var c = _text[_index++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }

                    if (AtEnd)
                    {
                        break;
                    }

                    var escape = _text[_index++];
                    switch (escape)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                        {
                            if (_index + 4 > _text.Length)
                            {
                                throw new FormatException("JSON \\u 转义不完整");
                            }

                            var hex = _text.Substring(_index, 4);
                            _index += 4;
                            builder.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            break;
                        }
                        default:
                            throw new FormatException("JSON 不认识转义 \\" + escape);
                    }
                }

                throw new FormatException("JSON 字符串没有结束");
            }

            private double ParseNumber()
            {
                var start = _index;
                while (_index < _text.Length)
                {
                    var c = _text[_index];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    {
                        _index++;
                        continue;
                    }

                    break;
                }

                var slice = _text.Substring(start, _index - start);
                if (!double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    throw new FormatException("JSON 数字格式不对：" + slice);
                }

                return number;
            }

            private void Expect(string literal)
            {
                if (_index + literal.Length > _text.Length ||
                    string.CompareOrdinal(_text, _index, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException("JSON 期望 " + literal + "（位置 " + _index + "）");
                }

                _index += literal.Length;
            }
        }
    }
}
