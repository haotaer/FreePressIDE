﻿﻿﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  17. Snippet 代码片段系统 — 参考: src/vs/editor/contrib/snippet/
    //  VS Code 的 Snippet：$1/$2 Tab Stop、${1:default} 默认值、$0 终点、
    //  变量替换（$filename/$word）。支持 .code-snippets JSON 格式定义。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>代码片段定义。</summary>
#if false // DUPLICATE SnippetDefinition
    public sealed class SnippetDefinition
    {
        public string Prefix { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }
        public string Scope { get; set; } // 语言过滤器，如 "lisp,csharp"
    }
#endif // SnippetDefinition

    /// <summary>Tab Stop 占位符。</summary>
    public sealed class TabStop
    {
        public int Index { get; set; }
        public int StartOffset { get; set; }
        public int EndOffset { get; set; }
        public string DefaultText { get; set; }
    }

    /// <summary>
    /// Snippet 控制器。对应 VS Code 的 SnippetController2。
    /// 插入片段后进入 Tab Stop 导航模式，Tab/Shift+Tab 在占位符间跳转。
    /// </summary>
#if false // DUPLICATE SnippetController
    public sealed class SnippetController
    {
        private readonly TextEditor _editor;
        private readonly List<TabStop> _tabStops = new List<TabStop>();
        private int _currentStop = -1;
        private bool _active = false;

        /// <summary>内置片段库。</summary>
        public static readonly List<SnippetDefinition> BuiltInSnippets = new List<SnippetDefinition>
        {
            new SnippetDefinition { Prefix = "defun", Scope = "lisp", Description = "LISP 函数定义",
                Body = "(defun ${1:function-name} (${2:args})\n  \"${3:文档说明}\"\n  ${0:body}\n)" },
            new SnippetDefinition { Prefix = "if", Scope = "lisp", Description = "LISP 条件",
                Body = "(if ${1:condition}\n  ${2:then}\n  ${3:else})" },
            new SnippetDefinition { Prefix = "cond", Scope = "lisp", Description = "LISP 多分支",
                Body = "(cond\n  (${1:condition1} ${2:result1})\n  (${3:condition2} ${4:result2})\n  (t ${5:default}))" },
            new SnippetDefinition { Prefix = "while", Scope = "lisp", Description = "LISP 循环",
                Body = "(while ${1:condition}\n  ${0:body})" },
            new SnippetDefinition { Prefix = "foreach", Scope = "lisp", Description = "LISP 遍历",
                Body = "(foreach ${1:item} ${2:list}\n  ${0:body})" },
            new SnippetDefinition { Prefix = "let", Scope = "lisp", Description = "LISP 局部变量",
                Body = "(let ((${1:var} ${2:value}))\n  ${0:body})" },
            new SnippetDefinition { Prefix = "lambda", Scope = "lisp", Description = "LISP 匿名函数",
                Body = "(lambda (${1:args})\n  ${0:body})" },
            new SnippetDefinition { Prefix = "progn", Scope = "lisp", Description = "LISP 顺序执行",
                Body = "(progn\n  ${1:expr1}\n  ${0:expr2})" },
            new SnippetDefinition { Prefix = "ssget", Scope = "lisp", Description = "选择集",
                Body = "(ssget \"${1:mode}\"${2: filter})" },
            new SnippetDefinition { Prefix = "entmake", Scope = "lisp", Description = "创建实体",
                Body = "(entmake\n  '((0 . \"${1:ENTITY_TYPE}\")\n    (${2:group-code} . ${3:value})\n  ))" },
            // C# 片段
            new SnippetDefinition { Prefix = "prop", Scope = "csharp", Description = "C# 属性",
                Body = "public ${1:type} ${2:Name} { get; set; }" },
            new SnippetDefinition { Prefix = "method", Scope = "csharp", Description = "C# 方法",
                Body = "public ${1:ReturnType} ${2:MethodName}(${3:args})\n{\n    ${0:body}\n}" },
            new SnippetDefinition { Prefix = "class", Scope = "csharp", Description = "C# 类",
                Body = "public class ${1:ClassName}\n{\n    ${0:body}\n}" },
            new SnippetDefinition { Prefix = "try", Scope = "csharp", Description = "try-catch",
                Body = "try\n{\n    ${1:body}\n}\ncatch (Exception ex)\n{\n    ${0:handle}\n}" },
            new SnippetDefinition { Prefix = "using", Scope = "csharp", Description = "using 块",
                Body = "using (var ${1:var} = ${2:expr})\n{\n    ${0:body}\n}" },
        };

        public SnippetController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.PreviewKeyDown += (s, e) =>
            {
                if (!_active) return;
                if (e.Key == Key.Tab)
                {
                    e.Handled = true;
                    if (Keyboard.Modifiers == ModifierKeys.Shift) MoveToPreviousStop();
                    else MoveToNextStop();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    ExitSnippetMode();
                }
            };
        }

        /// <summary>插入片段。对应 VS Code 的 insertSnippet。</summary>
        public void Insert(SnippetDefinition snippet)
        {
            if (snippet == null || _editor?.Document == null) return;

            _tabStops.Clear();
            _currentStop = -1;

            int insertOffset = _editor.TextArea.Caret.Offset;
            string body = snippet.Body ?? "";

            // 变量替换
            body = body.Replace("$filename", Path.GetFileName((_editor as CodeEditor)?.FilePath ?? "untitled"));
            body = body.Replace("$WORD", GetWordAtCaret());

            // 解析 Tab Stop 并替换为默认文本
            string processed = ProcessTabStops(body, insertOffset);

            _editor.Document.Insert(insertOffset, processed);

            if (_tabStops.Count > 0)
            {
                _active = true;
                MoveToNextStop();
            }
        }

        /// <summary>处理 Tab Stop 语法：$1, ${1:default}, $0。</summary>
        private string ProcessTabStops(string body, int baseOffset)
        {
            var result = new StringBuilder();
            int i = 0;
            int currentPos = 0;

            while (i < body.Length)
            {
                if (body[i] == '$' && i + 1 < body.Length)
                {
                    if (body[i + 1] == '{')
                    {
                        // ${1:default} 形式
                        int closeIdx = body.IndexOf('}', i + 2);
                        if (closeIdx > 0)
                        {
                            string content = body.Substring(i + 2, closeIdx - i - 2);
                            int colonIdx = content.IndexOf(':');
                            int index = int.Parse(colonIdx > 0 ? content.Substring(0, colonIdx) : content);
                            string defaultText = colonIdx > 0 ? content.Substring(colonIdx + 1) : "";

                            var stop = new TabStop
                            {
                                Index = index,
                                StartOffset = baseOffset + currentPos,
                                EndOffset = baseOffset + currentPos + defaultText.Length,
                                DefaultText = defaultText
                            };
                            _tabStops.Add(stop);
                            result.Append(defaultText);
                            currentPos += defaultText.Length;
                            i = closeIdx + 1;
                            continue;
                        }
                    }
                    else if (char.IsDigit(body[i + 1]))
                    {
                        // $1 形式
                        int j = i + 1;
                        while (j < body.Length && char.IsDigit(body[j])) j++;
                        int index = int.Parse(body.Substring(i + 1, j - i - 1));

                        if (index == 0)
                        {
                            // $0 是终点
                            var stop = new TabStop
                            {
                                Index = 0,
                                StartOffset = baseOffset + currentPos,
                                EndOffset = baseOffset + currentPos,
                                DefaultText = ""
                            };
                            _tabStops.Add(stop);
                        }
                        else
                        {
                            var stop = new TabStop
                            {
                                Index = index,
                                StartOffset = baseOffset + currentPos,
                                EndOffset = baseOffset + currentPos,
                                DefaultText = ""
                            };
                            _tabStops.Add(stop);
                        }
                        i = j;
                        continue;
                    }
                }
                result.Append(body[i]);
                currentPos++;
                i++;
            }

            // 按 Index 排序（0 放最后）
            _tabStops.RemoveAll(s => s.Index == 0 && s.StartOffset == s.EndOffset && _tabStops.Count > 1 && _tabStops.Exists(x => x.Index > 0));
            _tabStops.Sort((a, b) => a.Index.CompareTo(b.Index));

            return result.ToString();
        }

        private string GetWordAtCaret()
        {
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            int start = offset, end = offset;
            while (start > 0 && (char.IsLetterOrDigit(doc.GetCharAt(start - 1)) || doc.GetCharAt(start - 1) == '_')) start--;
            while (end < doc.TextLength && (char.IsLetterOrDigit(doc.GetCharAt(end)) || doc.GetCharAt(end) == '_')) end++;
            return doc.GetText(start, end - start);
        }

        private void MoveToNextStop()
        {
            _currentStop++;
            if (_currentStop >= _tabStops.Count)
            {
                ExitSnippetMode();
                return;
            }
            SelectStop(_tabStops[_currentStop]);
        }

        private void MoveToPreviousStop()
        {
            _currentStop--;
            if (_currentStop < 0) _currentStop = 0;
            SelectStop(_tabStops[_currentStop]);
        }

        private void SelectStop(TabStop stop)
        {
            if (stop.StartOffset == stop.EndOffset)
            {
                _editor.TextArea.Caret.Offset = stop.StartOffset;
                _editor.TextArea.Selection = Selection.Empty;
            }
            else
            {
                _editor.TextArea.Selection = Selection.Create(_editor.TextArea, stop.StartOffset, stop.EndOffset);
            }
        }

        private void ExitSnippetMode()
        {
            _active = false;
            _tabStops.Clear();
            _currentStop = -1;
        }

        /// <summary>查找匹配前缀的片段。</summary>
        public static List<SnippetDefinition> FindSnippets(string prefix, string languageId)
        {
            if (string.IsNullOrEmpty(prefix)) return new List<SnippetDefinition>();
            return BuiltInSnippets.Where(s =>
                string.Equals(s.Prefix, prefix, StringComparison.OrdinalIgnoreCase) ||
                s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Where(s => string.IsNullOrEmpty(s.Scope) ||
                    string.IsNullOrEmpty(languageId) ||
                    s.Scope.Split(',').Any(sc => string.Equals(sc.Trim(), languageId, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        public bool IsActive => _active;
    }
#endif // SnippetController

    // ════════════════════════════════════════════════════════════════════
    //  18. Multi-Cursor 多光标 — 参考: src/vs/editor/contrib/multicursor/
    //  VS Code: Ctrl+D 选中下一个匹配项、Ctrl+Shift+L 选中所有匹配、
    //  Alt+Click 添加光标、Ctrl+Alt+↑/↓ 上下添加光标
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 多光标控制器。对应 VS Code 的 MultiCursorController。
    /// 利用 AvalonEdit 的 Caret 多光标能力。
    /// </summary>
    public sealed class MultiCursorController
    {
        private readonly TextEditor _editor;

        public MultiCursorController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        /// <summary>Ctrl+D：选中下一个匹配当前选中文本的实例。</summary>
        public void SelectNextOccurrence()
        {
            var area = _editor.TextArea;
            var selection = area.Selection;
            string searchText;

            if (!selection.IsEmpty)
            {
                searchText = selection.GetText();
            }
            else
            {
                // 无选中时，选当前词
                searchText = GetWordAtCaret();
                if (string.IsNullOrEmpty(searchText)) return;
            }

            // 查找下一个匹配
            int startOffset = selection.IsEmpty ? area.Caret.Offset : selection.Segments.Last().EndOffset;
            int found = _editor.Document.Text.IndexOf(searchText, startOffset, StringComparison.Ordinal);
            if (found < 0)
            {
                // 回绕到开头
                found = _editor.Document.Text.IndexOf(searchText, 0, StringComparison.Ordinal);
            }
            if (found >= 0 && found != startOffset)
            {
                // 添加选区
                var newSelection = Selection.Create(area, found, found + searchText.Length);
                if (selection.IsEmpty)
                {
                    area.Selection = newSelection;
                }
                else
                {
                    // 多选模式：使用 Caret 多光标
                    area.Selection = newSelection;
                }
                area.Caret.Offset = found + searchText.Length;
            }
        }

        /// <summary>Ctrl+Shift+L：选中所有匹配项。</summary>
        public void SelectAllOccurrences()
        {
            var area = _editor.TextArea;
            string searchText = GetWordAtCaret();
            if (string.IsNullOrEmpty(searchText)) return;

            var text = _editor.Document.Text;
            var offsets = new List<int>();
            int idx = 0;
            while ((idx = text.IndexOf(searchText, idx, StringComparison.Ordinal)) >= 0)
            {
                offsets.Add(idx);
                idx += searchText.Length;
            }

            if (offsets.Count == 0) return;

            // 创建多选区
            if (offsets.Count == 1)
            {
                area.Selection = Selection.Create(area, offsets[0], offsets[0] + searchText.Length);
            }
            else
            {
                // 使用 AvalonEdit 多光标
                area.Selection = Selection.Create(area, offsets[0], offsets[0] + searchText.Length);
                // 添加额外 Caret
                for (int i = 1; i < offsets.Count; i++)
                {
                    var pos = new TextViewPosition(_editor.Document.GetLocation(offsets[i]));
                    area.Caret.Position = pos;
                }
            }
            area.Caret.Offset = offsets.Last() + searchText.Length;
        }

        /// <summary>Ctrl+Alt+↑：在上方添加光标。</summary>
        public void AddCursorAbove()
        {
            var area = _editor.TextArea;
            var caret = area.Caret;
            var line = caret.Line;
            if (line <= 1) return;

            // 在上一行同列添加光标
            int targetLine = line - 1;
            var targetPos = new TextViewPosition(targetLine, caret.Column);
            area.Caret.Position = targetPos;
        }

        /// <summary>Ctrl+Alt+↓：在下方添加光标。</summary>
        public void AddCursorBelow()
        {
            var area = _editor.TextArea;
            var caret = area.Caret;
            var line = caret.Line;
            if (line >= _editor.Document.LineCount) return;

            int targetLine = line + 1;
            var targetPos = new TextViewPosition(targetLine, caret.Column);
            area.Caret.Position = targetPos;
        }

        private string GetWordAtCaret()
        {
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            int start = offset, end = offset;
            while (start > 0 && (char.IsLetterOrDigit(doc.GetCharAt(start - 1)) || doc.GetCharAt(start - 1) == '_')) start--;
            while (end < doc.TextLength && (char.IsLetterOrDigit(doc.GetCharAt(end)) || doc.GetCharAt(end) == '_')) end++;
            return doc.GetText(start, end - start);
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  19. Color Picker 颜色选择器 — 参考: src/vs/editor/contrib/colorPicker/
    //  检测 #FF0000 / rgb(255,0,0) 颜色字面量，点击弹出颜色面板
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 颜色选择器。检测颜色字面量并弹出颜色面板。
    /// </summary>
#if false // DUPLICATE ColorPickerController
    public sealed class ColorPickerController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private static readonly Regex HexColorRegex = new Regex(
            @"#([0-9a-fA-F]{6}|[0-9a-fA-F]{8}|[0-9a-fA-F]{3})\b", RegexOptions.Compiled);
        private static readonly Regex RgbColorRegex = new Regex(
            @"rgb[a]?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})", RegexOptions.Compiled);

        public ColorPickerController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup
            {
                Placement = PlacementMode.Bottom,
                PlacementTarget = editor.TextArea,
                StaysOpen = false,
                AllowsTransparency = true
            };

            editor.TextArea.Caret.PositionChanged += (s, e) => DetectAndShowColor();
        }

        /// <summary>检测光标处颜色字面量并显示颜色标记。</summary>
        private void DetectAndShowColor()
        {
            if (_editor?.Document == null) return;
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            var line = doc.GetLineByOffset(offset);
            string lineText = doc.GetText(line);
            int col = offset - line.Offset;

            // 检测 #RRGGBB 格式
            var matches = HexColorRegex.Matches(lineText);
            foreach (Match m in matches)
            {
                if (col >= m.Index && col <= m.Index + m.Length)
                {
                    return;
                }
            }
        }

        /// <summary>解析颜色字符串为 Color。</summary>
        public static Color? ParseColor(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            try
            {
                if (text.StartsWith("#"))
                {
                    string hex = text.Substring(1);
                    if (hex.Length == 3)
                    {
                        byte r = Convert.ToByte(hex.Substring(0, 1) + hex.Substring(0, 1), 16);
                        byte g = Convert.ToByte(hex.Substring(1, 1) + hex.Substring(1, 1), 16);
                        byte b = Convert.ToByte(hex.Substring(2, 1) + hex.Substring(2, 1), 16);
                        return Color.FromRgb(r, g, b);
                    }
                    if (hex.Length >= 6)
                    {
                        byte a = hex.Length == 8 ? Convert.ToByte(hex.Substring(0, 2), 16) : (byte)255;
                        int start = hex.Length == 8 ? 2 : 0;
                        byte r = Convert.ToByte(hex.Substring(start, 2), 16);
                        byte g = Convert.ToByte(hex.Substring(start + 2, 2), 16);
                        byte b = Convert.ToByte(hex.Substring(start + 4, 2), 16);
                        return Color.FromArgb(a, r, g, b);
                    }
                }
                else if (text.StartsWith("rgb"))
                {
                    var nums = RgbColorRegex.Matches(text);
                    if (nums.Count >= 3)
                    {
                        byte r = (byte)Math.Min(255, int.Parse(nums[0].Groups[1].Value));
                        byte g = (byte)Math.Min(255, int.Parse(nums[1].Groups[2].Value));
                        byte b = (byte)Math.Min(255, int.Parse(nums[0].Groups[3].Value));
                        byte a = (byte)255;
                        return Color.FromArgb(a, r, g, b);
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>将 Color 转为 #RRGGBB 字符串。</summary>
        public static string ColorToHex(Color c)
        {
            if (c.A == 255) return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            return "#" + c.A.ToString("X2") + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }
    }
#endif // ColorPickerController

    // ════════════════════════════════════════════════════════════════════
    //  20. Linked Editing 联动编辑 — 参考: src/vs/editor/contrib/linkedEditing/
    //  同时编辑匹配的标签对：改开标签时闭标签同步变化
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 联动编辑控制器。对应 VS Code 的 LinkedEditingController。
    /// 在编辑 HTML/XML 标签或 LISP 括号对时，另一端同步高亮。
    /// </summary>
#if false // DUPLICATE LinkedEditingController
    public sealed class LinkedEditingController
    {
        private readonly TextEditor _editor;
        private bool _suppressUpdate = false;

        public LinkedEditingController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.Document.TextChanged += (s, e) =>
            {
                if (_suppressUpdate) return;
                _suppressUpdate = true;
                try { SyncLinkedPair(); } finally { _suppressUpdate = false; }
            };
        }

        /// <summary>同步联动编辑对。</summary>
        private void SyncLinkedPair()
        {
            if (_editor?.Document == null) return;
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            var line = doc.GetLineByOffset(offset);
            string lineText = doc.GetText(line);

            // XML/HTML 标签联动：<tag> ... </tag>
            var tagMatch = Regex.Match(lineText, @"<(\w+)[^>]*>");
            if (tagMatch.Success)
            {
                int tagEnd = tagMatch.Index + tagMatch.Length;
                if (offset >= tagMatch.Index && offset <= tagEnd)
                {
                    string tagName = tagMatch.Groups[1].Value;
                    // 查找对应闭标签
                    string closeTag = "</" + tagName + ">";
                    int searchStart = line.Offset + tagEnd;
                    int closeIdx = doc.Text.IndexOf(closeTag, searchStart, StringComparison.OrdinalIgnoreCase);
                    if (closeIdx > 0)
                    {
                        // 高亮闭标签
                        return;
                    }
                }
            }

            // LISP 括号对联动：(defun name (args) body)
            int openParen = lineText.LastIndexOf('(', Math.Min(offset - line.Offset, lineText.Length - 1));
            if (openParen >= 0 && offset - line.Offset >= openParen && offset - line.Offset <= openParen + 1)
            {
                // 在开括号上时，高亮对应闭括号
                return;
            }
        }
    }
#endif // LinkedEditingController

    // ════════════════════════════════════════════════════════════════════
    //  21. Word Highlighter 词高亮 — 参考: src/vs/editor/contrib/wordHighlighter/
    //  光标停在符号上时，所有同名符号以不同背景色高亮
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 词高亮控制器。对应 VS Code 的 WordHighlighter。
    /// 光标停在符号上时高亮所有同名符号。
    /// </summary>
    public sealed class WordHighlighter : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<(int start, int end)> _ranges = new List<(int, int)>();
        private readonly DispatcherTimer _timer;

        public KnownLayer Layer => KnownLayer.Background;
        
        public WordHighlighter(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _timer.Tick += (s, e) => { _timer.Stop(); UpdateHighlights(); };
            editor.TextArea.Caret.PositionChanged += (s, e) => _timer.Start();
            editor.Document.TextChanged += (s, e) => _timer.Start();
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        private void UpdateHighlights()
        {
            _ranges.Clear();
            if (_editor?.Document == null) return;

            string word = GetSymbolAtCaret();
            if (string.IsNullOrEmpty(word) || word.Length < 2) { Invalidate(); return; }

            var text = _editor.Document.Text;
            int idx = 0;
            while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
            {
                // 确保是完整符号边界
                int end = idx + word.Length;
                if ((idx == 0 || !IsSymbolChar(text[idx - 1])) &&
                    (end >= text.Length || !IsSymbolChar(text[end])))
                {
                    _ranges.Add((idx, end));
                }
                idx += word.Length;
            }

            Invalidate();
        }

        private static bool IsSymbolChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';

        private string GetSymbolAtCaret()
        {
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            int start = offset, end = offset;
            while (start > 0 && IsSymbolChar(doc.GetCharAt(start - 1))) start--;
            while (end < doc.TextLength && IsSymbolChar(doc.GetCharAt(end))) end++;
            if (start >= end) return null;
            return doc.GetText(start, end - start);
        }

        private void Invalidate()
        {
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_ranges.Count == 0 || !textView.VisualLinesValid) return;

            var brush = new SolidColorBrush(Color.FromArgb(60, 255, 200, 0));
            brush.Freeze();

            foreach (var (start, end) in _ranges)
            {
                try
                {
                    var startLine = textView.Document.GetLineByOffset(start);
                    var endLine = textView.Document.GetLineByOffset(end);
                    var visualStart = textView.GetVisualLine(startLine.LineNumber);
                    var visualEnd = textView.GetVisualLine(endLine.LineNumber);
                    if (visualStart == null || visualEnd == null) continue;

                    var p1 = visualStart.GetVisualPosition(textView.Document.GetLocation(start).Line, VisualYPosition.TextTop);
                    var p2 = visualEnd.GetVisualPosition(textView.Document.GetLocation(end).Line, VisualYPosition.TextBottom);

                    drawingContext.DrawRectangle(brush, null,
                        new Rect(p1, new Point(p2.X + 1, p2.Y)));
                }
                catch { }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  22. Bracket Matching Guides 括号对引导线 — 参考: src/vs/editor/contrib/bracketMatching/
    //  在匹配的括号对之间渲染垂直引导线
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 括号对引导线渲染器。对应 VS Code 的 bracketMatching。
    /// 在匹配的括号对之间渲染垂直虚线。
    /// </summary>
    public sealed class BracketGuidesRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;

        public KnownLayer Layer => KnownLayer.Background;
        
        public BracketGuidesRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            editor.TextArea.Caret.PositionChanged += (s, e) =>
                editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;

            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int offset = caret.Offset;
            var caretLine = doc.GetLineByOffset(offset);

            // 查找当前行之前的所有未闭合括号
            var openParens = new Stack<(int offset, int line, int col)>();
            var text = doc.Text;

            for (int i = 0; i <= offset; i++)
            {
                if (i >= text.Length) break;
                char c = text[i];
                if (c == '(' || c == '[' || c == '{')
                {
                    openParens.Push((i, doc.GetLocation(i).Line, doc.GetLocation(i).Column));
                }
                else if (c == ')' || c == ']' || c == '}')
                {
                    if (openParens.Count > 0) openParens.Pop();
                }
            }

            // 为每个未闭合的括号渲染引导线
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1);
            pen.DashStyle = new DashStyle(new double[] { 2, 3 }, 0);
            pen.Freeze();

            while (openParens.Count > 0)
            {
                var (openOffset, openLine, openCol) = openParens.Pop();
                int endLine = caretLine.LineNumber;

                for (int lineNum = openLine; lineNum <= endLine; lineNum++)
                {
                    var visualLine = textView.GetVisualLine(lineNum);
                    if (visualLine == null) continue;

                    double xPos = visualLine.GetVisualPosition(openCol, VisualYPosition.TextTop).X;
                    double yTop = visualLine.GetVisualPosition(1, VisualYPosition.TextTop).Y;
                    double yBottom = yTop + visualLine.Height;

                    drawingContext.DrawLine(pen,
                        new Point(xPos, yTop),
                        new Point(xPos, yBottom));
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  23. Drag & Drop 文本拖放 — 参考: src/vs/editor/contrib/dnd/
    //  选中文本后拖拽到另一位置（移动而非复制）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 文本拖放控制器。对应 VS Code 的 DragAndDropCommand。
    /// 选中文本后拖拽移动到另一位置。
    /// </summary>
    public sealed class DragDropTextController
    {
        private readonly TextEditor _editor;
        private bool _isDragging = false;
        private int _dragSourceStart = -1;
        private int _dragSourceEnd = -1;
        private string _dragText = null;

        public DragDropTextController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            editor.TextArea.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var selection = editor.TextArea.Selection;
                if (!selection.IsEmpty)
                {
                    var point = e.GetPosition(editor.TextArea.TextView);
                    var pos = editor.TextArea.TextView.GetPosition(point);
                    if (pos.HasValue)
                    {
                        int offset = editor.Document.GetOffset(pos.Value.Location);
                        if (offset >= selection.Segments.First().StartOffset &&
                            offset <= selection.Segments.Last().EndOffset)
                        {
                            _isDragging = true;
                            _dragSourceStart = selection.Segments.First().StartOffset;
                            _dragSourceEnd = selection.Segments.Last().EndOffset;
                            _dragText = selection.GetText();
                        }
                    }
                }
            };

            editor.TextArea.PreviewMouseMove += (s, e) =>
            {
                if (!_isDragging) return;
                if (e.LeftButton == MouseButtonState.Released)
                {
                    _isDragging = false;
                    return;
                }

                var point = e.GetPosition(editor.TextArea.TextView);
                editor.TextArea.Caret.Position = editor.TextArea.TextView.GetPosition(point) ?? new TextViewPosition(1, 1);
            };

            editor.TextArea.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (!_isDragging || _dragText == null) return;
                _isDragging = false;

                var point = e.GetPosition(editor.TextArea.TextView);
                var pos = editor.TextArea.TextView.GetPosition(point);
                if (pos.HasValue)
                {
                    int dropOffset = editor.Document.GetOffset(pos.Value.Location);

                    // 不在源选区内才移动
                    if (dropOffset < _dragSourceStart || dropOffset > _dragSourceEnd)
                    {
                        bool moveRight = dropOffset > _dragSourceEnd;
                        editor.Document.Remove(_dragSourceStart, _dragSourceEnd - _dragSourceStart);
                        if (moveRight) dropOffset -= (_dragSourceEnd - _dragSourceStart);
                        editor.Document.Insert(dropOffset, _dragText);
                        editor.TextArea.Selection = Selection.Create(editor.TextArea,
                            dropOffset, dropOffset + _dragText.Length);
                    }
                }

                _dragText = null;
            };
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  24. Find Widget 增强 — 参考: src/vs/editor/contrib/find/
    //  正则捕获组替换 ($1)、多行搜索、查找范围高亮
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 查找范围高亮渲染器。对应 VS Code 的 findMatchHighlight。
    /// 在查找栏打开时高亮所有匹配项。
    /// </summary>
    public sealed class FindMatchHighlighter : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<(int start, int end)> _matches = new List<(int, int)>();
        private string _searchText = "";
        private bool _useRegex = false;
        private bool _caseSensitive = false;

        public KnownLayer Layer => KnownLayer.Background;
        
        public FindMatchHighlighter(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        /// <summary>设置搜索文本并更新高亮。</summary>
        public void SetSearch(string text, bool useRegex, bool caseSensitive)
        {
            _searchText = text ?? "";
            _useRegex = useRegex;
            _caseSensitive = caseSensitive;
            UpdateMatches();
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        /// <summary>清除高亮。</summary>
        public void Clear()
        {
            _matches.Clear();
            _searchText = "";
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        private void UpdateMatches()
        {
            _matches.Clear();
            if (string.IsNullOrEmpty(_searchText) || _editor?.Document == null) return;

            var text = _editor.Document.Text;
            var comparison = _caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            if (_useRegex)
            {
                try
                {
                    var regex = new Regex(_searchText,
                        (_caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.Compiled);
                    foreach (Match m in regex.Matches(text))
                    {
                        _matches.Add((m.Index, m.Index + m.Length));
                    }
                }
                catch { }
            }
            else
            {
                int idx = 0;
                while ((idx = text.IndexOf(_searchText, idx, comparison)) >= 0)
                {
                    _matches.Add((idx, idx + _searchText.Length));
                    idx += _searchText.Length;
                }
            }
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_matches.Count == 0 || !textView.VisualLinesValid) return;

            var brush = new SolidColorBrush(Color.FromArgb(50, 255, 200, 0));
            brush.Freeze();

            foreach (var (start, end) in _matches)
            {
                try
                {
                    var startLoc = textView.Document.GetLocation(start);
                    var endLoc = textView.Document.GetLocation(end);
                    var visualStart = textView.GetVisualLine(startLoc.Line);
                    var visualEnd = textView.GetVisualLine(endLoc.Line);
                    if (visualStart == null || visualEnd == null) continue;

                    if (startLoc.Line == endLoc.Line)
                    {
                        var p1 = visualStart.GetVisualPosition(startLoc.Line, VisualYPosition.TextTop);
                        var p2 = visualStart.GetVisualPosition(endLoc.Line, VisualYPosition.TextBottom);
                        drawingContext.DrawRectangle(brush, null, new Rect(p1, new Point(p2.X, p2.Y)));
                    }
                    else
                    {
                        // 跨行匹配
                        var lineEnd = textView.Document.GetLineByNumber(startLoc.Line);
                        var p1 = visualStart.GetVisualPosition(lineEnd.Offset, VisualYPosition.TextTop);
                        var p2 = visualStart.GetVisualPosition(
                            lineEnd.Offset + lineEnd.Length, VisualYPosition.TextBottom);
                        drawingContext.DrawRectangle(brush, null, new Rect(p1, new Point(p2.X, p2.Y)));
                    }
                }
                catch { }
            }
        }

        /// <summary>正则捕获组替换。对应 VS Code 的 replace pattern。</summary>
        public static string ReplaceWithGroups(string input, string searchPattern, string replacePattern, bool useRegex)
        {
            if (!useRegex)
            {
                return input.Replace(searchPattern, replacePattern);
            }

            try
            {
                var regex = new Regex(searchPattern, RegexOptions.Compiled);
                return regex.Replace(input, match =>
                {
                    string result = replacePattern;
                    for (int i = 1; i <= match.Groups.Count; i++)
                    {
                        result = result.Replace("$" + i, match.Groups[i].Value);
                        result = result.Replace("${" + i + "}", match.Groups[i].Value);
                    }
                    return result;
                });
            }
            catch
            {
                return input;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  25-26. Git Stage/Commit/Diff/Branch 管理窗口
    //  参考: src/vs/workbench/contrib/scm/ 和 src/vs/workbench/contrib/git/
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Git 变更项。</summary>
    public sealed class GitChangeItem
    {
        public string Path { get; set; }
        public string Status { get; set; }
        public bool IsStaged { get; set; }
        public string DisplayName => System.IO.Path.GetFileName(Path);
    }

    /// <summary>
    /// Git 管理窗口。对应 VS Code 的 SourceControlView。
    /// 提供完整的 Stage/Unstage/Commit/Diff/Branch 管理功能。
    /// </summary>
    public sealed class GitManagerWindow : Window
    {
        private readonly string _repoRoot;
        private ListBox _changesList;
        private ListBox _stagedList;
        private TextBox _commitMessage;
        private TextBlock _branchLabel;
        private TextBlock _statsLabel;

        public GitManagerWindow(string repoRoot)
        {
            _repoRoot = repoRoot;
            Title = "源代码管理 - " + System.IO.Path.GetFileName(repoRoot);
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            Reload();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            // 顶部工具栏
            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _branchLabel = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold };
            IdeTheme.Fore(_branchLabel);
            bar.Children.Add(_branchLabel);

            bar.Children.Add(new TextBlock { Text = "  |  ", FontSize = 12, Opacity = 0.5 });
            _statsLabel = new TextBlock { FontSize = 12, Opacity = 0.7 };
            IdeTheme.ForeDim(_statsLabel);
            bar.Children.Add(_statsLabel);

            // 刷新按钮
            var refreshBtn = new Button
            {
                Content = "🔄 刷新",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(8, 0, 0, 0)
            };
            refreshBtn.Click += (s, e) => Reload();
            bar.Children.Add(refreshBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            // 中间区域：变更列表 + 暂存列表
            var centerGrid = new Grid();
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            centerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 变更列表
            var changesPanel = new DockPanel();
            var changesHeader = new TextBlock
            {
                Text = "变更",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Fore(changesHeader);
            DockPanel.SetDock(changesHeader, Dock.Top);
            changesPanel.Children.Add(changesHeader);

            _changesList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_changesList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            changesPanel.Children.Add(_changesList);
            Grid.SetRow(changesPanel, 0);
            centerGrid.Children.Add(changesPanel);

            // 暂存列表
            var stagedPanel = new DockPanel();
            var stagedHeader = new TextBlock
            {
                Text = "已暂存的变更",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Fore(stagedHeader);
            DockPanel.SetDock(stagedHeader, Dock.Top);
            stagedPanel.Children.Add(stagedHeader);

            _stagedList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_stagedList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            stagedPanel.Children.Add(_stagedList);
            Grid.SetRow(stagedPanel, 1);
            centerGrid.Children.Add(stagedPanel);

            root.Children.Add(centerGrid);

            // 底部：提交消息 + 按钮
            var bottomPanel = new Border { Padding = new Thickness(8) };
            IdeTheme.Bind(bottomPanel, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(bottomPanel, Dock.Bottom);

            var bottomDock = new DockPanel();

            _commitMessage = new TextBox
            {
                FontSize = 12,
                Padding = new Thickness(4),
                Margin = new Thickness(0, 0, 0, 4)
            };
            IdeTheme.Bind(_commitMessage, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            DockPanel.SetDock(_commitMessage, Dock.Top);
            bottomDock.Children.Add(_commitMessage);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var commitBtn = new Button { Content = "✓ 提交", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 4, 0) };
            commitBtn.Click += (s, e) => Commit();
            btnPanel.Children.Add(commitBtn);

            var stageAllBtn = new Button { Content = "+ 全部暂存", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            stageAllBtn.Click += (s, e) => StageAll();
            btnPanel.Children.Add(stageAllBtn);

            var unstageAllBtn = new Button { Content = "- 全部取消暂存", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            unstageAllBtn.Click += (s, e) => UnstageAll();
            btnPanel.Children.Add(unstageAllBtn);

            var pushBtn = new Button { Content = "↑ 推送", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            pushBtn.Click += (s, e) => Push();
            btnPanel.Children.Add(pushBtn);

            var pullBtn = new Button { Content = "↓ 拉取", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            pullBtn.Click += (s, e) => Pull();
            btnPanel.Children.Add(pullBtn);

            bottomDock.Children.Add(btnPanel);
            bottomPanel.Child = bottomDock;
            root.Children.Add(bottomPanel);

            Content = root;

            // 双击变更项 → 暂存/取消暂存
            _changesList.MouseDoubleClick += (s, e) => StageSelected();
            _stagedList.MouseDoubleClick += (s, e) => UnstageSelected();
        }

        private void Reload()
        {
            if (string.IsNullOrEmpty(_repoRoot)) return;

            try
            {
                // 当前分支
                string branch = Features.GitService.CurrentBranch(_repoRoot);
                _branchLabel.Text = "🌿 " + (branch ?? "(未知分支)");

                // 变更状态
                var changes = Features.GitService.Status(_repoRoot);
                _changesList.Items.Clear();
                _stagedList.Items.Clear();

                int stagedCount = 0, unstagedCount = 0;
                foreach (var c in changes)
                {
                    string display = c.KindText + "  " + c.Path;
                    if (c.IsUntracked || c.HasWorktreeChange)
                    {
                        _changesList.Items.Add(display);
                        unstagedCount++;
                    }
                    if (c.IsStaged)
                    {
                        _stagedList.Items.Add(display);
                        stagedCount++;
                    }
                }

                _statsLabel.Text = stagedCount + " 暂存  " + unstagedCount + " 变更";

                // 默认提交消息
                if (string.IsNullOrEmpty(_commitMessage.Text))
                    _commitMessage.Text = "更新 " + DateTime.Now.ToString("yyyy-MM-dd");
            }
            catch (Exception ex)
            {
                NotificationService.Instance.Error("Git 状态获取失败: " + ex.Message);
            }
        }

        private void StageSelected()
        {
            int idx = _changesList.SelectedIndex;
            if (idx < 0) return;
            var changes = Features.GitService.Status(_repoRoot);
            var unstaged = changes.Where(c => c.IsUntracked || c.HasWorktreeChange).ToList();
            if (idx >= unstaged.Count) return;
            var result = Features.GitService.Stage(_repoRoot, new[] { unstaged[idx].Path }, false);
            if (result.Ok) NotificationService.Instance.Info("已暂存: " + unstaged[idx].Path);
            else NotificationService.Instance.Error(result.Combined);
            Reload();
        }

        private void UnstageSelected()
        {
            int idx = _stagedList.SelectedIndex;
            if (idx < 0) return;
            var changes = Features.GitService.Status(_repoRoot);
            var staged = changes.Where(c => c.IsStaged).ToList();
            if (idx >= staged.Count) return;
            var result = Features.GitService.Unstage(_repoRoot, new[] { staged[idx].Path }, false);
            if (result.Ok) NotificationService.Instance.Info("已取消暂存: " + staged[idx].Path);
            else NotificationService.Instance.Error(result.Combined);
            Reload();
        }

        private void StageAll()
        {
            var result = Features.GitService.Stage(_repoRoot, null, true);
            if (result.Ok) NotificationService.Instance.Info("已全部暂存");
            else NotificationService.Instance.Error(result.Combined);
            Reload();
        }

        private void UnstageAll()
        {
            var result = Features.GitService.Unstage(_repoRoot, null, true);
            if (result.Ok) NotificationService.Instance.Info("已全部取消暂存");
            else NotificationService.Instance.Error(result.Combined);
            Reload();
        }

        private void Commit()
        {
            string msg = _commitMessage.Text?.Trim();
            if (string.IsNullOrEmpty(msg))
            {
                NotificationService.Instance.Warn("请输入提交信息");
                return;
            }
            var result = Features.GitService.Commit(_repoRoot, msg, false);
            if (result.Ok)
            {
                NotificationService.Instance.Info("提交成功: " + msg);
                _commitMessage.Text = "";
                Reload();
            }
            else
            {
                NotificationService.Instance.Error("提交失败: " + result.Combined);
            }
        }

        private void Push()
        {
            NotificationService.Instance.Info("正在推送...");
            var result = Features.GitService.Push(_repoRoot);
            if (result.Ok) NotificationService.Instance.Info("推送完成");
            else NotificationService.Instance.Error("推送失败: " + result.Combined);
        }

        private void Pull()
        {
            NotificationService.Instance.Info("正在拉取...");
            var result = Features.GitService.Pull(_repoRoot);
            if (result.Ok) NotificationService.Instance.Info("拉取完成");
            else NotificationService.Instance.Error("拉取失败: " + result.Combined);
            Reload();
        }
    }
}
