using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// 最小 FDCL JSON 读取器（不依赖 System.Text.Json，net48 的 CAD 运行时也能用）。
    ///
    /// .fdcl 的 JSON 结构由 IDE 的 FdclSerializer 产出：
    ///   { "sourcePath": "...", "dialogs": [ { "type": "Dialog", "key": "...", "name": "...",
    ///       "properties": [ { "name": "...", "value": "...", "category": "..." } ],
    ///       "children": [ ... ] } ] }
    /// 这里只实现对象/数组/字符串/数字/布尔/null，足够覆盖 FDCL；遇到坏 JSON 返回空文档而不是抛异常。
    /// </summary>
    public static class FdclJsonReader
    {
        public static FdclDocument Parse(string json)
        {
            FdclDocument doc = new FdclDocument();
            if (string.IsNullOrWhiteSpace(json)) return doc;
            try
            {
                object root = new Parser(json).ParseValue();
                var map = root as Dictionary<string, object>;
                if (map == null) return doc;
                object source;
                if (map.TryGetValue("sourcePath", out source) && source is string)
                {
                    doc.SourcePath = (string)source;
                }
                object dialogs;
                if (map.TryGetValue("dialogs", out dialogs) && dialogs is List<object>)
                {
                    foreach (object item in (List<object>)dialogs)
                    {
                        FdclControl ctrl = ToControl(item as Dictionary<string, object>);
                        if (ctrl != null) doc.Dialogs.Add(ctrl);
                    }
                }
            }
            catch
            {
                // 坏文件按空文档处理，调用方会用 Dialogs.Count == 0 报错。
            }
            return doc;
        }

        private static FdclControl ToControl(Dictionary<string, object> map)
        {
            if (map == null) return null;
            FdclControlType type = FdclControlType.Label;
            object rawType;
            if (map.TryGetValue("type", out rawType) && rawType is string)
            {
                try { type = (FdclControlType)Enum.Parse(typeof(FdclControlType), (string)rawType, true); }
                catch { type = FdclControlType.Label; }
            }

            var ctrl = new FdclControl(type);
            ctrl.Key = GetString(map, "key");
            ctrl.Name = GetString(map, "name");

            object props;
            if (map.TryGetValue("properties", out props) && props is List<object>)
            {
                foreach (object item in (List<object>)props)
                {
                    var p = item as Dictionary<string, object>;
                    if (p == null) continue;
                    string name = GetString(p, "name");
                    if (string.IsNullOrEmpty(name)) continue;
                    string rawValue = GetString(p, "value");
                    string category = GetString(p, "category");
                    ctrl.Properties.Add(new FdclProperty(name, ParsePropertyValue(rawValue),
                        string.IsNullOrEmpty(category) ? "常用" : category));
                }
            }

            object children;
            if (map.TryGetValue("children", out children) && children is List<object>)
            {
                foreach (object item in (List<object>)children)
                {
                    FdclControl child = ToControl(item as Dictionary<string, object>);
                    if (child != null) ctrl.Children.Add(child);
                }
            }
            return ctrl;
        }

        private static object ParsePropertyValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            bool b;
            if (bool.TryParse(s, out b)) return b;
            int i;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return i;
            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return s;
        }

        private static string GetString(Dictionary<string, object> map, string key)
        {
            object value;
            if (map.TryGetValue(key, out value) && value is string) return (string)value;
            return string.Empty;
        }

        /// <summary>递归下降 JSON 解析器；返回 Dictionary/List/string/double/bool/null。</summary>
        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;

            public Parser(string text)
            {
                _text = text ?? string.Empty;
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (_pos >= _text.Length) throw new FormatException("JSON 提前结束");
                char c = _text[_pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return ParseNumber();
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _pos++; // {
                SkipWhitespace();
                if (Peek() == '}') { _pos++; return map; }
                while (true)
                {
                    SkipWhitespace();
                    string key = ParseString();
                    SkipWhitespace();
                    if (Peek() != ':') throw new FormatException("对象缺少冒号");
                    _pos++;
                    map[key] = ParseValue();
                    SkipWhitespace();
                    char next = Peek();
                    _pos++;
                    if (next == '}') return map;
                    if (next != ',') throw new FormatException("对象缺少逗号或右花括号");
                }
            }

            private List<object> ParseArray()
            {
                var list = new List<object>();
                _pos++; // [
                SkipWhitespace();
                if (Peek() == ']') { _pos++; return list; }
                while (true)
                {
                    list.Add(ParseValue());
                    SkipWhitespace();
                    char next = Peek();
                    _pos++;
                    if (next == ']') return list;
                    if (next != ',') throw new FormatException("数组缺少逗号或右方括号");
                }
            }

            private string ParseString()
            {
                if (Peek() != '"') throw new FormatException("字符串缺少引号");
                _pos++;
                var sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    char c = _text[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    if (_pos >= _text.Length) break;
                    char esc = _text[_pos++];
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
                            if (_pos + 4 > _text.Length) throw new FormatException("\\u 转义不完整");
                            string hex = _text.Substring(_pos, 4);
                            _pos += 4;
                            sb.Append((char)Convert.ToInt32(hex, 16));
                            break;
                        default: throw new FormatException("未知转义 \\" + esc);
                    }
                }
                throw new FormatException("字符串没有结束引号");
            }

            private double ParseNumber()
            {
                int start = _pos;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
                string token = _text.Substring(start, _pos - start);
                double value;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    throw new FormatException("非法数字：" + token);
                }
                return value;
            }

            private void Expect(string literal)
            {
                if (_pos + literal.Length > _text.Length
                    || string.CompareOrdinal(_text, _pos, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException("期望 " + literal);
                }
                _pos += literal.Length;
            }

            private char Peek()
            {
                if (_pos >= _text.Length) throw new FormatException("JSON 提前结束");
                return _text[_pos];
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') _pos++;
                    else break;
                }
            }
        }
    }
}
