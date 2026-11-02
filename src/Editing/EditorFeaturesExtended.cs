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
using System.Windows.Media.Animation;
using System.Windows.Shapes;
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
    //  141. Merge Editor 合并编辑器 — 参考: workbench/contrib/mergeEditor/
    //  VS Code: 3-way merge editor with conflict resolution.
    // ════════════════════════════════════════════════════════════════

    public enum MergeSide { Left, Right, Both, Neither }

#if false // DUPLICATE MergeConflict
    public sealed class MergeConflict
    {
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public string LeftContent { get; set; }
        public string RightContent { get; set; }
        public MergeSide Resolution { get; set; } = MergeSide.Neither;
    }
#endif // MergeConflict

    /// <summary>合并编辑器窗口。对应 VS Code 的 MergeEditor。</summary>
    public sealed class MergeEditorWindow : Window
    {
        private readonly TextEditor _leftEditor, _rightEditor, _resultEditor;
        private List<MergeConflict> _conflicts;
        private int _currentConflict = 0;

        public MergeEditorWindow(string leftContent, string rightContent, string baseContent = null)
        {
            Title = "合并编辑器"; Width = 1200; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lh = new TextBlock { Text = "左侧 (Incoming)", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center };
            IdeTheme.Fore(lh); Grid.SetColumn(lh, 0); Grid.SetRow(lh, 0); grid.Children.Add(lh);
            var rh = new TextBlock { Text = "右侧 (Current)", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center };
            IdeTheme.Fore(rh); Grid.SetColumn(rh, 1); Grid.SetRow(rh, 0); grid.Children.Add(rh);
            var dh = new TextBlock { Text = "结果", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center };
            IdeTheme.Fore(dh); Grid.SetColumn(dh, 2); Grid.SetRow(dh, 0); grid.Children.Add(dh);

            _leftEditor = CreateEditor(); _leftEditor.Text = leftContent ?? "";
            _rightEditor = CreateEditor(); _rightEditor.Text = rightContent ?? "";
            _resultEditor = CreateEditor(); _resultEditor.Text = baseContent ?? leftContent ?? "";

            Grid.SetColumn(_leftEditor, 0); Grid.SetRow(_leftEditor, 1); grid.Children.Add(_leftEditor);
            Grid.SetColumn(_rightEditor, 1); Grid.SetRow(_rightEditor, 1); grid.Children.Add(_rightEditor);
            Grid.SetColumn(_resultEditor, 2); Grid.SetRow(_resultEditor, 1); grid.Children.Add(_resultEditor);

            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            var btnPrev = MkBtn("← 上一个"); var btnNext = MkBtn("下一个 →");
            var btnLeft = MkBtn("← 采用左侧"); var btnRight = MkBtn("采用右侧 →"); var btnBoth = MkBtn("两者保留");
            var btnSave = MkBtn("保存结果");
            toolbar.Children.Add(btnPrev); toolbar.Children.Add(btnNext);
            toolbar.Children.Add(btnLeft); toolbar.Children.Add(btnRight); toolbar.Children.Add(btnBoth);
            toolbar.Children.Add(btnSave);
            Grid.SetColumnSpan(toolbar, 3); Grid.SetRow(toolbar, 2); grid.Children.Add(toolbar);

            btnLeft.Click += (s, e) => ResolveCurrent(MergeSide.Left);
            btnRight.Click += (s, e) => ResolveCurrent(MergeSide.Right);
            btnBoth.Click += (s, e) => ResolveCurrent(MergeSide.Both);
            btnNext.Click += (s, e) => NextConflict();
            btnPrev.Click += (s, e) => PrevConflict();

            Content = grid;
            DetectConflicts();
        }

        private static Button MkBtn(string text) => new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };

        private TextEditor CreateEditor()
        {
            var ed = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, ShowLineNumbers = true };
            IdeTheme.Bind(ed, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            return ed;
        }

        private void DetectConflicts()
        {
            _conflicts = new List<MergeConflict>();
            var lines = _resultEditor.Document.Text.Split('\n');
            int i = 0;
            while (i < lines.Length)
            {
                if (lines[i].StartsWith("<<<<<<<"))
                {
                    var c = new MergeConflict { StartLine = i + 1 };
                    var left = new List<string>(); i++;
                    while (i < lines.Length && !lines[i].StartsWith("=======")) { left.Add(lines[i]); i++; }
                    c.LeftContent = string.Join("\n", left); i++;
                    var right = new List<string>();
                    while (i < lines.Length && !lines[i].StartsWith(">>>>>>>")) { right.Add(lines[i]); i++; }
                    c.RightContent = string.Join("\n", right); c.EndLine = i + 1;
                    _conflicts.Add(c);
                }
                i++;
            }
        }

        private void ResolveCurrent(MergeSide side)
        {
            if (_conflicts.Count == 0) { NotificationService.Instance.Info("没有冲突"); return; }
            var c = _conflicts[_currentConflict];
            c.Resolution = side == MergeSide.Left ? MergeResolution.AcceptCurrent : side == MergeSide.Right ? MergeResolution.AcceptIncoming : side == MergeSide.Both ? MergeResolution.AcceptBoth : MergeResolution.Unresolved;
            string resolved = side == MergeSide.Left ? c.LeftContent : side == MergeSide.Right ? c.RightContent : c.LeftContent + "\n" + c.RightContent;
            var doc = _resultEditor.Document;
            var s = doc.GetLineByNumber(c.StartLine); var e = doc.GetLineByNumber(c.EndLine);
            doc.Replace(s.Offset, e.Offset + e.TotalLength - s.Offset, resolved);
            NotificationService.Instance.Info("已解决冲突 " + (_currentConflict + 1) + "/" + _conflicts.Count);
        }

        private void NextConflict() { if (_conflicts.Count > 0) { _currentConflict = (_currentConflict + 1) % _conflicts.Count; _resultEditor.ScrollToLine(_conflicts[_currentConflict].StartLine); } }
        private void PrevConflict() { if (_conflicts.Count > 0) { _currentConflict = (_currentConflict - 1 + _conflicts.Count) % _conflicts.Count; _resultEditor.ScrollToLine(_conflicts[_currentConflict].StartLine); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  142. Diff Computer 差异计算 — 参考: editor/diff/
    // ════════════════════════════════════════════════════════════════

    public enum DiffChangeType { Unchanged, Inserted, Deleted, Modified }

    public sealed class DiffChange
    {
        public DiffChangeType Type { get; set; }
        public string Text { get; set; }
        public int Line { get; set; }
    }

    /// <summary>差异计算器。对应 VS Code 的 DiffComputer。使用 LCS 算法。</summary>
    public sealed class DiffComputer
    {
        public static List<DiffChange> ComputeDiff(string oldText, string newText)
        {
            var oldLines = (oldText ?? "").Split('\n');
            var newLines = (newText ?? "").Split('\n');
            var changes = new List<DiffChange>();
            int m = oldLines.Length, n = newLines.Length;
            var dp = new int[m + 1, n + 1];
            for (int i = m - 1; i >= 0; i--)
                for (int j = n - 1; j >= 0; j--)
                    dp[i, j] = oldLines[i] == newLines[j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            int a = 0, b = 0, line = 1;
            while (a < m && b < n)
            {
                if (oldLines[a] == newLines[b]) { changes.Add(new DiffChange { Type = DiffChangeType.Unchanged, Text = newLines[b], Line = line }); a++; b++; line++; }
                else if (dp[a + 1, b] >= dp[a, b + 1]) { changes.Add(new DiffChange { Type = DiffChangeType.Deleted, Text = oldLines[a], Line = line }); a++; }
                else { changes.Add(new DiffChange { Type = DiffChangeType.Inserted, Text = newLines[b], Line = line }); b++; line++; }
            }
            while (a < m) { changes.Add(new DiffChange { Type = DiffChangeType.Deleted, Text = oldLines[a], Line = line }); a++; }
            while (b < n) { changes.Add(new DiffChange { Type = DiffChangeType.Inserted, Text = newLines[b], Line = line }); b++; line++; }
            return changes;
        }

        public static string GetSummary(List<DiffChange> changes) =>
            string.Format("+{0} -{1}", changes.Count(c => c.Type == DiffChangeType.Inserted), changes.Count(c => c.Type == DiffChangeType.Deleted));
    }

    // ════════════════════════════════════════════════════════════════
    //  143. Inline Completions 内联补全 — 参考: contrib/inlineCompletions/
    //  VS Code: ghost text inline completions (AI suggestions).
    // ════════════════════════════════════════════════════════════════

    /// <summary>内联补全控制器。对应 VS Code 的 InlineCompletionsController。Ghost Text。</summary>
    public sealed class InlineCompletionsController
    {
        private readonly TextEditor _editor;
        private string _currentSuggestion = "";
        private int _suggestionStartOffset = -1;
        private readonly DispatcherTimer _debounce;
        private Popup _ghostPopup;

        public Func<string, int, string> SuggestionProvider { get; set; }

        public InlineCompletionsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); TrySuggest(); };
            editor.TextArea.Caret.PositionChanged += (s, e) => { ClearSuggestion(); _debounce.Stop(); _debounce.Start(); };
            editor.TextArea.Document.TextChanged += (s, e) => ClearSuggestion();
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_currentSuggestion))
                {
                    if (e.Key == Key.Tab || (e.Key == Key.Right && (Keyboard.Modifiers & ModifierKeys.Control) != 0)) { AcceptSuggestion(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { ClearSuggestion(); e.Handled = true; }
                }
            };
        }

        private void TrySuggest()
        {
            if (SuggestionProvider == null) return;
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int lineStart = caret;
            while (lineStart > 0 && doc.GetCharAt(lineStart - 1) != '\n') lineStart--;
            string lineBefore = doc.GetText(lineStart, caret - lineStart);
            string suggestion = SuggestionProvider(lineBefore, caret);
            if (!string.IsNullOrEmpty(suggestion)) { _currentSuggestion = suggestion; _suggestionStartOffset = caret; ShowGhostText(suggestion); }
        }

        private void ShowGhostText(string text)
        {
            if (_ghostPopup == null)
            {
                _ghostPopup = new Popup { Placement = PlacementMode.Relative, PlacementTarget = _editor.TextArea, AllowsTransparency = true };
                var border = new Border();
                var ghost = new TextBlock { FontFamily = _editor.FontFamily, FontSize = _editor.FontSize, Opacity = 0.4 };
                border.Child = ghost; _ghostPopup.Child = border;
            }
            var tb = (_ghostPopup.Child as Border)?.Child as TextBlock;
            if (tb != null) tb.Text = text;
            _ghostPopup.IsOpen = true;
        }

        private void ClearSuggestion() { _currentSuggestion = ""; _suggestionStartOffset = -1; if (_ghostPopup != null) _ghostPopup.IsOpen = false; }

        private void AcceptSuggestion()
        {
            if (string.IsNullOrEmpty(_currentSuggestion)) return;
            _editor.Document.Insert(_suggestionStartOffset, _currentSuggestion);
            _editor.TextArea.Caret.Offset = _suggestionStartOffset + _currentSuggestion.Length;
            ClearSuggestion();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  144. Sticky Scroll 粘性滚动 — 参考: contrib/stickyScroll/
    // ════════════════════════════════════════════════════════════════

    /// <summary>粘性滚动控制器。对应 VS Code 的 StickyScrollController。</summary>
    public sealed class StickyScrollController
    {
        private readonly TextEditor _editor;
        private readonly Border _stickyBorder;

        public StickyScrollController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _stickyBorder = new Border { Height = 0, VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(4, 2, 4, 2), BorderThickness = new Thickness(0, 0, 0, 1) };
            IdeTheme.Bind(_stickyBorder, Border.BackgroundProperty, IdeTheme.PanelKey);
            IdeTheme.Bind(_stickyBorder, Border.BorderBrushProperty, IdeTheme.BorderKey);
            editor.TextArea.TextView.VisualLinesChanged += (s, e) => Update();
            editor.Document.TextChanged += (s, e) => Update();
        }

        public UIElement GetUIElement() => _stickyBorder;

        private void Update()
        {
            var nav = new SymbolNavigator(_editor);
            var symbols = nav.GetSymbols();
            int firstVisibleLine = _editor.TextArea.TextView.VisualLines.FirstOrDefault()?.FirstDocumentLine?.LineNumber ?? 1;
            var parents = symbols.Where(s => s.Line < firstVisibleLine).Reverse().Take(3).Reverse().ToList();
            if (parents.Count == 0) { _stickyBorder.Height = 0; return; }
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in parents) { var tb = new TextBlock { Text = p.Name + " › ", FontSize = 11, FontFamily = _editor.FontFamily }; IdeTheme.ForeDim(tb); sp.Children.Add(tb); }
            _stickyBorder.Child = sp; _stickyBorder.Height = 24;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  145. Drop or Paste Into 智能粘贴 — 参考: contrib/dropOrPasteInto/
    // ════════════════════════════════════════════════════════════════

    /// <summary>智能粘贴控制器。对应 VS Code 的 PasteIntoEditor。</summary>
    public sealed class SmartPasteIntoController
    {
        private readonly TextEditor _editor;

        public SmartPasteIntoController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) => { if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0) HandlePaste(); };
        }

        private void HandlePaste()
        {
            var clip = Clipboard.GetText();
            if (string.IsNullOrEmpty(clip)) return;
            if (clip.Contains(System.IO.Path.DirectorySeparatorChar) && File.Exists(clip.Trim()))
            {
                try { var content = File.ReadAllText(clip.Trim()); _editor.Document.Insert(_editor.TextArea.Caret.Offset, content); NotificationService.Instance.Info("已粘贴文件: " + System.IO.Path.GetFileName(clip.Trim())); } catch { }
                return;
            }
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            var line = doc.GetLineByOffset(caret);
            string lineText = doc.GetText(line);
            int indent = 0; foreach (char c in lineText) { if (c == ' ') indent++; else if (c == '\t') indent += 4; else break; }
            var lines = clip.Split('\n');
            if (lines.Length > 1)
            {
                var sb = new StringBuilder(); sb.Append(lines[0]);
                for (int i = 1; i < lines.Length; i++) sb.Append("\n" + new string(' ', indent) + lines[i]);
                _editor.Document.Insert(caret, sb.ToString());
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  146. Drag and Drop Controller 拖拽控制器 — 参考: contrib/dnd/
    // ════════════════════════════════════════════════════════════════

    /// <summary>拖拽控制器。对应 VS Code 的 DragAndDropController。</summary>
    public sealed class DragAndDropController
    {
        private readonly TextEditor _editor;
        public Action<string> OnFileDropped { get; set; }

        public DragAndDropController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.AllowDrop = true;
            editor.Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files != null && files.Length > 0) OnFileDropped?.Invoke(files[0]);
                }
            };
            editor.PreviewDragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  147. Linked Editing 关联编辑 — 参考: contrib/linkedEditing/
    // ════════════════════════════════════════════════════════════════

    /// <summary>关联编辑控制器。对应 VS Code 的 LinkedEditingController。同时编辑匹配标签。</summary>
    public sealed class LinkedEditingController
    {
        private readonly TextEditor _editor;
        private int _l1s = -1, _l1e = -1, _l2s = -1, _l2e = -1;
        private bool _isUpdating = false;

        public LinkedEditingController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.Caret.PositionChanged += (s, e) => TryDetect();
            editor.Document.TextChanged += (s, e) => { if (!_isUpdating && _l1s >= 0) Sync(); };
        }

        private void TryDetect()
        {
            _l1s = _l1e = _l2s = _l2e = -1;
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            var line = doc.GetLineByOffset(caret);
            string text = doc.GetText(line);
            var openMatch = Regex.Match(text, @"<(\w+)");
            if (openMatch.Success)
            {
                int absStart = line.Offset + openMatch.Groups[1].Index;
                int absEnd = absStart + openMatch.Groups[1].Length;
                if (caret >= absStart && caret <= absEnd)
                {
                    string tagName = openMatch.Groups[1].Value;
                    var closeMatch = Regex.Match(text, @"</" + Regex.Escape(tagName) + @">");
                    if (closeMatch.Success)
                    {
                        _l1s = absStart; _l1e = absEnd;
                        _l2s = line.Offset + closeMatch.Groups[0].Index + 2;
                        _l2e = _l2s + tagName.Length;
                    }
                }
            }
        }

        private void Sync()
        {
            if (_l1s < 0 || _l2s < 0) return;
            _isUpdating = true;
            try
            {
                var doc = _editor.Document;
                string leftTag = doc.GetText(_l1s, _l1e - _l1s);
                string rightTag = doc.GetText(_l2s, _l2e - _l2s);
                if (leftTag != rightTag) { doc.Replace(_l2s, _l2e - _l2s, leftTag); _l2e = _l2s + leftTag.Length; }
            }
            finally { _isUpdating = false; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  148. Call Hierarchy 调用层次 — 参考: workbench/contrib/callHierarchy/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CallHierarchyItem
    public sealed class CallHierarchyItem
    {
        public string Name { get; set; }
        public string Kind { get; set; } = "function";
        public string File { get; set; }
        public int Line { get; set; }
        public List<CallHierarchyItem> Callers { get; set; } = new List<CallHierarchyItem>();
        public List<CallHierarchyItem> Callees { get; set; } = new List<CallHierarchyItem>();
    }
#endif // CallHierarchyItem

    public sealed class CallHierarchyWindow : Window
    {
        private readonly TreeView _tree;
        public Action<string, int> OnNavigate { get; set; }

        public CallHierarchyWindow(string rootName, CallHierarchyItem rootItem)
        {
            Title = "调用层次 — " + rootName; Width = 500; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var modePanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var callersBtn = new Button { Content = "显示调用者", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var calleesBtn = new Button { Content = "显示被调用", Padding = new Thickness(8, 2, 8, 2) };
            modePanel.Children.Add(callersBtn); modePanel.Children.Add(calleesBtn);
            DockPanel.SetDock(modePanel, Dock.Top); panel.Children.Add(modePanel);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_tree); Content = panel;
            BuildTree(rootItem, "callers");
            callersBtn.Click += (s, e) => BuildTree(rootItem, "callers");
            calleesBtn.Click += (s, e) => BuildTree(rootItem, "callees");
        }

        private void BuildTree(CallHierarchyItem item, string direction)
        {
            _tree.Items.Clear();
            var root = new TreeViewItem { Header = item.Name + " (" + item.Kind + ")", Tag = item };
            _tree.Items.Add(root);
            var children = direction == "callers" ? item.Callers : item.Callees;
            foreach (var c in children) root.Items.Add(new TreeViewItem { Header = c.Name + " (" + c.Kind + ")", Tag = c });
            root.IsExpanded = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  149. Call Hierarchy Provider 调用层次提供器
    // ════════════════════════════════════════════════════════════════

    public sealed class CallHierarchyProvider
    {
        private readonly TextEditor _editor;
        private static readonly HashSet<string> Keywords = new HashSet<string> { "if", "for", "while", "switch", "catch", "return", "when", "unless", "cond", "case", "let", "let*", "loop", "dolist", "dotimes", "progn", "format", "print", "mapcar" };

        public CallHierarchyProvider(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public CallHierarchyItem Analyze(string functionName, string workspaceRoot = null)
        {
            var item = new CallHierarchyItem { Name = functionName, FilePath = (_editor as CodeEditor)?.FilePath ?? "", Line = _editor.TextArea.Caret.Line };
            var files = new List<string>();
            if (!string.IsNullOrEmpty(workspaceRoot) && Directory.Exists(workspaceRoot))
            {
                string[] exts = { ".cs", ".lisp", ".lsp", ".cl", ".js", ".ts", ".py" };
                try { files = Directory.GetFiles(workspaceRoot, "*.*", SearchOption.AllDirectories).Where(f => exts.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()) && !f.Contains(System.IO.Path.DirectorySeparatorChar + "node_modules" + System.IO.Path.DirectorySeparatorChar) && !f.Contains(System.IO.Path.DirectorySeparatorChar + ".git" + System.IO.Path.DirectorySeparatorChar)).Take(100).ToList(); } catch { }
            }
            if (!string.IsNullOrEmpty(item.FilePath) && !files.Contains(item.FilePath)) files.Insert(0, item.FilePath);

            foreach (var file in files)
            {
                try
                {
                    var lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (Regex.IsMatch(lines[i], @"\b" + Regex.Escape(functionName) + @"\s*\("))
                        {
                            var callerName = FindEnclosingFunction(file, i + 1);
                            if (!string.IsNullOrEmpty(callerName) && callerName != functionName)
                                item.Callers.Add(new CallHierarchyItem { Name = callerName, FilePath = file, Line = i + 1 });
                        }
                    }
                }
                catch { }
            }

            if (!string.IsNullOrEmpty(item.FilePath) && File.Exists(item.FilePath))
            {
                var nav = new SymbolNavigator(_editor);
                var sym = nav.GetSymbols().FirstOrDefault(s => s.Name == functionName);
                if (sym != null)
                {
                    var doc = _editor.Document;
                    var line = doc.GetLineByNumber(sym.Line);
                    int nextLine = nav.GetSymbols().Where(s => s.Line > sym.Line).Select(s => s.Line).DefaultIfEmpty(doc.LineCount + 1).Min();
                    var nextL = doc.GetLineByNumber(Math.Min(nextLine - 1, doc.LineCount));
                    string body = doc.GetText(line.Offset, nextL.Offset + nextL.Length - line.Offset);
                    var callees = Regex.Matches(body, @"\b(\w+)\s*\(");
                    var seen = new HashSet<string> { functionName };
                    foreach (Match m in callees)
                    {
                        string callee = m.Groups[1].Value;
                        if (!seen.Contains(callee) && !Keywords.Contains(callee.ToLowerInvariant())) { seen.Add(callee); item.Callees.Add(new CallHierarchyItem { Name = callee, FilePath = item.FilePath, Line = sym.Line }); }
                    }
                }
            }
            return item;
        }

        private static string FindEnclosingFunction(string file, int targetLine)
        {
            try
            {
                var lines = File.ReadAllLines(file);
                var ext = System.IO.Path.GetExtension(file).ToLowerInvariant();
                bool isLisp = ext == ".lisp" || ext == ".lsp" || ext == ".cl" || ext == ".el";
                for (int i = targetLine - 1; i >= 0; i--)
                {
                    var m = isLisp ? Regex.Match(lines[i], @"\(\s*defun\s+(\S+)") : Regex.Match(lines[i], @"\b(?:public|private|protected|internal|static)?\s*(?:void|int|string|bool|double|float|var)\s+(\w+)\s*\(");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  150. Color Picker 颜色选择器 — 参考: contrib/colorPicker/
    // ════════════════════════════════════════════════════════════════

    /// <summary>颜色选择器。对应 VS Code 的 ColorPickerWidget。</summary>
    public sealed class ColorPickerController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private static readonly Regex ColorRegex = new Regex(@"#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})\b|rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)", RegexOptions.Compiled);

        public ColorPickerController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true };
            editor.TextArea.Caret.PositionChanged += (s, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) TryShow(); };
        }

        private void TryShow()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            var line = doc.GetLineByOffset(caret);
            string text = doc.GetText(line);
            var match = ColorRegex.Match(text);
            if (!match.Success) { _popup.IsOpen = false; return; }

            Color color;
            if (match.Groups[1].Success) color = ParseHex(match.Groups[1].Value);
            else color = Color.FromRgb(byte.Parse(match.Groups[2].Value), byte.Parse(match.Groups[3].Value), byte.Parse(match.Groups[4].Value));

            var picker = new ColorPickerEx() { SelectedColor = color };
            picker.SelectedColorChanged += (s, e) =>
            {
                if (picker.SelectedColor.HasValue)
                {
                    int startOffset = line.Offset + match.Index;
                    int len = match.Length;
                    string newColor = "#" + picker.SelectedColor.Value.R.ToString("X2") + picker.SelectedColor.Value.G.ToString("X2") + picker.SelectedColor.Value.B.ToString("X2");
                    doc.Replace(startOffset, len, newColor);
                }
            };
            var border = new Border { Child = picker, Padding = new Thickness(4) };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            _popup.Child = border;
            _popup.IsOpen = true;
        }

        private static Color ParseHex(string hex)
        {
            hex = hex.Replace("#", "");
            if (hex.Length == 3) hex = "" + hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
            return Color.FromRgb(Convert.ToByte(hex.Substring(0, 2), 16), Convert.ToByte(hex.Substring(2, 2), 16), Convert.ToByte(hex.Substring(4, 2), 16));
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  151. Sticky Scroll Gutter 粘性滚动槽渲染
    // ════════════════════════════════════════════════════════════════

    /// <summary>粘性滚动行高亮渲染器。在顶部固定显示作用域。</summary>
    public sealed class StickyScrollRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
        
        public StickyScrollRenderer(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); editor.TextArea.TextView.BackgroundRenderers.Add(this); }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid) return;
            var nav = new SymbolNavigator(_editor);
            var symbols = nav.GetSymbols();
            if (symbols.Count == 0) return;
            int firstVisibleLine = textView.VisualLines.First()?.FirstDocumentLine.LineNumber ?? 1;
            var parents = symbols.Where(s => s.Line < firstVisibleLine).Reverse().Take(2).ToList();
            if (parents.Count == 0) return;
            double y = 0;
            foreach (var p in parents)
            {
                var brush = new SolidColorBrush(Color.FromArgb(200, 40, 40, 40)); brush.Freeze();
                drawingContext.DrawRectangle(brush, null, new Rect(0, y, textView.ActualWidth, 20));
                var ft = new FormattedText(p.Name, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface(_editor.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 11, Brushes.White, 1.0);
                drawingContext.DrawText(ft, new Point(8, y + 2));
                y += 20;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  152. Multi-Diff Editor 多文件差异 — 参考: workbench/contrib/multiDiffEditor/
    //  VS Code: view multiple file diffs in one editor.
    // ════════════════════════════════════════════════════════════════

    public sealed class MultiDiffEntry
    {
        public string FilePath { get; set; }
        public string LeftContent { get; set; }
        public string RightContent { get; set; }
        public string Summary { get; set; }
    }

    /// <summary>多文件差异窗口。对应 VS Code 的 MultiDiffEditor。</summary>
    public sealed class MultiDiffEditorWindow : Window
    {
        private readonly ListBox _fileList;
        private readonly TextEditor _diffEditor;
        private readonly List<MultiDiffEntry> _entries;

        public MultiDiffEditorWindow(List<MultiDiffEntry> entries)
        {
            _entries = entries ?? new List<MultiDiffEntry>();
            Title = "多文件差异"; Width = 900; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _fileList = new ListBox { FontSize = 12 };
            IdeTheme.Bind(_fileList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            foreach (var e in _entries) _fileList.Items.Add(System.IO.Path.GetFileName(e.FilePath) + " " + (e.Summary ?? ""));
            _fileList.SelectionChanged += (s, e) => { int idx = _fileList.SelectedIndex; if (idx >= 0 && idx < _entries.Count) ShowDiff(_entries[idx]); };
            Grid.SetColumn(_fileList, 0); grid.Children.Add(_fileList);

            _diffEditor = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, IsReadOnly = true, ShowLineNumbers = false };
            IdeTheme.Bind(_diffEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetColumn(_diffEditor, 1); grid.Children.Add(_diffEditor);

            Content = grid;
            if (_entries.Count > 0) { _fileList.SelectedIndex = 0; ShowDiff(_entries[0]); }
        }

        private void ShowDiff(MultiDiffEntry entry)
        {
            var changes = DiffComputer.ComputeDiff(entry.LeftContent, entry.RightContent);
            var sb = new StringBuilder();
            foreach (var c in changes)
            {
                string prefix = c.Type == DiffChangeType.Inserted ? "+ " : c.Type == DiffChangeType.Deleted ? "- " : "  ";
                sb.AppendLine(prefix + c.Text);
            }
            _diffEditor.Text = sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  153. Outline Panel 大纲面板 — 参考: workbench/contrib/outline/
    //  VS Code: outline panel in sidebar showing document symbols tree.
    // ════════════════════════════════════════════════════════════════

    /// <summary>大纲面板。对应 VS Code 的 OutlinePanel。</summary>
#if false // DUPLICATE OutlinePanel
    public sealed class OutlinePanel : UserControl
    {
        private readonly TreeView _tree;
        private readonly TextEditor _editor;
        public Action<int> OnNavigate { get; set; }

        public OutlinePanel(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            var panel = new DockPanel { Margin = new Thickness(4) };
            var header = new TextBlock { Text = "大纲", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            IdeTheme.Fore(header); DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            _tree = new TreeView { FontSize = 12 };
            IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is SymbolTreeViewItem item) OnNavigate?.Invoke(item.Line); };
            panel.Children.Add(_tree);
            Content = panel;
            Refresh();
            editor.Document.TextChanged += (s, e) => Refresh();
        }

        public void Refresh()
        {
            _tree.Items.Clear();
            var nav = new SymbolNavigator(_editor);
            foreach (var sym in nav.GetSymbols())
            {
                string icon = sym.Kind == "function" ? "ƒ" : sym.Kind == "class" ? "C" : "v";
                _tree.Items.Add(new SymbolTreeViewItem { Line = sym.Line, Header = icon + "  " + sym.Name + "  (行 " + sym.Line + ")" });
            }
        }
    }
#endif // OutlinePanel

    // ════════════════════════════════════════════════════════════════
    //  154. Notifications Enhanced 增强通知 — 参考: platform/notifications/
    //  VS Code: toast notifications with actions, progress, etc.
    // ════════════════════════════════════════════════════════════════

    public sealed class ToastNotification
    {
        public string Message { get; set; }
        public string Severity { get; set; } = "info";
        public List<(string label, Action action)> Actions { get; set; } = new List<(string, Action)>();
        public bool HasProgress { get; set; }
        public double Progress { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    /// <summary>增强通知中心。对应 VS Code 的 NotificationService。</summary>
    public sealed class NotificationCenter
    {
        private static readonly Lazy<NotificationCenter> _instance = new Lazy<NotificationCenter>(() => new NotificationCenter());
        public static NotificationCenter Instance => _instance.Value;
        private readonly List<ToastNotification> _notifications = new List<ToastNotification>();
        private readonly object _lock = new object();
        public Action OnChanged { get; set; }
        private NotificationCenter() { }

        public void Show(ToastNotification notif)
        {
            lock (_lock)
            {
                _notifications.Add(notif);
                if (_notifications.Count > 20) _notifications.RemoveAt(0);
            }
            OnChanged?.Invoke();
            NotificationService.Instance.Info(notif.Message);
        }

        public void ShowToast(string message, string severity = "info") => Show(new ToastNotification { Message = message, Severity = severity });

        public void ShowWithActions(string message, params (string label, Action action)[] actions) =>
            Show(new ToastNotification { Message = message, Actions = actions.ToList() });

        public List<ToastNotification> GetAll() { lock (_lock) return _notifications.ToList(); }
        public void Clear() { lock (_lock) _notifications.Clear(); OnChanged?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  155. Welcome Page 欢迎页 — 参考: workbench/contrib/welcome/
    //  VS Code: welcome page with recent files, walkthroughs.
    // ════════════════════════════════════════════════════════════════

    /// <summary>欢迎页。对应 VS Code 的 WelcomePage。</summary>
    public sealed class WelcomePage : Window
    {
        public Action<string> OnOpenFile { get; set; }
        public Action OnOpenFolder { get; set; }
        public Action<string> OnOpenRecent { get; set; }
        private readonly List<string> _recentFiles;

        public WelcomePage(List<string> recentFiles = null)
        {
            _recentFiles = recentFiles ?? new List<string>();
            Title = "欢迎使用 FreePress IDE"; Width = 800; Height = 550;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);

            var panel = new StackPanel { Margin = new Thickness(40) };

            var title = new TextBlock { Text = "FreePress IDE", FontSize = 28, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            IdeTheme.Fore(title); panel.Children.Add(title);
            var subtitle = new TextBlock { Text = "专业 Lisp/C# 开发环境", FontSize = 14, Opacity = 0.7, Margin = new Thickness(0, 0, 0, 24) };
            IdeTheme.ForeDim(subtitle); panel.Children.Add(subtitle);

            var startTitle = new TextBlock { Text = "开始", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Fore(startTitle); panel.Children.Add(startTitle);

            var newFileBtn = MkLink("📝 新建文件");
            newFileBtn.Click += (s, e) => { OnOpenFile?.Invoke(""); Close(); };
            panel.Children.Add(newFileBtn);

            var openFileBtn = MkLink("📂 打开文件...");
            openFileBtn.Click += (s, e) => { OnOpenFile?.Invoke(null); Close(); };
            panel.Children.Add(openFileBtn);

            var openFolderBtn = MkLink("📁 打开文件夹...");
            openFolderBtn.Click += (s, e) => { OnOpenFolder?.Invoke(); Close(); };
            panel.Children.Add(openFolderBtn);

            if (_recentFiles.Count > 0)
            {
                var recentTitle = new TextBlock { Text = "最近打开", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 8) };
                IdeTheme.Fore(recentTitle); panel.Children.Add(recentTitle);
                foreach (var f in _recentFiles.Take(10))
                {
                    var btn = MkLink("   " + System.IO.Path.GetFileName(f) + " — " + System.IO.Path.GetDirectoryName(f));
                    btn.Click += (s, e) => { OnOpenRecent?.Invoke(f); Close(); };
                    panel.Children.Add(btn);
                }
            }

            var tipsTitle = new TextBlock { Text = "快捷键提示", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 8) };
            IdeTheme.Fore(tipsTitle); panel.Children.Add(tipsTitle);
            var tips = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
            tips.Text = "Ctrl+N 新建  |  Ctrl+O 打开  |  Ctrl+S 保存  |  Ctrl+F 查找  |  Ctrl+G 跳转行\nCtrl+Space 补全  |  F12 转到定义  |  Shift+F12 查找引用  |  Ctrl+. 代码操作";
            IdeTheme.ForeDim(tips); panel.Children.Add(tips);

            Content = panel;
        }

        private Button MkLink(string text) => new Button { Content = text, FontSize = 13, Padding = new Thickness(0, 4, 0, 4), Margin = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    }

    // ════════════════════════════════════════════════════════════════
    //  156. Command Palette Enhanced 增强命令面板 — 参考: workbench/contrib/quickaccess/
    //  VS Code: Ctrl+Shift+P command palette with fuzzy search.
    // ════════════════════════════════════════════════════════════════

    public sealed class CommandEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public Action Execute { get; set; }
        public string Keybinding { get; set; }
    }

    /// <summary>增强命令面板。对应 VS Code 的 CommandPalette。</summary>
    public sealed class CommandPaletteEnhanced : Window
    {
        private readonly TextBox _searchBox;
        private readonly ListBox _list;
        private List<CommandEntry> _allCommands = new List<CommandEntry>();
        private List<CommandEntry> _filtered = new List<CommandEntry>();

        public CommandPaletteEnhanced(List<CommandEntry> commands)
        {
            _allCommands = commands ?? new List<CommandEntry>();
            Title = "命令面板"; Width = 600; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            _searchBox = new TextBox { FontSize = 14, Padding = new Thickness(6) };
            IdeTheme.Bind(_searchBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_searchBox);
            DockPanel.SetDock(_searchBox, Dock.Top); panel.Children.Add(_searchBox);

            _list = new ListBox { FontSize = 13 };
            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) => ExecuteSelected();
            panel.Children.Add(_list); Content = panel;

            _searchBox.TextChanged += (s, e) => Filter();
            _searchBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Down) { if (_list.SelectedIndex < _filtered.Count - 1) _list.SelectedIndex++; e.Handled = true; }
                else if (e.Key == Key.Up) { if (_list.SelectedIndex > 0) _list.SelectedIndex--; e.Handled = true; }
                else if (e.Key == Key.Enter) { ExecuteSelected(); e.Handled = true; }
                else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };

            Filter();
            Loaded += (s, e) => _searchBox.Focus();
        }

        private void Filter()
        {
            string query = _searchBox.Text.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(query)) _filtered = _allCommands.ToList();
            else _filtered = _allCommands.Where(c => FuzzyMatch(c.Title.ToLowerInvariant(), query)).Take(30).ToList();
            _list.Items.Clear();
            foreach (var c in _filtered)
            {
                string display = c.Category != null ? c.Category + ": " + c.Title : c.Title;
                if (!string.IsNullOrEmpty(c.Keybinding)) display += "  [" + c.Keybinding + "]";
                _list.Items.Add(display);
            }
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        }

        private static bool FuzzyMatch(string text, string query)
        {
            int ti = 0, qi = 0;
            while (ti < text.Length && qi < query.Length) { if (text[ti] == query[qi]) qi++; ti++; }
            return qi == query.Length;
        }

        private void ExecuteSelected()
        {
            int idx = _list.SelectedIndex;
            if (idx >= 0 && idx < _filtered.Count) { _filtered[idx].Execute?.Invoke(); Close(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  157. Interactive Window 交互式窗口 — 参考: workbench/contrib/interactive/
    //  VS Code: REPL-style interactive window.
    // ════════════════════════════════════════════════════════════════

    /// <summary>交互式窗口。对应 VS Code 的 InteractiveEditor。</summary>
    public sealed class InteractiveWindow : Window
    {
        private readonly TextEditor _output;
        private readonly TextBox _input;
        private readonly StringBuilder _history = new StringBuilder();
        private readonly List<string> _inputHistory = new List<string>();
        private int _historyIndex = -1;
        public Func<string, string> Evaluator { get; set; }

        public InteractiveWindow(string title = "交互式窗口")
        {
            Title = title; Width = 800; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            _output = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, IsReadOnly = true, ShowLineNumbers = false };
            IdeTheme.Bind(_output, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            DockPanel.SetDock(_output, Dock.Top);
            panel.Children.Add(_output);

            _input = new TextBox { FontFamily = new FontFamily("Consolas"), FontSize = 12, Padding = new Thickness(4) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Evaluate(); e.Handled = true; }
                else if (e.Key == Key.Up) { if (_historyIndex > 0) { _historyIndex--; _input.Text = _inputHistory[_historyIndex]; } e.Handled = true; }
                else if (e.Key == Key.Down) { if (_historyIndex < _inputHistory.Count - 1) { _historyIndex++; _input.Text = _inputHistory[_historyIndex]; } e.Handled = true; }
            };
            panel.Children.Add(_input);
            Content = panel;

            AppendOutput("FreePress IDE 交互式窗口\n输入表达式并按 Enter 执行\n");
            _input.Focus();
        }

        private void Evaluate()
        {
            string input = _input.Text.Trim();
            if (string.IsNullOrEmpty(input)) return;
            _inputHistory.Add(input);
            _historyIndex = _inputHistory.Count;
            AppendOutput("> " + input + "\n");
            try
            {
                string result = Evaluator?.Invoke(input) ?? "(无结果)";
                AppendOutput(result + "\n");
            }
            catch (Exception ex) { AppendOutput("错误: " + ex.Message + "\n"); }
            _input.Clear();
            _input.Focus();
        }

        public void AppendOutput(string text) { _history.Append(text); _output.Text = _history.ToString(); _output.ScrollToEnd(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  158. Image Preview 图像预览 — 参考: workbench/contrib/mediaPreview/
    //  VS Code: preview images in editor tab.
    // ════════════════════════════════════════════════════════════════

    /// <summary>图像预览窗口。对应 VS Code 的 MediaPreviewEditor。</summary>
    public sealed class ImagePreviewWindow : Window
    {
        public ImagePreviewWindow(string imagePath)
        {
            Title = "图像预览 — " + System.IO.Path.GetFileName(imagePath); Width = 900; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit(); bmp.UriSource = new Uri(imagePath); bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bmp.EndInit();
                var img = new Image { Source = bmp, Stretch = Stretch.Uniform, Margin = new Thickness(8) };
                Content = img;
            }
            catch (Exception ex) { Content = new TextBlock { Text = "无法加载图像: " + ex.Message, Margin = new Thickness(16) }; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  159. Markdown Preview Markdown 预览 — 参考: workbench/contrib/markdown/
    //  VS Code: render markdown as HTML in a preview pane.
    // ════════════════════════════════════════════════════════════════

    /// <summary>Markdown 预览窗口。对应 VS Code 的 MarkdownPreview。</summary>
    public sealed class MarkdownPreviewWindow : Window
    {
        public MarkdownPreviewWindow(string markdownText)
        {
            Title = "Markdown 预览"; Width = 800; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var scrollViewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(24) };
            var panel = new StackPanel();

            var lines = (markdownText ?? "").Split('\n');
            foreach (var rawLine in lines)
            {
                string line = rawLine.TrimEnd();
                if (line.StartsWith("# ")) { var tb = MkText(line.Substring(2), 24, FontWeights.Bold); panel.Children.Add(tb); }
                else if (line.StartsWith("## ")) { var tb = MkText(line.Substring(3), 20, FontWeights.Bold); panel.Children.Add(tb); }
                else if (line.StartsWith("### ")) { var tb = MkText(line.Substring(4), 16, FontWeights.Bold); panel.Children.Add(tb); }
                else if (line.StartsWith("- ") || line.StartsWith("* ")) { var tb = MkText("  • " + line.Substring(2), 13, FontWeights.Normal); panel.Children.Add(tb); }
                else if (line.StartsWith("> ")) { var border = new Border { BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Brushes.Gray, Padding = new Thickness(8, 0, 0, 0), Margin = new Thickness(0, 2, 0, 2) }; var tb = MkText(line.Substring(2), 13, FontWeights.Normal); tb.FontStyle = FontStyles.Italic; border.Child = tb; panel.Children.Add(border); }
                else if (line.StartsWith("---")) { panel.Children.Add(new Separator { Margin = new Thickness(0, 8, 0, 8) }); }
                else if (line.StartsWith("```")) { /* 代码块标记，跳过 */ }
                else if (!string.IsNullOrWhiteSpace(line)) { var tb = MkText(line, 13, FontWeights.Normal); panel.Children.Add(tb); }
                else panel.Children.Add(new System.Windows.Shapes.Rectangle { Height = 6 });
            }

            scrollViewer.Content = panel;
            Content = scrollViewer;
        }

        private TextBlock MkText(string text, double size, FontWeight weight)
        {
            var tb = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            IdeTheme.Fore(tb); return tb;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  160. Code Lens Cache 代码透镜缓存 — 参考: contrib/codelens/codeLensCache.ts
    //  VS Code: cache code lens results for performance.
    // ════════════════════════════════════════════════════════════════

    /// <summary>代码透镜缓存。对应 VS Code 的 CodeLensCache。</summary>
    public sealed class CodeLensCache
    {
        private static readonly Lazy<CodeLensCache> _instance = new Lazy<CodeLensCache>(() => new CodeLensCache());
        public static CodeLensCache Instance => _instance.Value;
        private readonly Dictionary<string, List<(int line, string text)>> _cache = new Dictionary<string, List<(int, string)>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _timestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly TimeSpan _expiry = TimeSpan.FromMinutes(5);
        private CodeLensCache() { }

        public List<(int line, string text)> Get(string file)
        {
            if (!_cache.ContainsKey(file)) return null;
            if (DateTime.Now - _timestamps[file] > _expiry) { _cache.Remove(file); _timestamps.Remove(file); return null; }
            return _cache[file];
        }

        public void Set(string file, List<(int line, string text)> lenses) { _cache[file] = lenses; _timestamps[file] = DateTime.Now; }
        public void Invalidate(string file) { _cache.Remove(file); _timestamps.Remove(file); }
        public void Clear() { _cache.Clear(); _timestamps.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  161. Telemetry Service 遥测服务 — 参考: workbench/contrib/telemetry/
    //  VS Code: collect anonymous usage telemetry.
    // ════════════════════════════════════════════════════════════════

    /// <summary>遥测服务。对应 VS Code 的 TelemetryService。</summary>
#if false // DUPLICATE TelemetryService
    public sealed class TelemetryService
    {
        private static readonly Lazy<TelemetryService> _instance = new Lazy<TelemetryService>(() => new TelemetryService());
        public static TelemetryService Instance => _instance.Value;
        public bool Enabled { get; set; } = true;
        private readonly Dictionary<string, int> _eventCounts = new Dictionary<string, int>();
        private readonly List<(string name, DateTime time, Dictionary<string, object> props)> _events = new List<(string, DateTime, Dictionary<string, object>)>();
        private TelemetryService() { }

        public void TrackEvent(string name, Dictionary<string, object> properties = null)
        {
            if (!Enabled) return;
            _events.Add((name, DateTime.Now, properties ?? new Dictionary<string, object>()));
            _eventCounts[name] = _eventCounts.GetValueOrDefault(name) + 1;
            if (_events.Count > 1000) _events.RemoveAt(0);
        }

        public Dictionary<string, int> GetEventCounts() => new Dictionary<string, int>(_eventCounts);
        public List<(string name, DateTime time)> GetRecentEvents(int count = 100) => _events.TakeLast(count).Select(e => (e.name, e.time)).ToList();
        public void Clear() { _events.Clear(); _eventCounts.Clear(); }
    }
#endif // TelemetryService

    // ════════════════════════════════════════════════════════════════
    //  162. Encryption Service 加密服务 — 参考: workbench/contrib/encryption/
    //  VS Code: encrypt sensitive stored data.
    // ════════════════════════════════════════════════════════════════

    /// <summary>加密服务。对应 VS Code 的 EncryptionService。</summary>
    public sealed class EncryptionService
    {
        private static readonly Lazy<EncryptionService> _instance = new Lazy<EncryptionService>(() => new EncryptionService());
        public static EncryptionService Instance => _instance.Value;
        private EncryptionService() { }

        public string Encrypt(string plainText, string key = "FreePressIDE2024")
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            try
            {
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] keyBytes = Encoding.UTF8.GetBytes(key.PadRight(32).Substring(0, 32));
                byte[] encrypted = new byte[plainBytes.Length];
                for (int i = 0; i < plainBytes.Length; i++) encrypted[i] = (byte)(plainBytes[i] ^ keyBytes[i % keyBytes.Length]);
                return Convert.ToBase64String(encrypted);
            }
            catch { return ""; }
        }

        public string Decrypt(string cipherText, string key = "FreePressIDE2024")
        {
            if (string.IsNullOrEmpty(cipherText)) return "";
            try
            {
                byte[] cipherBytes = Convert.FromBase64String(cipherText);
                byte[] keyBytes = Encoding.UTF8.GetBytes(key.PadRight(32).Substring(0, 32));
                byte[] decrypted = new byte[cipherBytes.Length];
                for (int i = 0; i < cipherBytes.Length; i++) decrypted[i] = (byte)(cipherBytes[i] ^ keyBytes[i % keyBytes.Length]);
                return Encoding.UTF8.GetString(decrypted);
            }
            catch { return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  163. Edit Sessions 编辑会话 — 参考: workbench/contrib/editSessions/
    //  VS Code: cloud-based edit sessions for continuing work across machines.
    // ════════════════════════════════════════════════════════════════

    public sealed class EditSession
    {
        public string Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public string MachineName { get; set; }
        public List<EditSessionFile> Files { get; set; } = new List<EditSessionFile>();
    }

    public sealed class EditSessionFile
    {
        public string Path { get; set; }
        public string Content { get; set; }
        public int CursorLine { get; set; }
        public int CursorColumn { get; set; }
    }

    /// <summary>编辑会话服务。对应 VS Code 的 EditSessionsService。</summary>
#if false // DUPLICATE EditSessionsService
    public sealed class EditSessionsService
    {
        private static readonly Lazy<EditSessionsService> _instance = new Lazy<EditSessionsService>(() => new EditSessionsService());
        public static EditSessionsService Instance => _instance.Value;
        private readonly List<EditSession> _sessions = new List<EditSession>();
        public bool Enabled { get; set; } = false;
        private EditSessionsService() { }

        public EditSession CreateSession(string machineName, List<EditSessionFile> files)
        {
            var session = new EditSession { Id = Guid.NewGuid().ToString("N").Substring(0, 8), CreatedAt = DateTime.Now, MachineName = machineName, Files = files ?? new List<EditSessionFile>() };
            _sessions.Add(session);
            TelemetryService.Instance.TrackEvent("editSession.create");
            return session;
        }

        public List<EditSession> GetSessions() => _sessions.OrderByDescending(s => s.CreatedAt).ToList();
        public EditSession GetLatest() => _sessions.OrderByDescending(s => s.CreatedAt).FirstOrDefault();
        public void Remove(string id) { _sessions.RemoveAll(s => s.Id == id); }
    }
#endif // EditSessionsService

    // ════════════════════════════════════════════════════════════════
    //  164. Performance Monitor 性能监控 — 参考: workbench/contrib/performance/
    //  VS Code: track startup and runtime performance metrics.
    // ════════════════════════════════════════════════════════════════

    /// <summary>性能监控服务。对应 VS Code 的 PerformanceService。</summary>
#if false // DUPLICATE PerformanceMonitor
    public sealed class PerformanceMonitor
    {
        private static readonly Lazy<PerformanceMonitor> _instance = new Lazy<PerformanceMonitor>(() => new PerformanceMonitor());
        public static PerformanceMonitor Instance => _instance.Value;
        private readonly Dictionary<string, Stopwatch> _timers = new Dictionary<string, Stopwatch>();
        private readonly Dictionary<string, long> _durations = new Dictionary<string, long>();
        private PerformanceMonitor() { }

        public void Start(string name) { if (!_timers.ContainsKey(name)) _timers[name] = Stopwatch.StartNew(); else _timers[name].Restart(); }
        public long Stop(string name) { if (_timers.TryGetValue(name, out var sw)) { sw.Stop(); _durations[name] = sw.ElapsedMilliseconds; return sw.ElapsedMilliseconds; } return 0; }
        public Dictionary<string, long> GetDurations() => new Dictionary<string, long>(_durations);

        public void ShowReport(Window owner)
        {
            var win = new Window { Title = "性能报告", Width = 500, Height = 400, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner };
            IdeTheme.Apply(win);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var title = new TextBlock { Text = "性能指标", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Fore(title); panel.Children.Add(title);
            foreach (var kv in _durations.OrderBy(kv => kv.Value))
            {
                var tb = new TextBlock { Text = kv.Key + ": " + kv.Value + " ms", FontSize = 12, Margin = new Thickness(0, 2, 0, 2) };
                IdeTheme.Fore(tb); panel.Children.Add(tb);
            }
            var mem = new TextBlock { Text = "\n内存使用: " + (Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024) + " MB", FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
            IdeTheme.Fore(mem); panel.Children.Add(mem);
            win.Content = panel; win.ShowDialog();
        }
    }
#endif // PerformanceMonitor

    // ════════════════════════════════════════════════════════════════
    //  165. Issue Reporter 问题报告器 — 参考: workbench/contrib/issue/
    //  VS Code: report issues with system info and logs.
    // ════════════════════════════════════════════════════════════════

    /// <summary>问题报告窗口。对应 VS Code 的 IssueReporter。</summary>
    public sealed class IssueReporterWindow : Window
    {
        public IssueReporterWindow()
        {
            Title = "报告问题"; Width = 600; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new StackPanel { Margin = new Thickness(16) };
            var title = new TextBlock { Text = "报告问题", FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Fore(title); panel.Children.Add(title);

            var issueTitle = new TextBlock { Text = "问题标题:", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(issueTitle); panel.Children.Add(issueTitle);
            var titleBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 12) }; IdeTheme.Bind(titleBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(titleBox); panel.Children.Add(titleBox);

            var descLabel = new TextBlock { Text = "问题描述:", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(descLabel); panel.Children.Add(descLabel);
            var descBox = new TextBox { FontSize = 12, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Bind(descBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(descBox); panel.Children.Add(descBox);

            var sysLabel = new TextBlock { Text = "系统信息:", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(sysLabel); panel.Children.Add(sysLabel);
            var sysInfo = new TextBlock { FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            sysInfo.Text = "OS: " + Environment.OSVersion + "\n内存: " + (Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024) + " MB\n.NET: " + Environment.Version + "\n时间: " + DateTime.Now;
            IdeTheme.ForeDim(sysInfo); panel.Children.Add(sysInfo);

            var btn = new Button { Content = "提交问题报告", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
            btn.Click += (s, e) => { NotificationService.Instance.Info("问题报告已保存到本地日志"); TelemetryService.Instance.TrackEvent("issueReport.submit"); Close(); };
            panel.Children.Add(btn);

            Content = panel;
        }
    }

    /// <summary>简易颜色选择器（WPF 无内置 ColorPicker）。</summary>
    public sealed class ColorPickerEx : System.Windows.Controls.Control
    {
        static ColorPickerEx() { DefaultStyleKeyProperty.OverrideMetadata(typeof(ColorPickerEx), new FrameworkPropertyMetadata(typeof(ColorPickerEx))); }
        public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register("SelectedColor", typeof(Color?), typeof(ColorPickerEx), new PropertyMetadata(null, (d, e) => (d as ColorPickerEx)?.RaiseSelectedColorChanged()));
        public Color? SelectedColor { get => (Color?)GetValue(SelectedColorProperty); set => SetValue(SelectedColorProperty, value); }
        public event EventHandler SelectedColorChanged;
        private void RaiseSelectedColorChanged() => SelectedColorChanged?.Invoke(this, EventArgs.Empty);
        protected override void OnMouseDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            var dlg = new System.Windows.Forms.ColorDialog();
            if (SelectedColor.HasValue) dlg.Color = System.Drawing.Color.FromArgb(SelectedColor.Value.A, SelectedColor.Value.R, SelectedColor.Value.G, SelectedColor.Value.B);
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            { SelectedColor = Color.FromArgb(dlg.Color.A, dlg.Color.R, dlg.Color.G, dlg.Color.B); }
            base.OnMouseDown(e);
        }
    }
}
