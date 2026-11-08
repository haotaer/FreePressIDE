﻿using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Search;

namespace FreePressIde.Editing
{
    /// <summary>轻量多语言代码编辑器：按扩展名应用高亮，跟踪脏状态，支持保存/加载。</summary>
    public sealed class CodeEditor : TextEditor
    {
        public string FilePath { get; set; }
        public bool IsDirty { get; private set; }

        /// <summary>当前语言：C# / XAML / Lisp / 其他（由扩展名推导，编辑/补全/诊断都按它分发）。</summary>
        public string CodeLanguage { get; private set; }

        /// <summary>工程内自定义 LISP 函数名来源（LISP 补全用，由 MainWindow 注入）。</summary>
        public static Func<IList<string>> LispProjectSymbols;

        private CompletionWindow _completionWindow;
        private readonly DispatcherTimer _completionTimer;
        private ITextMarkerService _markerService;
        private readonly DispatcherTimer _diagTimer;

        // ---- 括号匹配 ----
        private BracketHighlightRenderer _brackets;
        private bool[] _bracketMask;
        private bool _bracketMaskDirty = true;

        // ---- 视图装饰 / 书签 / 缩放 ----
        private CaretLineRenderer _caretLine;
        private RainbowBracketColorizer _rainbow;
        private WordHighlightRenderer _wordHighlight;
        private readonly SortedSet<int> _bookmarks = new SortedSet<int>();
        private readonly Dictionary<int, ITextMarker> _bookmarkMarkers = new Dictionary<int, ITextMarker>();
        private string _foldState;
        private double _baseFontSize = 14;

        /// <summary>
        /// LISP 格式化实现（由 MainWindow 注入 LispEditorServices 的格式化器）。
        /// 编辑器本身不认识 LISP 语法层，只负责"把结果写回文档"，避免循环依赖。
        /// </summary>
        public static Func<string, string> LispFormatter;

        // ---- 折叠 / 查找 ----
        private SearchPanel _search;
        private FoldingManager _foldingManager;
        private readonly DispatcherTimer _foldTimer;
        private readonly LispFoldingStrategy _lispFolding = new LispFoldingStrategy();
        private readonly XmlFoldingStrategy _xmlFolding = new XmlFoldingStrategy();
        private readonly BraceFoldingStrategy _braceFolding = new BraceFoldingStrategy();

        /// <summary>光标位置变化（状态栏显示 行:列 用）。</summary>
        public event Action CaretMoved;

        // ---- C# 断点调试支持 ----
        public readonly SortedSet<int> Breakpoints = new SortedSet<int>();
        /// <summary>断点属性（条件/命中/日志）。行 -> 属性。</summary>
        public readonly Dictionary<int, BreakpointInfo> BreakpointProps = new Dictionary<int, BreakpointInfo>();
        public int CurrentExecLine = -1;
        public event Action BreakpointsChanged;
        public static readonly RoutedCommand ToggleBreakpointCommand = new RoutedCommand("ToggleBreakpoint", typeof(CodeEditor));
        private readonly Dictionary<int, ITextMarker> _breakpointMarkers = new Dictionary<int, ITextMarker>();
        private ITextMarker _currentMarker;

        /// <summary>断点附加属性。</summary>
        public class BreakpointInfo
        {
            public string Condition;
            public string HitCount;
            public string LogMessage;
            public bool IsLogOnly => !string.IsNullOrEmpty(LogMessage);
        }

        public CodeEditor()
        {
            WordWrap = false;
            ShowLineNumbers = true;
            FontFamily = new System.Windows.Media.FontFamily("Consolas");
            FontSize = 14;
            _baseFontSize = 14;
            Options = new TextEditorOptions
            {
                ConvertTabsToSpaces = true,
                IndentationSize = 4,
                EnableHyperlinks = false
            };
            Document.TextChanged += (s, e) =>
            {
                IsDirty = true;
                _bracketMaskDirty = true;
                if (IsCSharp() || IsLisp()) { _diagTimer.Stop(); _diagTimer.Start(); }
                if (IsLisp() || IsXaml()) { _foldTimer.Stop(); _foldTimer.Start(); }
                UpdateBracketHighlight();
                if (_wordHighlight != null) { _wordHighlight.Clear(); }
            };

            // 查找/替换面板（Ctrl+F / Ctrl+H），AvalonEdit 自带，之前没接进来
            _search = SearchPanel.Install(this);

            // 折叠：AutoLISP 按括号、XAML 按元素
            try
            {
                _foldingManager = FoldingManager.Install(TextArea);
                if (!TextArea.LeftMargins.OfType<FoldingMargin>().Any())
                {
                    TextArea.LeftMargins.Add(new FoldingMargin { FoldingManager = _foldingManager });
                }
            }
            catch
            {
                _foldingManager = null;
            }
            _foldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _foldTimer.Tick += (s, e) => { _foldTimer.Stop(); UpdateFolding(); };

            TextArea.Caret.PositionChanged += (s, e) =>
            {
                UpdateBracketHighlight();
                UpdateCaretDecorations();
                Action handler = CaretMoved;
                if (handler != null) { try { handler(); } catch { } }
            };

            // 悬停提示：LISP 内置函数显示签名与说明（对齐 VS Code 扩展的 hover）
            MouseHover += CodeEditor_MouseHover;
            MouseHoverStopped += (s, e) =>
            {
                var tip = ToolTip as System.Windows.Controls.ToolTip;
                if (tip != null) { tip.IsOpen = false; }
            };

            // 智能括号：AutoLISP 括号密度高，自动成对补全并跳过重复右括号
            TextArea.TextEntering += SmartBracketInput;
            TextArea.PreviewKeyDown += SmartBracketBackspace;
            // Tab / Shift+Tab：有选区时整块缩进/反缩进（VS Code 行为），无选区时保持默认
            TextArea.PreviewKeyDown += HandleTabIndent;

            // Roslyn 实时诊断：输入后延迟 800ms 后台编译，画错误/警告波浪线
            _markerService = new TextMarkerService(Document, TextArea.TextView);

            // 括号配对着色：光标落在括号上时，它和配对那个一起高亮（VB/VS Code 的手感）
            _brackets = new BracketHighlightRenderer(TextArea.TextView);
            TextArea.TextView.BackgroundRenderers.Add(_brackets);
            RefreshBracketColors();

            // 光标行底色 + 当前单词其它出现位置（LispDebugger 的 CaretLine/WordHighlight）
            _caretLine = new CaretLineRenderer(TextArea.TextView);
            TextArea.TextView.BackgroundRenderers.Add(_caretLine);
            _wordHighlight = new WordHighlightRenderer(TextArea.TextView);
            TextArea.TextView.BackgroundRenderers.Add(_wordHighlight);

            // 彩虹括号：按嵌套深度给 () [] {} 交替上色（VS Code Bracket Pair Colorization）
            try
            {
                _rainbow = new RainbowBracketColorizer(this);
                TextArea.TextView.LineTransformers.Add(_rainbow);
            }
            catch
            {
                _rainbow = null;
            }

            _diagTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _diagTimer.Tick += (s, e) => { _diagTimer.Stop(); RunDiagnostics(); };

            // Roslyn 补全：输入字母延迟 250ms 弹出
            _completionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _completionTimer.Tick += (s, e) => { _completionTimer.Stop(); StartCompletion(); };

            TextArea.TextEntered += (s, e) =>
            {
                if (e.Text.Length == 1 && char.IsLetterOrDigit(e.Text[0]) && IsCadCompletionLanguage())
                {
                    _completionTimer.Stop();
                    _completionTimer.Start();
                }
            };
            TextArea.TextEntering += (s, e) =>
            {
                if (_completionWindow != null && (string.IsNullOrEmpty(e.Text) || e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0])))
                {
                    _completionWindow.Close();
                }
            };

            // F9 切换断点（C# 调试）
            CommandBindings.Add(new CommandBinding(ToggleBreakpointCommand, (s, e) => ToggleBreakpoint()));
            TextArea.InputBindings.Add(new KeyBinding(ToggleBreakpointCommand, Key.F9, ModifierKeys.None));

            // 多光标：VS Code 风格 Ctrl+D / Ctrl+Shift+L / Ctrl+Alt+Up/Down
            MultiCursorCommands.Install(this);

            // VS Code AI InlineChat (Ctrl+I)：在编辑器内弹出 AI 输入框
            _inlineChat = new Ai.InlineChatController(this);
            var inlineChatCmd = new RoutedCommand("InlineChat", typeof(CodeEditor));
            CommandBindings.Add(new CommandBinding(inlineChatCmd, (s, e) => _inlineChat.Show()));
            TextArea.InputBindings.Add(new KeyBinding(inlineChatCmd, Key.I, ModifierKeys.Control));

            // CodeLens 渲染器 + Hover 管理器
            _codeLensRenderer = new CodeLensRenderer(this);
            _hoverManager = new HoverManager(this);
        }

        private Ai.InlineChatController _inlineChat;
        private CodeLensRenderer _codeLensRenderer;
        private HoverManager _hoverManager;

        /// <summary>显示 InlineChat 输入框（Ctrl+I）。</summary>
        public void ShowInlineChat() => _inlineChat?.Show();


        // ---- 断点 / 当前行渲染 ----

        /// <summary>在指定行设置断点（已存在则不重复添加）。供自动化测试/调试会话恢复使用。</summary>
        public void SetBreakpoint(int line)
        {
            if (line <= 0 || Document == null || line > Document.LineCount || Breakpoints.Contains(line))
            {
                return;
            }
            Breakpoints.Add(line);
            if (!BreakpointProps.ContainsKey(line)) BreakpointProps[line] = new BreakpointInfo();
            AddBreakpointMarker(line);
            BreakpointsChanged?.Invoke();
        }

        /// <summary>切换当前行断点并通知 MainWindow（调试中时同步到 netcoredbg）。</summary>
        public void ToggleBreakpoint()
        {
            int line = TextArea.Caret.Line;
            if (Breakpoints.Remove(line))
            {
                BreakpointProps.Remove(line);
                RemoveBreakpointMarker(line);
            }
            else
            {
                Breakpoints.Add(line);
                if (!BreakpointProps.ContainsKey(line)) BreakpointProps[line] = new BreakpointInfo();
                AddBreakpointMarker(line);
            }
            BreakpointsChanged?.Invoke();
        }

        public void AddBreakpointMarker(int line)        {
            if (line <= 0 || Document == null || line > Document.LineCount) return;
            var dl = Document.GetLineByNumber(line);
            int off = dl.Offset;
            var m = _markerService.Create(off, Math.Max(1, dl.Length));
            m.MarkerColor = System.Windows.Media.Colors.White;
            m.Tag = "breakpoint";
            _breakpointMarkers[line] = m;
        }

        public void RemoveBreakpointMarker(int line)
        {
            if (_breakpointMarkers.TryGetValue(line, out var m))
            {
                m.Delete();
                _breakpointMarkers.Remove(line);
            }
        }

        /// <summary>设置当前执行行（断点/单步命中后高亮并滚动）。</summary>
        public void SetCurrentLine(int line)
        {
            if (line <= 0 || Document == null || line > Document.LineCount)
            {
                ClearCurrentLine();
                return;
            }
            var dl = Document.GetLineByNumber(line);
            int off = dl.Offset;
            if (_currentMarker != null) _currentMarker.Delete();
            _currentMarker = _markerService.Create(off, Math.Max(1, dl.Length));
            _currentMarker.MarkerColor = System.Windows.Media.Colors.White;
            _currentMarker.Tag = "currentline";
            CurrentExecLine = line;
            ScrollToLine(line);
            if (TextArea != null)
            {
                TextArea.Caret.Line = line;
                TextArea.Caret.Column = 1;
                TextArea.Caret.BringCaretToView();
            }
        }

        public void ClearCurrentLine()
        {
            if (_currentMarker != null)
            {
                _currentMarker.Delete();
                _currentMarker = null;
            }
            CurrentExecLine = -1;
        }

        /// <summary>运行诊断：C# 走 Roslyn 编译，LISP 走 LispCore 语法检查（波浪线一致）。</summary>
        private void RunDiagnostics()
        {
            if (_markerService == null)
            {
                return;
            }
            if (IsLisp())
            {
                RunLispDiagnostics();
                return;
            }
            if (IsCpp() || IsDcl() || IsOpenDcl() || IsGrip() || IsFdcl())
            {
                RunCadApiDiagnostics();
                return;
            }
            if (!IsCSharp())
            {
                return;
            }
            string code = Text;
            if (code.Length > 150000)
            {
                ClearDiagMarkers();
                return; // 大文件保护：不后台编译
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                var issues = RoslynDiagnostics.GetDiagnostics(code);
                Dispatcher.BeginInvoke(new Action(() => ApplyDiagnostics(issues)));
            });
        }

        private void RunLispDiagnostics()
        {
            string code = Text;
            if (code.Length > 400000)
            {
                ClearDiagMarkers();
                return;
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                List<FreePress.LispDebugger.Core.LispDiagnostic> items;
                try
                {
                    items = FreePress.LispDebugger.Core.LispSyntaxChecker.Check(code).Diagnostics;
                }
                catch
                {
                    items = new List<FreePress.LispDebugger.Core.LispDiagnostic>();
                }
                Dispatcher.BeginInvoke(new Action(() => ApplyLispDiagnostics(items)));
            });
        }

        private void ApplyLispDiagnostics(List<FreePress.LispDebugger.Core.LispDiagnostic> issues)
        {
            if (_markerService == null || Document == null)
            {
                return;
            }
            ClearDiagMarkers();
            foreach (var issue in issues)
            {
                if (issue.Severity == FreePress.LispDebugger.Core.DiagnosticSeverity.Info)
                {
                    continue;
                }
                int off = GetOffset(issue.Line, Math.Max(0, issue.Column - 1));
                int len = 1;
                if (issue.EndLine == issue.Line && issue.EndColumn > issue.Column)
                {
                    len = Math.Max(1, issue.EndColumn - issue.Column);
                }
                else
                {
                    // 跨行诊断：只标到行尾，避免整段染色
                    try
                    {
                        var dl = Document.GetLineByNumber(issue.Line);
                        len = Math.Max(1, dl.Length - Math.Max(0, issue.Column - 1));
                    }
                    catch { }
                }
                var marker = _markerService.Create(off, len);
                bool isError = issue.Severity == FreePress.LispDebugger.Core.DiagnosticSeverity.Error;
                marker.MarkerColor = isError
                    ? System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00)
                    : System.Windows.Media.Color.FromRgb(0x1F, 0x8E, 0x3C);
                marker.Tag = isError ? "error" : "warning";
                marker.ToolTip = (string.IsNullOrEmpty(issue.Code) ? "LISP" : issue.Code) + ": " + issue.Message;
            }

            // 在语法检查之后追加"当前目标版本是否存在该 API"的诊断。
            ApplyCadApiDiagnostics(CadApiCatalog.Instance.Analyze(Text, CadApiLanguage.AutoLisp, CadApiProfile.Current));
        }

        private void RunCadApiDiagnostics()
        {
            if (_markerService == null || Document == null)
            {
                return;
            }
            string code = Text;
            if (code.Length > 400000)
            {
                ClearDiagMarkers();
                return;
            }
            ClearDiagMarkers();
            ApplyCadApiDiagnostics(CadApiCatalog.Instance.Analyze(code, CadLanguageForEditor(), CadApiProfile.Current));
        }

        private void ApplyCadApiDiagnostics(List<CadApiDiagnostic> issues)
        {
            if (_markerService == null || Document == null || issues == null)
            {
                return;
            }
            foreach (CadApiDiagnostic issue in issues)
            {
                int off = GetOffset(issue.Line, issue.Column);
                int len = Math.Max(1, issue.Length);
                var marker = _markerService.Create(off, len);
                bool isError = issue.Severity == CadApiDiagnosticSeverity.Error;
                marker.MarkerColor = isError
                    ? System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00)
                    : System.Windows.Media.Color.FromRgb(0xB7, 0x5C, 0x00);
                marker.Tag = isError ? "error" : "warning";
                marker.ToolTip = issue.Code + ": " + issue.Message;
            }
        }

        private void ApplyDiagnostics(List<CompileIssue> issues)
        {
            ClearDiagMarkers();
            foreach (CompileIssue issue in issues)
            {
                int off = GetOffset(issue.StartLine, issue.StartChar);
                int len = Math.Max(1, issue.Length);
                var marker = _markerService.Create(off, len);
                marker.MarkerColor = System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00);
                marker.Tag = issue.Severity == DiagnosticSeverity.Error ? "error" : "warning";
                marker.ToolTip = issue.Id + ": " + issue.Message;
            }

            ApplyCadApiDiagnostics(CadApiCatalog.Instance.Analyze(Text, CadApiLanguage.CSharp, CadApiProfile.Current));
        }

        /// <summary>只清除诊断标记，保留断点/当前行标记。</summary>
        private void ClearDiagMarkers()
        {
            _markerService.RemoveAll(m => Equals(m.Tag, "error") || Equals(m.Tag, "warning"));
        }

        private int GetOffset(int line, int col)
        {
            if (Document == null)
            {
                return 0;
            }
            try
            {
                DocumentLine dl = Document.GetLineByNumber(line);
                return dl.Offset + Math.Min(col, dl.Length);
            }
            catch
            {
                return 0;
            }
        }

        private bool IsCSharp()
        {
            IHighlightingDefinition def = SyntaxHighlighting;
            return def != null && def.Name == "C#";
        }

        private bool IsLisp()
        {
            IHighlightingDefinition def = SyntaxHighlighting;
            return def != null && def.Name == "AutoLISP";
        }

        private bool IsXaml()
        {
            return string.Equals(CodeLanguage, "XAML", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsDcl()
        {
            return string.Equals(CodeLanguage, "DCL", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsCpp()
        {
            return string.Equals(CodeLanguage, "C++", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(CodeLanguage, "CPP", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsOpenDcl()
        {
            return string.Equals(CodeLanguage, "OpenDCL", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsFdcl()
        {
            return string.Equals(CodeLanguage, "FDCL", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsGrip()
        {
            return string.Equals(CodeLanguage, "GRIP", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsCadCompletionLanguage()
        {
            return IsCSharp() || IsXaml() || IsLisp() || IsCpp() || IsDcl() ||
                   IsOpenDcl() || IsFdcl() || IsGrip();
        }

        private CadApiLanguage CadLanguageForEditor()
        {
            if (IsCSharp()) return CadApiLanguage.CSharp;
            if (IsCpp()) return CadApiLanguage.Cpp;
            if (IsDcl()) return CadApiLanguage.Dcl;
            if (IsOpenDcl()) return CadApiLanguage.OpenDcl;
            if (IsFdcl()) return CadApiLanguage.Fdcl;
            if (IsGrip()) return CadApiLanguage.Grip;
            if (IsXaml()) return CadApiLanguage.Xaml;
            return CadApiLanguage.AutoLisp;
        }

        private sealed class CompletionCandidate
        {
            public CompletionCandidate(string text, string detail)
            {
                Text = text;
                Detail = detail;
            }

            public string Text { get; private set; }

            public string Detail { get; private set; }
        }

        private void StartCompletion()
        {
            if (TextArea.Selection.Length > 0)
            {
                return;
            }
            int offset = TextArea.Caret.Offset;
            string prefix = GetWordBefore(offset);
            string beforeCaret = offset > 0 ? Document.GetText(0, offset) : string.Empty;
            var candidates = new List<CompletionCandidate>();

            if (IsCSharp())
            {
                foreach (string item in RoslynCompletion.GetCompletion(Document.Text, offset, prefix))
                {
                    candidates.Add(new CompletionCandidate(item, "C# / Roslyn"));
                }
                AddCadCompletions(candidates, CadApiLanguage.CSharp, prefix, beforeCaret);
            }
            else if (IsXaml())
            {
                foreach (string item in HandyXamlCompletion.GetCompletion(Document.Text, offset, prefix, prefix))
                {
                    candidates.Add(new CompletionCandidate(item, "XAML"));
                }
            }
            else if (IsLisp())
            {
                foreach (string item in GetLispCompletion(prefix))
                {
                    candidates.Add(new CompletionCandidate(item, LispCompletionDetail(item)));
                }
                // OpenDCL / Fdcl 兼容层都是 AutoLISP 调用形式，一并进入 .lsp 补全。
                AddCadCompletions(candidates, CadApiLanguage.AutoLisp, prefix, beforeCaret);
                AddCadCompletions(candidates, CadApiLanguage.OpenDcl, prefix, beforeCaret);
                AddCadCompletions(candidates, CadApiLanguage.Fdcl, prefix, beforeCaret);
            }
            else if (IsCpp())
            {
                foreach (CppCompletionItem item in CppLanguageService.Instance.GetCompletions(Document.Text, prefix))
                {
                    candidates.Add(new CompletionCandidate(
                        string.IsNullOrEmpty(item.InsertText) ? item.Label : item.InsertText,
                        string.IsNullOrEmpty(item.Detail) ? item.Kind : item.Detail));
                }
                AddCadCompletions(candidates, CadApiLanguage.Cpp, prefix, beforeCaret);
            }
            else if (IsDcl())
            {
                AddCadCompletions(candidates, CadApiLanguage.Dcl, prefix, beforeCaret);
            }
            else if (IsOpenDcl())
            {
                AddCadCompletions(candidates, CadApiLanguage.OpenDcl, prefix, beforeCaret);
            }
            else if (IsFdcl())
            {
                AddCadCompletions(candidates, CadApiLanguage.Fdcl, prefix, beforeCaret);
            }
            else if (IsGrip())
            {
                AddCadCompletions(candidates, CadApiLanguage.Grip, prefix, beforeCaret);
            }
            else
            {
                return;
            }

            if (candidates.Count == 0)
            {
                return;
            }

            _completionWindow = new CompletionWindow(TextArea)
            {
                StartOffset = offset - prefix.Length,
                EndOffset = offset
            };
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CompletionCandidate candidate in candidates)
            {
                if (string.IsNullOrEmpty(candidate.Text) || !added.Add(candidate.Text))
                {
                    continue;
                }
                _completionWindow.CompletionList.CompletionData.Add(
                    new CompletionData(candidate.Text, candidate.Detail));
                if (added.Count >= 400)
                {
                    break;
                }
            }
            _completionWindow.Show();
            _completionWindow.Closed += (s, e) => _completionWindow = null;
        }

        private void AddCadCompletions(List<CompletionCandidate> target, CadApiLanguage language,
            string prefix, string beforeCaret)
        {
            CadApiProfile profile = CadApiProfile.Current;
            foreach (CadApiDefinition definition in
                CadApiCatalog.Instance.GetCompletions(language, prefix, profile, beforeCaret, 160))
            {
                target.Add(new CompletionCandidate(definition.Name, definition.BuildDetail(profile)));
            }
        }

        private string LispCompletionDetail(string name)
        {
            CadApiDefinition definition = CadApiCatalog.Instance.Find(CadApiLanguage.AutoLisp, name) ??
                                          CadApiCatalog.Instance.Find(CadApiLanguage.OpenDcl, name) ??
                                          CadApiCatalog.Instance.Find(CadApiLanguage.Fdcl, name);
            return definition == null ? "AutoLISP" : definition.BuildDetail(CadApiProfile.Current);
        }

        /// <summary>
        /// LISP 补全：AutoLISP 内置函数库（含中文说明）+ 当前工程里 defun 出来的函数名。
        /// 前缀为空时也要给候选（用户习惯直接 Ctrl+Space 看全部）。
        /// </summary>
        private List<string> GetLispCompletion(string prefix)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var builtins = FreePress.LispDebugger.Core.LispFunctionDatabase.Instance.GetCompletionItems(prefix, 200);
                foreach (var item in builtins)
                {
                    if (item != null && !string.IsNullOrEmpty(item.Text) && seen.Add(item.Text))
                    {
                        list.Add(item.Text);
                    }
                }
            }
            catch { }

            Func<IList<string>> source = LispProjectSymbols;
            if (source != null)
            {
                IList<string> symbols;
                try { symbols = source(); }
                catch { symbols = null; }
                if (symbols != null)
                {
                    foreach (string name in symbols)
                    {
                        if (string.IsNullOrEmpty(name))
                        {
                            continue;
                        }
                        string bare = name.StartsWith("c:", StringComparison.OrdinalIgnoreCase) ? name.Substring(2) : name;
                        if (prefix.Length == 0 || name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            if (seen.Add(name)) list.Add(name);
                        }
                        else if (prefix.Length == 1 && bare.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            if (seen.Add(name)) list.Add(name);
                        }
                    }
                }
            }
            if (list.Count > 200)
            {
                list = list.GetRange(0, 200);
            }
            return list;
        }

        private string GetWordBefore(int offset)
        {
            if (offset <= 0)
            {
                return string.Empty;
            }
            int start = offset;
            while (start > 0 && IsCompletionWordChar(Document.GetCharAt(start - 1)))
            {
                start--;
            }
            return Document.GetText(start, offset - start);
        }

        private bool IsCompletionWordChar(char c)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                return true;
            }
            if (IsLisp() || IsOpenDcl() || IsFdcl())
            {
                // AutoLISP 符号允许 - : * + / ? ! < > = 等字符。
                return c == '-' || c == ':' || c == '*' || c == '+' || c == '/' ||
                       c == '?' || c == '!' || c == '<' || c == '>' || c == '=';
            }
            return false;
        }

        private string SymbolAtOffset(int offset)
        {
            if (Document == null || Document.TextLength == 0)
            {
                return string.Empty;
            }
            offset = Math.Max(0, Math.Min(offset, Document.TextLength));
            int start = offset;
            while (start > 0 && IsSymbolChar(Document.GetCharAt(start - 1)))
            {
                start--;
            }
            int end = offset;
            while (end < Document.TextLength && IsSymbolChar(Document.GetCharAt(end)))
            {
                end++;
            }
            return end > start ? Document.GetText(start, end - start) : string.Empty;
        }

        private static bool IsSymbolChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ':' ||
                   c == '.' || c == '>' || c == '*' || c == '?' || c == '!';
        }

        public void LoadFile(string path)
        {
            FilePath = path;
            Text = File.ReadAllText(path);
            IsDirty = false;
            Document.UndoStack.ClearAll();
            ApplyHighlight(path);
            UpdateFolding();
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return;
            }
            File.WriteAllText(FilePath, Text);
            IsDirty = false;
        }

        public void MarkSaved()
        {
            IsDirty = false;
        }

        /// <summary>
        /// VS Code 扩展语法解析钩子（由主窗口注入）。参数：文件扩展名（含点）；
        /// 返回值：高亮定义（null 表示"没有插件语法，走内置/纯文本"）；out 参数返回插件声明的语言 ID。
        /// </summary>
        public static ExtensionGrammarLookup ExtensionGrammar;

        /// <summary>AutoLISP 优先使用扩展提供的 tmLanguage（默认 false：用内置 LispHighlight）。</summary>
        public static bool PreferExtensionGrammar;

        public delegate IHighlightingDefinition ExtensionGrammarLookup(string extension, out string languageId);

        public void ApplyHighlight(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            HighlightingManager manager = HighlightingManager.Instance;
            if (ext == ".cs")
            {
                SyntaxHighlighting = manager.GetDefinition("C#");
                CodeLanguage = "C#";
            }
            else if (ext == ".cpp" || ext == ".cxx" || ext == ".cc" || ext == ".h"
                || ext == ".hpp" || ext == ".def" || ext == ".idl")
            {
                SyntaxHighlighting = manager.GetDefinition("C++");
                CodeLanguage = "C++";
            }
            else if (ext == ".xaml" || ext == ".xml" || ext == ".config" || ext == ".csproj" || ext == ".sln")
            {
                SyntaxHighlighting = manager.GetDefinition("XML");
                CodeLanguage = "XAML";
            }
            else if (ext == ".lsp" || ext == ".lisp" || ext == ".fas" || ext == ".vlx" || ext == ".mnl")
            {
                IHighlightingDefinition fromExtension = PreferExtensionGrammar ? TryExtensionGrammar(ext) : null;
                SyntaxHighlighting = fromExtension ?? LispHighlight.Load();
                CodeLanguage = "Lisp";
            }
            else if (ext == ".json")
            {
                SyntaxHighlighting = manager.GetDefinition("JavaScript");
                CodeLanguage = "JSON";
            }
            else if (ext == ".md")
            {
                SyntaxHighlighting = manager.GetDefinition("MarkDown");
                CodeLanguage = "Markdown";
            }
            else if (ext == ".dcl")
            {
                // DCL 高亮来自 VS Code 扩展（autodesk.autolispext 的 autolispdcl.tmLanguage）；
                // 没装扩展时退回纯文本，但语言标记仍要是 DCL —— 折叠、预览、设计器都靠它判断。
                string dclLanguage = null;
                SyntaxHighlighting = ExtensionGrammar != null ? ExtensionGrammar(ext, out dclLanguage) : null;
                CodeLanguage = "DCL";
            }
            else if (ext == ".odcl")
            {
                SyntaxHighlighting = manager.GetDefinition("XML");
                CodeLanguage = "OpenDCL";
            }
            else if (ext == ".fdcl" || ext == ".fdc")
            {
                SyntaxHighlighting = manager.GetDefinition("JavaScript");
                CodeLanguage = "FDCL";
            }
            else if (ext == ".grip" || ext == ".grs")
            {
                SyntaxHighlighting = manager.GetDefinition("C++");
                CodeLanguage = "GRIP";
            }
            else
            {
                // 内置没有的语言（.dcl/.vbs/.py/.cmake…）交给 VS Code 扩展提供的 tmLanguage
                string extensionLanguage = null;
                IHighlightingDefinition fromExtension = ExtensionGrammar != null
                    ? ExtensionGrammar(ext, out extensionLanguage)
                    : null;
                SyntaxHighlighting = fromExtension;
                CodeLanguage = fromExtension != null && !string.IsNullOrEmpty(extensionLanguage)
                    ? extensionLanguage
                    : "Text";
            }
            UpdateIndentationStrategy();
        }

        /// <summary>按当前语言装缩进策略：LISP 用括号/参数对齐缩进，其它用默认。</summary>
        private void UpdateIndentationStrategy()
        {
            TextArea.IndentationStrategy = CodeLanguage == "Lisp"
                ? (ICSharpCode.AvalonEdit.Indentation.IIndentationStrategy)new LispIndentationStrategy()
                : new ICSharpCode.AvalonEdit.Indentation.DefaultIndentationStrategy();
        }

        private static IHighlightingDefinition TryExtensionGrammar(string ext)
        {
            if (ExtensionGrammar == null)
            {
                return null;
            }
            string languageId;
            return ExtensionGrammar(ext, out languageId);
        }

        /// <summary>切换到指定高亮（用于未保存的新建文件按语言指定）。</summary>
        public void ApplyLanguage(string language)
        {
            HighlightingManager manager = HighlightingManager.Instance;
            switch (language)
            {
                case "C#":
                    SyntaxHighlighting = manager.GetDefinition("C#");
                    CodeLanguage = "C#";
                    break;
                case "C++":
                case "CPP":
                    SyntaxHighlighting = manager.GetDefinition("C++");
                    CodeLanguage = "C++";
                    break;
                case "XAML":
                    SyntaxHighlighting = manager.GetDefinition("XML");
                    CodeLanguage = "XAML";
                    break;
                case "Lisp":
                    SyntaxHighlighting = LispHighlight.Load();
                    CodeLanguage = "Lisp";
                    break;
                case "JSON":
                    SyntaxHighlighting = manager.GetDefinition("JavaScript");
                    CodeLanguage = "JSON";
                    break;
                case "Markdown":
                    SyntaxHighlighting = manager.GetDefinition("MarkDown");
                    CodeLanguage = "Markdown";
                    break;
                case "DCL":
                    {
                        string dclLanguage = null;
                        SyntaxHighlighting = ExtensionGrammar != null
                            ? ExtensionGrammar(".dcl", out dclLanguage)
                            : null;
                        CodeLanguage = "DCL";
                    }
                    break;
                case "OpenDCL":
                    SyntaxHighlighting = manager.GetDefinition("XML");
                    CodeLanguage = "OpenDCL";
                    break;
                case "FDCL":
                    SyntaxHighlighting = manager.GetDefinition("JavaScript");
                    CodeLanguage = "FDCL";
                    break;
                case "GRIP":
                    SyntaxHighlighting = manager.GetDefinition("C++");
                    CodeLanguage = "GRIP";
                    break;
                default:
                    SyntaxHighlighting = null;
                    CodeLanguage = "Text";
                    break;
            }
            TextArea.IndentationStrategy = CodeLanguage == "Lisp"
                ? new LispIndentationStrategy()
                : new ICSharpCode.AvalonEdit.Indentation.DefaultIndentationStrategy();
            UpdateFolding();
        }

        /// <summary>打开查找面板（Ctrl+F）。</summary>
        public void OpenSearch()
        {
            if (_search == null)
            {
                _search = SearchPanel.Install(this);
            }
            if (_search != null)
            {
                _search.Open();
            }
        }

        /// <summary>按当前文件/语言重新套一次高亮（切换主题后调用，让新的 token 颜色生效）。</summary>
        public void RefreshHighlighting()
        {
            if (!string.IsNullOrEmpty(FilePath))
            {
                ApplyHighlight(FilePath);
            }
            else
            {
                ApplyLanguage(CodeLanguage);
            }
            RefreshBracketColors();
            _bracketMaskDirty = true;
            UpdateBracketHighlight();
        }

        // ------------------------------------------------------------------
        // 括号匹配 / 着色
        // ------------------------------------------------------------------

        /// <summary>按当前主题重算括号高亮配色（切主题时由 RefreshHighlighting 调用）。</summary>
        public void RefreshBracketColors()
        {
            if (_brackets == null)
            {
                return;
            }
            Color accent = ResolveThemeColor("IdeAccentBrush", Color.FromRgb(0x00, 0x7A, 0xCC));
            Color error = ResolveThemeColor("IdeErrorBrush", Color.FromRgb(0xF4, 0x47, 0x47));
            _brackets.SetColors(accent, error);
            if (_caretLine != null)
            {
                _caretLine.SetColors(accent);
            }
            if (_wordHighlight != null)
            {
                _wordHighlight.SetColors(accent);
            }
        }

        /// <summary>光标行底色 + 当前单词高亮，跟着光标和文档内容更新。</summary>
        private void UpdateCaretDecorations()
        {
            if (Document == null || TextArea == null)
            {
                return;
            }
            if (_caretLine != null)
            {
                _caretLine.Update(TextArea.Caret.Line);
            }
            if (_wordHighlight != null)
            {
                _wordHighlight.Update(GetSymbolAtCaret());
            }
        }

        private static Color ResolveThemeColor(string key, Color fallback)
        {
            try
            {
                if (Application.Current != null)
                {
                    SolidColorBrush brush = Application.Current.TryFindResource(key) as SolidColorBrush;
                    if (brush != null)
                    {
                        return brush.Color;
                    }
                }
            }
            catch
            {
            }
            return fallback;
        }

        private bool[] CurrentBracketMask(out string text)
        {
            text = Document != null ? Document.Text : string.Empty;
            if (_bracketMaskDirty || _bracketMask == null || _bracketMask.Length != text.Length)
            {
                _bracketMask = BracketMatcher.BuildMask(text, IsLisp());
                _bracketMaskDirty = false;
            }
            return _bracketMask;
        }

        /// <summary>光标位置变化后重算"当前括号 + 配对括号"。</summary>
        private void UpdateBracketHighlight()
        {
            if (_brackets == null || Document == null || TextArea == null)
            {
                return;
            }
            string text;
            bool[] mask = CurrentBracketMask(out text);
            int caret = TextArea.Caret.Offset;
            int open;
            int close;
            bool mismatch;
            // 光标在括号上 → 它和配对；否则 → 包住光标的那一对；再否则 → 右侧最近的一对。
            // 三种都覆盖，避免"光标移到括号旁边高亮就消失"。
            if (BracketMatcher.ResolveHighlight(text, mask, caret, out open, out close, out mismatch))
            {
                _brackets.SetMatch(open, close, mismatch);
            }
            else
            {
                _brackets.Clear();
            }
        }

        /// <summary>
        /// 跳到配对括号（VS Code 的 Ctrl+Shift+\）。找不到配对时返回 false，
        /// 由调用方在状态栏提示 —— 不要静默无反应。
        /// </summary>
        public bool GotoMatchingBracket()
        {
            int target;
            if (!TryFindMatchTarget(out target))
            {
                return false;
            }
            if (target < 0)
            {
                return false;
            }
            TextArea.Caret.Offset = target;
            ScrollToLine(TextArea.Caret.Line);
            TextArea.Caret.BringCaretToView();
            Focus();
            return true;
        }

        /// <summary>选中"当前括号到配对括号"之间的内容。</summary>
        public bool SelectToMatchingBracket()
        {
            int target;
            if (!TryFindMatchTarget(out target) || target < 0)
            {
                return false;
            }
            int caret = TextArea.Caret.Offset;
            int start = Math.Min(caret, target);
            int end = Math.Max(caret, target) + 1;
            TextArea.Selection = Selection.Create(TextArea, start, end);
            Focus();
            return true;
        }

        /// <summary>定位配对括号的目标偏移（找不到配对返回负数）。</summary>
        private bool TryFindMatchTarget(out int target)
        {
            target = -1;
            if (Document == null || TextArea == null)
            {
                return false;
            }
            string text;
            bool[] mask = CurrentBracketMask(out text);
            int caret = TextArea.Caret.Offset;
            int open;
            int close;
            bool mismatch;
            if (!BracketMatcher.TryMatch(text, mask, caret, out open, out close, out mismatch))
            {
                return false;
            }
            // 光标在哪一侧就把光标送到另一侧
            bool caretOnOpen = (open >= 0 && (caret - 1 == open || caret == open));
            target = caretOnOpen ? close : open;
            if (target < 0)
            {
                target = caretOnOpen ? open : close;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // 折叠 / 定位 / 片段 / 悬停
        // ------------------------------------------------------------------

        /// <summary>按当前语言重算折叠区。语法错误时 FoldingManager 不会抛，最坏是折叠块少一点。</summary>
        public void UpdateFolding()
        {
            if (_foldingManager == null || Document == null)
            {
                return;
            }
            try
            {
                if (IsLisp())
                {
                    _lispFolding.UpdateFoldings(_foldingManager, Document);
                }
                else if (IsXaml())
                {
                    _xmlFolding.UpdateFoldings(_foldingManager, Document);
                }
                else if (IsDcl())
                {
                    _braceFolding.UpdateFoldings(_foldingManager, Document);
                }
                else
                {
                    _foldingManager.UpdateFoldings(new List<NewFolding>(), -1);
                }
            }
            catch
            {
                // 折叠失败不影响编辑
            }
            // 折叠区是重建出来的，重建后要把"上次的折叠状态"套回去，
            // 否则每次输入触发重算，用户的折叠就全被展开了。
            ApplyFoldStateInternal();
        }

        /// <summary>折叠全部可折叠区（VS Code 的 Ctrl+K Ctrl+0 等价物）。</summary>
        public bool FoldAll()
        {
            if (_foldingManager == null)
            {
                return false;
            }
            UpdateFolding();
            // 从内层往外层折，AvalonEdit 的折叠区有嵌套关系
            var sections = _foldingManager.AllFoldings.OrderByDescending(f => f.StartOffset).ToList();
            foreach (FoldingSection section in sections)
            {
                section.IsFolded = true;
            }
            return sections.Count > 0;
        }

        /// <summary>展开全部折叠区。</summary>
        public bool UnfoldAll()
        {
            if (_foldingManager == null)
            {
                return false;
            }
            var sections = _foldingManager.AllFoldings.OrderBy(f => f.StartOffset).ToList();
            foreach (FoldingSection section in sections)
            {
                section.IsFolded = false;
            }
            return sections.Count > 0;
        }

        /// <summary>选中光标所在整行（不含换行符）。</summary>
        public void SelectCurrentLine()
        {
            if (Document == null || TextArea == null)
            {
                return;
            }
            int line = TextArea.Caret.Line;
            if (line < 1 || line > Document.LineCount)
            {
                return;
            }
            DocumentLine documentLine = Document.GetLineByNumber(line);
            TextArea.Selection = Selection.Create(TextArea, documentLine.Offset,
                documentLine.Offset + documentLine.Length);
            Focus();
        }

        /// <summary>跳转到指定行并横向居中。</summary>
        public void GoToLine(int line)
        {
            if (line <= 0 || Document == null || line > Document.LineCount)
            {
                return;
            }
            TextArea.Caret.Line = line;
            TextArea.Caret.Column = 1;
            ScrollToLine(line);
            TextArea.Caret.BringCaretToView();
            Focus();
        }

        // ------------------------------------------------------------------
        // 行操作（对齐 VS Code：Alt+↑/↓ 移行、Shift+Alt+↓ 复制行、Ctrl+Shift+K 删行）
        // ------------------------------------------------------------------

        /// <summary>选区覆盖的行范围（含端点行）。</summary>
        private void GetSelectedLineRange(out DocumentLine first, out DocumentLine last)
        {
            TextDocument doc = Document;
            int start = SelectionStart;
            int end = SelectionStart + SelectionLength;
            if (end > doc.TextLength) { end = doc.TextLength; }
            first = doc.GetLineByOffset(start);
            last = doc.GetLineByOffset(end);
            // 选区正好停在下一行行首时，不要把那一行算进来（否则多移/多删一行）
            if (last.LineNumber > first.LineNumber && end == last.Offset)
            {
                last = last.PreviousLine;
            }
        }

        /// <summary>把当前行（或选中的整块行）整体上移一行。</summary>
        public void MoveLinesUp()
        {
            if (Document == null) { return; }
            DocumentLine first, last;
            GetSelectedLineRange(out first, out last);
            DocumentLine prev = first.PreviousLine;
            if (prev == null) { return; }

            TextDocument doc = Document;
            string block = doc.GetText(first.Offset, last.EndOffset - first.Offset);
            string prevText = doc.GetText(prev.Offset, prev.Length);
            string newline = doc.GetText(prev.EndOffset, prev.DelimiterLength);
            int selStart = SelectionStart;
            int selLength = SelectionLength;

            doc.Replace(prev.Offset, last.EndOffset - prev.Offset, block + newline + prevText);
            Select(selStart - prev.TotalLength, selLength);
            TextArea.Caret.BringCaretToView();
        }

        /// <summary>把当前行（或选中的整块行）整体下移一行。</summary>
        public void MoveLinesDown()
        {
            if (Document == null) { return; }
            DocumentLine first, last;
            GetSelectedLineRange(out first, out last);
            DocumentLine next = last.NextLine;
            if (next == null) { return; }

            TextDocument doc = Document;
            string block = doc.GetText(first.Offset, last.EndOffset - first.Offset);
            string nextText = doc.GetText(next.Offset, next.Length);
            string newline = doc.GetText(last.EndOffset, last.DelimiterLength);
            int selStart = SelectionStart;
            int selLength = SelectionLength;

            doc.Replace(first.Offset, next.EndOffset - first.Offset, nextText + newline + block);
            Select(selStart + next.TotalLength, selLength);
            TextArea.Caret.BringCaretToView();
        }

        /// <summary>删除当前行（或选中的整块行），光标落到下一行行首。</summary>
        public void DeleteLines()
        {
            if (Document == null) { return; }
            DocumentLine first, last;
            GetSelectedLineRange(out first, out last);

            TextDocument doc = Document;
            int start = first.Offset;
            int end = last.EndOffset;
            if (last.NextLine != null)
            {
                // 不是最后一行：连行尾换行一起删，视觉上才是"这一行消失"
                end += last.DelimiterLength;
            }
            else if (first.PreviousLine != null)
            {
                // 最后一行：往前吃一个换行，避免留下空行
                start = first.PreviousLine.EndOffset;
            }
            if (end <= start) { return; }
            doc.Remove(start, end - start);
            CaretOffset = start;
            TextArea.Caret.BringCaretToView();
        }

        /// <summary>向下复制当前行（或选中的整块行），光标留在副本上。</summary>
        public void DuplicateLines()
        {
            if (Document == null) { return; }
            DocumentLine first, last;
            GetSelectedLineRange(out first, out last);

            TextDocument doc = Document;
            string block = doc.GetText(first.Offset, last.EndOffset - first.Offset);
            string newline = last.DelimiterLength > 0
                ? doc.GetText(last.EndOffset, last.DelimiterLength)
                : (first.DelimiterLength > 0 ? doc.GetText(first.EndOffset, first.DelimiterLength) : "\r\n");

            int insertAt = last.EndOffset + last.DelimiterLength;
            string payload = last.DelimiterLength > 0 ? block + newline : newline + block;
            doc.Insert(insertAt, payload);

            int offsetShift = payload.Length;
            Select(SelectionStart + offsetShift, SelectionLength);
            TextArea.Caret.BringCaretToView();
        }

        /// <summary>
        /// 插入代码片段：支持 $1 / ${1:默认值} / $0 占位符，插入后光标停在第一个占位符并选中默认文本。
        /// </summary>
        public void InsertSnippet(string template)
        {
            if (string.IsNullOrEmpty(template))
            {
                return;
            }
            string indent = GetCurrentIndent();
            string text = template.Replace("\r\n", "\n").Replace("\n", "\n" + indent);

            int firstStart = -1;
            int firstLength = 0;
            var clean = new System.Text.StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != '$' || i + 1 >= text.Length)
                {
                    clean.Append(c);
                    continue;
                }
                // ${n:默认值}
                if (text[i + 1] == '{')
                {
                    int colon = text.IndexOf(':', i + 2);
                    int close = text.IndexOf('}', i + 2);
                    if (close > 0)
                    {
                        int number;
                        string inner = string.Empty;
                        if (colon > 0 && colon < close)
                        {
                            inner = text.Substring(colon + 1, close - colon - 1);
                        }
                        if (int.TryParse(text.Substring(i + 2, (colon > 0 && colon < close ? colon : close) - i - 2), out number))
                        {
                            if (number == 1 && firstStart < 0)
                            {
                                firstStart = clean.Length;
                                firstLength = inner.Length;
                            }
                            clean.Append(inner);
                            i = close;
                            continue;
                        }
                    }
                    clean.Append(c);
                    continue;
                }
                // $1 / $0
                int digit;
                if (int.TryParse(text[i + 1].ToString(), out digit))
                {
                    if (digit == 1 && firstStart < 0)
                    {
                        firstStart = clean.Length;
                        firstLength = 0;
                    }
                    i++;
                    continue;
                }
                clean.Append(c);
            }

            int offset = TextArea.Caret.Offset;
            string replacement = clean.ToString();
            Document.Replace(offset, TextArea.Selection.Length, replacement);
            if (firstStart >= 0)
            {
                TextArea.Caret.Offset = offset + firstStart;
                if (firstLength > 0)
                {
                    TextArea.Selection = Selection.Create(TextArea, offset + firstStart, offset + firstStart + firstLength);
                }
                TextArea.Caret.BringCaretToView();
            }
            Focus();
        }

        private string GetCurrentIndent()
        {
            if (Document == null)
            {
                return string.Empty;
            }
            DocumentLine line = Document.GetLineByOffset(TextArea.Caret.Offset);
            string text = Document.GetText(line);
            int i = 0;
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
            {
                i++;
            }
            return text.Substring(0, i);
        }

        private void CodeEditor_MouseHover(object sender, MouseEventArgs e)
        {
            if (Document == null)
            {
                return;
            }
            try
            {
                var pos = TextArea.TextView.GetPositionFloor(e.GetPosition(TextArea.TextView) + TextArea.TextView.ScrollOffset);
                if (pos == null)
                {
                    return;
                }
                int offset = Document.GetOffset(pos.Value.Line, pos.Value.Column);
                string symbol;
                string tip;
                if (IsLisp())
                {
                    symbol = Lisp.LispEditorServices.SymbolAt(Text, offset);
                    if (string.IsNullOrEmpty(symbol))
                    {
                        return;
                    }
                    tip = BuildLispTooltip(symbol);
                    if (string.IsNullOrEmpty(tip))
                    {
                        tip = CadApiCatalog.Instance.BuildHover(CadApiLanguage.AutoLisp, symbol, CadApiProfile.Current);
                    }
                }
                else
                {
                    symbol = SymbolAtOffset(offset);
                    if (string.IsNullOrEmpty(symbol))
                    {
                        return;
                    }
                    tip = CadApiCatalog.Instance.BuildHover(CadLanguageForEditor(), symbol, CadApiProfile.Current);
                }
                if (string.IsNullOrEmpty(tip))
                {
                    return;
                }
                var toolTip = new System.Windows.Controls.ToolTip
                {
                    Content = new System.Windows.Controls.TextBlock
                    {
                        Text = tip,
                        FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                        FontSize = 12.5,
                        MaxWidth = 520,
                        TextWrapping = TextWrapping.Wrap
                    },
                    PlacementTarget = this,
                    IsOpen = true
                };
                ToolTip = toolTip;
            }
            catch
            {
                // 悬停解析失败时静默
            }
        }

        // ---- 智能括号 ----

        private void SmartBracketInput(object sender, TextCompositionEventArgs e)
        {
            if (!IsLisp() || e.Text.Length != 1)
            {
                return;
            }
            char c = e.Text[0];
            var area = TextArea;
            int offset = area.Caret.Offset;
            int selectionLength = area.Selection.Length;

            if (c == '(')
            {
                e.Handled = true;
                if (selectionLength > 0)
                {
                    // 选区包一层括号，保持选区在括号内
                    int start = area.Selection.SurroundingSegment.Offset;
                    string selected = Document.GetText(start, selectionLength);
                    Document.Replace(start, selectionLength, "(" + selected + ")");
                    area.Selection = Selection.Create(area, start + 1, start + 1 + selectionLength);
                }
                else
                {
                    Document.Insert(offset, "()");
                    area.Caret.Offset = offset + 1;
                }
                return;
            }

            if (c == ')')
            {
                // 后面已经是右括号就跳过，不要叠一层
                if (offset < Document.TextLength && Document.GetCharAt(offset) == ')')
                {
                    e.Handled = true;
                    area.Caret.Offset = offset + 1;
                }
                return;
            }

            if (c == '"')
            {
                if (offset < Document.TextLength && Document.GetCharAt(offset) == '"')
                {
                    e.Handled = true;
                    area.Caret.Offset = offset + 1;
                    return;
                }
                if (IsInsideString(offset))
                {
                    return;   // 闭合字符串，正常输入
                }
                e.Handled = true;
                Document.Insert(offset, "\"\"");
                area.Caret.Offset = offset + 1;
            }
        }

        /// <summary>有选区时 Tab / Shift+Tab 整块缩进；无选区交给 AvalonEdit 默认处理。</summary>
        private void HandleTabIndent(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Tab || TextArea == null || TextArea.Selection.Length == 0)
            {
                return;
            }
            bool outdent = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            IndentSelection(outdent);
            e.Handled = true;
        }

        /// <summary>光标是否在字符串字面量内（按未转义双引号计数）。</summary>
        private bool IsInsideString(int offset)
        {
            bool inString = false;
            int lineStart = Document.GetLineByOffset(offset).Offset;
            for (int i = lineStart; i < offset; i++)
            {
                char c = Document.GetCharAt(i);
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                }
                else if (c == '"')
                {
                    inString = true;
                }
                else if (c == ';')
                {
                    break;   // 行注释之后的引号不算
                }
            }
            return inString;
        }

        private void SmartBracketBackspace(object sender, KeyEventArgs e)
        {
            if (!IsLisp() || e.Key != Key.Back || TextArea.Selection.Length > 0)
            {
                return;
            }
            int offset = TextArea.Caret.Offset;
            if (offset <= 0 || offset >= Document.TextLength)
            {
                return;
            }
            char before = Document.GetCharAt(offset - 1);
            char after = Document.GetCharAt(offset);
            bool emptyPair = (before == '(' && after == ')') || (before == '"' && after == '"');
            if (!emptyPair)
            {
                return;
            }
            // 一次删掉成对的括号/引号
            Document.Remove(offset - 1, 2);
            TextArea.Caret.Offset = offset - 1;
            e.Handled = true;
        }

        /// <summary>悬停内容：内置函数给出签名/说明，工程内函数给出定义位置。</summary>
        private string BuildLispTooltip(string symbol)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var fn = FreePress.LispDebugger.Core.LispFunctionDatabase.Instance.Find(symbol);
                if (fn != null)
                {
                    sb.Append(string.IsNullOrEmpty(fn.Signature) ? "(" + fn.Name + " ...)" : fn.Signature);
                    if (!string.IsNullOrEmpty(fn.ReturnType))
                    {
                        sb.Append("  →  ").Append(fn.ReturnType);
                    }
                    if (!string.IsNullOrEmpty(fn.DisplayDescription))
                    {
                        sb.AppendLine().Append(fn.DisplayDescription);
                    }
                }
            }
            catch { }

            Func<System.Collections.Generic.IList<string>> source = LispProjectSymbols;
            if (source != null)
            {
                try
                {
                    var symbols = source();
                    if (symbols != null && symbols.Any(s => string.Equals(s, symbol, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append("工程内定义的函数：").Append(symbol);
                    }
                }
                catch { }
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 书签（对齐 LispDebugger 的 Bookmarks：切换 / 上下跳 / 列清单）
        // ------------------------------------------------------------------

        /// <summary>当前全部书签行号（升序）。</summary>
        public IList<int> GetBookmarks()
        {
            return _bookmarks.ToList();
        }

        /// <summary>在光标行切换书签。</summary>
        public bool ToggleBookmarkAtCaret()
        {
            if (Document == null || TextArea == null)
            {
                return false;
            }
            int line = TextArea.Caret.Line;
            if (_bookmarks.Remove(line))
            {
                RemoveBookmarkMarker(line);
                return false;
            }
            _bookmarks.Add(line);
            AddBookmarkMarker(line);
            return true;
        }

        /// <summary>跳到下一个书签（到末尾后回到第一个）。</summary>
        public bool GotoNextBookmark()
        {
            if (_bookmarks.Count == 0 || Document == null)
            {
                return false;
            }
            int current = TextArea.Caret.Line;
            foreach (int line in _bookmarks)
            {
                if (line > current)
                {
                    GoToLine(line);
                    return true;
                }
            }
            GoToLine(_bookmarks.Min);
            return true;
        }

        /// <summary>跳到上一个书签（到开头后回到最后一个）。</summary>
        public bool GotoPreviousBookmark()
        {
            if (_bookmarks.Count == 0 || Document == null)
            {
                return false;
            }
            int current = TextArea.Caret.Line;
            foreach (int line in _bookmarks.Reverse())
            {
                if (line < current)
                {
                    GoToLine(line);
                    return true;
                }
            }
            GoToLine(_bookmarks.Max);
            return true;
        }

        /// <summary>清空全部书签。</summary>
        public void ClearBookmarks()
        {
            foreach (int line in _bookmarks.ToList())
            {
                RemoveBookmarkMarker(line);
            }
            _bookmarks.Clear();
        }

        private void AddBookmarkMarker(int line)
        {
            if (_markerService == null || Document == null || line <= 0 || line > Document.LineCount)
            {
                return;
            }
            DocumentLine documentLine = Document.GetLineByNumber(line);
            ITextMarker marker = _markerService.Create(documentLine.Offset, Math.Max(1, documentLine.Length));
            marker.MarkerColor = System.Windows.Media.Color.FromRgb(0xFF, 0xC1, 0x07);
            marker.Tag = "bookmark";
            _bookmarkMarkers[line] = marker;
        }

        private void RemoveBookmarkMarker(int line)
        {
            ITextMarker marker;
            if (_bookmarkMarkers.TryGetValue(line, out marker))
            {
                marker.Delete();
                _bookmarkMarkers.Remove(line);
            }
        }

        // ------------------------------------------------------------------
        // 行/选区操作（对齐 LispDebugger 的 Indent / InsertLineBelow / Select / Extend）
        // ------------------------------------------------------------------

        /// <summary>选区整体缩进（outdent=true 则反缩进）；无选区时只动光标行。</summary>
        public void IndentSelection(bool outdent)
        {
            if (Document == null || TextArea == null)
            {
                return;
            }
            int unitSize = Options != null && Options.IndentationSize > 0 ? Options.IndentationSize : 4;
            string unit = new string(' ', unitSize);

            int firstLine = TextArea.Caret.Line;
            int lastLine = firstLine;
            if (TextArea.Selection.Length > 0)
            {
                firstLine = TextArea.Selection.StartPosition.Line;
                lastLine = TextArea.Selection.EndPosition.Line;
            }
            if (firstLine > lastLine)
            {
                int swap = firstLine;
                firstLine = lastLine;
                lastLine = swap;
            }
            if (TextArea.Selection.Length == 0 && lastLine > firstLine)
            {
                lastLine = firstLine;
            }

            Document.BeginUpdate();
            try
            {
                for (int line = firstLine; line <= lastLine; line++)
                {
                    if (line < 1 || line > Document.LineCount)
                    {
                        continue;
                    }
                    DocumentLine documentLine = Document.GetLineByNumber(line);
                    if (!outdent)
                    {
                        if (documentLine.Length > 0)
                        {
                            Document.Insert(documentLine.Offset, unit);
                        }
                        continue;
                    }
                    // 反缩进：优先吃掉一个 tab，其次最多吃掉一个 indent 宽度的空格
                    if (documentLine.Length > 0 && Document.GetCharAt(documentLine.Offset) == '\t')
                    {
                        Document.Remove(documentLine.Offset, 1);
                        continue;
                    }
                    int spaces = 0;
                    while (spaces < unitSize
                        && spaces < documentLine.Length
                        && Document.GetCharAt(documentLine.Offset + spaces) == ' ')
                    {
                        spaces++;
                    }
                    if (spaces > 0)
                    {
                        Document.Remove(documentLine.Offset, spaces);
                    }
                }
            }
            finally
            {
                Document.EndUpdate();
            }
            TextArea.Caret.BringCaretToView();
            Focus();
        }

        /// <summary>在光标行下方插入一行（沿用当前行缩进），光标落到新行。</summary>
        public void InsertLineBelow()
        {
            if (Document == null || TextArea == null)
            {
                return;
            }
            DocumentLine line = Document.GetLineByNumber(TextArea.Caret.Line);
            string text = Document.GetText(line);
            int indent = 0;
            while (indent < text.Length && (text[indent] == ' ' || text[indent] == '\t'))
            {
                indent++;
            }
            string prefix = text.Substring(0, indent);
            string newLine = text.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n"
                : (Text.IndexOf('\n') >= 0 && Text.IndexOf("\r\n", StringComparison.Ordinal) < 0 ? "\n" : "\r\n");

            // 行尾若已有换行符，插到换行符之前；否则自己补一个
            int insertAt = line.EndOffset;
            string payload = newLine + prefix;
            Document.Insert(insertAt, payload);
            TextArea.Caret.Offset = insertAt + payload.Length;
            ScrollToLine(TextArea.Caret.Line);
            Focus();
        }

        /// <summary>按偏移选中一段（供"重命名/跳转"类操作使用）。</summary>
        public void SelectRange(int start, int length)
        {
            if (Document == null || TextArea == null)
            {
                return;
            }
            int safeStart = Math.Max(0, Math.Min(start, Document.TextLength));
            int safeLength = Math.Max(0, Math.Min(length, Document.TextLength - safeStart));
            TextArea.Selection = Selection.Create(TextArea, safeStart, safeStart + safeLength);
            TextArea.Caret.Offset = safeStart + safeLength;
            ScrollToLine(TextArea.Caret.Line);
            Focus();
        }

        /// <summary>
        /// 把选区扩到配对括号（Eclipse 的 Shift+Alt+↑）。
        /// shrink=true 时反过来收缩一层 —— 连续按就是逐层往外/往里。
        /// </summary>
        public bool ExtendSelectionToBracket(bool shrink)
        {
            if (Document == null || TextArea == null)
            {
                return false;
            }
            if (!shrink)
            {
                // 选区非空时以末尾为准继续向外扩，空选区就以光标所在括号为准
                int probe = TextArea.Selection.Length > 0
                    ? Math.Max(0, TextArea.Selection.Segments.First().EndOffset - 1)
                    : TextArea.Caret.Offset;
                string text;
                bool[] mask = CurrentBracketMask(out text);
                int open;
                int close;
                bool mismatch;
                if (!BracketMatcher.TryMatch(text, mask, probe, out open, out close, out mismatch))
                {
                    // 光标不在括号上，就找它外层最近的一对括号
                    int anchor = TextArea.Selection.Length > 0
                        ? TextArea.Selection.Segments.First().StartOffset
                        : TextArea.Caret.Offset;
                    if (!TryFindEnclosingPair(text, mask, anchor, out open, out close))
                    {
                        return false;
                    }
                }
                if (open < 0 || close < 0)
                {
                    return false;
                }
                TextArea.Selection = Selection.Create(TextArea, open, close + 1);
                Focus();
                return true;
            }

            // 收缩：把选区两端的括号各往里让一层
            if (TextArea.Selection.Length < 2)
            {
                return false;
            }
            int start = TextArea.Selection.Segments.First().StartOffset;
            int end = TextArea.Selection.Segments.Last().EndOffset;
            if (Document.GetCharAt(start) == '(' || Document.GetCharAt(start) == '[' || Document.GetCharAt(start) == '{')
            {
                start++;
            }
            if (end > start && ")]}".IndexOf(Document.GetCharAt(end - 1)) >= 0)
            {
                end--;
            }
            if (end <= start)
            {
                return false;
            }
            TextArea.Selection = Selection.Create(TextArea, start, end);
            Focus();
            return true;
        }

        /// <summary>找包住 offset 的最内层括号对（混合括号感知，见 BracketMatcher.FindEnclosing）。</summary>
        private static bool TryFindEnclosingPair(string text, bool[] mask, int offset, out int open, out int close)
        {
            bool mismatch;
            return BracketMatcher.FindEnclosing(text, mask, offset, out open, out close, out mismatch);
        }

        /// <summary>
        /// 格式化整篇文档。LISP 走 MainWindow 注入的格式化器（缩进规则和调试器一致），
        /// 其它语言目前没有公认的格式化器，返回 false 由调用方提示。
        /// </summary>
        public bool FormatDocument()
        {
            if (Document == null)
            {
                return false;
            }
            Func<string, string> formatter = LispFormatter;
            if (!IsLisp() || formatter == null)
            {
                return false;
            }
            string before = Text;
            string after;
            try
            {
                after = formatter(before);
            }
            catch
            {
                return false;
            }
            if (string.IsNullOrEmpty(after) || string.Equals(after, before, StringComparison.Ordinal))
            {
                return false;
            }
            int caret = TextArea != null ? TextArea.Caret.Offset : 0;
            int line = TextArea != null ? TextArea.Caret.Line : 1;
            Document.BeginUpdate();
            try
            {
                Document.Text = after;
            }
            finally
            {
                Document.EndUpdate();
            }
            if (TextArea != null)
            {
                GoToLine(Math.Min(line, Document.LineCount));
                TextArea.Caret.Offset = Math.Min(caret, Document.TextLength);
            }
            return true;
        }

        // ------------------------------------------------------------------
        // 查找 / 替换（不依赖 SearchPanel 的 UI，供命令和 AI 工具直接调用）
        // ------------------------------------------------------------------

        /// <summary>查找下一个并选中；找不到返回 false。到文档末尾会绕回开头。</summary>
        public bool FindNext(string pattern, bool matchCase, bool wholeWord, bool regex, bool backwards)
        {
            Regex re = BuildSearchRegex(pattern, matchCase, wholeWord, regex);
            if (re == null || Document == null || TextArea == null)
            {
                return false;
            }
            string text = Document.Text;
            int caret = Math.Min(TextArea.Caret.Offset, text.Length);
            Match hit = null;

            if (backwards)
            {
                foreach (Match match in re.Matches(text))
                {
                    if (match.Index < caret)
                    {
                        hit = match;
                    }
                }
                if (hit == null)
                {
                    MatchCollection all = re.Matches(text);
                    if (all.Count > 0)
                    {
                        hit = all[all.Count - 1];
                    }
                }
            }
            else
            {
                hit = re.Match(text, caret);
                if (!hit.Success && caret > 0)
                {
                    Match again = re.Match(text, 0);
                    if (again.Success && again.Index < caret)
                    {
                        hit = again;
                    }
                }
                if (hit != null && !hit.Success)
                {
                    hit = null;
                }
            }

            if (hit == null)
            {
                return false;
            }
            TextArea.Caret.Offset = hit.Index;
            SelectRange(hit.Index, hit.Length);
            return true;
        }

        /// <summary>全部替换，返回替换次数。</summary>
        public int ReplaceAll(string pattern, string replacement, bool matchCase, bool wholeWord, bool regex)
        {
            Regex re = BuildSearchRegex(pattern, matchCase, wholeWord, regex);
            if (re == null || Document == null)
            {
                return 0;
            }
            int count = 0;
            string result = re.Replace(Document.Text, match =>
            {
                count++;
                return replacement ?? string.Empty;
            });
            if (count > 0)
            {
                Document.BeginUpdate();
                try
                {
                    Document.Text = result;
                }
                finally
                {
                    Document.EndUpdate();
                }
            }
            return count;
        }

        private static Regex BuildSearchRegex(string pattern, bool matchCase, bool wholeWord, bool regex)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return null;
            }
            string body = regex ? pattern : Regex.Escape(pattern);
            if (wholeWord)
            {
                body = "(?<![\\w\\-?!*+/<>=])" + body + "(?![\\w\\-?!*+/<>=])";
            }
            RegexOptions options = RegexOptions.None;
            if (!matchCase)
            {
                options |= RegexOptions.IgnoreCase;
            }
            try
            {
                return new Regex(body, options);
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // 缩放 / 折叠状态 / 标识符
        // ------------------------------------------------------------------

        /// <summary>缩放（100 = 原始字号）。范围夹在 50%~400%，和 VS Code 一致。</summary>
        public void SetZoom(int percent)
        {
            int clamped = Math.Max(50, Math.Min(400, percent));
            FontSize = Math.Round(_baseFontSize * clamped / 100.0, 1);
        }

        /// <summary>当前缩放百分比（状态栏显示用）。</summary>
        public int GetZoom()
        {
            return (int)Math.Round(FontSize / _baseFontSize * 100.0);
        }

        /// <summary>折叠状态快照（"起点-终点"分号分隔），切文件时保存/恢复。</summary>
        public string GetFoldState()
        {
            if (_foldingManager == null)
            {
                return string.Empty;
            }
            var parts = new List<string>();
            foreach (FoldingSection section in _foldingManager.AllFoldings)
            {
                if (section.IsFolded)
                {
                    parts.Add(section.StartOffset + "-" + section.EndOffset);
                }
            }
            return string.Join(";", parts);
        }

        /// <summary>恢复折叠状态（先记住，等折叠区重建完再套用）。</summary>
        public void ApplyFoldState(string state)
        {
            _foldState = state;
            ApplyFoldStateInternal();
        }

        private void ApplyFoldStateInternal()
        {
            if (_foldingManager == null || string.IsNullOrEmpty(_foldState))
            {
                return;
            }
            try
            {
                var wanted = new HashSet<string>(_foldState.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                foreach (FoldingSection section in _foldingManager.AllFoldings)
                {
                    section.IsFolded = wanted.Contains(section.StartOffset + "-" + section.EndOffset);
                }
            }
            catch
            {
            }
        }

        /// <summary>光标处的标识符（LISP 允许 - ? ! * + / &lt; &gt; = 等符号字符）。</summary>
        public string GetSymbolAtCaret()
        {
            if (Document == null || TextArea == null)
            {
                return string.Empty;
            }
            string text = Document.Text;
            if (text.Length == 0)
            {
                return string.Empty;
            }
            bool lisp = IsLisp();
            int offset = Math.Min(TextArea.Caret.Offset, text.Length);

            int start = offset;
            while (start > 0 && IsSymbolChar(text[start - 1], lisp))
            {
                start--;
            }
            int end = offset;
            while (end < text.Length && IsSymbolChar(text[end], lisp))
            {
                end++;
            }
            if (end <= start)
            {
                return string.Empty;
            }
            string word = text.Substring(start, end - start);
            if (word.All(char.IsDigit))
            {
                return string.Empty;
            }
            return word;
        }

        private static bool IsSymbolChar(char c, bool lisp)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                return true;
            }
            if (!lisp)
            {
                return c == '@';
            }
            return "-?!*+/<>=&%$:".IndexOf(c) >= 0;
        }

        /// <summary>在本文档内重命名标识符，返回替换处数（"重命名符号"的落点）。</summary>
        public int RenameInDocument(string oldSymbol, string newSymbol)
        {
            if (string.IsNullOrEmpty(oldSymbol) || newSymbol == null || Document == null)
            {
                return 0;
            }
            string pattern = "(?<![\\w\\-?!*+/<>=])" + Regex.Escape(oldSymbol) + "(?![\\w\\-?!*+/<>=])";
            List<Match> hits;
            try
            {
                hits = Regex.Matches(Document.Text, pattern).Cast<Match>().ToList();
            }
            catch
            {
                return 0;
            }
            if (hits.Count == 0)
            {
                return 0;
            }
            int caret = TextArea != null ? TextArea.Caret.Offset : 0;
            int delta = newSymbol.Length - oldSymbol.Length;
            Document.BeginUpdate();
            try
            {
                // 从后往前替换，前面的偏移才不会被后面的改动带偏
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    Match hit = hits[i];
                    Document.Replace(hit.Index, hit.Length, newSymbol);
                    if (hit.Index < caret)
                    {
                        caret += delta;
                    }
                }
            }
            finally
            {
                Document.EndUpdate();
            }
            if (TextArea != null)
            {
                TextArea.Caret.Offset = Math.Max(0, Math.Min(caret, Document.TextLength));
            }
            return hits.Count;
        }
    }
}
