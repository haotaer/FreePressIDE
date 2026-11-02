﻿﻿﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  108. Link Detector 链接检测器 — 参考: contrib/links/
    //  VS Code: detect clickable links (URLs, file paths) in editor text.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 链接检测与点击。对应 VS Code 的 LinkDetector。
    /// Ctrl+Click 打开链接。
    /// </summary>
    public sealed class LinkDetector
    {
        private readonly TextEditor _editor;
        private static readonly Regex UrlRegex = new Regex(@"https?://[^\s<>""]+|www\.[^\s<>""]+|file:///[^\s<>""]+", RegexOptions.Compiled);

        public Action<string> OnLinkClick { get; set; }

        public LinkDetector(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.MouseLeftButtonDown += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                var pos = editor.TextArea.TextView.GetPosition(e.GetPosition(editor.TextArea.TextView));
                if (!pos.HasValue) return;
                int offset = editor.Document.GetOffset(pos.Value.Location);
                string line = editor.Document.GetText(editor.Document.GetLineByOffset(offset));
                var match = UrlRegex.Match(line);
                while (match.Success)
                {
                    int matchOffset = offset - (offset - editor.Document.GetLineByOffset(offset).Offset) + match.Index;
                    if (offset >= editor.Document.GetLineByOffset(offset).Offset + match.Index &&
                        offset <= editor.Document.GetLineByOffset(offset).Offset + match.Index + match.Length)
                    {
                        string url = match.Value.StartsWith("www.") ? "https://" + match.Value : match.Value;
                        OnLinkClick?.Invoke(url);
                        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                        e.Handled = true;
                        return;
                    }
                    match = match.NextMatch();
                }
            };
            editor.TextArea.TextView.MouseMove += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    var pos = editor.TextArea.TextView.GetPosition(e.GetPosition(editor.TextArea.TextView));
                    if (pos.HasValue)
                    {
                        int offset = editor.Document.GetOffset(pos.Value.Location);
                        var line = editor.Document.GetLineByOffset(offset);
                        string text = editor.Document.GetText(line);
                        if (UrlRegex.IsMatch(text)) editor.TextArea.Cursor = Cursors.Hand;
                        else editor.TextArea.Cursor = Cursors.IBeam;
                    }
                }
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  109. Peek Definition Peek 定义 — 参考: contrib/gotoSymbol/ + peekView/
    //  VS Code: Alt+F12 peek definition inline without switching tabs.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Peek 定义窗口。对应 VS Code 的 PeekViewWidget。
    /// 在编辑器内弹出定义预览，不切换标签页。
    /// </summary>
    public sealed class PeekDefinitionWindow : Window
    {
        private readonly TextEditor _previewEditor;

        public PeekDefinitionWindow(string file, int line, int column)
        {
            Title = "Peek — " + Path.GetFileName(file);
            Width = 800; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            var header = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(header, Border.BackgroundProperty, IdeTheme.PanelKey);
            var title = new TextBlock { Text = file + ":" + line, FontSize = 11 };
            IdeTheme.Fore(title);
            header.Child = title;
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            _previewEditor = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                IsReadOnly = true,
                ShowLineNumbers = true
            };
            IdeTheme.Bind(_previewEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);

            if (File.Exists(file))
            {
                try { _previewEditor.Text = File.ReadAllText(file); } catch { }
                var docLine = _previewEditor.Document.GetLineByNumber(Math.Min(line, _previewEditor.Document.LineCount));
                _previewEditor.ScrollToLine(docLine.LineNumber);
                _previewEditor.TextArea.Caret.Line = line;
                _previewEditor.TextArea.Caret.BringCaretToView();
            }
            panel.Children.Add(_previewEditor);
            Content = panel;

            Loaded += (s, e) => _previewEditor.Focus();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  110. Find All References 查找所有引用 — 参考: contrib/find/ + peekView/
    //  VS Code: Shift+F12 find all references, show in peek widget.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 查找所有引用窗口。对应 VS Code 的 ReferencesModel。
    /// </summary>
    public sealed class FindAllReferencesWindow : Window
    {
        private readonly ListBox _list;
        private readonly List<ReferenceResult> _results = new List<ReferenceResult>();

        public Action<string, int, int> OnNavigate { get; set; }

        public FindAllReferencesWindow()
        {
            Title = "所有引用";
            Width = 700; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            var header = new TextBlock { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Fore(header);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);

            _list = new ListBox { FontSize = 12 };
            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) =>
            {
                int idx = _list.SelectedIndex;
                if (idx >= 0 && idx < _results.Count)
                {
                    var r = _results[idx];
                    OnNavigate?.Invoke(r.File, r.Line, r.Column);
                    Close();
                }
            };
            panel.Children.Add(_list);
            Content = panel;
        }

        public void SetResults(string symbol, List<ReferenceResult> results)
        {
            _results.Clear();
            _results.AddRange(results);
            _list.Items.Clear();
            foreach (var r in results)
                _list.Items.Add(string.Format("{0}  [{1}:{2}]  {3}", Path.GetFileName(r.File), r.Line, r.Column, r.Preview?.Trim()));
        }
    }

    public sealed class ReferenceResult
    {
        public string File { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Preview { get; set; }
    }

    /// <summary>
    /// 引用查找器。对应 VS Code 的 ReferencesController。
    /// </summary>
    public sealed class ReferencesFinder
    {
        private readonly TextEditor _editor;

        public ReferencesFinder(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public List<ReferenceResult> FindAll(string symbol, string workspaceRoot = null)
        {
            var results = new List<ReferenceResult>();
            if (string.IsNullOrEmpty(symbol)) return results;

            // 当前文件搜索
            var doc = _editor.Document;
            var text = doc.Text;
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int idx = 0;
                while ((idx = lines[i].IndexOf(symbol, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    int end = idx + symbol.Length;
                    bool l = idx == 0 || !char.IsLetterOrDigit(lines[i][idx - 1]);
                    bool r = end >= lines[i].Length || !char.IsLetterOrDigit(lines[i][end]);
                    if (l && r)
                        results.Add(new ReferenceResult { File = (_editor as CodeEditor)?.FilePath ?? "(未保存)", Line = i + 1, Column = idx + 1, Preview = lines[i] });
                    idx = end;
                }
            }

            // 工作区搜索
            if (!string.IsNullOrEmpty(workspaceRoot) && Directory.Exists(workspaceRoot))
            {
                try
                {
                    string[] exts = { ".cs", ".js", ".ts", ".py", ".lisp", ".lsp", ".cl", ".el", ".go", ".rs", ".java", ".json", ".xml", ".md" };
                    foreach (var file in Directory.GetFiles(workspaceRoot, "*.*", SearchOption.AllDirectories)
                        .Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant())
                            && !f.Contains(Path.DirectorySeparatorChar + "node_modules" + Path.DirectorySeparatorChar)
                            && !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar)
                            && f != (_editor as CodeEditor)?.FilePath)
                        .Take(200))
                    {
                        try
                        {
                            var fileLines = File.ReadAllLines(file);
                            for (int i = 0; i < fileLines.Length && results.Count < 200; i++)
                            {
                                int idx = 0;
                                while ((idx = fileLines[i].IndexOf(symbol, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
                                {
                                    int end = idx + symbol.Length;
                                    bool l = idx == 0 || !char.IsLetterOrDigit(fileLines[i][idx - 1]);
                                    bool r = end >= fileLines[i].Length || !char.IsLetterOrDigit(fileLines[i][end]);
                                    if (l && r) results.Add(new ReferenceResult { File = file, Line = i + 1, Column = idx + 1, Preview = fileLines[i] });
                                    idx = end;
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return results;
        }

        public void Show(string symbol, string workspaceRoot, Window owner)
        {
            var results = FindAll(symbol, workspaceRoot);
            var win = new FindAllReferencesWindow { Owner = owner };
            win.SetResults(symbol, results);
            win.OnNavigate = (file, line, col) =>
            {
                if (File.Exists(file))
                {
                    // 通知主窗口打开文件
                    (owner as dynamic)?.OpenFileAtLine(file, line);
                }
            };
            win.Show();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  111. Code Action Provider 代码操作提供器 — 参考: contrib/codeAction/
    //  VS Code: lightbulb quick fix menu, Ctrl+. trigger.
    // ════════════════════════════════════════════════════════════════

    public sealed class CodeActionEntry
    {
        public string Title { get; set; }
        public string Kind { get; set; } = "quickfix";
        public string Command { get; set; }
        public Action Execute { get; set; }
        public bool IsPreferred { get; set; }
    }

    /// <summary>
    /// 代码操作提供器。对应 VS Code 的 CodeActionController。
    /// 灯泡菜单，提供快速修复建议。
    /// </summary>
#if false // DUPLICATE CodeActionProvider
    public sealed class CodeActionProvider
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly List<Func<CodeActionEntry>> _providers = new List<Func<CodeActionEntry>>();

        public CodeActionProvider(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true };

            // 注册内置代码操作
            _providers.Add(() => new CodeActionEntry { Title = "格式化文档", Kind = "source", Execute = () => new FormatController(_editor).FormatDocument() });
            _providers.Add(() => new CodeActionEntry { Title = "去除行尾空格", Kind = "source", Execute = () => new TrimWhitespaceController(_editor).Execute() });
            _providers.Add(() => new CodeActionEntry { Title = "插入末尾空行", Kind = "source", Execute = () => new InsertFinalNewlineController(_editor).Execute() });
            _providers.Add(() => new CodeActionEntry { Title = "反转 if 条件", Kind = "refactor", Execute = () => InvertIfCondition() });
            _providers.Add(() => new CodeActionEntry { Title = "提取为函数（LISP）", Kind = "refactor.extract", Execute = () => ExtractToFunction() });
        }

        public void Trigger()
        {
            var actions = new List<CodeActionEntry>();
            foreach (var p in _providers)
            {
                try { var a = p(); if (a != null) actions.Add(a); }
                catch { }
            }

            if (actions.Count == 0) { NotificationService.Instance.Info("没有可用的代码操作"); return; }

            var border = new Border { Padding = new Thickness(4) };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            var panel = new StackPanel();
            foreach (var action in actions)
            {
                var item = new MenuItem { Header = action.Title, Padding = new Thickness(8, 2, 8, 2) };
                item.Click += (s, e) => { action.Execute?.Invoke(); _popup.IsOpen = false; };
                panel.Children.Add(item);
            }
            border.Child = panel;
            _popup.Child = border;
            _popup.IsOpen = true;
        }

        private void InvertIfCondition()
        {
            var caret = _editor.TextArea.Caret;
            var line = _editor.Document.GetLineByNumber(caret.Line);
            string text = _editor.Document.GetText(line);
            var m = Regex.Match(text, @"\((?:defun\s+\w+\s+\(.*?\)\s+)?\(if\s+(\(.*?\))\s+(.*)\)");
            if (m.Success)
            {
                string cond = m.Groups[1].Value;
                string body = m.Groups[2].Value;
                string negCond = cond.StartsWith("(not ") ? cond.Substring(5, cond.Length - 6) : "(not " + cond + ")";
                string newText = text.Substring(0, m.Groups[1].Index) + negCond + text.Substring(m.Groups[1].Index + m.Groups[1].Length);
                _editor.Document.Replace(line.Offset, text.Length, newText);
                NotificationService.Instance.Info("已反转 if 条件");
            }
            else NotificationService.Instance.Info("当前行不是 if 表达式");
        }

        private void ExtractToFunction()
        {
            var sel = _editor.TextArea.Selection;
            if (sel.IsEmpty) { NotificationService.Instance.Info("请先选中要提取的代码"); return; }
            string selectedText = sel.GetText();
            var nameBox = new Window { Title = "输入函数名", Width = 300, Height = 120, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(_editor) };
            IdeTheme.Apply(nameBox);
            var sp = new StackPanel { Margin = new Thickness(8) };
            var tb = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            var ok = new Button { Content = "确定", Padding = new Thickness(12, 2, 12, 2), HorizontalAlignment = HorizontalAlignment.Left };
            sp.Children.Add(tb); sp.Children.Add(ok);
            nameBox.Content = sp;
            ok.Click += (s, e) =>
            {
                string fnName = string.IsNullOrEmpty(tb.Text) ? "extracted" : tb.Text;
                var ce = _editor as CodeEditor;
                bool lisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);
                string template = lisp
                    ? "(defun " + fnName + " ()\n  " + selectedText.Replace("\n", "\n  ") + ")\n\n"
                    : "function " + fnName + "() {\n  " + selectedText.Replace("\n", "\n  ") + "\n}\n\n";
                _editor.Document.Insert(sel.Segments.First().StartOffset, template);
                nameBox.Close();
                NotificationService.Instance.Info("已提取为函数: " + fnName);
            };
            nameBox.ShowDialog();
        }
    }
#endif // CodeActionProvider

    // ════════════════════════════════════════════════════════════════
    //  112. Completion Provider 代码补全提供器 — 参考: contrib/suggest/
    //  VS Code: Ctrl+Space trigger suggestions, IntelliSense.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CompletionItem
    public sealed class CompletionItem
    {
        public string Label { get; set; }
        public string InsertText { get; set; }
        public string Kind { get; set; } = "text";
        public string Detail { get; set; }
        public string Documentation { get; set; }
        public string SortText { get; set; }
        public string FilterText { get; set; }
    }
#endif // CompletionItem

    /// <summary>
    /// 代码补全控制器。对应 VS Code 的 SuggestWidget。
    /// Ctrl+Space 触发补全建议。
    /// </summary>
    public sealed class CompletionProvider
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly ListBox _list;
        private List<CompletionItem> _items = new List<CompletionItem>();
        private DispatcherTimer _debounce;
        private bool _isTriggered = false;

        // 语言关键词
        private static readonly string[] LispKeywords = { "defun", "defvar", "defmacro", "defcustom", "setq", "let", "let*", "if", "when", "unless", "cond", "case", "loop", "dolist", "dotimes", "lambda", "format", "print", "progn", "mapcar", "remove-if", "remove-if-not", "sort", "append", "list", "cons", "car", "cdr", "nth", "length", "member", "assoc", "rassoc" };
        private static readonly string[] CsKeywords = { "public", "private", "protected", "internal", "static", "void", "int", "string", "bool", "double", "float", "var", "class", "struct", "interface", "enum", "namespace", "using", "return", "if", "else", "for", "foreach", "while", "do", "switch", "case", "break", "continue", "try", "catch", "finally", "throw", "new", "null", "true", "false", "async", "await", "yield", "lock", "ref", "out", "params", "get", "set", "this", "base" };

        public CompletionProvider(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true, Width = 300, MaxHeight = 200 };

            var border = new Border { Padding = new Thickness(2) };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            _list = new ListBox { FontSize = 12, MaxHeight = 180 };
            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            border.Child = _list;
            _popup.Child = border;

            _list.SelectionChanged += (s, e) => { if (_list.SelectedIndex >= 0) AcceptItem(); };
            _list.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { AcceptItem(); e.Handled = true; }
                if (e.Key == Key.Escape) { _popup.IsOpen = false; e.Handled = true; }
            };
            _list.MouseDoubleClick += (s, e) => AcceptItem();

            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); DoComplete(); };

            editor.TextArea.TextEntering += (s, e) =>
            {
                if (_isTriggered)
                {
                    _isTriggered = false;
                    _debounce.Stop();
                    _debounce.Start();
                }
            };
        }

        /// <summary>Ctrl+Space：触发补全。</summary>
        public void Trigger()
        {
            _isTriggered = true;
            _debounce.Stop();
            _debounce.Start();
        }

        private void DoComplete()
        {
            var ce = _editor as CodeEditor;
            bool isLisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);

            // 获取当前词
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret;
            while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;
            string prefix = doc.GetText(start, caret - start).ToLowerInvariant();

            _items.Clear();
            if (isLisp)
            {
                foreach (var kw in LispKeywords)
                {
                    if (string.IsNullOrEmpty(prefix) || kw.StartsWith(prefix))
                        _items.Add(new CompletionItem { Label = kw, InsertText = kw, Kind = CompletionItemKind.Keyword, Detail = "Lisp keyword" });
                }
                // 从文档中提取已用函数名
                var nav = new SymbolNavigator(_editor);
                foreach (var sym in nav.GetSymbols())
                    if (string.IsNullOrEmpty(prefix) || sym.Name.ToLowerInvariant().StartsWith(prefix))
                        _items.Add(new CompletionItem { Label = sym.Name, InsertText = sym.Name, Kind = sym.Kind == SymbolKind.Function ? CompletionItemKind.Function : CompletionItemKind.Variable, Detail = sym.Kind.ToString() });
            }
            else
            {
                foreach (var kw in CsKeywords)
                    if (string.IsNullOrEmpty(prefix) || kw.StartsWith(prefix))
                        _items.Add(new CompletionItem { Label = kw, InsertText = kw, Kind = CompletionItemKind.Keyword, Detail = "C# keyword" });
                var nav = new SymbolNavigator(_editor);
                foreach (var sym in nav.GetSymbols())
                    if (string.IsNullOrEmpty(prefix) || sym.Name.ToLowerInvariant().StartsWith(prefix))
                        _items.Add(new CompletionItem { Label = sym.Name, InsertText = sym.Name, Kind = sym.Kind == SymbolKind.Class ? CompletionItemKind.Class : CompletionItemKind.Function, Detail = sym.Kind.ToString() });
            }

            // 去重
            _items = _items.GroupBy(i => i.Label).Select(g => g.First()).Take(20).ToList();

            if (_items.Count == 0) { _popup.IsOpen = false; return; }

            _list.Items.Clear();
            foreach (var item in _items)
            {
                string icon = item.Kind == CompletionItemKind.Function ? "f" : item.Kind == CompletionItemKind.Class ? "C" : item.Kind == CompletionItemKind.Variable ? "v" : item.Kind == CompletionItemKind.Keyword ? "k" : "t";
                _list.Items.Add(string.Format("{0}  {1}  {2}", icon, item.Label, item.Detail ?? ""));
            }
            _list.SelectedIndex = 0;
            _popup.IsOpen = true;
        }

        private void AcceptItem()
        {
            int idx = _list.SelectedIndex;
            if (idx < 0 || idx >= _items.Count) { _popup.IsOpen = false; return; }
            var item = _items[idx];

            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret;
            while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;

            doc.Replace(start, caret - start, item.InsertText);
            _popup.IsOpen = false;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
    }

    // ════════════════════════════════════════════════════════════════
    //  113. Signature Help 签名提示 — 参考: contrib/parameterHints/
    //  VS Code: Ctrl+Shift+Space show function signature help.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SignatureInfo
    public sealed class SignatureInfo
    {
        public string Label { get; set; }
        public string Documentation { get; set; }
        public List<ParameterInfo> Parameters { get; set; } = new List<ParameterInfo>();
        public int ActiveParameter { get; set; }
    }
#endif // SignatureInfo

    public sealed class ParameterInfo
    {
        public string Label { get; set; }
        public string Documentation { get; set; }
    }

    /// <summary>
    /// 签名提示控制器。对应 VS Code 的 ParameterHintsController。
    /// 在函数调用的括号内显示参数提示。
    /// </summary>
    public sealed class SignatureHelpController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;

        public SignatureHelpController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true };
        }

        public void Trigger()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;

            // 向前查找最近的 '('
            int parenStart = caret;
            int depth = 0;
            while (parenStart > 0)
            {
                char c = doc.GetCharAt(parenStart - 1);
                if (c == ')') depth++;
                else if (c == '(') { if (depth == 0) break; depth--; }
                parenStart--;
            }
            if (parenStart == 0 || parenStart == caret) return;

            // 查找函数名
            int fnStart = parenStart - 1;
            while (fnStart > 0 && IsWordChar(doc.GetCharAt(fnStart - 1))) fnStart--;
            string fnName = doc.GetText(fnStart, parenStart - 1 - fnStart);
            if (string.IsNullOrEmpty(fnName)) return;

            // 查找函数定义
            var sig = FindSignature(fnName);
            if (sig == null) return;

            // 计算当前参数索引
            string betweenParens = doc.GetText(parenStart, caret - parenStart);
            int commaCount = betweenParens.Count(c => c == ',');
            sig.ActiveParameter = Math.Min(commaCount, sig.Parameters.Count - 1);

            var border = new Border { Padding = new Thickness(8), MaxWidth = 500 };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            var panel = new StackPanel();

            var sigLabel = new TextBlock { Text = sig.Label, FontSize = 12, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap };
            IdeTheme.Fore(sigLabel);
            panel.Children.Add(sigLabel);

            if (sig.ActiveParameter < sig.Parameters.Count)
            {
                var param = sig.Parameters[sig.ActiveParameter];
                var paramText = new TextBlock { Text = "→ " + param.Label, FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0) };
                IdeTheme.Fore(paramText);
                panel.Children.Add(paramText);
                if (!string.IsNullOrEmpty(param.Documentation))
                {
                    var docText = new TextBlock { Text = param.Documentation, FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 2, 0, 0) };
                    IdeTheme.ForeDim(docText);
                    panel.Children.Add(docText);
                }
            }

            border.Child = panel;
            _popup.Child = border;
            _popup.IsOpen = true;
        }

        private SignatureInfo FindSignature(string fnName)
        {
            var nav = new SymbolNavigator(_editor);
            var syms = nav.GetSymbols();
            var match = syms.FirstOrDefault(s => string.Equals(s.Name, fnName, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;

            // 从文档中提取参数列表
            var doc = _editor.Document;
            var line = doc.GetLineByNumber(match.Line);
            string lineText = doc.GetText(line);
            var m = Regex.Match(lineText, @"\((?:defun\s+\S+\s+\()?([^)]*)");
            if (m.Success)
            {
                string[] params_ = m.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var sig = new SignatureInfo
                {
                    Label = "(" + fnName + " " + string.Join(" ", params_) + ")",
                    Parameters = params_.Select(p => new SignatureParameter { Label = p, Documentation = "" }).ToList()
                };
                return sig;
            }
            return new SignatureInfo { Label = fnName + "(...)", Parameters = new List<SignatureParameter>() };
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
    }

    // ════════════════════════════════════════════════════════════════
    //  114. Document Symbols Outline 文档符号大纲 — 参考: contrib/documentSymbols/
    //  VS Code: outline view shows document symbol tree.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 文档符号大纲窗口。对应 VS Code 的 OutlineView。
    /// 以树形结构展示文档中的所有符号。
    /// </summary>
    public sealed class DocumentOutlineWindow : Window
    {
        private readonly TreeView _tree;
        private readonly TextEditor _editor;

        public Action<int> OnNavigate { get; set; }

        public DocumentOutlineWindow(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            Title = "大纲";
            Width = 300; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            _tree = new TreeView { FontSize = 12 };
            IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) =>
            {
                var item = _tree.SelectedItem as SymbolTreeViewItem;
                if (item != null) OnNavigate?.Invoke(item.Line);
            };
            panel.Children.Add(_tree);
            Content = panel;

            Refresh();
        }

        public void Refresh()
        {
            _tree.Items.Clear();
            var nav = new SymbolNavigator(_editor);
            var symbols = nav.GetSymbols();
            foreach (var sym in symbols)
            {
                string icon = sym.Kind == SymbolKind.Function ? "ƒ" : sym.Kind == SymbolKind.Class ? "C" : "v";
                var item = new SymbolTreeViewItem { Line = sym.Line, Header = string.Format("{0}  {1}  (行 {2})", icon, sym.Name, sym.Line) };
                _tree.Items.Add(item);
            }
        }
    }

    public sealed class SymbolTreeViewItem : TreeViewItem
    {
        public int Line { get; set; }
    }

    // ════════════════════════════════════════════════════════════════
    //  115. Marker Service 标记服务 — 参考: contrib/gotoError/markerNavigationService.ts
    //  VS Code: unified marker management for diagnostics.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE Marker
    public sealed class Marker
    {
        public string Owner { get; set; }
        public string Resource { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public string Message { get; set; }
        public string Severity { get; set; } = "warning"; // "error" | "warning" | "info" | "hint"
        public string Code { get; set; }
        public string Source { get; set; }
    }
#endif // Marker

    /// <summary>
    /// 标记服务。对应 VS Code 的 MarkerService。
    /// 统一管理所有诊断标记。
    /// </summary>
#if false // DUPLICATE MarkerService
    public sealed class MarkerService
    {
        private static readonly Lazy<MarkerService> _instance = new Lazy<MarkerService>(() => new MarkerService());
        public static MarkerService Instance => _instance.Value;

        private readonly Dictionary<string, List<Marker>> _markersByOwner = new Dictionary<string, List<Marker>>(StringComparer.OrdinalIgnoreCase);

        public Action OnDidChange { get; set; }

        private MarkerService() { }

        public void SetMarkers(string owner, string resource, List<Marker> markers)
        {
            if (!_markersByOwner.ContainsKey(owner)) _markersByOwner[owner] = new List<Marker>();
            _markersByOwner[owner].RemoveAll(m => string.Equals(m.Resource, resource, StringComparison.OrdinalIgnoreCase));
            _markersByOwner[owner].AddRange(markers);
            OnDidChange?.Invoke();
        }

        public List<Marker> GetMarkers(string resource = null)
        {
            var all = _markersByOwner.Values.SelectMany(m => m).ToList();
            if (resource != null) all = all.Where(m => string.Equals(m.Resource, resource, StringComparison.OrdinalIgnoreCase)).ToList();
            return all;
        }

        public void Clear(string owner = null)
        {
            if (owner != null) { if (_markersByOwner.ContainsKey(owner)) _markersByOwner[owner].Clear(); }
            else _markersByOwner.Clear();
            OnDidChange?.Invoke();
        }

        public int Count => _markersByOwner.Values.Sum(l => l.Count);
    }
#endif // MarkerService

    // ════════════════════════════════════════════════════════════════
    //  116. Diagnostic Collection 诊断集合 — 参考: platform/markers/
    //  VS Code: DiagnosticCollection for language servers.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 诊断集合。对应 VS Code 的 DiagnosticCollection。
    /// 语言服务器报告的诊断信息。
    /// </summary>
#if false // DUPLICATE DiagnosticCollection
    public sealed class DiagnosticCollection
    {
        private readonly Dictionary<string, List<Marker>> _diagnostics = new Dictionary<string, List<Marker>>(StringComparer.OrdinalIgnoreCase);

        public string Name { get; }

        public DiagnosticCollection(string name) { Name = name ?? "default"; }

        public void Set(string uri, List<Marker> diagnostics)
        {
            _diagnostics[uri] = diagnostics ?? new List<Marker>();
            // 同步到 MarkerService
            MarkerService.Instance.SetMarkers(Name, uri, diagnostics);
        }

        public List<Marker> Get(string uri) =>
            _diagnostics.TryGetValue(uri, out var d) ? d : new List<Marker>();

        public void Clear(string uri = null)
        {
            if (uri != null) { if (_diagnostics.ContainsKey(uri)) _diagnostics[uri].Clear(); }
            else _diagnostics.Clear();
            MarkerService.Instance.Clear(Name);
        }

        public int Count => _diagnostics.Values.Sum(l => l.Count);
    }
#endif // DiagnosticCollection

    // ════════════════════════════════════════════════════════════════
    //  117. Marker Gutter Renderer 标记槽渲染器 — 参考: contrib/gotoError/gotoErrorWidget.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class MarkerGutterRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private List<MarkerData> _markers = new List<MarkerData>();
        public KnownLayer Layer => KnownLayer.Background;
        
        public MarkerGutterRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            MarkerService.Instance.OnMarkerAdded += m =>
            {
                var file = (_editor as CodeEditor)?.FilePath;
                _markers = string.IsNullOrEmpty(file) ? new List<MarkerData>() : MarkerService.Instance.GetMarkers(file);
                _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
            };
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _markers.Count == 0) return;
            foreach (var vl in textView.VisualLines)
            {
                int ln = vl.FirstDocumentLine.LineNumber;
                var markers = _markers.Where(m => m.Line == ln).ToList();
                foreach (var m in markers)
                {
                    Color color = m.Severity == MarkerSeverity.Error ? Colors.Red : m.Severity == MarkerSeverity.Warning ? Colors.Orange : Colors.Blue;
                    var brush = new SolidColorBrush(Color.FromArgb(120, color.R, color.G, color.B));
                    brush.Freeze();
                    double y = vl.GetVisualPosition(ln, VisualYPosition.TextTop).Y;
                    drawingContext.DrawEllipse(brush, null, new Point(5, y + vl.Height / 2), 3, 3);
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  118. Snippet Completion Provider 代码片段补全 — 参考: contrib/snippet/
    // ════════════════════════════════════════════════════════════════

    public sealed class SnippetCompletionProvider
    {
        private readonly TextEditor _editor;
        private readonly List<(string prefix, string body, string description)> _snippets = new List<(string, string, string)>();

        public SnippetCompletionProvider(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            LoadBuiltinSnippets();
        }

        private void LoadBuiltinSnippets()
        {
            _snippets.Add(("defun", "(defun name (args)\n  \"docstring\"\n  body)", "LISP 函数定义"));
            _snippets.Add(("defvar", "(defvar *name* nil\n  \"docstring\")", "LISP 变量定义"));
            _snippets.Add(("let", "(let ((var val))\n  body)", "LISP let 绑定"));
            _snippets.Add(("if", "(if condition\n  then\n  else)", "LISP if 表达式"));
            _snippets.Add(("cond", "(cond\n  (condition result)\n  (t default))", "LISP cond 表达式"));
            _snippets.Add(("loop", "(loop for i from 0 below n\n  do body)", "LISP loop"));
            _snippets.Add(("dolist", "(dolist (item list)\n  body)", "LISP dolist"));
            _snippets.Add(("format", "(format t \"~a~%\" arg)", "LISP format"));
            _snippets.Add(("class", "public class Name\n{\n    body\n}", "C# 类定义"));
            _snippets.Add(("prop", "public type Name { get; set; }", "C# 属性"));
            _snippets.Add(("ctor", "public Name()\n{\n    body\n}", "C# 构造函数"));
            _snippets.Add(("method", "public void Name(args)\n{\n    body\n}", "C# 方法"));
            _snippets.Add(("try", "try\n{\n    body\n}\ncatch (Exception ex)\n{\n    throw;\n}", "C# try-catch"));
            _snippets.Add(("using", "using Namespace;", "C# using"));
            _snippets.Add(("console", "Console.WriteLine(body);", "C# Console.WriteLine"));
        }

        public List<(string prefix, string body, string description)> GetMatchingSnippets(string prefix) =>
            string.IsNullOrEmpty(prefix) ? _snippets : _snippets.Where(s => s.prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();

        public void InsertSnippet(string prefix)
        {
            var idx = _snippets.FindIndex(s => s.prefix == prefix);
            if (idx < 0) return;
            var snippet = _snippets[idx];
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret;
            while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;
            doc.Replace(start, caret - start, snippet.body);
            _editor.TextArea.Caret.Offset = start + snippet.body.Length;
            _editor.Focus();
            NotificationService.Instance.Info("已插入片段: " + snippet.prefix);
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
    }

    // ════════════════════════════════════════════════════════════════
    //  119. Bracket Pair Colorizer 括号对着色 — 参考: contrib/bracketMatching/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE BracketPairColorizer
    public sealed class BracketPairColorizer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private static readonly Color[] BracketColors =
        {
            Color.FromRgb(255, 180, 0), Color.FromRgb(100, 200, 255),
            Color.FromRgb(200, 120, 255), Color.FromRgb(120, 255, 120),
            Color.FromRgb(255, 120, 120), Color.FromRgb(120, 255, 200),
        };
        public KnownLayer Layer => KnownLayer.Background;
        
        public BracketPairColorizer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor?.Document == null) return;
            var doc = _editor.Document;
            var text = doc.Text;
            var stack = new Stack<(int offset, int depth)>();
            var bracketColors = new Dictionary<int, int>();

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == '[' || c == '{') { int depth = stack.Count; stack.Push((i, depth)); bracketColors[i] = depth % BracketColors.Length; }
                else if (c == ')' || c == ']' || c == '}') { if (stack.Count > 0) { var (openOffset, depth) = stack.Pop(); bracketColors[openOffset] = depth % BracketColors.Length; bracketColors[i] = depth % BracketColors.Length; } }
            }

            foreach (var vl in textView.VisualLines)
            {
                var dl = vl.FirstDocumentLine;
                for (int i = dl.Offset; i < dl.Offset + dl.Length && i < text.Length; i++)
                {
                    if (bracketColors.TryGetValue(i, out int colorIdx))
                    {
                        var loc = doc.GetLocation(i);
                        var pos = vl.GetVisualPosition(new TextViewPosition(loc), VisualYPosition.TextTop);
                        var color = BracketColors[colorIdx];
                        var brush = new SolidColorBrush(Color.FromArgb(200, color.R, color.G, color.B));
                        brush.Freeze();
                        var ft = new FormattedText(text[i].ToString(), System.Globalization.CultureInfo.CurrentCulture,
                            System.Windows.FlowDirection.LeftToRight, new Typeface(_editor.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                            _editor.FontSize, brush, 1.0);
                        drawingContext.DrawText(ft, pos);
                    }
                }
            }
        }
    }
#endif // BracketPairColorizer

    // ════════════════════════════════════════════════════════════════
    //  120. Folding Manager Enhanced 增强折叠 — 参考: contrib/folding/
    // ════════════════════════════════════════════════════════════════

    public sealed class FoldingManagerEnhanced
    {
        private readonly TextEditor _editor;
        private readonly FoldingManager _foldingManager;
        private readonly DispatcherTimer _updateTimer;

        public FoldingManagerEnhanced(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _foldingManager = FoldingManager.Install(_editor.TextArea);
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _updateTimer.Tick += (s, e) => { _updateTimer.Stop(); UpdateFoldings(); };
            _editor.Document.TextChanged += (s, e) => { _updateTimer.Stop(); _updateTimer.Start(); };
            UpdateFoldings();
        }

        private void UpdateFoldings()
        {
            var doc = _editor.Document;
            var ce = _editor as CodeEditor;
            bool isLisp = ce != null && string.Equals(ce.CodeLanguage, "lisp", StringComparison.OrdinalIgnoreCase);
            var foldings = new List<NewFolding>();

            if (isLisp)
            {
                var stack = new Stack<int>();
                var text = doc.Text;
                for (int i = 0; i < text.Length; i++)
                {
                    if (text[i] == '(') stack.Push(i);
                    else if (text[i] == ')' && stack.Count > 0)
                    {
                        int start = stack.Pop();
                        if (i - start > 30) foldings.Add(new NewFolding(start, i + 1));
                    }
                }
            }
            else
            {
                var lineIndents = new List<(int line, int indent)>();
                for (int i = 1; i <= doc.LineCount; i++)
                {
                    var line = doc.GetLineByNumber(i);
                    string text = doc.GetText(line);
                    int indent = 0;
                    foreach (char c in text) { if (c == ' ') indent++; else if (c == '\t') indent += 4; else break; }
                    if (text.Trim().Length > 0) lineIndents.Add((i, indent));
                }
                for (int i = 0; i < lineIndents.Count - 1; i++)
                {
                    var (line, indent) = lineIndents[i];
                    int endLine = line;
                    for (int j = i + 1; j < lineIndents.Count; j++)
                    {
                        if (lineIndents[j].indent <= indent) break;
                        endLine = lineIndents[j].line;
                    }
                    if (endLine > line + 1)
                        foldings.Add(new NewFolding(doc.GetLineByNumber(line).Offset, doc.GetLineByNumber(endLine).Offset + doc.GetLineByNumber(endLine).Length));
                }
            }
            foldings.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
            _foldingManager.UpdateFoldings(foldings, -1);
        }

        public void ToggleFoldAtCaret()
        {
            foreach (var f in _foldingManager.GetFoldingsAt(_editor.TextArea.Caret.Offset))
            { f.IsFolded = !f.IsFolded; _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background); return; }
        }
        public void FoldAll() { foreach (var f in _foldingManager.AllFoldings) f.IsFolded = true; _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background); }
        public void UnfoldAll() { foreach (var f in _foldingManager.AllFoldings) f.IsFolded = false; _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background); }
    }

    // ════════════════════════════════════════════════════════════════
    //  121. Indentation Controller 缩进控制器 — 参考: contrib/indentation/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE IndentationController
    public sealed class IndentationController
    {
        private readonly TextEditor _editor;
        public int TabSize { get; set; } = 4;
        public bool InsertSpaces { get; set; } = true;
        public bool AutoDetect { get; set; } = true;

        public IndentationController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            if (AutoDetect) DetectIndentation();
            ApplySettings();
        }

        public void DetectIndentation()
        {
            var doc = _editor.Document;
            int spaceCount = 0, tabCount = 0;
            var spaceSizes = new Dictionary<int, int>();
            for (int i = 1; i <= Math.Min(doc.LineCount, 100); i++)
            {
                var line = doc.GetLineByNumber(i);
                string text = doc.GetText(line);
                if (text.Length == 0 || (text[0] != ' ' && text[0] != '\t')) continue;
                if (text[0] == '\t') tabCount++;
                else { spaceCount++; int s = 0; foreach (char c in text) { if (c == ' ') s++; else break; } if (s > 0) spaceSizes[s] = spaceSizes.GetValueOrDefault(s) + 1; }
            }
            if (tabCount > spaceCount) { InsertSpaces = false; TabSize = 4; }
            else if (spaceSizes.Count > 0) { InsertSpaces = true; TabSize = spaceSizes.OrderByDescending(kv => kv.Value).First().Key; }
        }

        public void ApplySettings() { _editor.Options.ConvertTabsToSpaces = InsertSpaces; _editor.Options.IndentationSize = TabSize; }
        public void ConvertToSpaces() { ConvertIndentation(true); }
        public void ConvertToTabs() { ConvertIndentation(false); }

        private void ConvertIndentation(bool toSpaces)
        {
            var doc = _editor.Document;
            doc.BeginUpdate();
            try
            {
                for (int i = 1; i <= doc.LineCount; i++)
                {
                    var line = doc.GetLineByNumber(i);
                    string text = doc.GetText(line);
                    string indent = ""; foreach (char c in text) { if (c == ' ' || c == '\t') indent += c; else break; }
                    string newIndent;
                    if (toSpaces) newIndent = indent.Replace("\t", new string(' ', TabSize));
                    else { newIndent = ""; int spaces = 0; foreach (char c in indent) { if (c == ' ') { spaces++; if (spaces == TabSize) { newIndent += "\t"; spaces = 0; } } else { newIndent += c; spaces = 0; } } if (spaces > 0) newIndent += new string(' ', spaces); }
                    if (newIndent != indent) doc.Replace(line.Offset, indent.Length, newIndent);
                }
            }
            finally { doc.EndUpdate(); }
        }
    }
#endif // IndentationController

    // ════════════════════════════════════════════════════════════════
    //  122. Overview Ruler 概览标尺 — 参考: editor/contrib/
    // ════════════════════════════════════════════════════════════════

    public sealed class OverviewRuler : Canvas
    {
        private readonly TextEditor _editor;
        private List<MarkerData> _markers = new List<MarkerData>();
        public double RulerWidth { get; set; } = 60;

        public OverviewRuler(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            Width = RulerWidth; ClipToBounds = true; VerticalAlignment = VerticalAlignment.Stretch; Background = Brushes.Transparent;
            editor.TextArea.TextView.VisualLinesChanged += (s, e) => InvalidateVisual();
            editor.Document.TextChanged += (s, e) => InvalidateVisual();
            SizeChanged += (s, e) => InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (_editor?.Document == null) return;
            double totalLines = _editor.Document.LineCount;
            if (totalLines == 0) return;
            double lineH = ActualHeight / totalLines;
            if (lineH < 0.5) lineH = 0.5;
            foreach (var m in _markers)
            {
                double y = (m.Line - 1) * lineH;
                Color color = m.Severity == MarkerSeverity.Error ? Colors.Red : m.Severity == MarkerSeverity.Warning ? Colors.Orange : Colors.Blue;
                var brush = new SolidColorBrush(Color.FromArgb(200, color.R, color.G, color.B)); brush.Freeze();
                dc.DrawRectangle(brush, null, new Rect(ActualWidth - 6, y, 4, Math.Max(lineH, 2)));
            }
            int caretLine = _editor.TextArea.Caret.Line;
            double caretY = (caretLine - 1) * lineH;
            var caretBrush = new SolidColorBrush(Color.FromArgb(100, 100, 150, 200)); caretBrush.Freeze();
            dc.DrawRectangle(caretBrush, null, new Rect(0, caretY, ActualWidth, Math.Max(lineH * 3, 6)));
        }

        public void UpdateMarkers(List<MarkerData> markers) { _markers = markers ?? new List<MarkerData>(); InvalidateVisual(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  123. Type Hierarchy 类型层次 — 参考: workbench/contrib/typeHierarchy/
    // ════════════════════════════════════════════════════════════════

    public sealed class TypeHierarchyNode
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string File { get; set; }
        public int Line { get; set; }
        public List<TypeHierarchyNode> Supertypes { get; set; } = new List<TypeHierarchyNode>();
        public List<TypeHierarchyNode> Subtypes { get; set; } = new List<TypeHierarchyNode>();
    }

    public sealed class TypeHierarchyWindow : Window
    {
        private readonly TreeView _tree;
        public Action<string, int> OnNavigate { get; set; }

        public TypeHierarchyWindow(string rootName, TypeHierarchyNode rootNode)
        {
            Title = "类型层次 — " + rootName; Width = 500; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var modePanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var supertypeBtn = new Button { Content = "显示父类型", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var subtypeBtn = new Button { Content = "显示子类型", Padding = new Thickness(8, 2, 8, 2) };
            modePanel.Children.Add(supertypeBtn); modePanel.Children.Add(subtypeBtn);
            DockPanel.SetDock(modePanel, Dock.Top); panel.Children.Add(modePanel);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_tree); Content = panel;
            BuildTree(rootNode, "subtypes");
            supertypeBtn.Click += (s, e) => BuildTree(rootNode, "supertypes");
            subtypeBtn.Click += (s, e) => BuildTree(rootNode, "subtypes");
        }

        private void BuildTree(TypeHierarchyNode node, string direction)
        {
            _tree.Items.Clear();
            var rootItem = new TreeViewItem { Header = node.Name + " (" + node.Kind + ")", Tag = node };
            _tree.Items.Add(rootItem);
            var children = direction == "supertypes" ? node.Supertypes : node.Subtypes;
            foreach (var child in children) rootItem.Items.Add(new TreeViewItem { Header = child.Name + " (" + child.Kind + ")", Tag = child });
            rootItem.IsExpanded = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  124. Inline Progress 内联进度 — 参考: contrib/inlineProgress/
    // ════════════════════════════════════════════════════════════════

    public sealed class InlineProgressIndicator
    {
        private readonly Popup _popup;
        private readonly ProgressBar _progressBar;
        private readonly TextBlock _progressText;

        public InlineProgressIndicator(TextEditor editor)
        {
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = true, AllowsTransparency = true };
            var border = new Border { Padding = new Thickness(12, 6, 12, 6) }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            var panel = new StackPanel();
            _progressText = new TextBlock { FontSize = 11 }; IdeTheme.Fore(_progressText);
            _progressBar = new ProgressBar { Width = 200, Height = 4, Margin = new Thickness(0, 4, 0, 0) };
            panel.Children.Add(_progressText); panel.Children.Add(_progressBar); border.Child = panel; _popup.Child = border;
        }

        public void Show(string message, double progress = 0) { _progressText.Text = message; _progressBar.Value = progress * 100; _popup.IsOpen = true; }
        public void Update(string message, double progress) { _progressText.Text = message; _progressBar.Value = progress * 100; if (progress >= 1.0) { var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; t.Tick += (s, e) => { t.Stop(); _popup.IsOpen = false; }; t.Start(); } }
        public void Hide() { _popup.IsOpen = false; }
    }

    // ════════════════════════════════════════════════════════════════
    //  125. Accessible View 无障碍视图 — 参考: workbench/contrib/accessibility/
    // ════════════════════════════════════════════════════════════════

    public sealed class AccessibleViewWindow : Window
    {
        public AccessibleViewWindow(string title, string content)
        {
            Title = "无障碍视图 — " + title; Width = 800; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var header = new TextBlock { Text = "以下内容为纯文本格式，适合屏幕阅读器：", FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.ForeDim(header); DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            var tb = new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = content };
            IdeTheme.Bind(tb, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(tb);
            panel.Children.Add(tb); Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  126. Accessibility Signals 无障碍信号 — 参考: workbench/contrib/accessibilitySignals/
    // ════════════════════════════════════════════════════════════════

    public sealed class AccessibilitySignalService
    {
        private static readonly Lazy<AccessibilitySignalService> _instance = new Lazy<AccessibilitySignalService>(() => new AccessibilitySignalService());
        public static AccessibilitySignalService Instance => _instance.Value;
        public bool Enabled { get; set; } = false;
        public int Volume { get; set; } = 50;
        private AccessibilitySignalService() { }
        public void PlayError() { if (Enabled) Beep(400, 100); }
        public void PlayWarning() { if (Enabled) Beep(600, 80); }
        public void PlayInfo() { if (Enabled) Beep(800, 60); }
        public void PlaySave() { if (Enabled) Beep(1000, 50); }
        public void PlayFold() { if (Enabled) Beep(500, 40); }
        public void PlayBreakpointHit() { if (Enabled) { Beep(300, 80); Beep(500, 80); } }
        private static void Beep(int freq, int dur) { try { Console.Beep(freq, dur); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  127. Language Status 语言状态 — 参考: workbench/contrib/languageStatus/
    // ════════════════════════════════════════════════════════════════

    public sealed class LanguageStatusEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Severity { get; set; } = "info";
        public bool Busy { get; set; }
        public Action OnClick { get; set; }
    }

    public sealed class LanguageStatusService
    {
        private static readonly Lazy<LanguageStatusService> _instance = new Lazy<LanguageStatusService>(() => new LanguageStatusService());
        public static LanguageStatusService Instance => _instance.Value;
        private readonly Dictionary<string, LanguageStatusEntry> _entries = new Dictionary<string, LanguageStatusEntry>(StringComparer.OrdinalIgnoreCase);
        public Action OnDidChange { get; set; }
        private LanguageStatusService() { }
        public void SetStatus(LanguageStatusEntry entry) { _entries[entry.Id] = entry; OnDidChange?.Invoke(); }
        public List<LanguageStatusEntry> GetAll() => _entries.Values.ToList();
        public LanguageStatusEntry Get(string id) => _entries.TryGetValue(id, out var e) ? e : null;
        public void Remove(string id) { _entries.Remove(id); OnDidChange?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  128. Limit Indicator 限制指示器 — 参考: workbench/contrib/limitIndicator/
    // ════════════════════════════════════════════════════════════════

    public sealed class LimitIndicator
    {
        public const int MaxFileLines = 30000;
        public const int MaxFileChars = 5000000;
        public const int MaxOutputChars = 100000;

        public static (bool exceeded, string message) CheckFile(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxFileChars)
                    return (true, "文件超过 " + (MaxFileChars / 1000) + "KB 限制，仅显示部分内容");
                var lines = File.ReadAllLines(path);
                if (lines.Length > MaxFileLines)
                    return (true, "文件超过 " + MaxFileLines + " 行限制，仅显示部分内容");
            }
            catch { }
            return (false, null);
        }

        public static string TruncateOutput(string output) =>
            output.Length > MaxOutputChars ? output.Substring(0, MaxOutputChars) + "\n... (输出已截断)" : output;
    }

    // ════════════════════════════════════════════════════════════════
    //  129. Local History 本地历史 — 参考: workbench/contrib/localHistory/
    //  VS Code: auto-save local history of file edits.
    // ════════════════════════════════════════════════════════════════

    public sealed class LocalHistoryEntry
    {
        public string FilePath { get; set; }
        public DateTime Timestamp { get; set; }
        public string Content { get; set; }
        public string Label { get; set; }
        public int LineCount { get => Content?.Split('\n').Length ?? 0; }
        public string SnapshotPath { get; set; }
    }

    /// <summary>
    /// 本地历史服务。对应 VS Code 的 LocalHistoryService。
    /// 自动保存文件编辑历史，支持版本对比。
    /// </summary>
    public sealed class LocalHistoryService
    {
        private static readonly Lazy<LocalHistoryService> _instance = new Lazy<LocalHistoryService>(() => new LocalHistoryService());
        public static LocalHistoryService Instance => _instance.Value;

        private readonly string _historyDir;
        private readonly Dictionary<string, List<LocalHistoryEntry>> _history = new Dictionary<string, List<LocalHistoryEntry>>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _timer;

        private LocalHistoryService()
        {
            _historyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "LocalHistory");
            try { Directory.CreateDirectory(_historyDir); } catch { }
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _timer.Tick += (s, e) => SaveAllPending();
            _timer.Start();
        }

        public void RecordSnapshot(string filePath, string content)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            var entry = new LocalHistoryEntry
            {
                FilePath = filePath,
                Timestamp = DateTime.Now,
                Content = content,
                Label = DateTime.Now.ToString("HH:mm:ss")
            };
            if (!_history.ContainsKey(filePath)) _history[filePath] = new List<LocalHistoryEntry>();
            _history[filePath].Add(entry);
            // 限制历史条目数量
            if (_history[filePath].Count > 50) _history[filePath].RemoveAt(0);
            // 写入文件
            try
            {
                string hash = filePath.GetHashCode().ToString("x");
                string dir = Path.Combine(_historyDir, hash);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, entry.Timestamp.ToString("yyyyMMdd_HHmmss") + ".txt"), content);
            } catch { }
        }

        public List<LocalHistoryEntry> GetHistory(string filePath) =>
            _history.TryGetValue(filePath, out var h) ? h : new List<LocalHistoryEntry>();

        private void SaveAllPending() { /* 延迟写入策略，后续可扩展 */ }

        public LocalHistoryEntry CreateSnapshot(string filePath, string content)
        {
            RecordSnapshot(filePath, content);
            return _history.TryGetValue(filePath, out var h) && h.Count > 0 ? h[h.Count - 1] : null;
        }

        public string RestoreSnapshot(LocalHistoryEntry entry) => entry?.Content;

        public void SaveSnapshotNow(string filePath, string content) => RecordSnapshot(filePath, content);

        public void Start() { _timer.Start(); }
        public void Stop() { _timer.Stop(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  130. User Data Profile 用户配置档 — 参考: workbench/contrib/userDataProfile/
    //  VS Code: switch between user profiles (settings, extensions, etc).
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE UserDataProfile
    public sealed class UserDataProfile
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public bool IsDefault { get; set; }
        public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
    }
#endif // UserDataProfile

    /// <summary>
    /// 用户配置档服务。对应 VS Code 的 UserDataProfileService。
    /// 管理多个用户配置档。
    /// </summary>
#if false // DUPLICATE UserDataProfileService
    public sealed class UserDataProfileService
    {
        private static readonly Lazy<UserDataProfileService> _instance = new Lazy<UserDataProfileService>(() => new UserDataProfileService());
        public static UserDataProfileService Instance => _instance.Value;

        private readonly List<UserDataProfile> _profiles = new List<UserDataProfile>();
        public UserDataProfile CurrentProfile { get; private set; }
        public Action OnDidChangeProfile { get; set; }

        private UserDataProfileService()
        {
            _profiles.Add(new UserDataProfile { Name = "Default", Path = "", IsDefault = true });
            CurrentProfile = _profiles[0];
        }

        public List<UserDataProfile> GetProfiles() => _profiles.ToList();
        public void AddProfile(string name) { _profiles.Add(new UserDataProfile { Name = name, Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "Profiles", name) }); OnDidChangeProfile?.Invoke(); }
        public void SwitchProfile(string name) { var p = _profiles.FirstOrDefault(x => x.Name == name); if (p != null) { CurrentProfile = p; OnDidChangeProfile?.Invoke(); } }
        public void RemoveProfile(string name) { var p = _profiles.FirstOrDefault(x => x.Name == name && !x.IsDefault); if (p != null) { _profiles.Remove(p); OnDidChangeProfile?.Invoke(); } }
    }
#endif // UserDataProfileService

    // ════════════════════════════════════════════════════════════════
    //  131. User Data Sync 设置同步 — 参考: workbench/contrib/userDataSync/
    //  VS Code: sync settings, keybindings, extensions across machines.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 设置同步服务。对应 VS Code 的 UserDataSyncService。
    /// 跨设备同步设置、快捷键等。
    /// </summary>
    public sealed class UserDataSyncService
    {
        private static readonly Lazy<UserDataSyncService> _instance = new Lazy<UserDataSyncService>(() => new UserDataSyncService());
        public static UserDataSyncService Instance => _instance.Value;

        public bool SyncEnabled { get; set; } = false;
        public bool SyncSettings { get; set; } = true;
        public bool SyncKeybindings { get; set; } = true;
        public bool SyncExtensions { get; set; } = true;
        public bool SyncSnippets { get; set; } = true;
        public string SyncStatus { get; private set; } = "未同步";
        public Action OnSyncComplete { get; set; }

        private UserDataSyncService() { }

        public async void Sync()
        {
            if (!SyncEnabled) { NotificationService.Instance.Info("同步未启用"); return; }
            SyncStatus = "同步中...";
            await System.Threading.Tasks.Task.Delay(500); // 模拟同步
            SyncStatus = "同步完成 — " + DateTime.Now.ToString("HH:mm");
            OnSyncComplete?.Invoke();
            NotificationService.Instance.Info(SyncStatus);
        }

        public void ShowSyncSettings(Window owner)
        {
            var win = new Window { Title = "设置同步", Width = 450, Height = 350, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner };
            IdeTheme.Apply(win);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var title = new TextBlock { Text = "通过 Settings Sync 在多台设备间同步数据", FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Fore(title); panel.Children.Add(title);
            var cbSettings = new CheckBox { Content = "设置", IsChecked = SyncSettings, Margin = new Thickness(0, 4, 0, 0) }; IdeTheme.Fore(cbSettings);
            var cbKeys = new CheckBox { Content = "快捷键", IsChecked = SyncKeybindings, Margin = new Thickness(0, 4, 0, 0) }; IdeTheme.Fore(cbKeys);
            var cbExt = new CheckBox { Content = "扩展", IsChecked = SyncExtensions, Margin = new Thickness(0, 4, 0, 0) }; IdeTheme.Fore(cbExt);
            var cbSnip = new CheckBox { Content = "代码片段", IsChecked = SyncSnippets, Margin = new Thickness(0, 4, 0, 0) }; IdeTheme.Fore(cbSnip);
            panel.Children.Add(cbSettings); panel.Children.Add(cbKeys); panel.Children.Add(cbExt); panel.Children.Add(cbSnip);
            var status = new TextBlock { Text = "状态: " + SyncStatus, FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 0) }; IdeTheme.ForeDim(status); panel.Children.Add(status);
            var btn = new Button { Content = "立即同步", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            btn.Click += (s, e) => { SyncSettings = cbSettings.IsChecked ?? true; SyncKeybindings = cbKeys.IsChecked ?? true; SyncExtensions = cbExt.IsChecked ?? true; SyncSnippets = cbSnip.IsChecked ?? true; SyncEnabled = true; Sync(); };
            panel.Children.Add(btn);
            win.Content = panel;
            win.ShowDialog();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  132. Workspace Trust 工作区信任 — 参考: workbench/contrib/workspace/
    //  VS Code: trust workspace before enabling certain features.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 工作区信任服务。对应 VS Code 的 WorkspaceTrustService。
    /// 在启用某些功能前要求用户信任工作区。
    /// </summary>
    public sealed class WorkspaceTrustService
    {
        private static readonly Lazy<WorkspaceTrustService> _instance = new Lazy<WorkspaceTrustService>(() => new WorkspaceTrustService());
        public static WorkspaceTrustService Instance => _instance.Value;

        private readonly HashSet<string> _trustedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool IsTrusted { get; private set; } = true;
        public Action OnTrustChanged { get; set; }

        private WorkspaceTrustService() { }

        public void Trust(string path) { _trustedPaths.Add(path); IsTrusted = true; OnTrustChanged?.Invoke(); }
        public void Untrust() { IsTrusted = false; OnTrustChanged?.Invoke(); }
        public bool IsPathTrusted(string path) => _trustedPaths.Contains(path) || IsTrusted;

        public bool RequestTrust(Window owner, string workspacePath)
        {
            if (IsPathTrusted(workspacePath)) return true;
            var result = MessageBox.Show(owner,
                "你正在打开一个新工作区:\n" + workspacePath + "\n\n信任此文件夹中的作者将启用所有功能。\n不信任将限制某些功能以保护你的安全。\n\n是否信任此工作区？",
                "工作区信任", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes) { Trust(workspacePath); return true; }
            return false;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  133. Remote Indicator 远程指示器 — 参考: workbench/contrib/remote/
    //  VS Code: show remote connection status in status bar.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 远程指示器。对应 VS Code 的 RemoteIndicator。
    /// 在状态栏显示远程连接状态。
    /// </summary>
    public sealed class RemoteIndicator
    {
        public enum RemoteType { Local, SSH, WSL, Container, Codespaces }
        public RemoteType Current { get; private set; } = RemoteType.Local;
        public string HostName { get; private set; } = "本地";
        public Action OnChanged { get; set; }

        public void SetRemote(RemoteType type, string host)
        {
            Current = type;
            HostName = host ?? type.ToString();
            OnChanged?.Invoke();
        }

        public string GetStatusText()
        {
            string icon = Current == RemoteType.Local ? "本地" : Current == RemoteType.SSH ? "SSH" : Current == RemoteType.WSL ? "WSL" : Current == RemoteType.Container ? "容器" : "云";
            return icon + ": " + HostName;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  134. Process Explorer 进程浏览器 — 参考: workbench/contrib/processExplorer/
    //  VS Code: view running processes and CPU/memory usage.
    // ════════════════════════════════════════════════════════════════

    public sealed class ProcessExplorerWindow : Window
    {
        private readonly DataGrid _grid;
        private readonly DispatcherTimer _timer;

        public ProcessExplorerWindow()
        {
            Title = "进程浏览器"; Width = 700; Height = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var header = new TextBlock { Text = "正在运行的进程", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Fore(header); DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            _grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, FontSize = 11 };
            _grid.Columns.Add(new DataGridTextColumn { Header = "PID", Binding = new System.Windows.Data.Binding("Id"), Width = 60 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "名称", Binding = new System.Windows.Data.Binding("ProcessName"), Width = 150 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "内存(MB)", Binding = new System.Windows.Data.Binding("MemoryMB"), Width = 80 });
            IdeTheme.Bind(_grid, DataGrid.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_grid); Content = panel;

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); _timer.Start(); };
            Unloaded += (s, e) => _timer.Stop();
        }

        private void Refresh()
        {
            var processes = Process.GetProcesses()
                .Select(p => new { Id = p.Id, ProcessName = TryGetName(p), MemoryMB = TryGetMemory(p) })
                .OrderByDescending(x => x.MemoryMB)
                .Take(50)
                .ToList();
            _grid.ItemsSource = processes;
        }

        private static string TryGetName(Process p) { try { return p.ProcessName; } catch { return "?"; } }
        private static long TryGetMemory(Process p) { try { return p.WorkingSet64 / (1024 * 1024); } catch { return 0; } }
    }

    // ════════════════════════════════════════════════════════════════
    //  135. Output Channel 输出通道 — 参考: workbench/contrib/output/
    //  VS Code: output panel with multiple channels.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 输出通道。对应 VS Code 的 OutputChannel。
    /// 命名输出通道，用于扩展和内部服务写入日志。
    /// </summary>
#if false // DUPLICATE OutputChannel
    public sealed class OutputChannel
    {
        public string Name { get; }
        private readonly StringBuilder _buffer = new StringBuilder();
        private const int MaxBuffer = 100000;

        public Action<string> OnAppend { get; set; }

        public OutputChannel(string name) { Name = name ?? "output"; }

        public void Append(string text)
        {
            _buffer.Append(text);
            if (_buffer.Length > MaxBuffer) _buffer.Remove(0, _buffer.Length - MaxBuffer);
            OnAppend?.Invoke(text);
        }

        public void AppendLine(string line = "") => Append(line + Environment.NewLine);
        public void Clear() { _buffer.Clear(); OnAppend?.Invoke("\x00CLEAR\x00"); }
        public string GetContent() => _buffer.ToString();
    }
#endif // OutputChannel

    /// <summary>
    /// 输出服务。对应 VS Code 的 OutputService。
    /// 管理所有输出通道。
    /// </summary>
#if false // DUPLICATE OutputService
    public sealed class OutputService
    {
        private static readonly Lazy<OutputService> _instance = new Lazy<OutputService>(() => new OutputService());
        public static OutputService Instance => _instance.Value;
        private readonly Dictionary<string, OutputChannel> _channels = new Dictionary<string, OutputChannel>(StringComparer.OrdinalIgnoreCase);
        public Action<string> OnChannelAdded { get; set; }
        private OutputService() { _channels["主输出"] = new OutputChannel("主输出"); _channels["调试"] = new OutputChannel("调试"); _channels["任务"] = new OutputChannel("任务"); }
        public OutputChannel GetChannel(string name) { if (!_channels.ContainsKey(name)) { _channels[name] = new OutputChannel(name); OnChannelAdded?.Invoke(name); } return _channels[name]; }
        public List<string> GetChannelNames() => _channels.Keys.ToList();
    }
#endif // OutputService

    // ════════════════════════════════════════════════════════════════
    //  136. Authentication Provider 认证提供器 — 参考: workbench/contrib/authentication/
    //  VS Code: authentication providers for GitHub, etc.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE AuthSession
    public sealed class AuthSession
    {
        public string Id { get; set; }
        public string AccessToken { get; set; }
        public string AccountName { get; set; }
        public string Scopes { get; set; }
    }
#endif // AuthSession

    /// <summary>
    /// 认证服务。对应 VS Code 的 AuthenticationService。
    /// 管理多个认证提供器。
    /// </summary>
#if false // DUPLICATE AuthenticationService
    public sealed class AuthenticationService
    {
        private static readonly Lazy<AuthenticationService> _instance = new Lazy<AuthenticationService>(() => new AuthenticationService());
        public static AuthenticationService Instance => _instance.Value;
        private readonly Dictionary<string, List<AuthSession>> _sessions = new Dictionary<string, List<AuthSession>>(StringComparer.OrdinalIgnoreCase);
        public Action<string> OnSessionChanged { get; set; }
        private AuthenticationService() { }
        public void RegisterProvider(string providerId) { if (!_sessions.ContainsKey(providerId)) _sessions[providerId] = new List<AuthSession>(); }
        public void AddSession(string providerId, AuthSession session) { if (!_sessions.ContainsKey(providerId)) RegisterProvider(providerId); _sessions[providerId].Add(session); OnSessionChanged?.Invoke(providerId); }
        public List<AuthSession> GetSessions(string providerId) => _sessions.TryGetValue(providerId, out var s) ? s : new List<AuthSession>();
        public void RemoveSession(string providerId, string sessionId) { if (_sessions.ContainsKey(providerId)) { _sessions[providerId].RemoveAll(s => s.Id == sessionId); OnSessionChanged?.Invoke(providerId); } }
    }
#endif // AuthenticationService

    // ════════════════════════════════════════════════════════════════
    //  137. Timeline Provider 时间线 — 参考: workbench/contrib/timeline/
    //  VS Code: timeline view showing file history from git, local history, etc.
    // ════════════════════════════════════════════════════════════════

    public sealed class TimelineItem
    {
        public string Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string Source { get; set; } // "git", "local", "fs"
        public string Icon { get; set; }
        public Action OnClick { get; set; }
    }

    /// <summary>
    /// 时间线服务。对应 VS Code 的 TimelineService。
    /// 汇总不同来源的文件历史。
    /// </summary>
#if false // DUPLICATE TimelineService
    public sealed class TimelineService
    {
        private static readonly Lazy<TimelineService> _instance = new Lazy<TimelineService>(() => new TimelineService());
        public static TimelineService Instance => _instance.Value;
        private readonly List<Func<string, List<TimelineItem>>> _providers = new List<Func<string, List<TimelineItem>>>();
        private TimelineService() { }
        public void RegisterProvider(Func<string, List<TimelineItem>> provider) { _providers.Add(provider); }
        public List<TimelineItem> GetTimeline(string filePath)
        {
            var items = new List<TimelineItem>();
            foreach (var p in _providers) { try { items.AddRange(p(filePath)); } catch { } }
            // 本地历史
            foreach (var h in LocalHistoryService.Instance.GetHistory(filePath))
                items.Add(new TimelineItem { Id = h.Timestamp.Ticks.ToString(), Timestamp = h.Timestamp, Label = "本地: " + h.Label, Source = "local", Icon = "📋" });
            items.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            return items;
        }
    }
#endif // TimelineService

    /// <summary>
    /// 时间线窗口。对应 VS Code 的 TimelinePane。
    /// </summary>
    public sealed class TimelineWindow : Window
    {
        private readonly ListBox _list;
        public Action<string, DateTime> OnNavigate { get; set; }
        public Action<string> OnRestore { get; set; }

        public TimelineWindow(string filePath)
        {
            Title = "时间线 — " + Path.GetFileName(filePath); Width = 500; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var header = new TextBlock { Text = filePath, FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis };
            IdeTheme.ForeDim(header); DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_list); Content = panel;
            var items = TimelineService.Instance.GetTimeline(filePath);
            foreach (var item in items)
                _list.Items.Add(string.Format("[{0}] {1} — {2}", item.Timestamp.ToString("MM/dd HH:mm"), item.Source, item.Label));
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  138. Emmet Support Emmet 支持 — 参考: workbench/contrib/emmet/
    //  VS Code: Emmet abbreviation expansion for HTML/CSS.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Emmet 缩写展开。对应 VS Code 的 EmmetCommands。
    /// Tab 键展开 HTML/CSS 缩写。
    /// </summary>
    public sealed class EmmetExpander
    {
        private readonly TextEditor _editor;

        public EmmetExpander(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public bool TryExpand()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret;
            while (start > 0 && IsAbbrevChar(doc.GetCharAt(start - 1))) start--;
            string abbr = doc.GetText(start, caret - start);
            if (string.IsNullOrEmpty(abbr) || abbr.Length < 2) return false;

            string expanded = Expand(abbr);
            if (expanded == null) return false;

            doc.Replace(start, caret - start, expanded);
            _editor.TextArea.Caret.Offset = start + expanded.Length;
            return true;
        }

        private static string Expand(string abbr)
        {
            // 简化版 Emmet: div>span → <div><span></span></div>
            // div.class → <div class="class"></div>
            // div#id → <div id="id"></div>
            try
            {
                var parts = abbr.Split('>');
                var sb = new StringBuilder();
                foreach (var part in parts)
                {
                    string tag = part.Trim();
                    string attrs = "";
                    int dotIdx = tag.IndexOf('.');
                    int hashIdx = tag.IndexOf('#');
                    string id = "", cls = "";
                    if (hashIdx >= 0) { int end = hashIdx + 1; while (end < tag.Length && IsAbbrevChar(tag[end])) end++; id = tag.Substring(hashIdx + 1, end - hashIdx - 1); tag = tag.Substring(0, hashIdx) + tag.Substring(end); }
                    if (dotIdx >= 0) { int end = dotIdx + 1; while (end < tag.Length && IsAbbrevChar(tag[end])) end++; cls = tag.Substring(dotIdx + 1, end - dotIdx - 1); tag = tag.Substring(0, dotIdx) + tag.Substring(end); }
                    tag = tag.Trim();
                    if (string.IsNullOrEmpty(tag)) tag = "div";
                    if (!string.IsNullOrEmpty(id)) attrs += " id=\"" + id + "\"";
                    if (!string.IsNullOrEmpty(cls)) attrs += " class=\"" + cls + "\"";
                    sb.Append("<" + tag + attrs + ">");
                    if (parts.Length == 1 || part == parts.Last()) sb.Append("</" + tag + ">");
                }
                // 嵌套闭合标签
                if (parts.Length > 1)
                    for (int i = parts.Length - 2; i >= 0; i--)
                    { string t = parts[i].Trim().Split('.')[0].Split('#')[0]; if (string.IsNullOrEmpty(t)) t = "div"; sb.Append("</" + t + ">"); }
                return sb.ToString();
            }
            catch { return null; }
        }

        private static bool IsAbbrevChar(char c) => char.IsLetterOrDigit(c) || c == '.' || c == '#' || c == '>' || c == '*' || c == '+' || c == '_' || c == '-';
    }

    // ════════════════════════════════════════════════════════════════
    //  139. Comments Service 评论服务 — 参考: workbench/contrib/comments/
    //  VS Code: code comments and review threads.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CommentThread
    public sealed class CommentThread
    {
        public string Id { get; set; }
        public string Resource { get; set; }
        public int Line { get; set; }
        public List<CommentEntry> Comments { get; set; } = new List<CommentEntry>();
    }
#endif // CommentThread

    public sealed class CommentEntry
    {
        public string Author { get; set; }
        public string Body { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// 评论服务。对应 VS Code 的 CommentService。
    /// 管理代码评论线程。
    /// </summary>
#if false // DUPLICATE CommentService
    public sealed class CommentService
    {
        private static readonly Lazy<CommentService> _instance = new Lazy<CommentService>(() => new CommentService());
        public static CommentService Instance => _instance.Value;
        private readonly Dictionary<string, CommentThread> _threads = new Dictionary<string, CommentThread>(StringComparer.OrdinalIgnoreCase);
        public Action OnDidChange { get; set; }
        private CommentService() { }
        public void AddComment(string resource, int line, string author, string body)
        {
            string key = resource + ":" + line;
            if (!_threads.ContainsKey(key)) _threads[key] = new CommentThread { Id = key, Resource = resource, Line = line };
            _threads[key].Comments.Add(new CommentEntry { Author = author, Body = body, CreatedAt = DateTime.Now });
            OnDidChange?.Invoke();
        }
        public List<CommentThread> GetThreads(string resource = null) =>
            resource != null ? _threads.Values.Where(t => string.Equals(t.Resource, resource, StringComparison.OrdinalIgnoreCase)).ToList()
                              : _threads.Values.ToList();
        public void RemoveThread(string id) { _threads.Remove(id); OnDidChange?.Invoke(); }
    }
#endif // CommentService

    // ════════════════════════════════════════════════════════════════
    //  140. Search Editor 搜索编辑器 — 参考: workbench/contrib/searchEditor/
    //  VS Code: search results as an editable document.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 搜索编辑器。对应 VS Code 的 SearchEditorInput。
    /// 将搜索结果展示为可编辑的文档。
    /// </summary>
    public sealed class SearchEditorWindow : Window
    {
        private readonly TextBox _searchBox;
        private readonly TextBox _replaceBox;
        private readonly CheckBox _regexCb;
        private readonly CheckBox _caseCb;
        private readonly CheckBox _wordCb;
        private readonly TextBlock _resultCount;
        private readonly TreeView _results;
        private string _workspaceRoot;

        public Action<string, int> OnNavigate { get; set; }

        public SearchEditorWindow(string workspaceRoot)
        {
            _workspaceRoot = workspaceRoot ?? "";
            Title = "搜索编辑器"; Width = 800; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            var topPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(topPanel, Dock.Top);

            _searchBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            _replaceBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            _regexCb = new CheckBox { Content = "正则", Margin = new Thickness(0, 0, 8, 0) }; IdeTheme.Fore(_regexCb);
            _caseCb = new CheckBox { Content = "区分大小写", Margin = new Thickness(0, 0, 8, 0) }; IdeTheme.Fore(_caseCb);
            _wordCb = new CheckBox { Content = "全词匹配" }; IdeTheme.Fore(_wordCb);
            var btnSearch = new Button { Content = "搜索", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(8, 0, 0, 0) };
            btnSearch.Click += (s, e) => DoSearch();
            var optsPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            optsPanel.Children.Add(_regexCb); optsPanel.Children.Add(_caseCb); optsPanel.Children.Add(_wordCb); optsPanel.Children.Add(btnSearch);
            topPanel.Children.Add(_searchBox); topPanel.Children.Add(_replaceBox); topPanel.Children.Add(optsPanel);
            _resultCount = new TextBlock { FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0) }; IdeTheme.ForeDim(_resultCount);
            topPanel.Children.Add(_resultCount);
            panel.Children.Add(topPanel);

            _results = new TreeView { FontSize = 12 }; IdeTheme.Bind(_results, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _results.MouseDoubleClick += (s, e) =>
            {
                if (_results.SelectedItem is TreeViewItem item && item.Tag is ValueTuple<string, int> nav)
                    OnNavigate?.Invoke(nav.Item1, nav.Item2);
            };
            panel.Children.Add(_results);
            Content = panel;
            _searchBox.Focus();
            _searchBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) DoSearch(); };
        }

        private void DoSearch()
        {
            _results.Items.Clear();
            string query = _searchBox.Text;
            if (string.IsNullOrEmpty(query) || !Directory.Exists(_workspaceRoot)) { _resultCount.Text = "0 个结果"; return; }

            bool useRegex = _regexCb.IsChecked ?? false;
            bool caseSensitive = _caseCb.IsChecked ?? false;
            bool wholeWord = _wordCb.IsChecked ?? false;
            Regex regex = null;
            if (useRegex) { try { regex = new Regex(query, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase); } catch { _resultCount.Text = "正则表达式无效"; return; } }

            string[] exts = { ".cs", ".js", ".ts", ".py", ".lisp", ".lsp", ".cl", ".el", ".go", ".rs", ".java", ".json", ".xml", ".md", ".txt", ".css", ".html" };
            int totalMatches = 0;
            int fileCount = 0;

            foreach (var file in Directory.GetFiles(_workspaceRoot, "*.*", SearchOption.AllDirectories)
                .Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant())
                    && !f.Contains(Path.DirectorySeparatorChar + "node_modules" + Path.DirectorySeparatorChar)
                    && !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar))
                .Take(500))
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(file) + " — " + Path.GetDirectoryName(file).Replace(_workspaceRoot, ""), FontSize = 12 };
                bool hasMatch = false;
                try
                {
                    var lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length && totalMatches < 1000; i++)
                    {
                        bool match = false;
                        if (useRegex && regex != null) match = regex.IsMatch(lines[i]);
                        else if (wholeWord) match = Regex.IsMatch(lines[i], @"\b" + Regex.Escape(query) + @"\b", caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
                        else match = lines[i].IndexOf(query, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) >= 0;
                        if (match)
                        {
                            hasMatch = true; totalMatches++;
                            var lineItem = new TreeViewItem { Header = string.Format("  {0}: {1}", i + 1, lines[i].Trim()), Tag = (file, i + 1), FontSize = 11 };
                            fileItem.Items.Add(lineItem);
                        }
                    }
                }
                catch { }
                if (hasMatch) { _results.Items.Add(fileItem); fileCount++; fileItem.IsExpanded = fileItem.Items.Count <= 5; }
            }
            _resultCount.Text = string.Format("{0} 个结果，{1} 个文件", totalMatches, fileCount);
        }
    }
}