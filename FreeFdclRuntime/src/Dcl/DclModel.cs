using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FreePressIde.Dcl
{
    /// <summary>
    /// DCL 的一个属性，例如 <c>key = "accept";</c> 或开关式 <c>fixed_width;</c>。
    /// 值区分"字符串"与"字面量"：字符串重新序列化时要补引号并转义，数字/标识符原样输出。
    /// </summary>
    public sealed class DclAttribute
    {
        public string Name;
        public string Value;
        public bool IsString;

        public DclAttribute()
        {
            Name = string.Empty;
            Value = string.Empty;
        }

        public DclAttribute(string name, string value, bool isString)
        {
            Name = name ?? string.Empty;
            Value = value;
            IsString = isString;
        }

        /// <summary>是否只是开关（没有 = value）。</summary>
        public bool IsFlag
        {
            get { return Value == null; }
        }

        public string Literal
        {
            get
            {
                if (Value == null)
                {
                    return string.Empty;
                }
                return IsString ? DclSyntax.Quote(Value) : Value;
            }
        }

        public DclAttribute Clone()
        {
            return new DclAttribute(Name, Value, IsString);
        }

        public override string ToString()
        {
            return IsFlag ? Name : Name + " = " + Literal;
        }
    }

    /// <summary>
    /// DCL 的一个瓦片（tile）。对话框本身也是瓦片（Type = "dialog"）。
    /// 属性用有序列表保存，保证"读进来再写出去"顺序稳定，diff 不会乱跳。
    /// </summary>
    public sealed class DclTile
    {
        public string Type = string.Empty;
        /// <summary>对话框定义名（<c>sl : dialog {</c> 里的 sl），仅根节点有值。</summary>
        public string Name = string.Empty;
        /// <summary>源码行号（1 基），点结构树可跳回源码。</summary>
        public int Line;

        public readonly List<DclAttribute> Attributes = new List<DclAttribute>();
        public readonly List<DclTile> Children = new List<DclTile>();

        public DclTile()
        {
        }

        public DclTile(string type)
        {
            Type = type ?? string.Empty;
        }

        public bool IsContainer
        {
            get { return DclTileTypes.IsContainer(Type); }
        }

        /// <summary>控件键（action_tile 里用的名字）。</summary>
        public string Key
        {
            get { return Get("key"); }
        }

        public string Label
        {
            get { return Get("label"); }
        }

        public string Get(string attributeName)
        {
            for (int i = 0; i < Attributes.Count; i++)
            {
                if (string.Equals(Attributes[i].Name, attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    return Attributes[i].Value ?? string.Empty;
                }
            }
            return null;
        }

        public bool Has(string attributeName)
        {
            for (int i = 0; i < Attributes.Count; i++)
            {
                if (string.Equals(Attributes[i].Name, attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public DclAttribute Find(string attributeName)
        {
            for (int i = 0; i < Attributes.Count; i++)
            {
                if (string.Equals(Attributes[i].Name, attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    return Attributes[i];
                }
            }
            return null;
        }

        /// <summary>写属性：不存在则追加，存在则改值（保留原有顺序与"是否字符串"）。</summary>
        public void Set(string attributeName, string value, bool isString)
        {
            DclAttribute attr = Find(attributeName);
            if (attr == null)
            {
                Attributes.Add(new DclAttribute(attributeName, value, isString));
                return;
            }
            attr.Value = value;
            attr.IsString = isString;
        }

        public void SetFlag(string attributeName, bool on)
        {
            DclAttribute attr = Find(attributeName);
            if (on)
            {
                if (attr == null)
                {
                    Attributes.Add(new DclAttribute(attributeName, null, false));
                }
                else
                {
                    attr.Value = null;
                    attr.IsString = false;
                }
            }
            else if (attr != null)
            {
                Attributes.Remove(attr);
            }
        }

        public void Remove(string attributeName)
        {
            DclAttribute attr = Find(attributeName);
            if (attr != null)
            {
                Attributes.Remove(attr);
            }
        }

        public int GetInt(string attributeName, int fallback)
        {
            string text = Get(attributeName);
            int value;
            if (!string.IsNullOrEmpty(text)
                && int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return fallback;
        }

        public bool GetBool(string attributeName, bool fallback)
        {
            string text = Get(attributeName);
            if (text == null)
            {
                return fallback;
            }
            text = text.Trim();
            if (text.Length == 0)
            {
                return true;   // 开关属性
            }
            return string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1";
        }

        public DclTile AddChild(DclTile child)
        {
            if (child != null)
            {
                Children.Add(child);
            }
            return child;
        }

        public DclTile Clone()
        {
            DclTile copy = new DclTile(Type) { Name = Name, Line = Line };
            for (int i = 0; i < Attributes.Count; i++)
            {
                copy.Attributes.Add(Attributes[i].Clone());
            }
            for (int i = 0; i < Children.Count; i++)
            {
                copy.Children.Add(Children[i].Clone());
            }
            return copy;
        }

        /// <summary>结构树/下拉里显示的文字。</summary>
        public string DisplayName
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(':').Append(Type);
                string key = Key;
                if (!string.IsNullOrEmpty(key))
                {
                    sb.Append("  [").Append(key).Append(']');
                }
                else
                {
                    string label = Label;
                    if (!string.IsNullOrEmpty(label))
                    {
                        sb.Append("  ").Append(Trim(label, 20));
                    }
                }
                if (string.Equals(Type, "dialog", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(Name))
                {
                    sb.Insert(0, Name + "  ");
                }
                return sb.ToString();
            }
        }

        private static string Trim(string text, int max)
        {
            text = text.Replace("\r", " ").Replace("\n", " ");
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        public override string ToString()
        {
            return DisplayName;
        }

        // ------------------------------------------------------------------
        // 序列化
        // ------------------------------------------------------------------

        /// <summary>把瓦片写回 DCL 文本（含缩进）。</summary>
        public void Write(StringBuilder sb, int depth)
        {
            string indent = new string(' ', depth * 2);
            if (!string.IsNullOrEmpty(Name))
            {
                sb.Append(indent).Append(Name).Append(" : ").Append(Type).AppendLine(" {");
            }
            else
            {
                sb.Append(indent).Append(": ").Append(Type).AppendLine(" {");
            }

            for (int i = 0; i < Attributes.Count; i++)
            {
                DclAttribute attr = Attributes[i];
                sb.Append(indent).Append("  ").Append(attr.Name);
                if (!attr.IsFlag)
                {
                    sb.Append(" = ").Append(attr.Literal);
                }
                sb.AppendLine(";");
            }

            for (int i = 0; i < Children.Count; i++)
            {
                Children[i].Write(sb, depth + 1);
            }

            sb.Append(indent).AppendLine("}");
        }
    }

    /// <summary>一个 .dcl 文件（可包含多个 dialog 定义）。</summary>
    public sealed class DclDocument
    {
        public readonly List<DclTile> Dialogs = new List<DclTile>();
        public string SourcePath;

        public DclTile FindDialog(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return Dialogs.Count > 0 ? Dialogs[0] : null;
            }
            for (int i = 0; i < Dialogs.Count; i++)
            {
                if (string.Equals(Dialogs[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return Dialogs[i];
                }
            }
            return Dialogs.Count > 0 ? Dialogs[0] : null;
        }

        public string ToSource()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Dialogs.Count; i++)
            {
                if (i > 0)
                {
                    sb.AppendLine();
                }
                Dialogs[i].Write(sb, 0);
            }
            return sb.ToString();
        }

        /// <summary>所有带 key 的控件（用于"取值/写回 action_tile"清单）。</summary>
        public List<DclTile> AllKeyTiles()
        {
            List<DclTile> list = new List<DclTile>();
            for (int i = 0; i < Dialogs.Count; i++)
            {
                Collect(Dialogs[i], list);
            }
            return list;
        }

        private static void Collect(DclTile tile, List<DclTile> list)
        {
            if (!string.IsNullOrEmpty(tile.Key))
            {
                list.Add(tile);
            }
            for (int i = 0; i < tile.Children.Count; i++)
            {
                Collect(tile.Children[i], list);
            }
        }

        /// <summary>某个 dialog 下所有带 key 控件的 key 列表。</summary>
        public List<string> KeysOf(DclTile dialog)
        {
            List<DclTile> tiles = new List<DclTile>();
            Collect(dialog, tiles);
            List<string> keys = new List<string>();
            for (int i = 0; i < tiles.Count; i++)
            {
                keys.Add(tiles[i].Key);
            }
            return keys;
        }

        public string Describe()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Dialogs.Count; i++)
            {
                Describe(Dialogs[i], sb, 0);
            }
            return sb.ToString();
        }

        private static void Describe(DclTile tile, StringBuilder sb, int depth)
        {
            sb.Append(new string(' ', depth * 2)).Append(tile.DisplayName).AppendLine();
            for (int i = 0; i < tile.Children.Count; i++)
            {
                Describe(tile.Children[i], sb, depth + 1);
            }
        }
    }

    /// <summary>DCL 文本处理的公共小工具。</summary>
    public static class DclSyntax
    {
        /// <summary>AutoCAD DCL 的字符串转义：只有 \" 与 \\ 需要处理。</summary>
        public static string Unescape(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\\' && i + 1 < raw.Length)
                {
                    char next = raw[i + 1];
                    if (next == '"' || next == '\\')
                    {
                        sb.Append(next);
                        i++;
                        continue;
                    }
                    // \n 之类在 DCL 里不是转义序列，原样保留
                    sb.Append(c);
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Quote(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }
            StringBuilder sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '"' || c == '\\')
                {
                    sb.Append('\\');
                }
                sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>值是否必须加引号（含空格、分号、花括号、等号等）。</summary>
        public static bool NeedsQuote(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return true;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '+' || c == '$')
                {
                    continue;
                }
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 宽容的 DCL 解析器。
    ///
    /// 为什么不用严格语法：AutoCAD 自己接受一些"缺少分号""多余空行"的写法，
    /// 而 LISP 里拼出来的 DCL 更容易出现缺项。这里对错误一律跳过 token 继续，
    /// 只要还能看出 <c>名字 : 类型 { ... }</c> 的结构就能渲染出预览。
    /// </summary>
    public static class DclParser
    {
        private enum Kind
        {
            Ident,
            String,
            Number,
            Colon,
            LBrace,
            RBrace,
            Equals,
            Semicolon,
            Eof
        }

        private struct Token
        {
            public Kind Kind;
            public string Text;
            public int Line;
        }

        public static DclDocument Parse(string text)
        {
            DclDocument doc;
            string error;
            if (!TryParse(text, out doc, out error))
            {
                throw new FormatException(error);
            }
            return doc;
        }

        public static bool TryParse(string text, out DclDocument document, out string error)
        {
            document = new DclDocument();
            error = null;
            if (text == null)
            {
                text = string.Empty;
            }
            List<Token> tokens = Tokenize(text);
            int pos = 0;
            try
            {
                while (!IsEof(tokens, pos))
                {
                    Token token = tokens[pos];
                    if (token.Kind == Kind.Colon)
                    {
                        document.Dialogs.Add(ParseTile(tokens, ref pos, string.Empty));
                        continue;
                    }
                    if (token.Kind == Kind.Ident)
                    {
                        // name : type { ... }
                        string name = token.Text;
                        int line = token.Line;
                        pos++;
                        if (Peek(tokens, pos).Kind == Kind.Colon)
                        {
                            pos++;
                            if (Peek(tokens, pos).Kind == Kind.Ident)
                            {
                                DclTile tile = ParseTile(tokens, ref pos, name);
                                if (tile.Line <= 0)
                                {
                                    tile.Line = line;
                                }
                                document.Dialogs.Add(tile);
                                continue;
                            }
                        }
                        continue;
                    }
                    pos++;
                }
            }
            catch (Exception ex)
            {
                error = "解析中断（第 " + (pos < tokens.Count ? tokens[pos].Line : 0) + " 行）: " + ex.Message;
            }

            if (document.Dialogs.Count == 0)
            {
                if (error == null)
                {
                    error = "没有找到 dialog 定义（应以 `名称 : dialog {` 或 `: dialog {` 开头）";
                }
                return false;
            }
            return true;
        }

        private static DclTile ParseTile(List<Token> tokens, ref int pos, string name)
        {
            // 期望：':' Ident '{'
            if (Peek(tokens, pos).Kind == Kind.Colon)
            {
                pos++;
            }
            string type = "dialog";
            if (Peek(tokens, pos).Kind == Kind.Ident)
            {
                type = tokens[pos].Text;
                pos++;
            }
            DclTile tile = new DclTile(type) { Name = name ?? string.Empty, Line = Peek(tokens, pos).Line };

            if (Peek(tokens, pos).Kind != Kind.LBrace)
            {
                // 没有花括号（例如 `: ok_cancel;`），当成空瓦片
                if (Peek(tokens, pos).Kind == Kind.Semicolon)
                {
                    pos++;
                }
                return tile;
            }
            pos++;   // {

            while (!IsEof(tokens, pos))
            {
                Token token = tokens[pos];
                if (token.Kind == Kind.RBrace)
                {
                    pos++;
                    break;
                }
                if (token.Kind == Kind.Colon)
                {
                    tile.Children.Add(ParseTile(tokens, ref pos, string.Empty));
                    continue;
                }
                if (token.Kind == Kind.Semicolon)
                {
                    pos++;
                    continue;
                }
                if (token.Kind != Kind.Ident)
                {
                    pos++;
                    continue;
                }

                // 属性
                string attributeName = token.Text;
                pos++;
                DclAttribute attribute = new DclAttribute(attributeName, null, false);
                if (Peek(tokens, pos).Kind == Kind.Equals)
                {
                    pos++;
                    Token value = Peek(tokens, pos);
                    if (value.Kind == Kind.String)
                    {
                        attribute.Value = value.Text;
                        attribute.IsString = true;
                        pos++;
                    }
                    else if (value.Kind == Kind.Number || value.Kind == Kind.Ident)
                    {
                        attribute.Value = value.Text;
                        attribute.IsString = false;
                        pos++;
                    }
                }
                if (Peek(tokens, pos).Kind == Kind.Semicolon)
                {
                    pos++;
                }
                tile.Attributes.Add(attribute);
            }
            return tile;
        }

        private static Token Peek(List<Token> tokens, int pos)
        {
            if (pos >= 0 && pos < tokens.Count)
            {
                return tokens[pos];
            }
            return new Token { Kind = Kind.Eof, Text = string.Empty, Line = 0 };
        }

        private static bool IsEof(List<Token> tokens, int pos)
        {
            return pos >= tokens.Count || tokens[pos].Kind == Kind.Eof;
        }

        private static List<Token> Tokenize(string text)
        {
            List<Token> tokens = new List<Token>();
            int line = 1;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\n')
                {
                    line++;
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                // 注释
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < text.Length && !(text[i] == '*' && text[i + 1] == '/'))
                    {
                        if (text[i] == '\n')
                        {
                            line++;
                        }
                        i++;
                    }
                    i = Math.Min(text.Length, i + 2);
                    continue;
                }
                if (c == '{') { tokens.Add(new Token { Kind = Kind.LBrace, Text = "{", Line = line }); i++; continue; }
                if (c == '}') { tokens.Add(new Token { Kind = Kind.RBrace, Text = "}", Line = line }); i++; continue; }
                if (c == ':') { tokens.Add(new Token { Kind = Kind.Colon, Text = ":", Line = line }); i++; continue; }
                if (c == '=') { tokens.Add(new Token { Kind = Kind.Equals, Text = "=", Line = line }); i++; continue; }
                if (c == ';') { tokens.Add(new Token { Kind = Kind.Semicolon, Text = ";", Line = line }); i++; continue; }
                if (c == '"')
                {
                    int startLine = line;
                    i++;
                    StringBuilder sb = new StringBuilder();
                    while (i < text.Length)
                    {
                        char ch = text[i];
                        if (ch == '\\' && i + 1 < text.Length)
                        {
                            char next = text[i + 1];
                            if (next == '"' || next == '\\')
                            {
                                sb.Append(next);
                                i += 2;
                                continue;
                            }
                            sb.Append(ch);
                            i++;
                            continue;
                        }
                        if (ch == '"')
                        {
                            i++;
                            break;
                        }
                        if (ch == '\n')
                        {
                            line++;
                        }
                        sb.Append(ch);
                        i++;
                    }
                    tokens.Add(new Token { Kind = Kind.String, Text = sb.ToString(), Line = startLine });
                    continue;
                }
                if (char.IsDigit(c) || (c == '-' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    int start = i;
                    i++;
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.'))
                    {
                        i++;
                    }
                    tokens.Add(new Token { Kind = Kind.Number, Text = text.Substring(start, i - start), Line = line });
                    continue;
                }
                if (IsIdentChar(c))
                {
                    int start = i;
                    i++;
                    while (i < text.Length && IsIdentChar(text[i]))
                    {
                        i++;
                    }
                    tokens.Add(new Token { Kind = Kind.Ident, Text = text.Substring(start, i - start), Line = line });
                    continue;
                }
                i++;   // 未知字符直接跳过
            }
            tokens.Add(new Token { Kind = Kind.Eof, Text = string.Empty, Line = line });
            return tokens;
        }

        private static bool IsIdentChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == '+' || c == '/';
        }
    }
}
