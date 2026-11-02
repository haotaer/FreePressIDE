using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/editor/contrib/folding/browser/folding.ts
    //  参考: src/vs/editor/contrib/indentation/browser/indentation.ts
    //  参考: src/vs/editor/contrib/multicursor/browser/multicursor.ts
    //  参考: src/vs/editor/contrib/smartSelect/browser/smartSelect.ts
    //
    //  Editor Enhancement: 代码折叠策略 + 缩进指南 +
    //  多光标增强 + 智能选择 + 括号匹配
    // ════════════════════════════════════════════════════════════════

    /// <summary>折叠区域。对应 VS Code 的 FoldingRegion。</summary>
    public sealed class FoldingRegion
    {
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public string Text { get; set; }
        public FoldingKind Kind { get; set; }
        public bool IsCollapsed { get; set; }
    }

    /// <summary>折叠类型。</summary>
    public enum FoldingKind { Region, Comment, Import, Bracket, Indent, Markup }

    /// <summary>
    /// 代码折叠策略。对应 VS Code 的 FoldingController。
    /// 支持：基于缩进、基于括号、基于 #region 标记、基于注释块。
    /// </summary>
    public sealed class FoldingStrategyService
    {
        private static readonly Lazy<FoldingStrategyService> _instance = new Lazy<FoldingStrategyService>(() => new FoldingStrategyService());
        public static FoldingStrategyService Instance => _instance.Value;
        private FoldingStrategyService() { }

        /// <summary>计算所有折叠区域。</summary>
        public List<FoldingRegion> ComputeFoldings(string[] lines, string language = null)
        {
            var regions = new List<FoldingRegion>();
            if (lines == null || lines.Length == 0) return regions;

            // 基于缩进的折叠
            regions.AddRange(ComputeIndentFoldings(lines));

            // 基于 #region 标记
            regions.AddRange(ComputeRegionFoldings(lines));

            // 基于括号匹配
            regions.AddRange(ComputeBracketFoldings(lines, language));

            // 基于注释块
            regions.AddRange(ComputeCommentFoldings(lines, language));

            // 去重并合并
            return regions.OrderBy(r => r.StartLine).ToList();
        }

        private List<FoldingRegion> ComputeIndentFoldings(string[] lines)
        {
            var regions = new List<FoldingRegion>();
            var stack = new Stack<(int line, int indent)>();

            for (int i = 0; i < lines.Length; i++)
            {
                var indent = GetIndentLevel(lines[i]);
                if (indent == 0) { stack.Clear(); continue; }

                while (stack.Count > 0 && stack.Peek().indent >= indent)
                {
                    var (startLine, startIndent) = stack.Pop();
                    if (i - startLine > 1)
                    {
                        regions.Add(new FoldingRegion
                        {
                            StartLine = startLine,
                            EndLine = i - 1,
                            Kind = FoldingKind.Indent,
                            Text = lines[startLine].Trim()
                        });
                    }
                }
                stack.Push((i, indent));
            }

            // 处理剩余
            while (stack.Count > 0)
            {
                var (startLine, _) = stack.Pop();
                if (lines.Length - startLine > 1)
                    regions.Add(new FoldingRegion { StartLine = startLine, EndLine = lines.Length - 1, Kind = FoldingKind.Indent, Text = lines[startLine].Trim() });
            }

            return regions;
        }

        private List<FoldingRegion> ComputeRegionFoldings(string[] lines)
        {
            var regions = new List<FoldingRegion>();
            var regionStack = new Stack<int>();

            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("#region") || trimmed.StartsWith("#pragma region"))
                    regionStack.Push(i);
                else if ((trimmed.StartsWith("#endregion") || trimmed.StartsWith("#pragma endregion")) && regionStack.Count > 0)
                {
                    var start = regionStack.Pop();
                    regions.Add(new FoldingRegion { StartLine = start, EndLine = i, Kind = FoldingKind.Region, Text = lines[start].Trim() });
                }
            }

            return regions;
        }

        private List<FoldingRegion> ComputeBracketFoldings(string[] lines, string language)
        {
            var regions = new List<FoldingRegion>();
            var bracketStack = new Stack<(int line, char bracket)>();

            for (int i = 0; i < lines.Length; i++)
            {
                foreach (var ch in lines[i])
                {
                    if (ch == '{' || ch == '[' || ch == '(')
                        bracketStack.Push((i, ch));
                    else if ((ch == '}' || ch == ']' || ch == ')') && bracketStack.Count > 0)
                    {
                        var (startLine, openBracket) = bracketStack.Pop();
                        if (i - startLine > 1 && IsMatchingBracket(openBracket, ch))
                            regions.Add(new FoldingRegion { StartLine = startLine, EndLine = i, Kind = FoldingKind.Bracket, Text = lines[startLine].Trim() });
                    }
                }
            }

            return regions;
        }

        private List<FoldingRegion> ComputeCommentFoldings(string[] lines, string language)
        {
            var regions = new List<FoldingRegion>();
            int commentStart = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("/*") || trimmed.StartsWith("<!--"))
                {
                    if (commentStart == -1) commentStart = i;
                    if (trimmed.Contains("*/") || trimmed.Contains("-->"))
                    {
                        if (i - commentStart > 1)
                            regions.Add(new FoldingRegion { StartLine = commentStart, EndLine = i, Kind = FoldingKind.Comment, Text = "Comment block" });
                        commentStart = -1;
                    }
                }
                else if (commentStart >= 0 && (trimmed.Contains("*/") || trimmed.Contains("-->")))
                {
                    if (i - commentStart > 1)
                        regions.Add(new FoldingRegion { StartLine = commentStart, EndLine = i, Kind = FoldingKind.Comment, Text = "Comment block" });
                    commentStart = -1;
                }
            }

            return regions;
        }

        private static int GetIndentLevel(string line)
        {
            if (string.IsNullOrEmpty(line)) return 0;
            int indent = 0;
            foreach (var ch in line) { if (ch == ' ') indent++; else if (ch == '\t') indent += 4; else break; }
            return indent;
        }

        private static bool IsMatchingBracket(char open, char close) =>
            (open == '{' && close == '}') || (open == '[' && close == ']') || (open == '(' && close == ')');
    }

    // ── 缩进指南 ──

    /// <summary>缩进指南线。对应 VS Code 的 IndentGuide。</summary>
    public sealed class IndentGuide
    {
        public int VisibleLineNumber { get; set; }
        public int Column { get; set; }
        public int Level { get; set; }
        public bool IsActive { get; set; }
        public bool IsVisible { get; set; } = true;
    }

    /// <summary>缩进指南服务。对应 VS Code 的 IndentGuidesController。</summary>
    public sealed class IndentGuideService
    {
        private static readonly Lazy<IndentGuideService> _instance = new Lazy<IndentGuideService>(() => new IndentGuideService());
        public static IndentGuideService Instance => _instance.Value;
        private IndentGuideService() { }

        /// <summary>计算缩进指南线。</summary>
        public List<IndentGuide> ComputeGuides(string[] lines, int tabSize = 4)
        {
            var guides = new List<IndentGuide>();
            if (lines == null) return guides;

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                int indent = 0;
                int level = 0;
                foreach (var ch in line)
                {
                    if (ch == ' ') indent++;
                    else if (ch == '\t') indent += tabSize;
                    else break;
                }

                for (int l = 1; l <= indent / tabSize; l++)
                {
                    guides.Add(new IndentGuide
                    {
                        VisibleLineNumber = i,
                        Column = l * tabSize,
                        Level = l
                    });
                }
            }

            return guides;
        }
    }

    // ── 多光标增强 ──

    /// <summary>多光标位置。</summary>
    public sealed class CursorPosition
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public bool HasSelection { get; set; }
        public int SelectionStart { get; set; }
        public int SelectionEnd { get; set; }
    }

    /// <summary>多光标操作类型。</summary>
    public enum MultiCursorOp
    {
        AddAbove, AddBelow, AddAtCursors, SelectAllOccurrences,
        SelectNextOccurrence, SelectPreviousOccurrence,
        AddToLineStart, AddToLineEnd, UndoCursor
    }

    /// <summary>多光标服务。对应 VS Code 的 MultiCursorController。</summary>
    public sealed class MultiCursorEnhancedService
    {
        private readonly List<CursorPosition> _cursors = new List<CursorPosition>();
        private readonly Stack<List<CursorPosition>> _undoStack = new Stack<List<CursorPosition>>();

        public IReadOnlyList<CursorPosition> Cursors => _cursors.ToList();
        public bool HasMultipleCursors => _cursors.Count > 1;
        public event Action OnCursorsChanged;

        public void SetSingleCursor(int line, int column)
        {
            SaveUndo();
            _cursors.Clear();
            _cursors.Add(new CursorPosition { Line = line, Column = column });
            OnCursorsChanged?.Invoke();
        }

        public void AddCursor(int line, int column)
        {
            SaveUndo();
            _cursors.Add(new CursorPosition { Line = line, Column = column });
            SortCursors();
            OnCursorsChanged?.Invoke();
        }

        public void SelectAllOccurrences(string text, string selectedText)
        {
            if (string.IsNullOrEmpty(selectedText)) return;
            SaveUndo();
            _cursors.Clear();

            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int idx = 0;
                while ((idx = lines[i].IndexOf(selectedText, idx, StringComparison.Ordinal)) >= 0)
                {
                    _cursors.Add(new CursorPosition
                    {
                        Line = i,
                        Column = idx,
                        HasSelection = true,
                        SelectionStart = idx,
                        SelectionEnd = idx + selectedText.Length
                    });
                    idx += selectedText.Length;
                }
            }
            OnCursorsChanged?.Invoke();
        }

        public void AddCursorAbove() { if (_cursors.Count > 0) { SaveUndo(); var top = _cursors[0]; AddCursor(Math.Max(0, top.Line - 1), top.Column); } }
        public void AddCursorBelow(int maxLine) { if (_cursors.Count > 0) { SaveUndo(); var bot = _cursors[_cursors.Count - 1]; AddCursor(Math.Min(maxLine, bot.Line + 1), bot.Column); } }

        public void UndoCursor()
        {
            if (_undoStack.Count > 0)
            {
                _cursors.Clear();
                _cursors.AddRange(_undoStack.Pop());
                OnCursorsChanged?.Invoke();
            }
        }

        public void Clear()
        {
            _cursors.Clear();
            _undoStack.Clear();
            OnCursorsChanged?.Invoke();
        }

        private void SaveUndo() => _undoStack.Push(_cursors.Select(c => new CursorPosition { Line = c.Line, Column = c.Column, HasSelection = c.HasSelection, SelectionStart = c.SelectionStart, SelectionEnd = c.SelectionEnd }).ToList());
        private void SortCursors() { _cursors.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column)); }
    }

    // ── 智能选择 ──

    /// <summary>智能选择服务。对应 VS Code 的 SmartSelectController。</summary>
    public sealed class SmartSelectService
    {
        private static readonly Lazy<SmartSelectService> _instance = new Lazy<SmartSelectService>(() => new SmartSelectService());
        public static SmartSelectService Instance => _instance.Value;
        private SmartSelectService() { }

        /// <summary>扩大选择范围（从当前选区向外扩展到括号、语句、块）。</summary>
        public (int startLine, int startCol, int endLine, int endCol) ExpandSelection(
            string[] lines, int startLine, int startCol, int endLine, int endCol)
        {
            // 如果没有选区，先选中当前词
            if (startLine == endLine && startCol == endCol)
            {
                var line = lines[startLine];
                var (ws, we) = GetWordRange(line, startCol);
                return (startLine, ws, endLine, we);
            }

            // 尝试扩展到括号对
            var bracketRange = FindEnclosingBracket(lines, startLine, startCol, endLine, endCol);
            if (bracketRange.HasValue) return bracketRange.Value;

            // 尝试扩展到整行
            if (startLine == endLine)
                return (startLine, 0, endLine, lines[endLine].Length);

            // 扩展到更多行
            var newStart = Math.Max(0, startLine - 1);
            var newEnd = Math.Min(lines.Length - 1, endLine + 1);
            return (newStart, 0, newEnd, lines[newEnd].Length);
        }

        /// <summary>收缩选择范围。</summary>
        public (int startLine, int startCol, int endLine, int endCol) ShrinkSelection(
            string[] lines, int startLine, int startCol, int endLine, int endCol)
        {
            // 收缩到当前行
            if (startLine < endLine)
                return (startLine, 0, startLine, lines[startLine].Length);

            // 收缩到当前词
            var line = lines[startLine];
            var (ws, we) = GetWordRange(line, startCol);
            if (ws < startCol || we > endCol)
                return (startLine, ws, endLine, we);

            // 收缩到光标
            return (startLine, startCol, endLine, startCol);
        }

        private (int start, int end) GetWordRange(string line, int col)
        {
            if (string.IsNullOrEmpty(line) || col >= line.Length) return (col, col);
            var wordChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_";
            int start = col;
            while (start > 0 && wordChars.Contains(line[start - 1])) start--;
            int end = col;
            while (end < line.Length && wordChars.Contains(line[end])) end++;
            return (start, end);
        }

        private (int sl, int sc, int el, int ec)? FindEnclosingBracket(
            string[] lines, int sl, int sc, int el, int ec)
        {
            // 向上找开括号
            int openLine = -1, openCol = -1;
            int depth = 0;
            for (int i = el; i >= sl && openLine == -1; i--)
            {
                var line = lines[i];
                int startCol = i == el ? ec - 1 : line.Length - 1;
                int endCol = i == sl ? sc : 0;
                for (int j = startCol; j >= endCol; j--)
                {
                    if (j < 0 || j >= line.Length) continue;
                    if (line[j] == '}' || line[j] == ']' || line[j] == ')') depth++;
                    else if (line[j] == '{' || line[j] == '[' || line[j] == '(')
                    {
                        if (depth == 0) { openLine = i; openCol = j; break; }
                        depth--;
                    }
                }
            }
            if (openLine == -1) return null;

            // 向下找闭括号
            int closeLine = -1, closeCol = -1;
            depth = 0;
            for (int i = openLine; i < lines.Length && closeLine == -1; i++)
            {
                var line = lines[i];
                int sCol = i == openLine ? openCol + 1 : 0;
                for (int j = sCol; j < line.Length; j++)
                {
                    if (line[j] == '{' || line[j] == '[' || line[j] == '(') depth++;
                    else if (line[j] == '}' || line[j] == ']' || line[j] == ')')
                    {
                        if (depth == 0) { closeLine = i; closeCol = j; break; }
                        depth--;
                    }
                }
            }
            if (closeLine == -1) return null;
            return (openLine, openCol, closeLine, closeCol + 1);
        }
    }

    // ── 括号匹配增强 ──

    /// <summary>括号对。</summary>
    public sealed class BracketMatchPair
    {
        public int OpenLine { get; set; }
        public int OpenCol { get; set; }
        public int CloseLine { get; set; }
        public int CloseCol { get; set; }
        public char OpenChar { get; set; }
        public char CloseChar { get; set; }
    }

    /// <summary>括号匹配服务。对应 VS Code 的 BracketMatchingController。</summary>
    public sealed class BracketMatchingEnhancedService
    {
        private static readonly Lazy<BracketMatchingEnhancedService> _instance = new Lazy<BracketMatchingEnhancedService>(() => new BracketMatchingEnhancedService());
        public static BracketMatchingEnhancedService Instance => _instance.Value;
        private BracketMatchingEnhancedService() { }

        private static readonly Dictionary<char, char> Pairs = new()
        {
            {'(', ')'}, {'[', ']'}, {'{', '}'}, {'<', '>'}
        };

        /// <summary>查找匹配括号。</summary>
        public BracketMatchPair FindMatchingBracket(string[] lines, int line, int col)
        {
            if (line < 0 || line >= lines.Length) return null;
            var lineText = lines[line];
            if (col < 0 || col >= lineText.Length) return null;

            var ch = lineText[col];
            char targetChar;
            bool forward;

            if (Pairs.ContainsKey(ch)) { targetChar = Pairs[ch]; forward = true; }
            else if (Pairs.ContainsValue(ch)) { targetChar = Pairs.FirstOrDefault(p => p.Value == ch).Key; forward = false; }
            else return null;

            int depth = 0;
            if (forward)
            {
                for (int i = line; i < lines.Length; i++)
                {
                    var text = lines[i];
                    int start = i == line ? col + 1 : 0;
                    for (int j = start; j < text.Length; j++)
                    {
                        if (text[j] == ch) depth++;
                        else if (text[j] == targetChar)
                        {
                            if (depth == 0) return new BracketMatchPair { OpenLine = line, OpenCol = col, CloseLine = i, CloseCol = j, OpenChar = ch, CloseChar = targetChar };
                            depth--;
                        }
                    }
                }
            }
            else
            {
                for (int i = line; i >= 0; i--)
                {
                    var text = lines[i];
                    int start = i == line ? col - 1 : text.Length - 1;
                    for (int j = start; j >= 0; j--)
                    {
                        if (text[j] == ch) depth++;
                        else if (text[j] == targetChar)
                        {
                            if (depth == 0) return new BracketMatchPair { OpenLine = i, OpenCol = j, CloseLine = line, CloseCol = col, OpenChar = targetChar, CloseChar = ch };
                            depth--;
                        }
                    }
                }
            }
            return null;
        }
    }
}
