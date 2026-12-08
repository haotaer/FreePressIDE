﻿﻿﻿using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // 42. Rename 重构 — 参考: contrib/rename/
    public sealed class RenameController
    {
        private readonly TextEditor _editor;
        public RenameController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void Trigger()
        {
            if (_editor?.Document == null) return;
            string word = GetSymbolAtCaret();
            if (string.IsNullOrEmpty(word)) return;

            var popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = _editor.TextArea, StaysOpen = false, AllowsTransparency = true };
            var panel = new StackPanel();
            var border = new Border { Padding = new Thickness(4) };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);

            var input = new TextBox { Text = word, FontSize = 12, MinWidth = 200, Padding = new Thickness(4), BorderThickness = new Thickness(1) };
            IdeTheme.Bind(input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            panel.Children.Add(input);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            var okBtn = new Button { Content = "替换全部", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var cancelBtn = new Button { Content = "取消", Padding = new Thickness(8, 2, 8, 2) };
            btnPanel.Children.Add(okBtn); btnPanel.Children.Add(cancelBtn);
            panel.Children.Add(btnPanel);
            border.Child = panel;
            popup.Child = border;
            popup.IsOpen = true;
            input.Focus(); input.SelectAll();

            okBtn.Click += (s, e) => { string n = input.Text.Trim(); popup.IsOpen = false; if (!string.IsNullOrEmpty(n) && n != word) RenameSymbol(word, n); };
            cancelBtn.Click += (s, e) => popup.IsOpen = false;
            input.KeyDown += (s, e) => { if (e.Key == Key.Enter) okBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); if (e.Key == Key.Escape) popup.IsOpen = false; };
        }

        private void RenameSymbol(string oldName, string newName)
        {
            var doc = _editor.Document;
            var text = doc.Text;
            int idx = 0, count = 0;
            while ((idx = text.IndexOf(oldName, idx, StringComparison.Ordinal)) >= 0)
            {
                int end = idx + oldName.Length;
                bool l = idx == 0 || !IsSym(text[idx - 1]);
                bool r = end >= text.Length || !IsSym(text[end]);
                if (l && r) { doc.Replace(idx, oldName.Length, newName); text = doc.Text; count++; }
                idx += newName.Length;
            }
            NotificationService.Instance.Info(string.Format("已替换 {0} 处 \"{1}\" -> \"{2}\"", count, oldName, newName));
        }

        private static bool IsSym(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
        private string GetSymbolAtCaret()
        {
            var doc = _editor.Document;
            int o = _editor.TextArea.Caret.Offset, s = o, e = o;
            while (s > 0 && IsSym(doc.GetCharAt(s - 1))) s--;
            while (e < doc.TextLength && IsSym(doc.GetCharAt(e))) e++;
            return s >= e ? null : doc.GetText(s, e - s);
        }
    }

    // 43. Format Document — 参考: contrib/format/
    public sealed class FormatController
    {
        private readonly TextEditor _editor;
        public FormatController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void FormatDocument()
        {
            if (_editor?.Document == null) return;
            var doc = _editor.Document;
            int n = doc.LineCount;
            doc.BeginUpdate();
            try
            {
                for (int i = 1; i <= n; i++)
                {
                    var line = doc.GetLineByNumber(i);
                    string t = doc.GetText(line);
                    string tr = t.TrimEnd();
                    if (tr != t) doc.Replace(line.Offset, t.Length, tr);
                    if (tr.Contains("\t")) { string ex = tr.Replace("\t", "    "); doc.Replace(line.Offset, tr.Length, ex); }
                }
                var last = doc.GetLineByNumber(n);
                if (!string.IsNullOrEmpty(doc.GetText(last).TrimEnd())) doc.Insert(doc.TextLength, "\n");
            }
            finally { doc.EndUpdate(); }
            NotificationService.Instance.Info("文档已格式化");
        }

        public void FormatSelection()
        {
            if (_editor?.Document == null) return;
            var sel = _editor.TextArea.Selection;
            if (sel.IsEmpty) { FormatDocument(); return; }
            var doc = _editor.Document;
            int s = doc.GetLineByOffset(sel.Segments.First().StartOffset).LineNumber;
            int e = doc.GetLineByOffset(sel.Segments.Last().EndOffset).LineNumber;
            doc.BeginUpdate();
            try
            {
                for (int i = s; i <= e; i++)
                {
                    var line = doc.GetLineByNumber(i);
                    string t = doc.GetText(line), tr = t.TrimEnd();
                    if (tr != t) doc.Replace(line.Offset, t.Length, tr);
                }
            }
            finally { doc.EndUpdate(); }
        }
    }

    // 44. Go to Symbol — 参考: contrib/gotoSymbol/


    // 45. Editor Zoom — 参考: contrib/fontZoom/

    // 46. Column Selection — 参考: contrib/lineSelection/
    public sealed class ColumnSelectionController
    {
        private readonly TextEditor _editor;
        public ColumnSelectionController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }
        public void AddColumnUp() { var a = _editor.TextArea; var c = a.Caret; if (c.Line <= 1) return; a.Selection = Selection.Create(a, c.Offset - c.Column, c.Offset); }
        public void AddColumnDown() { var a = _editor.TextArea; var c = a.Caret; if (c.Line >= _editor.Document.LineCount) return; a.Selection = Selection.Create(a, c.Offset, c.Offset + c.Column); }
    }

    // 47. Indent Guides — 参考: contrib/folding/ IndentGuidesOverlay
    public sealed class IndentGuidesRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
                public IndentGuidesRenderer(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); editor.TextArea.TextView.BackgroundRenderers.Add(this); }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(30, 128, 128, 128)), 1);
            pen.DashStyle = new DashStyle(new double[] { 2, 4 }, 0); pen.Freeze();
            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                var dl = textView.Document.GetLineByNumber(ln);
                string t = textView.Document.GetText(dl);
                int indent = 0;
                foreach (char c in t) { if (c == ' ') indent++; else if (c == '\t') indent += 4; else break; }
                indent /= 4;
                for (int lv = 1; lv <= indent; lv++)
                {
                    double x = vl.GetVisualPosition(lv * 4 + 1, VisualYPosition.TextTop).X;
                    double yT = vl.GetVisualPosition(1, VisualYPosition.TextTop).Y;
                    double yB = yT + vl.Height;
                    drawingContext.DrawLine(pen, new Point(x - 2, yT), new Point(x - 2, yB));
                }
            }
        }
    }

    // 48. Code Lens — 参考: contrib/codelens/
    public sealed class CodeLensRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<(int line, string text)> _lenses = new List<(int, string)>();
        public KnownLayer Layer => KnownLayer.Background;
        
        public CodeLensRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => { timer.Stop(); UpdateLenses(); }; timer.Start();
            editor.Document.TextChanged += (s, e) => { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; t.Tick += (s2, e2) => { t.Stop(); UpdateLenses(); }; t.Start(); };
        }

        private void UpdateLenses()
        {
            _lenses.Clear();
            if (_editor?.Document == null) return;
            var nav = new SymbolNavigator(_editor); var symbols = nav.GetSymbols();
            var text = _editor.Document.Text;
            foreach (var sym in symbols)
            {
                int cnt = 0, idx = 0;
                while ((idx = text.IndexOf(sym.Name, idx, StringComparison.Ordinal)) >= 0) { cnt++; idx += sym.Name.Length; }
                _lenses.Add((sym.Line, sym.Name + " - " + cnt + " refs"));
            }
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_lenses.Count == 0 || !textView.VisualLinesValid) return;
            var brush = new SolidColorBrush(Color.FromArgb(100, 100, 150, 200)); brush.Freeze();
            foreach (var (ln, txt) in _lenses)
            {
                var vl = textView.GetVisualLine(ln); if (vl == null) continue;
                var ft = new FormattedText(txt, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Consolas"), 9, brush, 1.0);
                double y = vl.GetVisualPosition(1, VisualYPosition.TextTop).Y - 12;
                if (y >= 0) drawingContext.DrawText(ft, new Point(20, y));
            }
        }
    }

    // 49. Go to Error/Warning — 参考: contrib/gotoError/
    public sealed class ErrorNavigator
    {
        private readonly TextEditor _editor;
        private List<(int line, int col, string message, string severity)> _markers = new List<(int, int, string, string)>();
        public ErrorNavigator(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }
        public void UpdateMarkers(List<(int line, int col, string msg, string sev)> markers) { _markers = markers ?? new List<(int, int, string, string)>(); }
        public void GotoNext()
        {
            if (_markers.Count == 0) { NotificationService.Instance.Info("没有错误/警告"); return; }
            int cl = _editor.TextArea.Caret.Line;
            var next = _markers.FirstOrDefault(m => m.line > cl);
            if (next.line == 0) next = _markers[0];
            _editor.TextArea.Caret.Line = next.line; _editor.TextArea.Caret.Column = next.col; _editor.TextArea.Caret.BringCaretToView();
            NotificationService.Instance.Info(next.severity + ": " + next.message);
        }
        public void GotoPrevious()
        {
            if (_markers.Count == 0) { NotificationService.Instance.Info("没有错误/警告"); return; }
            int cl = _editor.TextArea.Caret.Line;
            var prev = _markers.LastOrDefault(m => m.line < cl);
            if (prev.line == 0) prev = _markers[_markers.Count - 1];
            _editor.TextArea.Caret.Line = prev.line; _editor.TextArea.Caret.Column = prev.col; _editor.TextArea.Caret.BringCaretToView();
            NotificationService.Instance.Info(prev.severity + ": " + prev.message);
        }
    }

    // 50. Hover 信息浮层 — 参考: contrib/hover/

    // 51. Inlay Hints — 参考: contrib/inlayHints/
    public sealed class InlayHintsRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<(int offset, string text)> _hints = new List<(int, string)>();
        public KnownLayer Layer => KnownLayer.Background;
                public InlayHintsRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => { timer.Stop(); UpdateHints(); }; timer.Start();
        }

        private void UpdateHints()
        {
            _hints.Clear();
            if (_editor?.Document == null) return;
            var text = _editor.Document.Text;
            var ce = _editor as CodeEditor;
            if (ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase))
            {
                var rx = new Regex(@"\(defun\s+(\S+)\s+\(", RegexOptions.Compiled);
                foreach (Match m in rx.Matches(text)) _hints.Add((m.Index, "fn"));
            }
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_hints.Count == 0 || !textView.VisualLinesValid) return;
            var brush = new SolidColorBrush(Color.FromArgb(120, 100, 150, 200)); brush.Freeze();
            foreach (var (off, txt) in _hints)
            {
                try
                {
                    var loc = textView.Document.GetLocation(off);
                    var vl = textView.GetVisualLine(loc.Line); if (vl == null) continue;
                    var pos = vl.GetVisualPosition(loc.Line, VisualYPosition.TextTop);
                    var ft = new FormattedText(txt + ":", System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Consolas"), 9, brush, 1.0);
                    drawingContext.DrawText(ft, pos);
                }
                catch { }
            }
        }
    }

    // 52. Clipboard 高级操作 — 参考: contrib/clipboard/
    public sealed class ClipboardController
    {
        private readonly TextEditor _editor;
        public ClipboardController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void Copy()
        {
            var a = _editor.TextArea; var sel = a.Selection;
            if (sel.IsEmpty) { var ln = _editor.Document.GetLineByNumber(a.Caret.Line); Clipboard.SetText(_editor.Document.GetText(ln) + "\n"); }
            else Clipboard.SetText(sel.GetText());
        }
        public void Cut()
        {
            var a = _editor.TextArea; var sel = a.Selection;
            if (sel.IsEmpty) { var ln = _editor.Document.GetLineByNumber(a.Caret.Line); Clipboard.SetText(_editor.Document.GetText(ln) + "\n"); _editor.Document.Remove(ln.Offset, ln.TotalLength); }
            else { Clipboard.SetText(sel.GetText()); _editor.Document.Remove(sel.Segments.First().StartOffset, sel.Segments.Last().EndOffset - sel.Segments.First().StartOffset); }
        }
        public void Paste()
        {
            if (!Clipboard.ContainsText()) return;
            string t = Clipboard.GetText();
            var a = _editor.TextArea; var sel = a.Selection;
            if (sel.IsEmpty) _editor.Document.Insert(a.Caret.Offset, t);
            else _editor.Document.Replace(sel.Segments.First().StartOffset, sel.Segments.Last().EndOffset - sel.Segments.First().StartOffset, t);
        }
    }

    // 53. Line Operations — 参考: contrib/linesOperations/

    // 54. Context Menu 右键菜单 — 参考: contrib/contextmenu/

    // 55. Unicode Highlighter — 参考: contrib/unicodeHighlighter/
    public sealed class UnicodeHighlighter : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
                private static readonly char[] InvisibleChars = { '\u200b', '\u200c', '\u200d', '\u2060', '\ufeff' };

        public UnicodeHighlighter(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;
            var brush = new SolidColorBrush(Color.FromArgb(100, 255, 0, 0)); brush.Freeze();

            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                var dl = textView.Document.GetLineByNumber(ln);
                string t = textView.Document.GetText(dl);
                for (int i = 0; i < t.Length; i++)
                {
                    if (Array.IndexOf(InvisibleChars, t[i]) >= 0)
                    {
                        double x = vl.GetVisualPosition(i + 1, VisualYPosition.TextTop).X;
                        double yT = vl.GetVisualPosition(1, VisualYPosition.TextTop).Y;
                        double yB = yT + vl.Height;
                        drawingContext.DrawRectangle(brush, null, new Rect(x, yT, vl.GetVisualPosition(i + 2, VisualYPosition.TextTop).X - x, yB - yT));
                    }
                }
            }
        }
    }

    // 56. Toggle Comment 注释切换 — 参考: contrib/comment/
    public sealed class CommentToggleController
    {
        private readonly TextEditor _editor;
        public CommentToggleController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public void ToggleLineComment()
        {
            var a = _editor.TextArea; var doc = _editor.Document;
            var ce = _editor as CodeEditor;
            bool lisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);
            string prefix = lisp ? ";; " : "// ";

            var sel = a.Selection;
            if (sel.IsEmpty)
            {
                var line = doc.GetLineByNumber(a.Caret.Line);
                string t = doc.GetText(line);
                if (t.TrimStart().StartsWith(prefix.Trim())) doc.Replace(line.Offset, t.Length, t.TrimStart().Substring(prefix.Trim().Length));
                else doc.Replace(line.Offset, t.Length, prefix + t);
            }
            else
            {
                int s = doc.GetLineByOffset(sel.Segments.First().StartOffset).LineNumber;
                int e = doc.GetLineByOffset(sel.Segments.Last().EndOffset).LineNumber;
                doc.BeginUpdate();
                try
                {
                    for (int i = s; i <= e; i++)
                    {
                        var line = doc.GetLineByNumber(i);
                        string t = doc.GetText(line);
                        if (t.TrimStart().StartsWith(prefix.Trim())) doc.Replace(line.Offset, t.Length, t.TrimStart().Substring(prefix.Trim().Length));
                        else if (!string.IsNullOrWhiteSpace(t)) doc.Replace(line.Offset, t.Length, prefix + t);
                    }
                }
                finally { doc.EndUpdate(); }
            }
        }

        public void ToggleBlockComment()
        {
            var a = _editor.TextArea; var doc = _editor.Document;
            var sel = a.Selection;
            if (sel.IsEmpty) return;
            string text = sel.GetText();
            if (text.StartsWith("/*") && text.EndsWith("*/"))
                doc.Replace(sel.Segments.First().StartOffset, text.Length, text.Substring(2, text.Length - 4));
            else
                doc.Replace(sel.Segments.First().StartOffset, text.Length, "/* " + text + " */");
        }
    }

    // 57. Insert Final Newline — 参考: contrib/insertFinalNewLine/
    public sealed class InsertFinalNewlineController
    {
        private readonly TextEditor _editor;
        public InsertFinalNewlineController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }
        public void Execute()
        {
            var doc = _editor.Document;
            var last = doc.GetLineByNumber(doc.LineCount);
            string t = doc.GetText(last);
            if (!string.IsNullOrEmpty(t.TrimEnd())) doc.Insert(doc.TextLength, "\n");
        }
    }

    // 58. Trim Trailing Whitespace — 参考: contrib/format/
    public sealed class TrimWhitespaceController
    {
        private readonly TextEditor _editor;
        public TrimWhitespaceController(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }
        public void Execute()
        {
            var doc = _editor.Document;
            doc.BeginUpdate();
            try
            {
                for (int i = 1; i <= doc.LineCount; i++)
                {
                    var line = doc.GetLineByNumber(i);
                    string t = doc.GetText(line), tr = t.TrimEnd();
                    if (tr != t) doc.Replace(line.Offset, t.Length, tr);
                }
            }
            finally { doc.EndUpdate(); }
        }
    }
}
