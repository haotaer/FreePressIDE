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
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  241. Debug Service 调试服务 — 参考: workbench/contrib/debug/
    //  VS Code: debug sessions, breakpoints, call stack, variables.
    // ════════════════════════════════════════════════════════════════

    public sealed class Breakpoint
    {
        public string File { get; set; }
        public int Line { get; set; }
        public bool Enabled { get; set; } = true;
        public string Condition { get; set; }
        public string HitCondition { get; set; }
        public string LogMessage { get; set; }
    }

#if false // DUPLICATE StackFrame
    public sealed class StackFrame
    {
        public string Function { get; set; }
        public string File { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
    }
#endif // StackFrame

#if false // DUPLICATE DebugVariable
    public sealed class DebugVariable
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public string Type { get; set; }
        public List<DebugVariable> Children { get; set; } = new List<DebugVariable>();
    }
#endif // DebugVariable

#if false // DUPLICATE DebugSession
    public sealed class DebugSession
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool IsRunning { get; set; }
        public List<Breakpoint> Breakpoints { get; set; } = new List<Breakpoint>();
        public List<StackFrame> CallStack { get; set; } = new List<StackFrame>();
        public List<DebugVariable> Variables { get; set; } = new List<DebugVariable>();
        public List<DebugVariable> WatchExpressions { get; set; } = new List<DebugVariable>();
    }
#endif // DebugSession

#if false // DUPLICATE DebugState
    public enum DebugState { Inactive, Running, Paused, Terminated }
#endif // DebugState

    /// <summary>调试服务。对应 VS Code 的 DebugService。</summary>
    public sealed class DebugService
    {
        private static readonly Lazy<DebugService> _instance = new Lazy<DebugService>(() => new DebugService());
        public static DebugService Instance => _instance.Value;
        private readonly List<Breakpoint> _breakpoints = new List<Breakpoint>();
        private DebugSession _currentSession;
        public DebugState State { get; private set; } = DebugState.Inactive;
        public Action<DebugState> OnStateChanged { get; set; }
        public Action<string> OnOutput { get; set; }
        private DebugService() { }

        public void AddBreakpoint(Breakpoint bp) { _breakpoints.Add(bp); OnStateChanged?.Invoke(State); }
        public void RemoveBreakpoint(string file, int line) { _breakpoints.RemoveAll(b => b.File == file && b.Line == line); OnStateChanged?.Invoke(State); }
        public void ToggleBreakpoint(string file, int line) { var bp = _breakpoints.FirstOrDefault(b => b.File == file && b.Line == line); if (bp != null) _breakpoints.Remove(bp); else _breakpoints.Add(new Breakpoint { File = file, Line = line }); OnStateChanged?.Invoke(State); }
        public List<Breakpoint> GetBreakpoints() => _breakpoints.ToList();
        public List<Breakpoint> GetBreakpoints(string file) => _breakpoints.Where(b => b.File == file).ToList();

        public void Start(string programPath, string args = null)
        {
            State = DebugState.Running;
            _currentSession = new DebugSession { Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = Path.GetFileName(programPath), State = DebugState.Running };
            OnOutput?.Invoke("调试会话已启动: " + programPath + "\n");
            OnStateChanged?.Invoke(State);
            TelemetryService.Instance.TrackEvent("debug.start");
        }

        public void Pause() { State = DebugState.Paused; OnOutput?.Invoke("执行已暂停\n"); OnStateChanged?.Invoke(State); }
        public void Continue() { State = DebugState.Running; OnOutput?.Invoke("继续执行\n"); OnStateChanged?.Invoke(State); }
        public void StepOver() { OnOutput?.Invoke("单步跳过\n"); }
        public void StepInto() { OnOutput?.Invoke("单步进入\n"); }
        public void StepOut() { OnOutput?.Invoke("单步跳出\n"); }
        public void Stop() { State = DebugState.Inactive; if (_currentSession != null) _currentSession.State = DebugState.Inactive; OnOutput?.Invoke("调试会话已停止\n"); OnStateChanged?.Invoke(State); }
        public DebugSession GetCurrentSession() => _currentSession;
    }

    /// <summary>调试工具栏。对应 VS Code 的 DebugToolbar。</summary>
    public sealed class DebugToolbar : Window
    {
        public DebugToolbar()
        {
            Title = "调试"; Width = 300; Height = 50;
            WindowStyle = WindowStyle.ToolWindow;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var btnContinue = MkBtn("▶"); var btnPause = MkBtn("⏸"); var btnStepOver = MkBtn("⏭"); var btnStepInto = MkBtn("⤵"); var btnStepOut = MkBtn("⤴"); var btnStop = MkBtn("⏹");
            btnContinue.Click += (s, e) => DebugService.Instance.Continue();
            btnPause.Click += (s, e) => DebugService.Instance.Pause();
            btnStepOver.Click += (s, e) => DebugService.Instance.StepOver();
            btnStepInto.Click += (s, e) => DebugService.Instance.StepInto();
            btnStepOut.Click += (s, e) => DebugService.Instance.StepOut();
            btnStop.Click += (s, e) => DebugService.Instance.Stop();
            panel.Children.Add(btnContinue); panel.Children.Add(btnPause); panel.Children.Add(btnStepOver); panel.Children.Add(btnStepInto); panel.Children.Add(btnStepOut); panel.Children.Add(btnStop);
            Content = panel;
        }
        private static Button MkBtn(string text) => new Button { Content = text, FontSize = 16, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(2) };
    }

    // ════════════════════════════════════════════════════════════════
    //  242. Context Menu Service 上下文菜单 — 参考: editor/contrib/contextmenu/
    // ════════════════════════════════════════════════════════════════

    public sealed class EditorContextMenu
    {
        private readonly TextEditor _editor;

        public EditorContextMenu(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _editor.ContextMenu = BuildMenu();
        }

        private ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            var miCut = new MenuItem { Header = "剪切\tCtrl+X" }; miCut.Click += (s, e) => _editor.Cut();
            var miCopy = new MenuItem { Header = "复制\tCtrl+C" }; miCopy.Click += (s, e) => _editor.Copy();
            var miPaste = new MenuItem { Header = "粘贴\tCtrl+V" }; miPaste.Click += (s, e) => _editor.Paste();
            menu.Items.Add(miCut); menu.Items.Add(miCopy); menu.Items.Add(miPaste);
            menu.Items.Add(new Separator());
            var miSelectAll = new MenuItem { Header = "全选\tCtrl+A" }; miSelectAll.Click += (s, e) => _editor.SelectAll();
            menu.Items.Add(miSelectAll);
            menu.Items.Add(new Separator());
            var miFormat = new MenuItem { Header = "格式化文档" }; miFormat.Click += (s, e) => FormatService.Instance.FormatDocument(_editor);
            var miComment = new MenuItem { Header = "切换行注释\tCtrl+/" };
            var miRename = new MenuItem { Header = "重命名符号\tF2" };
            var miGoToDef = new MenuItem { Header = "转到定义\tF12" };
            var miFindRef = new MenuItem { Header = "查找引用\tShift+F12" };
            menu.Items.Add(miFormat); menu.Items.Add(miComment);
            menu.Items.Add(new Separator());
            menu.Items.Add(miRename); menu.Items.Add(miGoToDef); menu.Items.Add(miFindRef);
            return menu;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  243. Go to Line 跳转到行 — 参考: editor/contrib/linesOperations/
    // ════════════════════════════════════════════════════════════════

    public sealed class GotoLineWindow : Window
    {
        private readonly TextBox _input;
        private readonly TextEditor _editor;

        public GotoLineWindow(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            Title = "转到行"; Width = 350; Height = 130;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var label = new TextBlock { Text = string.Format("行号 (1-{0}):", _editor.Document.LineCount), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(label); panel.Children.Add(label);
            _input = new TextBox { FontSize = 13, Padding = new Thickness(4) }; IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input); panel.Children.Add(_input);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
            var btnOK = new Button { Content = "转到", Padding = new Thickness(12, 2, 12, 2) };
            btnCancel.Click += (s, e) => Close();
            btnOK.Click += (s, e) => Go();
            btnPanel.Children.Add(btnCancel); btnPanel.Children.Add(btnOK);
            panel.Children.Add(btnPanel);
            Content = panel;
            _input.Focus();
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) Go(); if (e.Key == Key.Escape) Close(); };
        }

        private void Go()
        {
            if (int.TryParse(_input.Text.Trim(), out int line) && line >= 1 && line <= _editor.Document.LineCount)
            { _editor.ScrollToLine(line); _editor.TextArea.Caret.Line = line; Close(); }
            else NotificationService.Instance.Info("无效行号");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  244. Line Operations 行操作 — 参考: editor/contrib/linesOperations/
    // ════════════════════════════════════════════════════════════════

    public sealed class LineOperationsController
    {
        private readonly TextEditor _editor;

        public LineOperationsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                var mods = Keyboard.Modifiers;
                if (e.Key == Key.Up && (mods & ModifierKeys.Alt) != 0 && (mods & ModifierKeys.Shift) == 0) { MoveLineUp(); e.Handled = true; }
                else if (e.Key == Key.Down && (mods & ModifierKeys.Alt) != 0 && (mods & ModifierKeys.Shift) == 0) { MoveLineDown(); e.Handled = true; }
                else if (e.Key == Key.Up && (mods & (ModifierKeys.Shift | ModifierKeys.Alt)) == (ModifierKeys.Shift | ModifierKeys.Alt)) { CopyLineUp(); e.Handled = true; }
                else if (e.Key == Key.Down && (mods & (ModifierKeys.Shift | ModifierKeys.Alt)) == (ModifierKeys.Shift | ModifierKeys.Alt)) { CopyLineDown(); e.Handled = true; }
                else if (e.Key == Key.K && (mods & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) { DeleteLine(); e.Handled = true; }
            };
        }

        public void MoveLineUp()
        {
            var doc = _editor.Document;
            int line = _editor.TextArea.Caret.Line;
            if (line <= 1) return;
            var cur = doc.GetLineByNumber(line);
            var prev = doc.GetLineByNumber(line - 1);
            string curText = doc.GetText(cur); string prevText = doc.GetText(prev);
            doc.Replace(prev.Offset, prev.Length + cur.TotalLength, curText + "\n" + prevText);
            _editor.TextArea.Caret.Line = line - 1;
        }

        public void MoveLineDown()
        {
            var doc = _editor.Document;
            int line = _editor.TextArea.Caret.Line;
            if (line >= doc.LineCount) return;
            var cur = doc.GetLineByNumber(line);
            var next = doc.GetLineByNumber(line + 1);
            string curText = doc.GetText(cur); string nextText = doc.GetText(next);
            doc.Replace(cur.Offset, cur.TotalLength + next.Length, nextText + "\n" + curText);
            _editor.TextArea.Caret.Line = line + 1;
        }

        public void CopyLineUp() { var doc = _editor.Document; int line = _editor.TextArea.Caret.Line; var l = doc.GetLineByNumber(line); string text = doc.GetText(l); doc.Insert(l.Offset, text + "\n"); }
        public void CopyLineDown() { var doc = _editor.Document; int line = _editor.TextArea.Caret.Line; var l = doc.GetLineByNumber(line); string text = doc.GetText(l); doc.Insert(l.Offset + l.TotalLength, "\n" + text); }
        public void DeleteLine() { var doc = _editor.Document; int line = _editor.TextArea.Caret.Line; var l = doc.GetLineByNumber(line); doc.Remove(l.Offset, l.TotalLength); }

        public void TrimTrailingWhitespace()
        {
            var doc = _editor.Document;
            for (int i = 1; i <= doc.LineCount; i++)
            {
                var line = doc.GetLineByNumber(i);
                string text = doc.GetText(line);
                int len = text.Length;
                while (len > 0 && (text[len - 1] == ' ' || text[len - 1] == '\t')) len--;
                if (len < text.Length) doc.Replace(line.Offset, line.Length, text.Substring(0, len));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  245. Code Lens 代码透镜 — 参考: editor/contrib/codelens/
    // ════════════════════════════════════════════════════════════════

    public sealed class CodeLensItem
    {
        public int Line { get; set; }
        public string Command { get; set; }
        public string Title { get; set; }
        public Action Execute { get; set; }
    }

    public sealed class CodeLensController
    {
        private readonly TextEditor _editor;
        private readonly List<CodeLensItem> _lenses = new List<CodeLensItem>();
        public bool Enabled { get; set; } = true;

        public CodeLensController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.Document.TextChanged += (s, e) => AutoGenerate();
            AutoGenerate();
        }

        private void AutoGenerate()
        {
            _lenses.Clear();
            if (!Enabled) return;
            var nav = new SymbolNavigator(_editor);
            foreach (var sym in nav.GetSymbols().Where(s => s.Kind == SymbolKind.Function || s.Kind == SymbolKind.Class))
                _lenses.Add(new CodeLensItem { Line = sym.Line, Title = sym.Kind == SymbolKind.Function ? "▶ 运行" : "📋 详情", Command = sym.Name });
        }

        public List<CodeLensItem> GetLenses() => _lenses.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  246. Floating Menu 浮动菜单 — 参考: editor/contrib/floatingMenu/
    // ════════════════════════════════════════════════════════════════

    public sealed class FloatingMenuController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;

        public FloatingMenuController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = false, AllowsTransparency = true };
            editor.TextArea.SelectionChanged += (s, e) => { if (!editor.TextArea.Selection.IsEmpty) Show(); else _popup.IsOpen = false; };
        }

        private void Show()
        {
            var border = new Border { Padding = new Thickness(4) }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            border.BorderBrush = Brushes.Gray; border.BorderThickness = new Thickness(1); border.CornerRadius = new CornerRadius(4);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var btnFormat = new Button { Content = "格式化", Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(1) };
            var btnCopy = new Button { Content = "复制", Padding = new Thickness(6, 1, 6, 1), FontSize = 11, Margin = new Thickness(1) };
            btnFormat.Click += (s, e) => { FormatService.Instance.FormatSelection(_editor); _popup.IsOpen = false; };
            btnCopy.Click += (s, e) => { _editor.Copy(); _popup.IsOpen = false; };
            sp.Children.Add(btnFormat); sp.Children.Add(btnCopy);
            border.Child = sp; _popup.Child = border; _popup.IsOpen = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  247. Section Headers 区域标题 — 参考: editor/contrib/sectionHeaders/
    // ════════════════════════════════════════════════════════════════

    public sealed class SectionHeaderDetector
    {
        private static readonly Regex RegionRegex = new Regex(@"^\s*#region\s+(.+)$|^\s*//\s*={3,}\s*(.+)\s*={3,}\s*$|^\s*;\s*={3,}\s*(.+)\s*={3,}\s*$", RegexOptions.Compiled | RegexOptions.Multiline);

        public static List<(int line, string title)> Detect(TextEditor editor)
        {
            var result = new List<(int, string)>();
            if (editor == null) return result;
            var doc = editor.Document;
            for (int i = 1; i <= doc.LineCount; i++)
            {
                var line = doc.GetLineByNumber(i);
                string text = doc.GetText(line);
                var m = RegionRegex.Match(text);
                if (m.Success) result.Add((i, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value));
            }
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  248. Read Only Message 只读提示 — 参考: editor/contrib/readOnlyMessage/
    // ════════════════════════════════════════════════════════════════

    public sealed class ReadOnlyMessageController
    {
        private readonly TextEditor _editor;

        public ReadOnlyMessageController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (editor.IsReadOnly && IsEditingKey(e.Key)) { NotificationService.Instance.Info("文件为只读模式"); e.Handled = true; }
            };
        }

        private static bool IsEditingKey(Key key)
        {
            var allowed = new HashSet<Key> { Key.Left, Key.Right, Key.Up, Key.Down, Key.PageUp, Key.PageDown, Key.Home, Key.End, Key.Escape, Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12 };
            return !allowed.Contains(key);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  249. Semantic Tokens 语义标记 — 参考: editor/contrib/semanticTokens/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SemanticToken
    public sealed class SemanticToken
    {
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int Length { get; set; }
        public string Type { get; set; }
        public List<string> Modifiers { get; set; } = new List<string>();
    }
#endif // SemanticToken

    public sealed class SemanticTokensService
    {
        private static readonly Lazy<SemanticTokensService> _instance = new Lazy<SemanticTokensService>(() => new SemanticTokensService());
        public static SemanticTokensService Instance => _instance.Value;
        private readonly Dictionary<string, List<SemanticToken>> _tokens = new Dictionary<string, List<SemanticToken>>(StringComparer.OrdinalIgnoreCase);
        private SemanticTokensService() { }
        public void SetTokens(string file, List<SemanticToken> tokens) { _tokens[file] = tokens; }
        public List<SemanticToken> GetTokens(string file) => _tokens.TryGetValue(file, out var t) ? t : new List<SemanticToken>();
        public void Invalidate(string file) { _tokens.Remove(file); }
        public void Clear() { _tokens.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  250. Snippet Controller 代码片段 — 参考: editor/contrib/snippet/
    // ════════════════════════════════════════════════════════════════

    public sealed class SnippetTabStop
    {
        public int Index { get; set; }
        public int StartOffset { get; set; }
        public int EndOffset { get; set; }
        public string Placeholder { get; set; }
    }

    public sealed class SnippetController
    {
        private readonly TextEditor _editor;
        private List<SnippetTabStop> _tabStops;
        private int _currentStop = -1;

        public SnippetController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (_tabStops != null && e.Key == Key.Tab) { NextStop(); e.Handled = true; }
                else if (_tabStops != null && e.Key == Key.Escape) { _tabStops = null; _currentStop = -1; }
            };
        }

        public void InsertSnippet(string snippetText)
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            _tabStops = new List<SnippetTabStop>();
            var sb = new StringBuilder();
            int i = 0;
            while (i < snippetText.Length)
            {
                if (snippetText[i] == '$' && i + 1 < snippetText.Length)
                {
                    if (snippetText[i + 1] == '{')
                    {
                        int end = snippetText.IndexOf('}', i + 2);
                        if (end > 0)
                        {
                            string content = snippetText.Substring(i + 2, end - i - 2);
                            int colonIdx = content.IndexOf(':');
                            int stopIdx = colonIdx > 0 ? int.Parse(content.Substring(0, colonIdx)) : int.Parse(content);
                            string placeholder = colonIdx > 0 ? content.Substring(colonIdx + 1) : "";
                            int startOffset = caret + sb.Length;
                            sb.Append(placeholder);
                            _tabStops.Add(new SnippetTabStop { Index = stopIdx, StartOffset = startOffset, EndOffset = startOffset + placeholder.Length, Placeholder = placeholder });
                            i = end + 1; continue;
                        }
                    }
                    else if (char.IsDigit(snippetText[i + 1]))
                    {
                        int stopIdx = snippetText[i + 1] - '0';
                        _tabStops.Add(new SnippetTabStop { Index = stopIdx, StartOffset = caret + sb.Length, EndOffset = caret + sb.Length });
                        i += 2; continue;
                    }
                }
                sb.Append(snippetText[i]); i++;
            }
            doc.Insert(caret, sb.ToString());
            _tabStops = _tabStops.OrderBy(t => t.Index).ToList();
            _currentStop = -1;
            NextStop();
        }

        private void NextStop()
        {
            if (_tabStops == null || _tabStops.Count == 0) return;
            _currentStop++;
            if (_currentStop >= _tabStops.Count) { _tabStops = null; _currentStop = -1; return; }
            var stop = _tabStops[_currentStop];
            _editor.TextArea.Selection = Selection.Create(_editor.TextArea, stop.StartOffset, stop.EndOffset);
            _editor.TextArea.Caret.Offset = stop.EndOffset;
        }

        public static List<SnippetDefinition> BuiltInSnippets { get; } = new List<SnippetDefinition>
        {
            new SnippetDefinition { Prefix = "for", Body = "for (int i = 0; i < ${1:count}; i++)\n{\n\t${2:// body}\n}", Description = "For loop", Language = "csharp" },
            new SnippetDefinition { Prefix = "foreach", Body = "foreach (var ${1:item} in ${2:collection})\n{\n\t${3:// body}\n}", Description = "Foreach loop", Language = "csharp" },
            new SnippetDefinition { Prefix = "if", Body = "if (${1:condition})\n{\n\t${2:// body}\n}", Description = "If statement", Language = "csharp" },
            new SnippetDefinition { Prefix = "prop", Body = "public ${1:type} ${2:Name} { get; set; }", Description = "Auto property", Language = "csharp" },
            new SnippetDefinition { Prefix = "cw", Body = "Console.WriteLine(${1:text});", Description = "Console.WriteLine", Language = "csharp" },
            new SnippetDefinition { Prefix = "try", Body = "try\n{\n\t${1:// body}\n}\ncatch (${2:Exception} ex)\n{\n\t${3:// handle}\n}", Description = "Try-catch", Language = "csharp" },
            new SnippetDefinition { Prefix = "class", Body = "public class ${1:Name}\n{\n\t${2:// body}\n}", Description = "Class declaration", Language = "csharp" },
            new SnippetDefinition { Prefix = "ctor", Body = "public ${1:Name}()\n{\n\t${2:// body}\n}", Description = "Constructor", Language = "csharp" },
        };
    }

    // ════════════════════════════════════════════════════════════════
    //  251. Bracket Matching 括号匹配 — 参考: editor/contrib/bracketMatching/
    // ════════════════════════════════════════════════════════════════

    public sealed class BracketMatchingController
    {
        private readonly TextEditor _editor;
        private static readonly Dictionary<char, char> Pairs = new Dictionary<char, char> { { '(', ')' }, { '[', ']' }, { '{', '}' }, { '<', '>' } };
        private static readonly Dictionary<char, char> ReversePairs = new Dictionary<char, char> { { ')', '(' }, { ']', '[' }, { '}', '{' }, { '>', '<' } };

        public BracketMatchingController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.OemOpenBrackets && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { GoToMatch(); e.Handled = true; }
            };
        }

        public int? FindMatchingBracket(int offset)
        {
            var doc = _editor.Document;
            if (offset < 0 || offset >= doc.TextLength) return null;
            char c = doc.GetCharAt(offset);
            int direction; char target;
            if (Pairs.ContainsKey(c)) { direction = 1; target = Pairs[c]; }
            else if (ReversePairs.ContainsKey(c)) { direction = -1; target = ReversePairs[c]; }
            else return null;
            int depth = 0; int i = offset + direction;
            while (i >= 0 && i < doc.TextLength)
            {
                char ch = doc.GetCharAt(i);
                if (ch == c) depth++;
                else if (ch == target) { if (depth == 0) return i; depth--; }
                i += direction;
            }
            return null;
        }

        private void GoToMatch()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            if (caret > 0) caret--;
            var match = FindMatchingBracket(caret);
            if (match.HasValue) _editor.TextArea.Caret.Offset = match.Value + 1;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  252. Caret Operations 光标操作 — 参考: editor/contrib/caretOperations/
    // ════════════════════════════════════════════════════════════════

    public sealed class CaretOperationsController
    {
        private readonly TextEditor _editor;

        public CaretOperationsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Home && (Keyboard.Modifiers & ModifierKeys.Control) == 0 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { MoveToFirstNonWhitespace(); e.Handled = true; }
            };
        }

        private void MoveToFirstNonWhitespace()
        {
            var doc = _editor.Document;
            int line = _editor.TextArea.Caret.Line;
            var docLine = doc.GetLineByNumber(line);
            string text = doc.GetText(docLine);
            int col = 0;
            while (col < text.Length && char.IsWhiteSpace(text[col])) col++;
            _editor.TextArea.Caret.Column = col + 1;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  253. Keybindings Service 快捷键服务 — 参考: workbench/contrib/keybindings/
    // ════════════════════════════════════════════════════════════════

    public sealed class Keybinding
    {
        public Key Key { get; set; }
        public ModifierKeys Modifiers { get; set; }
        public string Command { get; set; }
        public string When { get; set; }
        public Action Action { get; set; }
    }

    public sealed class KeybindingsService
    {
        private static readonly Lazy<KeybindingsService> _instance = new Lazy<KeybindingsService>(() => new KeybindingsService());
        public static KeybindingsService Instance => _instance.Value;
        private readonly List<Keybinding> _keybindings = new List<Keybinding>();
        public Action<string, Key, ModifierKeys> OnKeybindingChanged { get; set; }
        private KeybindingsService() { }

        public void Register(Keybinding kb) { _keybindings.Add(kb); }
        public void Register(Key key, ModifierKeys mods, string command, Action action) { _keybindings.Add(new Keybinding { Key = key, Modifiers = mods, Command = command, Action = action }); }
        public List<Keybinding> GetAll() => _keybindings.ToList();
        public Keybinding Find(Key key, ModifierKeys mods) => _keybindings.FirstOrDefault(k => k.Key == key && k.Modifiers == mods);

        public bool HandleKey(Key key, ModifierKeys mods)
        {
            var kb = Find(key, mods);
            if (kb != null) { kb.Action?.Invoke(); return true; }
            return false;
        }

        public void LoadDefaults(TextEditor editor)
        {
            Register(Key.F, ModifierKeys.Control, "find", () => { });
            Register(Key.H, ModifierKeys.Control, "replace", () => { });
            Register(Key.G, ModifierKeys.Control, "gotoLine", () => { });
            Register(Key.O, ModifierKeys.Control | ModifierKeys.Shift, "gotoSymbol", () => { });
            Register(Key.P, ModifierKeys.Control | ModifierKeys.Shift, "gotoFile", () => { });
            Register(Key.P, ModifierKeys.Control, "quickOpen", () => { });
            Register(Key.B, ModifierKeys.Control, "toggleSidebar", () => { });
            Register(Key.J, ModifierKeys.Control, "togglePanel", () => { });
            Register(Key.F12, ModifierKeys.None, "goToDefinition", () => { });
            Register(Key.F2, ModifierKeys.None, "rename", () => { });
            Register(Key.F8, ModifierKeys.None, "gotoNextError", () => { });
            Register(Key.F5, ModifierKeys.None, "startDebug", () => DebugService.Instance.Start(""));
            Register(Key.F9, ModifierKeys.None, "toggleBreakpoint", () => { });
            Register(Key.S, ModifierKeys.Control, "save", () => { });
            Register(Key.S, ModifierKeys.Control | ModifierKeys.Shift, "saveAll", () => { });
            Register(Key.W, ModifierKeys.Control, "closeTab", () => { });
            Register(Key.Divide, ModifierKeys.Control, "toggleComment", () => { });
            Register(Key.K, ModifierKeys.Control | ModifierKeys.Shift, "deleteLine", () => { });
            Register(Key.D, ModifierKeys.Control, "addSelectionToNextMatch", () => { });
            Register(Key.U, ModifierKeys.Control, "cursorUndo", () => { });
            Register(Key.OemPlus, ModifierKeys.Control, "zoomIn", () => { });
            Register(Key.OemMinus, ModifierKeys.Control, "zoomOut", () => { });
        }

        public void Unregister(string command) { _keybindings.RemoveAll(k => k.Command == command); }
    }

    // ════════════════════════════════════════════════════════════════
    //  254. Files Service 文件服务 — 参考: workbench/contrib/files/
    // ════════════════════════════════════════════════════════════════

    public sealed class FileNode
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDirectory { get; set; }
        public List<FileNode> Children { get; set; } = new List<FileNode>();
    }

    public sealed class FilesService
    {
        private static readonly Lazy<FilesService> _instance = new Lazy<FilesService>(() => new FilesService());
        public static FilesService Instance => _instance.Value;
        private readonly Dictionary<string, FileSystemWatcher> _watchers = new Dictionary<string, FileSystemWatcher>();
        public Action<string, WatcherChangeTypes> OnFileChanged { get; set; }
        public bool AutoSave { get; set; } = true;
        public int AutoSaveDelay { get; set; } = 1000;
        private FilesService() { }

        public FileNode BuildFileTree(string rootPath)
        {
            if (!Directory.Exists(rootPath)) return null;
            var node = new FileNode { Name = Path.GetFileName(rootPath), FullPath = rootPath, IsDirectory = true };
            try
            {
                foreach (var dir in Directory.GetDirectories(rootPath).OrderBy(d => Path.GetFileName(d)))
                {
                    var dirName = Path.GetFileName(dir);
                    if (dirName.StartsWith(".") || dirName == "node_modules" || dirName == "bin" || dirName == "obj") continue;
                    node.Children.Add(BuildFileTree(dir));
                }
                foreach (var file in Directory.GetFiles(rootPath).OrderBy(f => Path.GetFileName(f)))
                {
                    var fileName = Path.GetFileName(file);
                    if (fileName.StartsWith(".")) continue;
                    node.Children.Add(new FileNode { Name = fileName, FullPath = file, IsDirectory = false });
                }
            }
            catch { }
            return node;
        }

        public void WatchFile(string path)
        {
            if (_watchers.ContainsKey(path)) return;
            try
            {
                var dir = Path.GetDirectoryName(path);
                var watcher = new FileSystemWatcher(dir, Path.GetFileName(path)) { EnableRaisingEvents = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
                watcher.Changed += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Changed);
                watcher.Deleted += (s, e) => OnFileChanged?.Invoke(e.FullPath, WatcherChangeTypes.Deleted);
                watcher.Renamed += (s, e) => OnFileChanged?.Invoke(e.OldFullPath, WatcherChangeTypes.Renamed);
                _watchers[path] = watcher;
            }
            catch { }
        }

        public void UnwatchFile(string path)
        {
            if (_watchers.TryGetValue(path, out var w)) { w.EnableRaisingEvents = false; w.Dispose(); _watchers.Remove(path); }
        }

        public void CreateFile(string path, string content = "") { Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ""); if (!File.Exists(path)) File.WriteAllText(path, content); }
        public void MoveFile(string oldPath, string newPath) { if (File.Exists(oldPath)) File.Move(oldPath, newPath); }
        public void DeleteFile(string path) { if (File.Exists(path)) File.Delete(path); }
        public void CopyFile(string source, string dest) { if (File.Exists(source)) File.Copy(source, dest, true); }
        public string ReadAllText(string path) { return File.Exists(path) ? File.ReadAllText(path) : null; }
        public void WriteAllText(string path, string content) { File.WriteAllText(path, content ?? ""); }
    }

    // ════════════════════════════════════════════════════════════════
    //  255. URL Opener URL 打开器 — 参考: workbench/contrib/url/
    // ════════════════════════════════════════════════════════════════

    public sealed class UrlOpenerService
    {
        private static readonly Lazy<UrlOpenerService> _instance = new Lazy<UrlOpenerService>(() => new UrlOpenerService());
        public static UrlOpenerService Instance => _instance.Value;
        private static readonly Regex UrlRegex = new Regex(@"https?://[^\s<""]+", RegexOptions.Compiled);
        private UrlOpenerService() { }

        public List<(int offset, int length, string url)> DetectUrls(string text)
        {
            var result = new List<(int, int, string)>();
            foreach (Match m in UrlRegex.Matches(text)) result.Add((m.Index, m.Length, m.Value));
            return result;
        }

        public void OpenUrl(string url) { try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch (Exception ex) { NotificationService.Instance.Info("无法打开 URL: " + ex.Message); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  256. External Opener 外部打开器 — 参考: workbench/contrib/externalUriOpener/
    // ════════════════════════════════════════════════════════════════

    public sealed class ExternalUriOpenerService
    {
        private static readonly Lazy<ExternalUriOpenerService> _instance = new Lazy<ExternalUriOpenerService>(() => new ExternalUriOpenerService());
        public static ExternalUriOpenerService Instance => _instance.Value;
        private ExternalUriOpenerService() { }

        public void OpenExternal(string uri) { try { Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true }); } catch (Exception ex) { NotificationService.Instance.Info("无法打开: " + ex.Message); } }
        public void OpenInBrowser(string url) => OpenExternal(url);
        public void OpenInExplorer(string path) { if (Directory.Exists(path)) OpenExternal(path); else if (File.Exists(path)) OpenExternal(Path.GetDirectoryName(path) ?? path); }
    }

    // ════════════════════════════════════════════════════════════════
    //  257. Output Service 输出面板 — 参考: workbench/contrib/output/
    //  VS Code: output channel for logging and diagnostics.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE OutputChannel
    public sealed class OutputChannel
    {
        public string Name { get; set; }
        public StringBuilder Buffer { get; } = new StringBuilder();
        public Action<string> OnAppend { get; set; }
        public int MaxLines { get; set; } = 10000;

        public void Append(string text) { Buffer.Append(text); OnAppend?.Invoke(text); TrimIfNeeded(); }
        public void AppendLine(string text) { Append(text + "\n"); }
        public void Clear() { Buffer.Clear(); OnAppend?.Invoke("\x00CLEAR\x00"); }
        public string GetText() => Buffer.ToString();

        private void TrimIfNeeded()
        {
            if (Buffer.Length > MaxLines * 80) { var lines = Buffer.ToString().Split('\n'); if (lines.Length > MaxLines) Buffer.Clear(); Buffer.Append(string.Join("\n", lines.Skip(lines.Length - MaxLines))); }
        }
    }
#endif // OutputChannel

    /// <summary>输出服务。对应 VS Code 的 OutputService。</summary>
#if false // DUPLICATE OutputService
    public sealed class OutputService
    {
        private static readonly Lazy<OutputService> _instance = new Lazy<OutputService>(() => new OutputService());
        public static OutputService Instance => _instance.Value;
        private readonly Dictionary<string, OutputChannel> _channels = new Dictionary<string, OutputChannel>(StringComparer.OrdinalIgnoreCase);
        private OutputService() { }

        public OutputChannel GetChannel(string name)
        {
            if (!_channels.TryGetValue(name, out var ch)) { ch = new OutputChannel { Name = name }; _channels[name] = ch; }
            return ch;
        }

        public void Append(string channel, string text) => GetChannel(channel).Append(text);
        public void AppendLine(string channel, string text) => GetChannel(channel).AppendLine(text);
        public void Clear(string channel) => GetChannel(channel).Clear();
        public List<string> GetChannelNames() => _channels.Keys.ToList();
    }
#endif // OutputService

    // ════════════════════════════════════════════════════════════════
    //  258. Outline Service 大纲服务 — 参考: workbench/contrib/outline/
    //  VS Code: document outline tree view.
    // ════════════════════════════════════════════════════════════════

    /// <summary>大纲面板。对应 VS Code 的 OutlinePanel。</summary>
    public sealed class OutlinePanel : UserControl
    {
        private readonly TreeView _tree;
        public Action<int> OnNavigate { get; set; }

        public OutlinePanel()
        {
            _tree = new TreeView { FontSize = 12 };
            IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is TreeViewItem item && item.Tag is SymbolInfo sym) OnNavigate?.Invoke(sym.Line); };
            Content = _tree;
        }

        public void Update(TextEditor editor)
        {
            _tree.Items.Clear();
            if (editor == null) return;
            var nav = new SymbolNavigator(editor);
            var symbols = nav.GetSymbols();
            BuildTree(_tree.Items, symbols, 0);
        }

        private void BuildTree(ItemCollection parent, List<SymbolInfo> symbols, int startIndex)
        {
            int i = startIndex;
            while (i < symbols.Count)
            {
                var sym = symbols[i];
                string icon = sym.Kind == SymbolKind.Function ? "ƒ" : sym.Kind == SymbolKind.Class ? "C" : sym.Kind == SymbolKind.Variable ? "v" : sym.Kind == SymbolKind.Namespace ? "▢" : "•";
                var item = new TreeViewItem { Header = icon + " " + sym.Name, Tag = sym };
                i++;
                // 查找子项
                while (i < symbols.Count && symbols[i].Kind != SymbolKind.Class && symbols[i].Kind != SymbolKind.Function)
                {
                    var child = new TreeViewItem { Header = "• " + symbols[i].Name, Tag = symbols[i] };
                    item.Items.Add(child);
                    i++;
                }
                parent.Add(item);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  259. Timeline Service 时间线服务 — 参考: workbench/contrib/timeline/
    //  VS Code: timeline view showing file history.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE TimelineEntry
    public sealed class TimelineEntry
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public DateTime Timestamp { get; set; }
        public string Source { get; set; }
        public string Description { get; set; }
    }
#endif // TimelineEntry

    /// <summary>时间线服务。对应 VS Code 的 TimelineService。</summary>
#if false // DUPLICATE TimelineService
    public sealed class TimelineService
    {
        private static readonly Lazy<TimelineService> _instance = new Lazy<TimelineService>(() => new TimelineService());
        public static TimelineService Instance => _instance.Value;
        private readonly Dictionary<string, List<TimelineEntry>> _entries = new Dictionary<string, List<TimelineEntry>>(StringComparer.OrdinalIgnoreCase);
        private TimelineService() { }

        public void AddEntry(string uri, TimelineEntry entry)
        {
            if (!_entries.ContainsKey(uri)) _entries[uri] = new List<TimelineEntry>();
            _entries[uri].Insert(0, entry);
        }

        public List<TimelineEntry> GetEntries(string uri)
        {
            return _entries.TryGetValue(uri, out var list) ? list : new List<TimelineEntry>();
        }

        public void LoadGitHistory(string uri, string repoRoot)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = "git", Arguments = "log --oneline -20 -- \"" + Path.GetFileName(uri) + "\"", WorkingDirectory = repoRoot, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                var p = Process.Start(psi); var output = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
                foreach (var line in output.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var parts = line.Trim().Split(new[] { ' ' }, 2);
                    if (parts.Length >= 2)
                        AddEntry(uri, new TimelineEntry { Id = parts[0], Label = parts[1], Source = "git", Timestamp = DateTime.Now });
                }
            }
            catch { }
        }
    }
#endif // TimelineService

    // ════════════════════════════════════════════════════════════════
    //  260. Authentication Service 认证服务 — 参考: workbench/contrib/authentication/
    //  VS Code: manage authentication sessions for providers.
    // ════════════════════════════════════════════════════════════════

    public sealed class AuthSession
    {
        public string Id { get; set; }
        public string ProviderId { get; set; }
        public string Label { get; set; }
        public string AccessToken { get; set; }
        public string AccountName { get; set; }
    }

    /// <summary>认证服务。对应 VS Code 的 AuthenticationService。</summary>
    public sealed class AuthenticationService
    {
        private static readonly Lazy<AuthenticationService> _instance = new Lazy<AuthenticationService>(() => new AuthenticationService());
        public static AuthenticationService Instance => _instance.Value;
        private readonly List<AuthSession> _sessions = new List<AuthSession>();
        public Action OnDidChange { get; set; }
        private AuthenticationService() { }

        public void AddSession(AuthSession session) { _sessions.Add(session); OnDidChange?.Invoke(); }
        public void RemoveSession(string id) { _sessions.RemoveAll(s => s.Id == id); OnDidChange?.Invoke(); }
        public List<AuthSession> GetSessions(string providerId = null) => providerId != null ? _sessions.Where(s => s.ProviderId == providerId).ToList() : _sessions.ToList();
        public AuthSession GetSession(string id) => _sessions.FirstOrDefault(s => s.Id == id);
    }

    // ════════════════════════════════════════════════════════════════
    //  261. Emmet Service Emmet 服务 — 参考: workbench/contrib/emmet/
    //  VS Code: Emmet abbreviation expansion for HTML/CSS.
    // ════════════════════════════════════════════════════════════════

    /// <summary>Emmet 展开服务。对应 VS Code 的 EmmetService。</summary>
    public sealed class EmmetService
    {
        private static readonly Lazy<EmmetService> _instance = new Lazy<EmmetService>(() => new EmmetService());
        public static EmmetService Instance => _instance.Value;
        private EmmetService() { }

        public string ExpandAbbreviation(string abbr)
        {
            if (string.IsNullOrEmpty(abbr)) return "";
            var sb = new StringBuilder();
            // 简单 Emmet 展开
            var parts = abbr.Split('>');
            string indent = "";
            foreach (var part in parts)
            {
                string tag = part.Trim();
                string text = "";
                int mul = 1;
                // 处理乘法 a*3
                var mulMatch = Regex.Match(tag, @"^(.+?)\*(\d+)$");
                if (mulMatch.Success) { tag = mulMatch.Groups[1].Value; mul = int.Parse(mulMatch.Groups[2].Value); }
                // 处理文本 a{Click}
                var textMatch = Regex.Match(tag, @"^(.+?)\{(.+)\}$");
                if (textMatch.Success) { tag = textMatch.Groups[1].Value; text = textMatch.Groups[2].Value; }
                // 处理类和ID
                string cls = "", id = "";
                var clsMatch = Regex.Match(tag, @"^(.+?)\.([a-zA-Z0-9_-]+)$");
                if (clsMatch.Success) { tag = clsMatch.Groups[1].Value; cls = clsMatch.Groups[2].Value; }
                var idMatch = Regex.Match(tag, @"^(.+?)#([a-zA-Z0-9_-]+)$");
                if (idMatch.Success) { tag = idMatch.Groups[1].Value; id = idMatch.Groups[2].Value; }
                for (int i = 0; i < mul; i++)
                {
                    sb.Append(indent + "<" + tag);
                    if (!string.IsNullOrEmpty(id)) sb.Append(" id=\"" + id + "\"");
                    if (!string.IsNullOrEmpty(cls)) sb.Append(" class=\"" + cls + "\"");
                    sb.Append(">" + text + "</" + tag + ">\n");
                }
                indent += "  ";
            }
            return sb.ToString().TrimEnd('\n');
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  262. Localization Service 本地化服务 — 参考: workbench/contrib/localization/
    //  VS Code: i18n / language packs.
    // ════════════════════════════════════════════════════════════════

    /// <summary>本地化服务。对应 VS Code 的 LocalizationService。</summary>
    public sealed class LocalizationService
    {
        private static readonly Lazy<LocalizationService> _instance = new Lazy<LocalizationService>(() => new LocalizationService());
        public static LocalizationService Instance => _instance.Value;
        private readonly Dictionary<string, Dictionary<string, string>> _locales = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        public string CurrentLocale { get; set; } = "en";
        private LocalizationService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _locales["en"] = new Dictionary<string, string> { { "file.save", "Save" }, { "file.open", "Open" }, { "edit.undo", "Undo" }, { "edit.redo", "Redo" }, { "view.explorer", "Explorer" }, { "view.search", "Search" }, { "view.debug", "Debug" }, { "view.scm", "Source Control" } };
            _locales["zh"] = new Dictionary<string, string> { { "file.save", "保存" }, { "file.open", "打开" }, { "edit.undo", "撤销" }, { "edit.redo", "重做" }, { "view.explorer", "资源管理器" }, { "view.search", "搜索" }, { "view.debug", "调试" }, { "view.scm", "源代码管理" } };
        }

        public string Translate(string key)
        {
            if (_locales.TryGetValue(CurrentLocale, out var locale) && locale.TryGetValue(key, out var val)) return val;
            return key;
        }

        public void SetLocale(string locale) { CurrentLocale = locale; }
        public List<string> GetAvailableLocales() => _locales.Keys.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  263. Snippets Service 代码片段管理 — 参考: workbench/contrib/snippets/
    //  VS Code: manage user-defined snippets.
    // ════════════════════════════════════════════════════════════════

    public sealed class SnippetDefinition
    {
        public string Prefix { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }
        public string Language { get; set; }
        public string Scope { get => Language; set => Language = value; }
    }

    /// <summary>代码片段管理服务。对应 VS Code 的 SnippetsService。</summary>
    public sealed class SnippetsService
    {
        private static readonly Lazy<SnippetsService> _instance = new Lazy<SnippetsService>(() => new SnippetsService());
        public static SnippetsService Instance => _instance.Value;
        private readonly List<SnippetDefinition> _snippets = new List<SnippetDefinition>();
        private SnippetsService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _snippets.Add(new SnippetDefinition { Prefix = "cw", Body = "Console.WriteLine($1);", Description = "Console.WriteLine", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "if", Body = "if ($1)\n{\n\t$2\n}", Description = "if statement", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "for", Body = "for (int i = 0; i < $1; i++)\n{\n\t$2\n}", Description = "for loop", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "foreach", Body = "foreach (var item in $1)\n{\n\t$2\n}", Description = "foreach loop", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "prop", Body = "public ${1:type} ${2:Name} { get; set; }", Description = "Property", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "class", Body = "public class ${1:ClassName}\n{\n\t$2\n}", Description = "Class", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "try", Body = "try\n{\n\t$1\n}\ncatch (Exception ex)\n{\n\t$2\n}", Description = "try-catch", Language = "csharp" });
            _snippets.Add(new SnippetDefinition { Prefix = "defun", Body = "(defun ${1:name} (${2:args})\n  ${3:body})", Description = "defun", Language = "lisp" });
            _snippets.Add(new SnippetDefinition { Prefix = "let", Body = "(let ((${1:var} ${2:val}))\n  ${3:body})", Description = "let binding", Language = "lisp" });
            _snippets.Add(new SnippetDefinition { Prefix = "cond", Body = "(cond\n  (${1:test} ${2:result})\n  (t ${3:else}))", Description = "cond", Language = "lisp" });
        }

        public List<SnippetDefinition> GetSnippets(string language = null) => language != null ? _snippets.Where(s => s.Language == language).ToList() : _snippets.ToList();
        public List<SnippetDefinition> FindByPrefix(string prefix, string language = null) => _snippets.Where(s => s.Prefix == prefix && (language == null || s.Language == language)).ToList();
        public void AddSnippet(SnippetDefinition snippet) { _snippets.Add(snippet); }
        public void RemoveSnippet(string prefix, string language) { _snippets.RemoveAll(s => s.Prefix == prefix && s.Language == language); }
    }

    // ════════════════════════════════════════════════════════════════
    //  264. Drop or Paste Into 拖放/粘贴处理 — 参考: editor/contrib/dropOrPasteInto/
    //  VS Code: handle drag-drop and paste with smart actions.
    // ════════════════════════════════════════════════════════════════

    /// <summary>拖放/粘贴控制器。对应 VS Code 的 DropOrPasteInto。</summary>
    public sealed class DropPasteController
    {
        private readonly TextEditor _editor;

        public DropPasteController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.AllowDrop = true;
            editor.Drop += (s, e) => HandleDrop(e);
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { HandlePaste(); }
            };
        }

        private void HandleDrop(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    var doc = _editor.Document;
                    int caret = _editor.TextArea.Caret.Offset;
                    foreach (var file in files)
                    {
                        try { var content = File.ReadAllText(file); doc.Insert(caret, content + "\n"); caret += content.Length + 1; }
                        catch { }
                    }
                    e.Handled = true;
                }
            }
        }

        private void HandlePaste()
        {
            // 在默认粘贴基础上添加智能处理
            try
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrEmpty(text))
                {
                    // 自动检测是否需要缩进调整
                    if (text.Contains("\n") && _editor.TextArea.Caret.Column > 1)
                    {
                        var line = _editor.Document.GetLineByOffset(_editor.TextArea.Caret.Offset);
                        string lineText = _editor.Document.GetText(line);
                        string indent = new string(' ', CountLeading(lineText));
                        var indented = text.Replace("\n", "\n" + indent);
                        _editor.Document.Replace(_editor.TextArea.Selection.Segments.FirstOrDefault()?.StartOffset ?? _editor.TextArea.Caret.Offset,
                            _editor.TextArea.Selection.IsEmpty ? 0 : _editor.TextArea.Selection.Segments.First().Length, indented);
                    }
                }
            }
            catch { }
        }

        private static int CountLeading(string s) { int n = 0; foreach (char c in s) { if (c == ' ') n++; else if (c == '\t') n += 4; else break; } return n; }
    }

    // ════════════════════════════════════════════════════════════════
    //  265. Accessibility Service 无障碍服务 — 参考: workbench/contrib/accessibility/
    //  VS Code: accessibility features, screen reader support.
    // ════════════════════════════════════════════════════════════════

    /// <summary>无障碍服务。对应 VS Code 的 AccessibilityService。</summary>
    public sealed class AccessibilityService
    {
        private static readonly Lazy<AccessibilityService> _instance = new Lazy<AccessibilityService>(() => new AccessibilityService());
        public static AccessibilityService Instance => _instance.Value;
        public bool ScreenReaderOptimized { get; set; } = false;
        public bool TabFocusMode { get; set; } = false;
        public int AnnouncementDelay { get; set; } = 200;
        public Action<string> OnAnnounce { get; set; }
        private AccessibilityService() { }

        public void Announce(string message)
        {
            if (!ScreenReaderOptimized) return;
            OnAnnounce?.Invoke(message);
        }

        public void AnnounceCursorChange(TextEditor editor)
        {
            if (!ScreenReaderOptimized || editor == null) return;
            int line = editor.TextArea.Caret.Line;
            int col = editor.TextArea.Caret.Column;
            Announce(string.Format("行 {0}, 列 {1}", line, col));
        }

        public void ToggleScreenReaderMode()
        {
            ScreenReaderOptimized = !ScreenReaderOptimized;
            NotificationService.Instance.Info(ScreenReaderOptimized ? "屏幕阅读器模式已开启" : "屏幕阅读器模式已关闭");
        }
    }
}