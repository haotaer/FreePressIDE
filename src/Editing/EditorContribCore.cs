using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  1. Inlay Hints — 参考: src/vs/editor/contrib/inlayHints/browser/inlayHints.ts
    //  VS Code 在代码行内显示类型/参数名提示（灰色半透明文字），
    //  如 `var x = foo(42)` → `var x = foo(/* count: */ 42)` 或 `(int)x`
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Inlay Hint 数据。</summary>
#if false // DUPLICATE InlayHint
    public sealed class InlayHint
    {
        public int Offset { get; set; }
        public string Label { get; set; }
        public string Tooltip { get; set; }
        public string Kind { get; set; } // "type" | "parameter" | "hint"
    }
#endif // InlayHint

    /// <summary>Inlay Hint Provider 接口。</summary>
    public interface IInlayHintsProvider
    {
        string LanguageId { get; }
        Task<List<InlayHint>> ProvideInlayHintsAsync(TextDocument document, int startOffset, int endOffset, CancellationToken token);
    }

    /// <summary>Inlay Hint 渲染器。在编辑器中渲染行内提示。</summary>
#if false // DUPLICATE InlayHintsRenderer
    public sealed class InlayHintsRenderer : IBackgroundRenderer
    {
        private readonly TextView _textView;
        private List<InlayHint> _hints = new List<InlayHint>();
        private readonly DispatcherTimer _timer;

        public InlayHintsRenderer(TextView textView, TextEditor editor)
        {
            _textView = textView;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _timer.Tick += async (s, e) => { _timer.Stop(); await RefreshHints(editor); };
            editor.Document.TextChanged += (s, e) => _timer.Start();
        }

        public TextViewLayer Layer => TextViewLayer.Background;
        public KnownLayer KnownLayer => KnownLayer.Background;

        private async Task RefreshHints(TextEditor editor)
        {
            if (editor?.Document == null) return;

            string languageId = editor is CodeEditor ce ? ce.CodeLanguage?.ToLowerInvariant() : null;

            // LISP 行内提示：函数参数注释
            if (languageId == "lisp")
            {
                var lispHints = GenerateLispHints(editor.Document);
                _hints = lispHints;
                _textView.InvalidateLayer(KnownLayer);
                return;
            }

            _hints = new List<InlayHint>();
            _textView.InvalidateLayer(KnownLayer);
        }

        /// <summary>为 LISP 生成行内提示（函数名提示）。</summary>
        private List<InlayHint> GenerateLispHints(TextDocument doc)
        {
            var hints = new List<InlayHint>();
            var text = doc.Text;
            if (text.Length > 100000) return hints;

            // 检测 (defun ... 行，在行尾标注参数个数
            int pos = 0;
            while (pos < text.Length)
            {
                int lineEnd = text.IndexOf('\n', pos);
                if (lineEnd < 0) lineEnd = text.Length;
                string line = text.Substring(pos, lineEnd - pos);

                int defunIdx = line.IndexOf("(defun", StringComparison.OrdinalIgnoreCase);
                if (defunIdx >= 0)
                {
                    // 找到函数名后面的参数列表
                    int nameStart = defunIdx + 7;
                    if (nameStart < line.Length)
                    {
                        int spaceIdx = line.IndexOf(' ', nameStart);
                        if (spaceIdx > 0)
                        {
                            string funcName = line.Substring(nameStart, spaceIdx - nameStart).Trim();
                            int parenStart = line.IndexOf('(', spaceIdx);
                            if (parenStart > 0)
                            {
                                int parenEnd = line.IndexOf(')', parenStart);
                                if (parenEnd > 0)
                                {
                                    string args = line.Substring(parenStart + 1, parenEnd - parenStart - 1);
                                    int argCount = string.IsNullOrWhiteSpace(args) ? 0
                                        : args.Split(new[] { ' ', '/' }, StringSplitOptions.RemoveEmptyEntries).Length;

                                    hints.Add(new InlayHint
                                    {
                                        Offset = pos + parenEnd,
                                        Label = "  " + argCount + " 个参数",
                                        Kind = "hint",
                                        Tooltip = "函数 " + funcName + " 有 " + argCount + " 个参数"
                                    });
                                }
                            }
                        }
                    }
                }

                pos = lineEnd + 1;
            }

            return hints;
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_hints.Count == 0 || !textView.VisualLinesValid) return;

            foreach (var hint in _hints)
            {
                if (hint.Offset < 0 || hint.Offset >= textView.Document.TextLength) continue;

                try
                {
                    var location = textView.Document.GetLocation(hint.Offset);
                    var visualLine = textView.GetVisualLine(location.Line);
                    if (visualLine == null) continue;

                    // 在行尾绘制半透明提示
                    var lastLine = visualLine.LastTextLine;
                    double endPos = visualLine.GetTextLineVisualStart(lastLine) + lastLine.WidthIncludingTrailingWhitespace;
                    double yPos = visualLine.GetTextLineVisualYPosition(lastLine, VisualYPosition.TextTop);

                    var formattedText = new FormattedText(
                        hint.Label,
                        System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight,
                        new Typeface("Consolas"),
                        10,
                        new SolidColorBrush(Color.FromArgb(100, 150, 150, 150)),
                        1.0);

                    drawingContext.DrawText(formattedText, new Point(endPos, yPos));
                }
                catch { }
            }
        }

        /// <summary>更新提示。</summary>
        public void ScheduleUpdate() => _timer.Start();
    }
#endif // InlayHintsRenderer

    // ════════════════════════════════════════════════════════════════════
    //  2. Smart Selection — 参考: src/vs/editor/contrib/smartSelect/browser/smartSelect.ts
    //  VS Code 的 Shift+Alt+→ / Shift+Alt+← 逐步扩展/收缩选区：
    //    词 → 表达式 → 行 → 块 → 函数 → 文件
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 智能选区控制器。对应 VS Code 的 SmartSelectController。
    /// Shift+Alt+→ 扩展选区，Shift+Alt+← 收缩选区。
    /// </summary>
#if false // DUPLICATE SmartSelectController
    public sealed class SmartSelectController
    {
        private readonly TextEditor _editor;
        private List<List<ISegment>> _selectionRanges;
        private int[] _indices;

        public SmartSelectController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        /// <summary>扩展选区（Shift+Alt+→）。</summary>
        public void Expand()
        {
            EnsureState();
            if (_selectionRanges == null) return;

            bool changed = false;
            for (int i = 0; i < _selectionRanges.Count; i++)
            {
                var ranges = _selectionRanges[i];
                int idx = _indices[i];
                if (idx < ranges.Count - 1)
                {
                    _indices[i] = idx + 1;
                    changed = true;
                }
            }
            if (changed) ApplySelections();
        }

        /// <summary>收缩选区（Shift+Alt+←）。</summary>
        public void Shrink()
        {
            EnsureState();
            if (_selectionRanges == null) return;

            bool changed = false;
            for (int i = 0; i < _selectionRanges.Count; i++)
            {
                if (_indices[i] > 0)
                {
                    _indices[i]--;
                    changed = true;
                }
            }
            if (changed) ApplySelections();
        }

        private void EnsureState()
        {
            var segments = _editor.TextArea.Selection.Segments.ToList();
            if (segments.Count == 0)
            {
                // 光标位置作为零宽选区
                int offset = _editor.TextArea.Caret.Offset;
                segments.Add(new SimpleSegment(offset, 0));
            }

            // 为每个选区生成扩展层级
            _selectionRanges = new List<List<ISegment>>();
            _indices = new int[segments.Count];

            for (int i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                var ranges = GenerateRanges(seg);
                _selectionRanges.Add(ranges);
                _indices[i] = 0;
            }
        }

        /// <summary>为选区生成扩展层级：词 → 行 → 括号块 → 函数 → 文件。</summary>
        private List<ISegment> GenerateRanges(ISegment selection)
        {
            var ranges = new List<ISegment>();
            var doc = _editor.Document;

            // Level 0: 当前选区
            ranges.Add(selection);

            // Level 1: 扩展到当前单词
            int wordStart = selection.StartOffset;
            int wordEnd = selection.EndOffset;
            while (wordStart > 0 && IsWordChar(doc.GetCharAt(wordStart - 1))) wordStart--;
            while (wordEnd < doc.TextLength && IsWordChar(doc.GetCharAt(wordEnd))) wordEnd++;
            if (wordStart < selection.StartOffset || wordEnd > selection.EndOffset)
                ranges.Add(new SimpleSegment(wordStart, wordEnd - wordStart));

            // Level 2: 扩展到整行
            var startLine = doc.GetLineByOffset(ranges[ranges.Count - 1].StartOffset);
            var endLine = doc.GetLineByOffset(ranges[ranges.Count - 1].EndOffset);
            ranges.Add(new SimpleSegment(startLine.Offset, endLine.Offset + endLine.TotalLength - startLine.Offset));

            // Level 3: 扩展到括号块
            int bracketStart = FindMatchingBracket(doc, ranges[ranges.Count - 1].StartOffset, -1);
            int bracketEnd = FindMatchingBracket(doc, ranges[ranges.Count - 1].EndOffset, 1);
            if (bracketStart >= 0 && bracketEnd > bracketStart)
                ranges.Add(new SimpleSegment(bracketStart, bracketEnd - bracketStart + 1));

            // Level 4: 扩展到函数/defun 块
            int funcStart = FindFunctionStart(doc, ranges[ranges.Count - 1].StartOffset);
            int funcEnd = FindFunctionEnd(doc, ranges[ranges.Count - 1].EndOffset);
            if (funcStart >= 0 && funcEnd > funcStart)
                ranges.Add(new SimpleSegment(funcStart, funcEnd - funcStart));

            // Level 5: 整个文件
            ranges.Add(new SimpleSegment(0, doc.TextLength));

            return ranges;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        private int FindMatchingBracket(TextDocument doc, int startOffset, int direction)
        {
            char open = direction < 0 ? ')' : '(';
            char close = direction < 0 ? '(' : ')';
            int depth = 0;
            int pos = startOffset;
            while (pos > 0 && pos < doc.TextLength)
            {
                pos += direction;
                if (pos < 0 || pos >= doc.TextLength) break;
                char c = doc.GetCharAt(pos);
                if (c == open) depth++;
                else if (c == close)
                {
                    if (depth == 0) return pos;
                    depth--;
                }
            }
            return -1;
        }

        private int FindFunctionStart(TextDocument doc, int offset)
        {
            var text = doc.Text;
            for (int i = offset; i >= 6; i--)
            {
                if (text[i] == '(' &&
                    i + 6 <= text.Length &&
                    string.Equals(text.Substring(i, 6), "(defun", StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private int FindFunctionEnd(TextDocument doc, int offset)
        {
            int depth = 0;
            for (int i = offset; i < doc.TextLength; i++)
            {
                char c = doc.GetCharAt(i);
                if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth <= 0) return i + 1;
                }
            }
            return doc.TextLength;
        }

        private void ApplySelections()
        {
            var segments = new List<ISegment>();
            for (int i = 0; i < _selectionRanges.Count; i++)
            {
                var ranges = _selectionRanges[i];
                int idx = Math.Min(_indices[i], ranges.Count - 1);
                segments.Add(ranges[idx]);
            }

            if (segments.Count == 1)
            {
                var seg = segments[0];
                _editor.TextArea.Selection = Selection.Create(_editor.TextArea, seg.StartOffset, seg.EndOffset);
            }
        }
    }
#endif // SmartSelectController

    // ════════════════════════════════════════════════════════════════════
    //  3. Breadcrumb — 参考: src/vs/editor/contrib/documentSymbols/browser/documentSymbols.ts
    //  VS Code 在编辑器顶部显示当前文件路径和符号层级面包屑：
    //    src › editor › CodeEditor.cs › CodeEditor › ToggleBreakpoint
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 面包屑项。</summary>
#if false // DUPLICATE BreadcrumbItem
    public sealed class BreadcrumbItem
    {
        public string Label { get; set; }
        public string Kind { get; set; } // "folder" | "file" | "class" | "method" | "symbol"
        public int Line { get; set; }
        public Action OnClick { get; set; }
    }
#endif // BreadcrumbItem

    /// <summary>
    /// 面包屑导航控件。对应 VS Code 的 BreadcrumbsController。
    /// 在编辑器顶部显示文件路径 + 当前光标所在符号层级。
    /// </summary>
    public sealed class BreadcrumbBar : UserControl
    {
        private readonly ItemsControl _items;
        private readonly TextEditor _editor;

        public BreadcrumbBar(TextEditor editor)
        {
            _editor = editor;
            var border = new Border
            {
                Padding = new Thickness(6, 2, 6, 2),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);

            _items = new ItemsControl();
            var factory = new FrameworkElementFactory(typeof(StackPanel));
            factory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            _items.ItemsPanel = new ItemsPanelTemplate(factory);
            border.Child = _items;
            Content = border;

            editor.TextArea.Caret.PositionChanged += (s, e) => Refresh();
        }

        /// <summary>刷新面包屑。</summary>
        public void Refresh()
        {
            _items.Items.Clear();

            if (_editor is CodeEditor ce && !string.IsNullOrEmpty(ce.FilePath))
            {
                // 文件路径面包屑
                var parts = ce.FilePath.Replace('\\', '/').Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                        _items.Items.Add(CreateSeparator());

                    var item = new TextBlock
                    {
                        Text = parts[i],
                        FontSize = 11,
                        Padding = new Thickness(2, 0, 2, 0),
                        Opacity = i == parts.Length - 1 ? 1.0 : 0.7,
                        Cursor = Cursors.Hand
                    };
                    IdeTheme.ForeDim(item);
                    _items.Items.Add(item);
                }
            }

            // 当前符号面包屑（如果是 LISP，显示当前 defun 名）
            if (_editor is CodeEditor codeEd && codeEd.CodeLanguage?.ToLowerInvariant() == "lisp")
            {
                var funcName = GetCurrentLispFunction(_editor);
                if (!string.IsNullOrEmpty(funcName))
                {
                    _items.Items.Add(CreateSeparator());
                    var symbolItem = new TextBlock
                    {
                        Text = funcName,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Padding = new Thickness(2, 0, 2, 0),
                        Opacity = 0.9
                    };
                    IdeTheme.Fore(symbolItem);
                    _items.Items.Add(symbolItem);
                }
            }
        }

        private TextBlock CreateSeparator()
        {
            return new TextBlock { Text = " › ", FontSize = 11, Opacity = 0.4 };
        }

        private string GetCurrentLispFunction(TextEditor editor)
        {
            var doc = editor.Document;
            int pos = editor.TextArea.Caret.Offset;
            var text = doc.Text;

            for (int i = pos; i >= 6; i--)
            {
                if (text[i] == '(' &&
                    i + 6 <= text.Length &&
                    string.Equals(text.Substring(i, 6), "(defun", StringComparison.OrdinalIgnoreCase))
                {
                    int nameStart = i + 7;
                    while (nameStart < text.Length && char.IsWhiteSpace(text[nameStart])) nameStart++;
                    int nameEnd = nameStart;
                    while (nameEnd < text.Length && !char.IsWhiteSpace(text[nameEnd])) nameEnd++;
                    return text.Substring(nameStart, nameEnd - nameStart);
                }
            }
            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  4. Sticky Scroll — 参考: src/vs/editor/contrib/stickyScroll/browser/stickyScrollController.ts
    //  VS Code 滚动时在编辑器顶部固定显示当前所在的函数/类定义行，
    //  让用户始终知道自己在哪个上下文中。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 粘性滚动控制器。对应 VS Code 的 StickyScrollController。
    /// 在编辑器顶部固定显示当前所在的作用域头（函数/类定义行）。
    /// </summary>
#if false // DUPLICATE StickyScrollController
    public sealed class StickyScrollController
    {
        private readonly TextEditor _editor;
        private readonly Border _stickyBar;
        private readonly StackPanel _stickyLines;
        private List<int> _stickyLineNumbers = new List<int>();

        /// <summary>创建粘性滚动控制器。</summary>
        /// <param name="editor">编辑器。</param>
        /// <param name="parent">挂载粘性条的父容器。</param>
        public StickyScrollController(TextEditor editor, Panel parent)
        {
            _editor = editor;

            _stickyBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 0),
                Visibility = Visibility.Collapsed
            };
            IdeTheme.Bind(_stickyBar, Border.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_stickyBar, Border.BorderBrushProperty, IdeTheme.BorderKey);

            _stickyLines = new StackPanel { Orientation = Orientation.Vertical };
            _stickyBar.Child = _stickyLines;

            parent.Children.Add(_stickyBar);

            _editor.ScrollOffsetChanged += (s, e) => UpdateSticky();
            _editor.Document.TextChanged += (s, e) => UpdateSticky();
        }

        private void UpdateSticky()
        {
            if (_editor?.Document == null) return;

            // 找到当前可见区域上方最近的 defun/class/namespace 行
            double scrollOffset = _editor.VerticalOffset;
            int firstVisibleLine = Math.Max(1, (int)(scrollOffset / _editor.FontSize) + 1);

            // 找到所有 enclosing scopes
            var enclosingLines = FindEnclosingScopes(firstVisibleLine);
            _stickyLineNumbers = enclosingLines;

            _stickyLines.Children.Clear();

            if (enclosingLines.Count == 0)
            {
                _stickyBar.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var lineNum in enclosingLines)
            {
                var docLine = _editor.Document.GetLineByNumber(lineNum);
                string text = _editor.Document.GetText(docLine).TrimEnd();
                if (string.IsNullOrEmpty(text)) continue;

                var linePanel = new StackPanel { Orientation = Orientation.Horizontal };

                // 行号
                var lineNo = new TextBlock
                {
                    Text = lineNum.ToString(),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = _editor.FontSize * 0.85,
                    Opacity = 0.5,
                    Width = 40,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                IdeTheme.ForeDim(lineNo);
                linePanel.Children.Add(lineNo);

                // 代码文本
                var code = new TextBlock
                {
                    Text = text,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = _editor.FontSize * 0.85,
                    Opacity = 0.9
                };
                IdeTheme.Fore(code);
                linePanel.Children.Add(code);

                _stickyLines.Children.Add(linePanel);
            }

            _stickyBar.Visibility = Visibility.Visible;
        }

        /// <summary>查找当前行上方所有 enclosing scope 头（defun/class/namespace/region）。</summary>
        private List<int> FindEnclosingScopes(int currentLine)
        {
            var result = new List<int>();
            var text = _editor.Document.Text;
            int pos = 0;

            for (int line = 1; line < currentLine; line++)
            {
                int lineEnd = text.IndexOf('\n', pos);
                if (lineEnd < 0) lineEnd = text.Length;
                string lineText = text.Substring(pos, lineEnd - pos).TrimStart();

                // LISP: (defun
                if (lineText.StartsWith("(defun", StringComparison.OrdinalIgnoreCase))
                    result.Add(line);
                // C#: public/private/protected ... class/method/namespace
                else if (lineText.Contains("class ") || lineText.Contains("namespace ")
                    || lineText.Contains("#region") || lineText.Contains("interface "))
                    result.Add(line);

                pos = lineEnd + 1;
            }

            // 只保留最近的 3 个
            if (result.Count > 3)
                result = result.Skip(result.Count - 3).ToList();

            return result;
        }
    }
#endif // StickyScrollController

    // ════════════════════════════════════════════════════════════════════
    //  5. Merge Editor — 参考: src/vs/workbench/contrib/mergeEditor/browser/view/mergeEditor.ts
    //  VS Code 的三向合并编辑器：左 (incoming) | 中 (result) | 右 (base)
    //  本实现做一个轻量版：双列 Diff + 合并按钮
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 合并编辑器窗口。对应 VS Code 的 MergeEditor。
    /// 左侧显示 incoming 变更，右侧显示 base 内容，中间合并。
    /// </summary>
#if false // DUPLICATE MergeEditorWindow
    public sealed class MergeEditorWindow : Window
    {
        private readonly TextEditor _leftEditor;
        private readonly TextEditor _rightEditor;
        private string _baseText;
        private string _incomingText;

        /// <summary>合并结果保存事件。</summary>
        public event Action<string> OnMergeComplete;

        public MergeEditorWindow(string baseText, string incomingText, string title = "三向合并编辑器")
        {
            _baseText = baseText ?? "";
            _incomingText = incomingText ?? "";

            Title = title;
            Width = 1200;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var root = new DockPanel();

            // 工具栏
            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };

            var acceptAll = new Button
            {
                Content = "← 全部采用 Incoming",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 4, 0)
            };
            acceptAll.Click += (s, e) => { _leftEditor.Text = _incomingText; };
            bar.Children.Add(acceptAll);

            var acceptBase = new Button
            {
                Content = "全部采用 Base →",
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 4, 0)
            };
            acceptBase.Click += (s, e) => { _leftEditor.Text = _baseText; };
            bar.Children.Add(acceptBase);

            var saveBtn = new Button
            {
                Content = "✓ 完成合并",
                Padding = new Thickness(12, 2, 12, 2),
                Margin = new Thickness(8, 0, 0, 0)
            };
            saveBtn.Click += (s, e) =>
            {
                OnMergeComplete?.Invoke(_leftEditor.Text);
                Close();
            };
            bar.Children.Add(saveBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            // 双列编辑器
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 左侧：结果（可编辑）
            var leftPanel = new DockPanel();
            var leftLabel = new TextBlock
            {
                Text = "结果（可编辑）",
                Padding = new Thickness(4, 2, 4, 2),
                FontSize = 11
            };
            IdeTheme.Bind(leftLabel, TextBlock.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.ForeDim(leftLabel);
            DockPanel.SetDock(leftLabel, Dock.Top);
            leftPanel.Children.Add(leftLabel);

            _leftEditor = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                ShowLineNumbers = true,
                IsReadOnly = false
            };
            _leftEditor.Text = _baseText;
            leftPanel.Children.Add(_leftEditor);
            Grid.SetColumn(leftPanel, 0);
            grid.Children.Add(leftPanel);

            // 分隔线
            var splitter = new GridSplitter
            {
                Width = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            IdeTheme.Bind(splitter, GridSplitter.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            grid.Children.Add(splitter);

            // 右侧：Incoming（只读）
            var rightPanel = new DockPanel();
            var rightLabel = new TextBlock
            {
                Text = "Incoming（只读）",
                Padding = new Thickness(4, 2, 4, 2),
                FontSize = 11
            };
            IdeTheme.Bind(rightLabel, TextBlock.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.ForeDim(rightLabel);
            DockPanel.SetDock(rightLabel, Dock.Top);
            rightPanel.Children.Add(rightLabel);

            _rightEditor = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                ShowLineNumbers = true,
                IsReadOnly = true
            };
            _rightEditor.Text = _incomingText;
            rightPanel.Children.Add(_rightEditor);
            Grid.SetColumn(rightPanel, 2);
            grid.Children.Add(rightPanel);

            root.Children.Add(grid);
            Content = root;
        }
    }
#endif // MergeEditorWindow

    // ════════════════════════════════════════════════════════════════════
    //  6. Multi-Diff Editor — 参考: src/vs/workbench/contrib/multiDiffEditor/
    //  VS Code 的多文件差异编辑器：一次查看多个文件的变更（如 Git commit diff）。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>多文件差异项。</summary>
    public sealed class DiffEntry
    {
        public string FilePath { get; set; }
        public string OldContent { get; set; }
        public string NewContent { get; set; }
        public string Status { get; set; } // "modified" | "added" | "deleted"
    }

    /// <summary>
    /// 多文件差异编辑器窗口。对应 VS Code 的 MultiDiffEditor。
    /// 在一个窗口中展示多个文件的 diff。
    /// </summary>
#if false // DUPLICATE MultiDiffEditorWindow
    public sealed class MultiDiffEditorWindow : Window
    {
        /// <summary>创建多文件差异编辑器。</summary>
        public MultiDiffEditorWindow(List<DiffEntry> entries, string title = "多文件差异")
        {
            Title = title;
            Width = 1100;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var root = new DockPanel();

            // 工具栏
            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var summary = new TextBlock
            {
                FontSize = 12,
                Text = entries.Count + " 个文件变更"
            };
            IdeTheme.ForeDim(summary);
            toolbar.Child = summary;
            root.Children.Add(toolbar);

            // 文件列表 + diff 查看
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 文件列表
            var fileList = new ListBox { FontSize = 12 };
            IdeTheme.Bind(fileList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            IdeTheme.Bind(fileList, ListBox.ForegroundProperty, IdeTheme.PanelTextKey);

            foreach (var entry in entries)
            {
                string icon = entry.Status == "added" ? "+"
                    : entry.Status == "deleted" ? "−"
                    : "M";
                fileList.Items.Add(string.Format("{0}  {1}", icon, System.IO.Path.GetFileName(entry.FilePath)));
            }
            Grid.SetColumn(fileList, 0);
            grid.Children.Add(fileList);

            // 分隔
            var splitter = new GridSplitter { Width = 4 };
            IdeTheme.Bind(splitter, GridSplitter.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            grid.Children.Add(splitter);

            // Diff 查看器
            var diffViewer = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                ShowLineNumbers = true,
                IsReadOnly = true
            };
            IdeTheme.Bind(diffViewer, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetColumn(diffViewer, 2);
            grid.Children.Add(diffViewer);

            // 选中文件时显示 diff
            if (entries.Count > 0)
            {
                ShowDiff(diffViewer, entries[0]);
                fileList.SelectedIndex = 0;
            }
            fileList.SelectionChanged += (s, e) =>
            {
                int idx = fileList.SelectedIndex;
                if (idx >= 0 && idx < entries.Count)
                    ShowDiff(diffViewer, entries[idx]);
            };

            root.Children.Add(grid);
            Content = root;
        }

        private void ShowDiff(TextEditor viewer, DiffEntry entry)
        {
            // 简单的行级 diff
            var oldLines = (entry.OldContent ?? "").Split('\n');
            var newLines = (entry.NewContent ?? "").Split('\n');
            var result = new System.Text.StringBuilder();
            result.AppendLine("--- " + entry.FilePath + " (base)");
            result.AppendLine("+++ " + entry.FilePath + " (incoming)");
            result.AppendLine();

            // 简单逐行比较
            int maxLines = Math.Max(oldLines.Length, newLines.Length);
            for (int i = 0; i < maxLines; i++)
            {
                string oldLine = i < oldLines.Length ? oldLines[i] : "";
                string newLine = i < newLines.Length ? newLines[i] : "";

                if (oldLine == newLine)
                {
                    result.AppendLine("  " + oldLine);
                }
                else
                {
                    if (!string.IsNullOrEmpty(oldLine))
                        result.AppendLine("- " + oldLine);
                    if (!string.IsNullOrEmpty(newLine))
                        result.AppendLine("+ " + newLine);
                }
            }

            viewer.Text = result.ToString();
        }
    }
#endif // MultiDiffEditorWindow

    // ════════════════════════════════════════════════════════════════════
    //  7. Settings UI — 参考: src/vs/workbench/contrib/preferences/browser/settingsEditor2.ts
    //  VS Code 的图形化设置编辑器：左侧目录树 + 右侧设置项列表 + 搜索。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>设置项定义。</summary>
    public sealed class SettingSchema
    {
        public string Key { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string Type { get; set; } // "bool" | "string" | "int" | "enum"
        public object Default { get; set; }
        public string[] EnumValues { get; set; }
    }

    /// <summary>
    /// 设置编辑器窗口。对应 VS Code 的 SettingsEditor2。
    /// 搜索 + 分组列表展示所有注册的设置项。
    /// </summary>
#if false // DUPLICATE SettingsEditorWindow
    public sealed class SettingsEditorWindow : Window
    {
        private readonly TextBox _searchBox;
        private readonly StackPanel _settingsList;
        private readonly TextBlock _summary;

        public SettingsEditorWindow()
        {
            Title = "设置";
            Width = 900;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var root = new DockPanel();

            // 搜索栏
            var searchBorder = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(searchBorder, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(searchBorder, Dock.Top);

            _searchBox = new TextBox
            {
                FontSize = 13,
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Bind(_searchBox, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_searchBox, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _searchBox.TextChanged += (s, e) => Refresh();
            searchBorder.Child = _searchBox;
            root.Children.Add(searchBorder);

            _summary = new TextBlock { FontSize = 11, Padding = new Thickness(8, 2, 8, 2) };
            IdeTheme.ForeDim(_summary);
            DockPanel.SetDock(_summary, Dock.Top);
            root.Children.Add(_summary);

            // 设置列表
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _settingsList = new StackPanel();
            scroll.Content = _settingsList;
            root.Children.Add(scroll);

            Content = root;
            Refresh();
        }

        private void Refresh()
        {
            _settingsList.Children.Clear();
            string filter = _searchBox?.Text?.Trim() ?? "";

            var schemas = GetDefaultSchemas();
            int shown = 0;

            // 按分类分组
            var byCategory = schemas
                .Where(s => string.IsNullOrEmpty(filter)
                    || s.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    || s.Description.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    || s.Category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .GroupBy(s => s.Category)
                .OrderBy(g => g.Key);

            foreach (var group in byCategory)
            {
                // 分类标题
                var header = new TextBlock
                {
                    Text = group.Key,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(8, 8, 8, 4)
                };
                IdeTheme.Fore(header);
                _settingsList.Children.Add(header);

                foreach (var schema in group)
                {
                    _settingsList.Children.Add(CreateSettingRow(schema));
                    shown++;
                }
            }

            _summary.Text = shown + " 个设置" + (string.IsNullOrEmpty(filter) ? "" : "（搜索: " + filter + "）");
        }

        private FrameworkElement CreateSettingRow(SettingSchema schema)
        {
            var row = new Border
            {
                Padding = new Thickness(16, 4, 8, 4),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            IdeTheme.Bind(row, Border.BorderBrushProperty, IdeTheme.BorderKey);

            var panel = new DockPanel { LastChildFill = true };

            // 描述
            var desc = new TextBlock
            {
                Text = schema.Description,
                FontSize = 12,
                Opacity = 0.8
            };
            IdeTheme.ForeDim(desc);
            DockPanel.SetDock(desc, Dock.Top);
            panel.Children.Add(desc);

            // Key + 控件
            var controlPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };

            var keyLabel = new TextBlock
            {
                Text = schema.Key,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Opacity = 0.6,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(keyLabel);
            controlPanel.Children.Add(keyLabel);

            // 根据类型创建控件
            string currentVal = Views.ConfigurationService.Instance.GetValue(schema.Key, schema.Default?.ToString() ?? "");

            if (schema.Type == "bool")
            {
                var cb = new CheckBox
                {
                    IsChecked = string.Equals(currentVal, "true", StringComparison.OrdinalIgnoreCase),
                    VerticalAlignment = VerticalAlignment.Center
                };
                cb.Checked += (s, e) => Views.ConfigurationService.Instance.SetValue(schema.Key, "true");
                cb.Unchecked += (s, e) => Views.ConfigurationService.Instance.SetValue(schema.Key, "false");
                controlPanel.Children.Add(cb);
            }
            else if (schema.Type == "enum" && schema.EnumValues != null)
            {
                var combo = new ComboBox { FontSize = 12, MinWidth = 120 };
                foreach (var v in schema.EnumValues)
                    combo.Items.Add(v);
                combo.SelectedItem = currentVal;
                combo.SelectionChanged += (s, e) =>
                    Views.ConfigurationService.Instance.SetValue(schema.Key, combo.SelectedItem?.ToString());
                controlPanel.Children.Add(combo);
            }
            else
            {
                var tb = new TextBox
                {
                    Text = currentVal ?? "",
                    FontSize = 12,
                    MinWidth = 200,
                    Padding = new Thickness(4, 1, 4, 1)
                };
                tb.LostFocus += (s, e) =>
                    Views.ConfigurationService.Instance.SetValue(schema.Key, tb.Text);
                controlPanel.Children.Add(tb);
            }

            panel.Children.Add(controlPanel);
            row.Child = panel;
            return row;
        }

        /// <summary>获取默认设置 schema 列表。</summary>
        public static List<SettingSchema> GetDefaultSchemas()
        {
            return new List<SettingSchema>
            {
                new SettingSchema { Key = "editor.fontSize", Description = "编辑器字体大小", Category = "编辑器", Type = "int", Default = 13 },
                new SettingSchema { Key = "editor.fontFamily", Description = "编辑器字体族", Category = "编辑器", Type = "string", Default = "Consolas" },
                new SettingSchema { Key = "editor.wordWrap", Description = "自动换行", Category = "编辑器", Type = "bool", Default = false },
                new SettingSchema { Key = "editor.showLineNumbers", Description = "显示行号", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.minimap.enabled", Description = "启用缩略图", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.stickyScroll.enabled", Description = "启用粘性滚动", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.inlayHints.enabled", Description = "启用行内提示", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.breadcrumb.enabled", Description = "启用面包屑导航", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.smartSelect.enabled", Description = "启用智能选区扩展", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.multiCursor.enabled", Description = "启用多光标", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.tabSize", Description = "Tab 缩进大小", Category = "编辑器", Type = "int", Default = 4 },
                new SettingSchema { Key = "editor.insertSpaces", Description = "用空格代替 Tab", Category = "编辑器", Type = "bool", Default = true },
                new SettingSchema { Key = "editor.renderWhitespace", Description = "显示空白字符", Category = "编辑器", Type = "enum", Default = "none", EnumValues = new[] { "none", "boundary", "all" } },
                new SettingSchema { Key = "ai.enableInlineChat", Description = "启用内联 AI 对话 (Ctrl+I)", Category = "AI", Type = "bool", Default = true },
                new SettingSchema { Key = "ai.model", Description = "AI 模型", Category = "AI", Type = "enum", Default = "gpt-4", EnumValues = new[] { "gpt-4", "gpt-3.5-turbo", "claude-3", "local" } },
                new SettingSchema { Key = "ai.apiKey", Description = "AI API Key", Category = "AI", Type = "string", Default = "" },
                new SettingSchema { Key = "ai.maxTokens", Description = "AI 最大 Token 数", Category = "AI", Type = "int", Default = 4096 },
                new SettingSchema { Key = "terminal.fontSize", Description = "终端字体大小", Category = "终端", Type = "int", Default = 13 },
                new SettingSchema { Key = "terminal.fontFamily", Description = "终端字体族", Category = "终端", Type = "string", Default = "Consolas" },
                new SettingSchema { Key = "terminal.scrollback", Description = "终端回滚行数", Category = "终端", Type = "int", Default = 1000 },
                new SettingSchema { Key = "workbench.colorTheme", Description = "颜色主题", Category = "外观", Type = "enum", Default = "Dark+", EnumValues = new[] { "Dark+", "Light+", "High Contrast" } },
                new SettingSchema { Key = "workbench.sideBarLocation", Description = "侧边栏位置", Category = "外观", Type = "enum", Default = "left", EnumValues = new[] { "left", "right" } },
                new SettingSchema { Key = "workbench.panelLocation", Description = "面板位置", Category = "外观", Type = "enum", Default = "bottom", EnumValues = new[] { "bottom", "right" } },
                new SettingSchema { Key = "files.autoSave", Description = "自动保存", Category = "文件", Type = "enum", Default = "off", EnumValues = new[] { "off", "afterDelay", "onFocusChange" } },
                new SettingSchema { Key = "files.exclude", Description = "文件排除模式", Category = "文件", Type = "string", Default = "**/node_modules/**" },
                new SettingSchema { Key = "search.useIgnoreCase", Description = "搜索忽略大小写", Category = "搜索", Type = "bool", Default = true },
                new SettingSchema { Key = "search.useRegex", Description = "搜索使用正则表达式", Category = "搜索", Type = "bool", Default = false },
            };
        }
    }
#endif // SettingsEditorWindow

    // ════════════════════════════════════════════════════════════════════
    //  8. Keybindings Editor — 参考: src/vs/workbench/contrib/preferences/browser/keybindingsEditor.ts
    //  VS Code 的快捷键编辑器：搜索、修改、重置、添加快捷键绑定。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>快捷键项定义。</summary>
    public sealed class KeybindingEntry
    {
        public string Command { get; set; }
        public string Description { get; set; }
        public string Keybinding { get; set; }
        public string When { get; set; } // 条件表达式
        public string Source { get; set; } // "default" | "user"
    }

    /// <summary>
    /// 快捷键编辑器窗口。对应 VS Code 的 KeybindingsEditor。
    /// 搜索 + 列表展示所有快捷键绑定，支持修改和重置。
    /// </summary>
#if false // DUPLICATE KeybindingsEditorWindow
    public sealed class KeybindingsEditorWindow : Window
    {
        private readonly TextBox _searchBox;
        private readonly StackPanel _bindingsList;
        private readonly TextBlock _summary;
        private readonly List<KeybindingEntry> _allBindings;

        public KeybindingsEditorWindow()
        {
            Title = "快捷键设置";
            Width = 900;
            Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            _allBindings = GetDefaultKeybindings();

            var root = new DockPanel();

            // 搜索栏
            var searchBorder = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(searchBorder, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(searchBorder, Dock.Top);

            _searchBox = new TextBox
            {
                FontSize = 13,
                Padding = new Thickness(8, 4, 8, 4)
            };
            IdeTheme.Bind(_searchBox, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_searchBox, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _searchBox.TextChanged += (s, e) => Refresh();
            searchBorder.Child = _searchBox;
            root.Children.Add(searchBorder);

            _summary = new TextBlock { FontSize = 11, Padding = new Thickness(8, 2, 8, 2) };
            IdeTheme.ForeDim(_summary);
            DockPanel.SetDock(_summary, Dock.Top);
            root.Children.Add(_summary);

            // 列表
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            _bindingsList = new StackPanel();
            scroll.Content = _bindingsList;
            root.Children.Add(scroll);

            Content = root;
            Refresh();
        }

        private void Refresh()
        {
            _bindingsList.Children.Clear();
            string filter = _searchBox?.Text?.Trim() ?? "";

            // 表头
            var header = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(header, Border.BackgroundProperty, IdeTheme.SectionKey);
            var headerPanel = new Grid();
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

            var h1 = new TextBlock { Text = "快捷键", FontSize = 11, FontWeight = FontWeights.Bold };
            var h2 = new TextBlock { Text = "命令", FontSize = 11, FontWeight = FontWeights.Bold };
            var h3 = new TextBlock { Text = "说明", FontSize = 11, FontWeight = FontWeights.Bold };
            var h4 = new TextBlock { Text = "来源", FontSize = 11, FontWeight = FontWeights.Bold };
            IdeTheme.ForeDim(h1); IdeTheme.ForeDim(h2); IdeTheme.ForeDim(h3); IdeTheme.ForeDim(h4);
            Grid.SetColumn(h1, 0); Grid.SetColumn(h2, 1); Grid.SetColumn(h3, 2); Grid.SetColumn(h4, 3);
            headerPanel.Children.Add(h1); headerPanel.Children.Add(h2);
            headerPanel.Children.Add(h3); headerPanel.Children.Add(h4);
            header.Child = headerPanel;
            _bindingsList.Children.Add(header);

            int shown = 0;
            foreach (var entry in _allBindings)
            {
                if (!string.IsNullOrEmpty(filter))
                {
                    bool match = entry.Command.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        || entry.Description.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        || entry.Keybinding.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match) continue;
                }

                _bindingsList.Children.Add(CreateBindingRow(entry));
                shown++;
            }

            _summary.Text = shown + " 个快捷键" + (string.IsNullOrEmpty(filter) ? "" : "（搜索: " + filter + "）");
        }

        private FrameworkElement CreateBindingRow(KeybindingEntry entry)
        {
            var row = new Border
            {
                Padding = new Thickness(8, 3, 8, 3),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            IdeTheme.Bind(row, Border.BorderBrushProperty, IdeTheme.BorderKey);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

            // 快捷键
            var keyLabel = new Border
            {
                Padding = new Thickness(4, 1, 4, 1),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            IdeTheme.Bind(keyLabel, Border.BackgroundProperty, IdeTheme.SectionKey);
            var keyText = new TextBlock
            {
                Text = entry.Keybinding ?? "—",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11
            };
            IdeTheme.Fore(keyText);
            keyLabel.Child = keyText;
            Grid.SetColumn(keyLabel, 0);
            grid.Children.Add(keyLabel);

            // 命令
            var cmd = new TextBlock
            {
                Text = entry.Command,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Opacity = 0.8
            };
            IdeTheme.Fore(cmd);
            Grid.SetColumn(cmd, 1);
            grid.Children.Add(cmd);

            // 说明
            var desc = new TextBlock
            {
                Text = entry.Description,
                FontSize = 11,
                Opacity = 0.7
            };
            IdeTheme.ForeDim(desc);
            Grid.SetColumn(desc, 2);
            grid.Children.Add(desc);

            // 来源
            var src = new TextBlock
            {
                Text = entry.Source,
                FontSize = 10,
                Opacity = 0.5,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            IdeTheme.ForeDim(src);
            Grid.SetColumn(src, 3);
            grid.Children.Add(src);

            row.Child = grid;
            return row;
        }

        /// <summary>获取默认快捷键列表。</summary>
        public static List<KeybindingEntry> GetDefaultKeybindings()
        {
            return new List<KeybindingEntry>
            {
                new KeybindingEntry { Command = "editor.action.copy", Description = "复制选中内容", Keybinding = "Ctrl+C", Source = "default" },
                new KeybindingEntry { Command = "editor.action.paste", Description = "粘贴", Keybinding = "Ctrl+V", Source = "default" },
                new KeybindingEntry { Command = "editor.action.cut", Description = "剪切", Keybinding = "Ctrl+X", Source = "default" },
                new KeybindingEntry { Command = "editor.action.undo", Description = "撤销", Keybinding = "Ctrl+Z", Source = "default" },
                new KeybindingEntry { Command = "editor.action.redo", Description = "重做", Keybinding = "Ctrl+Y", Source = "default" },
                new KeybindingEntry { Command = "editor.action.selectAll", Description = "全选", Keybinding = "Ctrl+A", Source = "default" },
                new KeybindingEntry { Command = "editor.action.find", Description = "查找", Keybinding = "Ctrl+F", Source = "default" },
                new KeybindingEntry { Command = "editor.action.replace", Description = "替换", Keybinding = "Ctrl+H", Source = "default" },
                new KeybindingEntry { Command = "editor.action.gotoLine", Description = "跳转到行", Keybinding = "Ctrl+G", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.quickOpen", Description = "快速打开文件", Keybinding = "Ctrl+P", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.showCommands", Description = "显示命令面板", Keybinding = "Ctrl+Shift+P", Source = "default" },
                new KeybindingEntry { Command = "editor.action.commentLine", Description = "注释/取消注释行", Keybinding = "Ctrl+/", Source = "default" },
                new KeybindingEntry { Command = "editor.action.formatDocument", Description = "格式化文档", Keybinding = "Shift+Alt+F", Source = "default" },
                new KeybindingEntry { Command = "editor.action.smartSelect.expand", Description = "扩展选区", Keybinding = "Shift+Alt+→", Source = "default" },
                new KeybindingEntry { Command = "editor.action.smartSelect.shrink", Description = "收缩选区", Keybinding = "Shift+Alt+←", Source = "default" },
                new KeybindingEntry { Command = "editor.action.multiCursor.add", Description = "添加多光标", Keybinding = "Ctrl+D", Source = "default" },
                new KeybindingEntry { Command = "editor.action.multiCursor.selectAll", Description = "全选匹配", Keybinding = "Ctrl+Shift+L", Source = "default" },
                new KeybindingEntry { Command = "editor.action.multiCursor.addAbove", Description = "向上添加光标", Keybinding = "Ctrl+Alt+↑", Source = "default" },
                new KeybindingEntry { Command = "editor.action.multiCursor.addBelow", Description = "向下添加光标", Keybinding = "Ctrl+Alt+↓", Source = "default" },
                new KeybindingEntry { Command = "ai.inlineChat", Description = "内联 AI 对话", Keybinding = "Ctrl+I", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.terminal.toggleTerminal", Description = "切换终端", Keybinding = "Ctrl+`", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.problems.toggle", Description = "切换问题面板", Keybinding = "Ctrl+Shift+M", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.settings", Description = "打开设置", Keybinding = "Ctrl+,", Source = "default" },
                new KeybindingEntry { Command = "workbench.action.keybindings", Description = "打开快捷键设置", Keybinding = "Ctrl+K Ctrl+S", Source = "default" },
                new KeybindingEntry { Command = "editor.action.toggleWordWrap", Description = "切换自动换行", Keybinding = "Alt+Z", Source = "default" },
                new KeybindingEntry { Command = "editor.action.toggleMinimap", Description = "切换缩略图", Keybinding = "Ctrl+K Ctrl+M", Source = "default" },
                new KeybindingEntry { Command = "editor.action.openMergeEditor", Description = "打开合并编辑器", Keybinding = "Ctrl+Shift+M", Source = "user" },
                new KeybindingEntry { Command = "editor.action.goToDefinition", Description = "跳转到定义", Keybinding = "F12", Source = "default" },
                new KeybindingEntry { Command = "editor.action.goToDeclaration", Description = "跳转到声明", Keybinding = "Ctrl+F12", Source = "default" },
                new KeybindingEntry { Command = "editor.action.peekDefinition", Description = "窥探定义", Keybinding = "Alt+F12", Source = "default" },
                new KeybindingEntry { Command = "editor.action.rename", Description = "重命名符号", Keybinding = "F2", Source = "default" },
                new KeybindingEntry { Command = "editor.action.formatSelection", Description = "格式化选区", Keybinding = "Ctrl+K Ctrl+F", Source = "default" },
                new KeybindingEntry { Command = "editor.action.fold", Description = "折叠", Keybinding = "Ctrl+Shift+[", Source = "default" },
                new KeybindingEntry { Command = "editor.action.unfold", Description = "展开", Keybinding = "Ctrl+Shift+]", Source = "default" },
                new KeybindingEntry { Command = "editor.action.foldAll", Description = "全部折叠", Keybinding = "Ctrl+K Ctrl+0", Source = "default" },
                new KeybindingEntry { Command = "editor.action.unfoldAll", Description = "全部展开", Keybinding = "Ctrl+K Ctrl+J", Source = "default" },
            };
        }
    }
#endif // KeybindingsEditorWindow
}
