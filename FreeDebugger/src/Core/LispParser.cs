using System;
using System.Collections.Generic;
using System.Globalization;

namespace FreePress.LispDebugger.Core
{
    public enum LispNodeKind
    {
        Atom = 0,
        String = 1,
        List = 2
    }

    /// <summary>
    /// AutoLISP 语法树节点。Start/End 为源文本中的半开区间 [Start, End)。
    /// 行号、列号均从 1 开始。
    /// </summary>
    public sealed class LispNode
    {
        public LispNodeKind Kind { get; set; }
        public int Start { get; set; }
        public int End { get; set; }
        public string RawText { get; set; }
        public string Atom { get; set; }
        public bool Quoted { get; set; }
        public bool Unterminated { get; set; }
        public LispNode Parent { get; set; }
        public List<LispNode> Children { get; private set; }

        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }

        public LispNode()
        {
            RawText = string.Empty;
            Atom = string.Empty;
            Children = new List<LispNode>();
            Line = 1;
            Column = 1;
            EndLine = 1;
            EndColumn = 1;
        }

        public bool IsList { get { return Kind == LispNodeKind.List; } }

        public bool IsAtom { get { return Kind == LispNodeKind.Atom; } }

        public bool IsString { get { return Kind == LispNodeKind.String; } }

        /// <summary>列表首元素的小写符号名；首元素不是符号时返回空串。</summary>
        public string Head
        {
            get
            {
                if (Kind != LispNodeKind.List || Children.Count == 0)
                {
                    return string.Empty;
                }

                LispNode first = Children[0];
                if (first.Kind != LispNodeKind.Atom || first.Quoted)
                {
                    return string.Empty;
                }

                return (first.Atom ?? string.Empty).ToLowerInvariant();
            }
        }

        /// <summary>列表首元素节点；不是符号时返回 null。</summary>
        public LispNode HeadNode
        {
            get
            {
                if (Kind != LispNodeKind.List || Children.Count == 0)
                {
                    return null;
                }

                LispNode first = Children[0];
                return first.Kind == LispNodeKind.Atom ? first : null;
            }
        }

        public bool IsNumber
        {
            get
            {
                if (Kind != LispNodeKind.Atom || Quoted)
                {
                    return false;
                }

                double value;
                return double.TryParse(Atom, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
        }

        public bool IsNil
        {
            get
            {
                return Kind == LispNodeKind.Atom
                    && string.Equals(Atom, "nil", StringComparison.OrdinalIgnoreCase);
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} {1}:{2} {3}",
                Kind, Line, Column, TextUtil.Truncate(RawText, 60));
        }
    }

    public sealed class LispParseResult
    {
        public string Text { get; private set; }
        public List<LispNode> TopLevel { get; private set; }
        public List<LispDiagnostic> Diagnostics { get; private set; }
        public int[] LineStarts { get; internal set; }

        public LispParseResult(string text)
        {
            Text = text ?? string.Empty;
            TopLevel = new List<LispNode>();
            Diagnostics = new List<LispDiagnostic>();
            LineStarts = new int[] { 0 };
        }

        public int LineCount
        {
            get { return LineStarts.Length; }
        }

        public int GetLine(int position)
        {
            int clamped = Math.Max(0, Math.Min(position, Text.Length));
            int index = Array.BinarySearch(LineStarts, clamped);
            if (index < 0)
            {
                index = ~index - 1;
            }
            if (index < 0)
            {
                index = 0;
            }
            return index + 1;
        }

        public int GetColumn(int position)
        {
            int line = GetLine(position) - 1;
            return Math.Max(0, position - LineStarts[line]) + 1;
        }

        /// <summary>把 1-based 行号转换为 0-based 字符偏移；行号越界时返回 -1。</summary>
        public int GetLineStart(int line)
        {
            if (line < 1 || line > LineStarts.Length)
            {
                return -1;
            }

            return LineStarts[line - 1];
        }

        public int GetLineEnd(int line)
        {
            if (line < 1 || line > LineStarts.Length)
            {
                return -1;
            }

            if (line == LineStarts.Length)
            {
                return Text.Length;
            }

            int end = LineStarts[line] - 1;
            if (end > 0 && Text[end - 1] == '\r')
            {
                end--;
            }
            return end;
        }

        public string GetLineText(int line)
        {
            int start = GetLineStart(line);
            int end = GetLineEnd(line);
            if (start < 0 || end < start)
            {
                return string.Empty;
            }
            return Text.Substring(start, end - start);
        }

        /// <summary>返回包含指定偏移的最内层节点（优先返回列表节点）。</summary>
        public LispNode FindNodeAt(int position)
        {
            return FindNodeAt(TopLevel, position, null);
        }

        private static LispNode FindNodeAt(List<LispNode> nodes, int position, LispNode best)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                LispNode node = nodes[i];
                if (position < node.Start || position > node.End)
                {
                    continue;
                }

                best = node;
                if (node.Children.Count > 0)
                {
                    best = FindNodeAt(node.Children, position, best) ?? best;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// 容错的 AutoLISP 解析器。与语法检查器独立：这里不做语义校验，
    /// 只产出带源码范围的语法树，供智能提示、大纲、格式化和断点插桩使用。
    /// </summary>
    public static class LispParser
    {
        private const int MaxDepth = 512;

        public static LispParseResult Parse(string text)
        {
            if (text == null)
            {
                text = string.Empty;
            }

            LispParseResult result = new LispParseResult(text);
            result.LineStarts = BuildLineStarts(text);
            ParserState state = new ParserState(text, result);
            state.ParseAll();
            return result;
        }

        public static int[] BuildLineStarts(string text)
        {
            List<int> starts = new List<int>();
            starts.Add(0);
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '\n')
                    {
                        starts.Add(i + 1);
                    }
                }
            }
            return starts.ToArray();
        }

        private sealed class ParserState
        {
            private readonly string _text;
            private readonly LispParseResult _result;
            private int _pos;
            private int _depth;

            public ParserState(string text, LispParseResult result)
            {
                _text = text;
                _result = result;
            }

            public void ParseAll()
            {
                while (_pos < _text.Length)
                {
                    SkipTrivia();
                    if (_pos >= _text.Length)
                    {
                        break;
                    }

                    int before = _pos;
                    LispNode node = ParseNode();
                    if (node == null)
                    {
                        if (_pos <= before)
                        {
                            _pos++;
                        }
                        continue;
                    }

                    _result.TopLevel.Add(node);
                }

                for (int i = 0; i < _result.TopLevel.Count; i++)
                {
                    SetPositions(_result.TopLevel[i], _result.LineStarts);
                }
            }

            private LispNode ParseNode()
            {
                SkipTrivia();
                if (_pos >= _text.Length)
                {
                    return null;
                }

                char c = _text[_pos];
                if (c == ')')
                {
                    int p = _pos;
                    _pos++;
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP004", "多余的右括号", p, p);
                    return null;
                }

                if (c == '(')
                {
                    return ParseList();
                }

                if (c == '"')
                {
                    return ParseString();
                }

                if (c == '\'')
                {
                    int start = _pos;
                    _pos++;
                    LispNode child = ParseNode();
                    if (child == null)
                    {
                        AddDiagnostic(DiagnosticSeverity.Error, "LSP006", "quote 后缺少表达式", start, Math.Max(start, _pos - 1));
                        return MakeAtom(start, _pos, "'");
                    }

                    child.Start = start;
                    child.RawText = _text.Substring(start, Math.Max(0, child.End - start));
                    child.Quoted = true;
                    return child;
                }

                if (c == '|')
                {
                    return ParseEscapedSymbol();
                }

                return ParseAtom();
            }

            private LispNode ParseList()
            {
                int start = _pos;
                _pos++;

                LispNode node = NewNode(LispNodeKind.List, start);
                if (_depth >= MaxDepth)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP007", "表达式嵌套过深，无法继续解析", start, start);
                    SkipListBody(start, node);
                    return node;
                }

                _depth++;
                try
                {
                    while (true)
                    {
                        SkipTrivia();
                        if (_pos >= _text.Length)
                        {
                            node.Unterminated = true;
                            node.End = _text.Length;
                            AddDiagnostic(DiagnosticSeverity.Error, "LSP003", "左括号没有闭合", start, Math.Max(start, _text.Length - 1));
                            break;
                        }

                        if (_text[_pos] == ')')
                        {
                            _pos++;
                            node.End = _pos;
                            break;
                        }

                        int before = _pos;
                        LispNode child = ParseNode();
                        if (child != null)
                        {
                            child.Parent = node;
                            node.Children.Add(child);
                        }
                        else if (_pos <= before)
                        {
                            _pos++;
                        }
                    }
                }
                finally
                {
                    _depth--;
                }

                if (node.End == 0)
                {
                    node.End = _pos;
                }

                node.RawText = _text.Substring(node.Start, Math.Max(0, node.End - node.Start));
                return node;
            }

            private void SkipListBody(int start, LispNode node)
            {
                int level = 1;
                _pos = start + 1;
                while (_pos < _text.Length && level > 0)
                {
                    char c = _text[_pos];
                    if (c == '(')
                    {
                        level++;
                    }
                    else if (c == ')')
                    {
                        level--;
                    }
                    _pos++;
                }

                node.End = _pos;
                node.Unterminated = level > 0;
                node.RawText = _text.Substring(node.Start, Math.Max(0, node.End - node.Start));
            }

            private LispNode ParseString()
            {
                int start = _pos;
                _pos++;
                bool closed = false;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == '\\')
                    {
                        _pos += _pos + 1 < _text.Length ? 2 : 1;
                        continue;
                    }
                    if (c == '"')
                    {
                        _pos++;
                        closed = true;
                        break;
                    }
                    _pos++;
                }

                if (!closed)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP001", "字符串缺少结束双引号", start, Math.Max(start, _text.Length - 1));
                }

                LispNode node = NewNode(LispNodeKind.String, start);
                node.End = _pos;
                node.RawText = _text.Substring(start, Math.Max(0, node.End - start));
                node.Atom = node.RawText;
                return node;
            }

            private LispNode ParseEscapedSymbol()
            {
                int start = _pos;
                _pos++;
                bool closed = false;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (c == '\\')
                    {
                        _pos += _pos + 1 < _text.Length ? 2 : 1;
                        continue;
                    }
                    if (c == '|')
                    {
                        _pos++;
                        closed = true;
                        break;
                    }
                    _pos++;
                }

                if (!closed)
                {
                    AddDiagnostic(DiagnosticSeverity.Error, "LSP005", "竖线符号没有结束", start, Math.Max(start, _text.Length - 1));
                }

                LispNode node = NewNode(LispNodeKind.Atom, start);
                node.End = _pos;
                node.RawText = _text.Substring(start, Math.Max(0, node.End - start));
                node.Atom = node.RawText;
                return node;
            }

            private LispNode ParseAtom()
            {
                int start = _pos;
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (char.IsWhiteSpace(c) || c == '(' || c == ')' || c == '"' || c == ';' || c == '\'' || c == '|')
                    {
                        break;
                    }
                    _pos++;
                }

                if (_pos == start)
                {
                    _pos++;
                }

                LispNode node = NewNode(LispNodeKind.Atom, start);
                node.End = _pos;
                node.RawText = _text.Substring(start, Math.Max(0, node.End - start));
                node.Atom = node.RawText;
                return node;
            }

            private LispNode MakeAtom(int start, int end, string atom)
            {
                LispNode node = NewNode(LispNodeKind.Atom, start);
                node.End = end;
                node.Atom = atom;
                node.RawText = atom;
                return node;
            }

            private LispNode NewNode(LispNodeKind kind, int start)
            {
                LispNode node = new LispNode();
                node.Kind = kind;
                node.Start = start;
                node.End = start;
                return node;
            }

            private void SkipTrivia()
            {
                while (_pos < _text.Length)
                {
                    char c = _text[_pos];
                    if (char.IsWhiteSpace(c))
                    {
                        _pos++;
                        continue;
                    }

                    if (c == ';')
                    {
                        if (_pos + 1 < _text.Length && _text[_pos + 1] == '|')
                        {
                            int start = _pos;
                            _pos += 2;
                            int level = 1;
                            while (_pos < _text.Length)
                            {
                                if (_pos + 1 < _text.Length && _text[_pos] == ';' && _text[_pos + 1] == '|')
                                {
                                    level++;
                                    _pos += 2;
                                }
                                else if (_pos + 1 < _text.Length && _text[_pos] == '|' && _text[_pos + 1] == ';')
                                {
                                    level--;
                                    _pos += 2;
                                    if (level == 0)
                                    {
                                        break;
                                    }
                                }
                                else
                                {
                                    _pos++;
                                }
                            }

                            if (level > 0)
                            {
                                AddDiagnostic(DiagnosticSeverity.Error, "LSP002", "块注释没有结束（缺少 |;）",
                                    start, Math.Max(start, _text.Length - 1));
                            }
                            continue;
                        }

                        while (_pos < _text.Length && _text[_pos] != '\n')
                        {
                            _pos++;
                        }
                        continue;
                    }

                    break;
                }
            }

            private void AddDiagnostic(DiagnosticSeverity severity, string code, string message, int start, int end)
            {
                int[] starts = _result.LineStarts;
                int line = GetLine(starts, start);
                int column = start - starts[Math.Max(0, line - 1)] + 1;
                int endLine = GetLine(starts, end);
                int endColumn = end - starts[Math.Max(0, endLine - 1)] + 2;
                _result.Diagnostics.Add(new LispDiagnostic
                {
                    Severity = severity,
                    Code = code,
                    Message = message,
                    Line = line,
                    Column = column,
                    EndLine = endLine,
                    EndColumn = endColumn,
                    Suggestion = string.Empty
                });
            }

            private static int GetLine(int[] starts, int pos)
            {
                if (starts.Length == 0)
                {
                    return 1;
                }
                if (pos < 0)
                {
                    pos = 0;
                }
                int index = Array.BinarySearch(starts, pos);
                if (index < 0)
                {
                    index = ~index - 1;
                }
                if (index < 0)
                {
                    index = 0;
                }
                return index + 1;
            }
        }

        private static void SetPositions(LispNode node, int[] starts)
        {
            int line = GetLineIndex(starts, node.Start);
            node.Line = line + 1;
            node.Column = node.Start - starts[line] + 1;
            int last = node.End > node.Start ? node.End - 1 : node.Start;
            int endLine = GetLineIndex(starts, last);
            node.EndLine = endLine + 1;
            node.EndColumn = last - starts[endLine] + 2;

            for (int i = 0; i < node.Children.Count; i++)
            {
                SetPositions(node.Children[i], starts);
            }
        }

        private static int GetLineIndex(int[] starts, int pos)
        {
            if (starts.Length == 0)
            {
                return 0;
            }
            if (pos < 0)
            {
                pos = 0;
            }
            int index = Array.BinarySearch(starts, pos);
            if (index < 0)
            {
                index = ~index - 1;
            }
            if (index < 0)
            {
                index = 0;
            }
            return index;
        }
    }
}
