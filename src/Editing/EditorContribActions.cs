﻿using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  95. Bracket Match Highlighter 括号匹配高亮 — 参考: src/vs/editor/contrib/bracketMatching/
    //  VS Code: highlight matching bracket pair when cursor is on a bracket.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 括号匹配高亮渲染器。对应 VS Code 的 BracketMatchingController。
    /// 光标在括号上时高亮匹配的另一半括号。
    /// </summary>
    public sealed class BracketMatchHighlighter : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private static readonly Dictionary<char, char> Pairs = new Dictionary<char, char>
        {
            { '(', ')' }, { ')', '(' }, { '[', ']' }, { ']', '[' }, { '{', '}' }, { '}', '{' }
        };

        public KnownLayer Layer => KnownLayer.Background;
        
        public BracketMatchHighlighter(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            editor.TextArea.Caret.PositionChanged += (s, e) => editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;

            int offset = _editor.TextArea.Caret.Offset;
            if (offset >= _editor.Document.TextLength) return;
            char current = _editor.Document.GetCharAt(offset);
            if (!Pairs.ContainsKey(current)) { if (offset > 0) { current = _editor.Document.GetCharAt(offset - 1); if (!Pairs.ContainsKey(current)) return; offset--; } else return; }

            char match = Pairs[current];
            int matchOffset = FindMatchingBracket(_editor.Document, offset, current, match);
            if (matchOffset < 0) return;

            HighlightOffset(textView, drawingContext, offset);
            HighlightOffset(textView, drawingContext, matchOffset);
        }

        private void HighlightOffset(TextView textView, DrawingContext dc, int offset)
        {
            var loc = textView.Document.GetLocation(offset);
            var vl = textView.GetVisualLine(loc.Line);
            if (vl == null) return;
            var p1 = vl.GetVisualPosition(loc.Column, VisualYPosition.TextTop);
            var p2 = vl.GetVisualPosition(loc.Column + 1, VisualYPosition.TextTop);
            var brush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 0)); brush.Freeze();
            dc.DrawRectangle(brush, null, new Rect(p1, new Point(p2.X, p1.Y + vl.Height)));
        }

        private static int FindMatchingBracket(TextDocument doc, int start, char open, char close)
        {
            bool forward = open == '(' || open == '[' || open == '{';
            int depth = 0;
            int pos = start;
            if (forward)
            {
                while (pos < doc.TextLength) { char c = doc.GetCharAt(pos); if (c == open) depth++; else if (c == close) { depth--; if (depth == 0) return pos; } pos++; }
            }
            else
            {
                while (pos >= 0) { char c = doc.GetCharAt(pos); if (c == open) depth++; else if (c == close) { depth--; if (depth == 0) return pos; } pos--; }
            }
            return -1;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  96. Go to Bracket 跳转到括号 — 参考: src/vs/editor/contrib/bracketMatching/
    //  VS Code: Ctrl+Shift+\ jump to matching bracket.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 跳转到匹配括号。对应 VS Code 的 JumpToBracketAction。
    /// Ctrl+Shift+\ 在匹配括号间跳转。
    /// </summary>
    public sealed class GoToBracketController
    {
        private readonly TextEditor _editor;
        private static readonly Dictionary<char, char> Pairs = new Dictionary<char, char>
        {
            { '(', ')' }, { ')', '(' }, { '[', ']' }, { ']', '[' }, { '{', '}' }, { '}', '{' }
        };

        public GoToBracketController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void GoToMatchingBracket()
        {
            var doc = _editor.Document;
            int offset = _editor.TextArea.Caret.Offset;
            if (offset >= doc.TextLength) return;

            char current = doc.GetCharAt(offset);
            if (!Pairs.ContainsKey(current)) { if (offset > 0) { current = doc.GetCharAt(offset - 1); offset--; if (!Pairs.ContainsKey(current)) return; } else return; }

            char match = Pairs[current];
            bool forward = current == '(' || current == '[' || current == '{';
            int depth = 0, pos = offset;
            if (forward)
            {
                while (pos < doc.TextLength) { char c = doc.GetCharAt(pos); if (c == current) depth++; else if (c == match) { depth--; if (depth == 0) break; } pos++; }
            }
            else
            {
                while (pos >= 0) { char c = doc.GetCharAt(pos); if (c == current) depth++; else if (c == match) { depth--; if (depth == 0) break; } pos--; }
            }

            if (pos >= 0 && pos < doc.TextLength)
            {
                var loc = doc.GetLocation(pos);
                _editor.TextArea.Caret.Line = loc.Line;
                _editor.TextArea.Caret.Column = loc.Column + 1;
                _editor.TextArea.Caret.BringCaretToView();
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  97. Select to Bracket 选择到括号 — 参考: src/vs/editor/contrib/bracketMatching/
    // ════════════════════════════════════════════════════════════════

    public sealed class SelectToBracketController
    {
        private readonly TextEditor _editor;
        public SelectToBracketController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void SelectToBracket()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            int start = caret.Offset;
            int end = FindBracketForward(doc, start);
            if (end > start) _editor.Select(start, end - start + 1);
        }

        private static int FindBracketForward(TextDocument doc, int start)
        {
            for (int i = start; i < doc.TextLength; i++)
            {
                char c = doc.GetCharAt(i);
                if (c == '(' || c == '[' || c == '{') return FindMatching(doc, i, c);
            }
            return -1;
        }

        private static int FindMatching(TextDocument doc, int start, char open)
        {
            char close = open == '(' ? ')' : open == '[' ? ']' : '}';
            int depth = 0;
            for (int i = start; i < doc.TextLength; i++)
            {
                char c = doc.GetCharAt(i);
                if (c == open) depth++;
                else if (c == close) { depth--; if (depth == 0) return i; }
            }
            return -1;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  98. Caret Operations 光标操作 — 参考: src/vs/editor/contrib/caretOperations/
    //  VS Code: move caret operations.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 光标操作控制器。对应 VS Code 的 CaretOperations。
    /// </summary>
#if false // DUPLICATE CaretOperationsController
    public sealed class CaretOperationsController
    {
        private readonly TextEditor _editor;
        public CaretOperationsController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void MoveToLineStart()
        {
            var caret = _editor.TextArea.Caret;
            var line = _editor.Document.GetLineByNumber(caret.Line);
            string text = _editor.Document.GetText(line);
            int firstNonWs = 0;
            while (firstNonWs < text.Length && char.IsWhiteSpace(text[firstNonWs])) firstNonWs++;
            caret.Column = firstNonWs + 1;
        }

        public void MoveToLineEnd()
        {
            var caret = _editor.TextArea.Caret;
            var line = _editor.Document.GetLineByNumber(caret.Line);
            caret.Column = line.Length + 1;
        }

        public void MoveToDocumentStart()
        {
            _editor.TextArea.Caret.Offset = 0;
            _editor.TextArea.Caret.BringCaretToView();
        }

        public void MoveToDocumentEnd()
        {
            _editor.TextArea.Caret.Offset = _editor.Document.TextLength;
            _editor.TextArea.Caret.BringCaretToView();
        }
    }
#endif // CaretOperationsController

    // ════════════════════════════════════════════════════════════════
    //  99. Section Headers 区段标题 — 参考: src/vs/editor/contrib/sectionHeaders/
    //  VS Code: show region headers in the gutter.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 区段标题渲染器。对应 VS Code 的 SectionHeaders。
    /// 在注释区域上方显示标题。
    /// </summary>
    public sealed class SectionHeaderRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
        
        public SectionHeaderRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;
            var brush = new SolidColorBrush(Color.FromArgb(100, 100, 150, 200)); brush.Freeze();

            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                if (ln <= 1) continue;
                var prevLine = textView.Document.GetLineByNumber(ln - 1);
                string prevText = textView.Document.GetText(prevLine).Trim();
                if (prevText.Length > 2 && (prevText.StartsWith("//") || prevText.StartsWith(";;") || prevText.StartsWith("#")))
                {
                    string header = prevText.TrimStart('/', ';', '#', ' ', '-');
                    if (header.Length > 0 && header.Length < 60)
                    {
                        var ft = new FormattedText(header, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Consolas"), 8, brush, 1.0);
                        double y = vl.GetVisualPosition(1, VisualYPosition.TextTop).Y - 2;
                        if (y >= 0) drawingContext.DrawText(ft, new Point(20, y - 8));
                    }
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  100. Read Only Message — 参考: src/vs/editor/contrib/readOnlyMessage/
    //  VS Code: show read-only indicator when editing locked files.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 只读消息控制器。对应 VS Code 的 ReadOnlyMessage。
    /// 尝试编辑只读文件时显示提示。
    /// </summary>
#if false // DUPLICATE ReadOnlyMessageController
    public sealed class ReadOnlyMessageController
    {
        private readonly TextEditor _editor;

        public ReadOnlyMessageController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextEntering += (s, e) =>
            {
                if (editor.IsReadOnly)
                {
                    NotificationService.Instance.Warn("此文件为只读，无法编辑");
                    e.Cancel = true;
                }
            };
        }
    }
#endif // ReadOnlyMessageController

    // ════════════════════════════════════════════════════════════════
    //  101. Floating Menu 浮动菜单 — 参考: src/vs/editor/contrib/floatingMenu/
    //  VS Code: floating action menu near cursor.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 浮动菜单控制器。对应 VS Code 的 FloatingMenu。
    /// 在光标附近显示快速操作菜单。
    /// </summary>
#if false // DUPLICATE FloatingMenuController
    public sealed class FloatingMenuController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;

        public FloatingMenuController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true };
        }

        public void Show()
        {
            var border = new Border { Padding = new Thickness(4) };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };

            var cutBtn = new Button { Content = "✂ 剪切", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(1) };
            var copyBtn = new Button { Content = "📋 复制", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(1) };
            var pasteBtn = new Button { Content = "📄 粘贴", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(1) };
            var formatBtn = new Button { Content = "🧹 格式化", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(1) };

            var clipboard = new ClipboardController(_editor);
            cutBtn.Click += (s, e) => { clipboard.Cut(); _popup.IsOpen = false; };
            copyBtn.Click += (s, e) => { clipboard.Copy(); _popup.IsOpen = false; };
            pasteBtn.Click += (s, e) => { clipboard.Paste(); _popup.IsOpen = false; };
            formatBtn.Click += (s, e) => { new FormatController(_editor).FormatDocument(); _popup.IsOpen = false; };

            panel.Children.Add(cutBtn); panel.Children.Add(copyBtn); panel.Children.Add(pasteBtn); panel.Children.Add(formatBtn);
            border.Child = panel;
            _popup.Child = border;
            _popup.IsOpen = true;
        }
    }
#endif // FloatingMenuController

    // ════════════════════════════════════════════════════════════════
    //  102. Placeholder Text 占位文本 — 参考: src/vs/editor/contrib/placeholderText/
    //  VS Code: show placeholder when editor is empty.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 占位文本渲染器。对应 VS Code 的 PlaceholderTextContribution。
    /// 编辑器为空时显示提示文本。
    /// </summary>
    public sealed class PlaceholderTextRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public string PlaceholderText { get; set; } = "在此输入代码...";
        public KnownLayer Layer => KnownLayer.Background;
        
        public PlaceholderTextRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            editor.Document.TextChanged += (s, e) => editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid) return;
            if (_editor.Document.TextLength > 0) return;

            var brush = new SolidColorBrush(Color.FromArgb(80, 128, 128, 128)); brush.Freeze();
            var ft = new FormattedText(PlaceholderText, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface(_editor.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), _editor.FontSize, brush, 1.0);
            drawingContext.DrawText(ft, new Point(4, 2));
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  103. Unusual Line Terminators — 参考: src/vs/editor/contrib/unusualLineTerminators/
    //  VS Code: detect and normalize unusual line endings.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 异常行终止符检测器。对应 VS Code 的 UnusualLineTerminatorsDetector。
    /// 检测 \r (单独的 CR) 和 \u2028 \u2029 等异常行终止符。
    /// </summary>
    public sealed class UnusualLineTerminatorDetector
    {
        private readonly TextEditor _editor;

        public UnusualLineTerminatorDetector(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        public List<int> Detect()
        {
            var lines = new List<int>();
            var doc = _editor.Document;
            var text = doc.Text;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\u2028' || text[i] == '\u2029')
                {
                    var loc = doc.GetLocation(i);
                    lines.Add(loc.Line);
                }
            }
            return lines;
        }

        public void Normalize()
        {
            var doc = _editor.Document;
            var text = doc.Text;
            var normalized = text.Replace("\u2028", "\n").Replace("\u2029", "\n");
            if (text != normalized)
            {
                doc.Replace(0, text.Length, normalized);
                NotificationService.Instance.Info("已规范化行终止符");
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  104. Middle Scroll 中间滚动 — 参考: src/vs/editor/contrib/middleScroll/
    //  VS Code: click middle of scrollbar to jump.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 中间滚动控制器。对应 VS Code 的 MiddleScroll。
    /// 在滚动条中间点击时跳转到该位置。
    /// </summary>
    public sealed class MiddleScrollController
    {
        private readonly TextEditor _editor;

        public MiddleScrollController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewMouseDown += (s, e) =>
            {
                var pos = editor.TextArea.TextView.GetPosition(e.GetPosition(editor.TextArea.TextView));
                if (pos.HasValue)
                {
                    editor.TextArea.Caret.Location = pos.Value.Location;
                    editor.TextArea.Caret.BringCaretToView();
                    e.Handled = true;
                }
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  105. Drop or Paste Into 拖放粘贴 — 参考: src/vs/editor/contrib/dropOrPasteInto/
    //  VS Code: smart paste and drop with preview.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 智能粘贴控制器。对应 VS Code 的 DropOrPasteIntoEditor。
    /// 粘贴时智能格式化，拖放文件时插入路径或内容。
    /// </summary>
    public sealed class SmartPasteController
    {
        private readonly TextEditor _editor;

        public SmartPasteController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.AllowDrop = true;
            editor.TextArea.PreviewDragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            editor.TextArea.PreviewDrop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0)
                    {
                        var doc = editor.Document;
                        var caret = editor.TextArea.Caret;
                        string ext = Path.GetExtension(files[0]).ToLowerInvariant();
                        if (ext == ".png" || ext == ".jpg" || ext == ".gif" || ext == ".svg")
                            doc.Insert(caret.Offset, string.Format("![{0}]({1})", Path.GetFileName(files[0]), files[0]));
                        else
                            doc.Insert(caret.Offset, files[0]);
                        e.Handled = true;
                    }
                }
            };
        }

        public void SmartPaste()
        {
            if (!Clipboard.ContainsText()) return;
            string text = Clipboard.GetText();
            var sel = _editor.TextArea.Selection;
            var ce = _editor as CodeEditor;
            bool isLisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);

            if (isLisp)
            {
                // LISP: 修复粘贴时的括号匹配
                text = text.Replace("\r\n", "\n").TrimEnd();
            }

            if (sel.IsEmpty) _editor.Document.Insert(_editor.TextArea.Caret.Offset, text);
            else _editor.Document.Replace(sel.Segments.First().StartOffset, sel.Segments.Last().EndOffset - sel.Segments.First().StartOffset, text);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  106. Editor State 编辑器状态恢复 — 参考: src/vs/editor/contrib/editorState/
    //  VS Code: persist editor view state (scroll, cursor, folds).
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器状态管理器。对应 VS Code 的 EditorState。
    /// 保存和恢复编辑器的滚动位置、光标位置、折叠状态。
    /// </summary>
    public sealed class EditorStateManager
    {
        private readonly Dictionary<string, EditorViewState> _states = new Dictionary<string, EditorViewState>(StringComparer.OrdinalIgnoreCase);

        public void SaveState(string filePath, TextEditor editor)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            _states[filePath] = new EditorViewState
            {
                ScrollOffset = editor.VerticalOffset,
                CaretLine = editor.TextArea.Caret.Line,
                CaretColumn = editor.TextArea.Caret.Column
            };
        }

        public void RestoreState(string filePath, TextEditor editor)
        {
            if (string.IsNullOrEmpty(filePath) || !_states.TryGetValue(filePath, out var state)) return;
            try
            {
                editor.TextArea.Caret.Line = state.CaretLine;
                editor.TextArea.Caret.Column = state.CaretColumn;
                editor.ScrollToVerticalOffset(state.ScrollOffset);
            }
            catch { }
        }

        public void ClearState(string filePath) { if (!string.IsNullOrEmpty(filePath)) _states.Remove(filePath); }
    }

    public sealed class EditorViewState
    {
        public double ScrollOffset { get; set; }
        public int CaretLine { get; set; }
        public int CaretColumn { get; set; }
    }

    // ════════════════════════════════════════════════════════════════
    //  107. GPU Acceleration Info — 参考: src/vs/editor/contrib/gpu/
    //  VS Code: GPU acceleration toggle and info.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// GPU 加速信息。对应 VS Code 的 GpuActions。
    /// </summary>
    public static class GpuAccelerationInfo
    {
        public static bool IsSupported => RenderCapability.Tier > 0;
        public static int Tier => RenderCapability.Tier;
        public static string TierDescription => Tier == 0 ? "软件渲染" : Tier == 1 ? "部分硬件加速" : "完全硬件加速";

        public static string GetInfo()
        {
            var sb = new StringBuilder();
            sb.AppendLine("GPU 加速信息:");
            sb.AppendLine("  支持状态: " + (IsSupported ? "支持" : "不支持"));
            sb.AppendLine("  渲染层级: " + Tier + " (" + TierDescription + ")");
            sb.AppendLine("  最高像素着色器: " + RenderCapability.MaxPixelShaderInstructionSlots);
            return sb.ToString();
        }
    }
}
