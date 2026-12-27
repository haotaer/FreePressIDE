using System;
using System.Collections.Generic;
using System.Windows.Controls;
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
        private DiagnosticBackgroundRenderer _diagBackground;
        private RainbowBracketColorizer _rainbow;
        // 不可见字符高亮（构造时把自己挂到 TextView.BackgroundRenderers）
        private UnicodeHighlightRenderer _unicodeHighlighter;
        // 保存时补齐末尾换行
        private readonly InsertFinalNewlineService _finalNewline = new InsertFinalNewlineService();
        // Ctrl+Click 打开文本里的 URL / 文件路径（LinkDetector 构造时自挂鼠标事件）
        private LinkDetector _linkDetector;
        // Emmet 缩写展开（div>span.class → HTML 片段）
        private EmmetExpander _emmet;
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
        private readonly CppFoldingStrategy _cppFolding = new CppFoldingStrategy();
        private readonly CSharpFoldingStrategy _csharpFolding = new CSharpFoldingStrategy();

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
                if (IsCSharp() || IsLisp() || IsCpp()) { _diagTimer.Stop(); _diagTimer.Start(); }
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

            // 语法错误整段红底（警告黄底）：波浪线在长代码里几乎看不见，红底才是"立刻能看到"
            _diagBackground = new DiagnosticBackgroundRenderer(TextArea.TextView);
            TextArea.TextView.BackgroundRenderers.Add(_diagBackground);

            // 不可见/易混字符高亮（全角空格、零宽字符、BOM 残留）：AutoLISP 里一个全角空格
            // 能让 (defun ...) 整段不生效，肉眼完全看不出来。这个渲染器构造时自注册。
            _unicodeHighlighter = new UnicodeHighlightRenderer(this);

            // 链接检测：Ctrl+Click 命中 http(s):// 或 file:/// 时直接打开（不打断正文编辑）
            _linkDetector = new LinkDetector(this);
            // Emmet 缩写展开：命令 edit.expandEmmet / 补全后按 Tab 走这里
            _emmet = new EmmetExpander(this);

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

            _diagTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _diagTimer.Tick += (s, e) => { _diagTimer.Stop(); RunDiagnostics(); };

            // Roslyn 补全：输入字母延迟 250ms 弹出
            _completionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _completionTimer.Tick += (s, e) => { _completionTimer.Stop(); StartCompletion(); };

            TextArea.TextEntered += (s, e) =>
            {
                if (e.Text.Length == 1 && char.IsLetterOrDigit(e.Text[0]) && (IsCSharp() || IsXaml() || IsLisp() || IsCpp()))
                {
                    _completionTimer.Stop();
                    _completionTimer.Start();
                }
                // LISP：fdcl:ui-show / dcl-Form-Show 这类带冒号、短横、下划线的名字，敲分隔符后继续弹补全
                else if (e.Text.Length == 1 && IsLisp() && IsLispIdentPart(e.Text[0]))
                {
                    _completionTimer.Stop();
                    _completionTimer.Start();
                }
            };
            TextArea.TextEntering += (s, e) =>
            {
                if (_completionWindow != null && (string.IsNullOrEmpty(e.Text) || e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0]))
                    && !(e.Text.Length == 1 && IsLisp() && IsLispIdentPart(e.Text[0])))
                {
                    _completionWindow.Close();
                }
            };

            // F9 切换断点（C# 调试）
            CommandBindings.Add(new CommandBinding(ToggleBreakpointCommand, (s, e) => ToggleBreakpoint()));
            TextArea.InputBindings.Add(new KeyBinding(ToggleBreakpointCommand, Key.F9, ModifierKeys.None));

            // 词部件移动/删除（VS Code 的 WordPart 语义）：驼峰、下划线、数字都算边界，
            // 比 AvalonEdit 默认"整词跳"细一档，AutoLISP 的 fp-xxx / c:yyy 这种名字正好用得上。
            var wordRight = new RoutedCommand("WordPartRight", typeof(CodeEditor));
            CommandBindings.Add(new CommandBinding(wordRight,
                (s, e) => { WordPartOperations.MoveWordPartRight(this); e.Handled = true; },
                (s, e) => { e.CanExecute = !IsReadOnly; }));
            TextArea.InputBindings.Add(new KeyBinding(wordRight, Key.Right, ModifierKeys.Control));

            var wordLeft = new RoutedCommand("WordPartLeft", typeof(CodeEditor));
            CommandBindings.Add(new CommandBinding(wordLeft,
                (s, e) => { WordPartOperations.MoveWordPartLeft(this); e.Handled = true; },
                (s, e) => { e.CanExecute = !IsReadOnly; }));
            TextArea.InputBindings.Add(new KeyBinding(wordLeft, Key.Left, ModifierKeys.Control));

            var wordDeleteRight = new RoutedCommand("WordPartDeleteRight", typeof(CodeEditor));
            CommandBindings.Add(new CommandBinding(wordDeleteRight,
                (s, e) => { WordPartOperations.DeleteWordPartRight(this); e.Handled = true; },
                (s, e) => { e.CanExecute = !IsReadOnly; }));
            TextArea.InputBindings.Add(new KeyBinding(wordDeleteRight, Key.Delete, ModifierKeys.Control));

            var wordDeleteLeft = new RoutedCommand("WordPartDeleteLeft", typeof(CodeEditor));
            CommandBindings.Add(new CommandBinding(wordDeleteLeft,
                (s, e) => { WordPartOperations.DeleteWordPartLeft(this); e.Handled = true; },
                (s, e) => { e.CanExecute = !IsReadOnly; }));
            TextArea.InputBindings.Add(new KeyBinding(wordDeleteLeft, Key.Back, ModifierKeys.Control));
            TextArea.InputBindings.Add(new KeyBinding(wordDeleteLeft, Key.Back, ModifierKeys.Control | ModifierKeys.Shift));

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

        /// <summary>展开光标前的 Emmet 缩写（div>span.item → HTML 片段）。返回是否发生替换。</summary>
        public bool ExpandEmmet()
        {
            try
            {
                return _emmet != null && _emmet.TryExpand();
            }
            catch
            {
                return false;
            }
        }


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
        /// <summary>立刻跑一遍诊断（自动化探针/测试用，不等输入防抖）。</summary>
        public void ForceDiagnostics()
        {
            RunDiagnostics();
        }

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
            if (IsCpp())
            {
                RunCppDiagnostics();
                return;
            }
            if (!IsCSharp())
            {
                return;
            }
            string code = Text;
            string filePath = FilePath;
            if (code.Length > 150000)
            {
                ClearDiagMarkers();
                return; // 大文件保护：不后台编译
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                var issues = RoslynDiagnostics.GetDiagnostics(code, filePath);
                Dispatcher.BeginInvoke(new Action(() => ApplyDiagnostics(issues)));
            });
        }

        /// <summary>
        /// C++ 补全：SDK API 索引（ObjectARX / UF / NXOpen）+ 本文件里定义的函数/类。
        /// 首次使用会触发 SDK 头文件扫描（后台，已有缓存则毫秒级）。
        /// </summary>
        private List<string> GetCppCompletion(string prefix)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (FreePressIde.Cpp.CppApiSymbol item in FreePressIde.Cpp.CppApiCatalog.Instance.Complete(prefix, 120))
                {
                    if (item != null && !string.IsNullOrEmpty(item.Name) && seen.Add(item.Name))
                    {
                        list.Add(item.Name);
                    }
                }
            }
            catch
            {
            }
            try
            {
                foreach (FreePressIde.Cpp.CppSymbol sym in FreePressIde.Cpp.CppLanguageService.GetSymbols(Text))
                {
                    if (sym.Kind == "function" || sym.Kind == "class" || sym.Kind == "struct" || sym.Kind == "enum")
                    {
                        if (prefix.Length == 0 || sym.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            if (seen.Add(sym.Name))
                            {
                                list.Add(sym.Name);
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return list.Take(200).ToList();
        }

        /// <summary>C++ 诊断：括号/注释、未知 ARX/UF API 调用、缺 include。后台跑，结果回 UI 画波浪线。</summary>
        private void RunCppDiagnostics()
        {
            string code = Text;
            if (code.Length > 600000)
            {
                ClearDiagMarkers();
                return;
            }
            string path = FilePath;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<FreePressIde.Cpp.CppDiagnostic> issues;
                try
                {
                    issues = FreePressIde.Cpp.CppLanguageService.GetDiagnostics(code, path);
                }
                catch
                {
                    issues = new List<FreePressIde.Cpp.CppDiagnostic>();
                }
                Dispatcher.BeginInvoke(new Action(() => ApplyCppDiagnostics(issues)));
            });
        }

        private void ApplyCppDiagnostics(List<FreePressIde.Cpp.CppDiagnostic> issues)
        {
            if (_markerService == null)
            {
                return;
            }
            ClearDiagMarkers();
            string uri = string.IsNullOrEmpty(FilePath) ? ("untitled-" + GetHashCode()) : FilePath;
            List<Diagnostic> panel = new List<Diagnostic>();
            var ranges = new List<DiagRange>();
            foreach (FreePressIde.Cpp.CppDiagnostic issue in issues)
            {
                int off = GetOffset(issue.Line, Math.Max(0, issue.Column - 1));
                int len = 1;
                try
                {
                    var dl = Document.GetLineByNumber(issue.Line);
                    len = Math.Max(1, dl.Length - Math.Max(0, issue.Column - 1));
                    if (len <= 0) len = 1;
                }
                catch { }
                var marker = _markerService.Create(off, len);
                marker.MarkerColor = issue.IsError
                    ? System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00)
                    : System.Windows.Media.Color.FromRgb(0x1F, 0x8E, 0x3C);
                marker.Tag = issue.IsError ? "error" : "warning";
                marker.ToolTip = (string.IsNullOrEmpty(issue.Code) ? "C++" : issue.Code) + ": " + issue.Message;
                ranges.Add(new DiagRange(off, len, issue.IsError));
                panel.Add(new Diagnostic
                {
                    FilePath = uri,
                    Line = issue.Line,
                    Column = issue.Column,
                    EndLine = issue.Line,
                    EndColumn = issue.Column + 1,
                    Severity = issue.IsError ? MarkerSeverity.Error : MarkerSeverity.Warning,
                    Code = issue.Code,
                    Source = "cpp",
                    Message = issue.Message
                });
            }
            if (_diagBackground != null)
            {
                _diagBackground.Set(ranges);
            }
            try
            {
                DiagnosticCollection.Instance.Set(uri, panel);
            }
            catch
            {
                // 问题面板写失败不影响波浪线
            }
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
                List<FreePress.Debugger.Core.LispDiagnostic> items;
                try
                {
                    // 结构 + 语义（参数个数）一起查；Info 级别不上波浪线，只报错误/警告。
                    items = FreePress.Debugger.Core.LispFileInspector.CheckText(code, false).Diagnostics;
                }
                catch
                {
                    items = new List<FreePress.Debugger.Core.LispDiagnostic>();
                }
                Dispatcher.BeginInvoke(new Action(() => ApplyLispDiagnostics(items)));
            });
        }

        private void ApplyLispDiagnostics(List<FreePress.Debugger.Core.LispDiagnostic> issues)
        {
            if (Document == null)
            {
                return;
            }
            // 先同步到问题面板：DiagnosticCollection 是问题面板唯一的数据源，
            // 以前只画波浪线不写集合，导致下方「问题」页签永远是空的。
            PublishLispDiagnostics(issues);
            if (_markerService == null)
            {
                return;
            }
            ClearDiagMarkers();
            var ranges = new List<DiagRange>();
            foreach (var issue in issues)
            {
                if (issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Info)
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
                bool isError = issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Error;
                marker.MarkerColor = isError
                    ? System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00)
                    : System.Windows.Media.Color.FromRgb(0x1F, 0x8E, 0x3C);
                marker.Tag = isError ? "error" : "warning";
                marker.ToolTip = (string.IsNullOrEmpty(issue.Code) ? "LISP" : issue.Code) + ": " + issue.Message;
                // 红底按"出问题的整段"：只有一两个字符时扩到整行，才看得见
                int paintLen = len;
                if (paintLen < 8)
                {
                    try
                    {
                        var line = Document.GetLineByNumber(issue.Line);
                        paintLen = Math.Max(1, line.Length - Math.Max(0, issue.Column - 1));
                    }
                    catch { }
                }
                ranges.Add(new DiagRange(off, paintLen, isError));
            }
            if (_diagBackground != null)
            {
                _diagBackground.Set(ranges);
            }
        }

        /// <summary>把 LISP 诊断写进 DiagnosticCollection，问题面板据此列出条目。</summary>
        private void PublishLispDiagnostics(List<FreePress.Debugger.Core.LispDiagnostic> issues)
        {
            try
            {
                string uri = string.IsNullOrEmpty(FilePath) ? ("untitled-" + GetHashCode()) : FilePath;
                List<Diagnostic> list = new List<Diagnostic>(issues.Count);
                for (int i = 0; i < issues.Count; i++)
                {
                    FreePress.Debugger.Core.LispDiagnostic issue = issues[i];
                    MarkerSeverity severity = issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Error
                        ? MarkerSeverity.Error
                        : issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Info
                            ? MarkerSeverity.Info
                            : MarkerSeverity.Warning;
                    list.Add(new Diagnostic
                    {
                        FilePath = uri,
                        Line = issue.Line,
                        Column = issue.Column,
                        EndLine = issue.EndLine,
                        EndColumn = issue.EndColumn,
                        Severity = severity,
                        Code = issue.Code,
                        Source = uri,
                        Message = issue.Message
                    });
                }
                DiagnosticCollection.Instance.Set(uri, list);
            }
            catch
            {
                // 诊断面板只是展示层，写失败不影响编辑器
            }
        }

        private void ApplyDiagnostics(List<CompileIssue> issues)
        {
            ClearDiagMarkers();
            var ranges = new List<DiagRange>();
            foreach (CompileIssue issue in issues)
            {
                int off = GetOffset(issue.StartLine, issue.StartChar);
                int len = Math.Max(1, issue.Length);
                var marker = _markerService.Create(off, len);
                marker.MarkerColor = System.Windows.Media.Color.FromRgb(0xE5, 0x14, 0x00);
                marker.Tag = issue.Severity == DiagnosticSeverity.Error ? "error" : "warning";
                marker.ToolTip = issue.Id + ": " + issue.Message;
                ranges.Add(new DiagRange(off, len, issue.Severity == DiagnosticSeverity.Error));
            }
            if (_diagBackground != null)
            {
                _diagBackground.Set(ranges);
            }
        }

        /// <summary>
        /// 运行期错误现场：把出错那一行整行染红（调试器捕获异常后由主窗口调用）。
        /// 行号 ≤ 0 或越界时只清掉旧的。
        /// </summary>
        public void MarkRuntimeErrorLine(int line, string tooltip)
        {
            if (_diagBackground == null || Document == null)
            {
                return;
            }
            var segments = new List<TextSegment>();
            if (line > 0 && line <= Document.LineCount)
            {
                DocumentLine dl = Document.GetLineByNumber(line);
                segments.Add(new TextSegment { StartOffset = dl.Offset, Length = Math.Max(1, dl.Length) });
            }
            _diagBackground.SetErrorLines(segments);
        }

        /// <summary>清掉运行期错误红带（下一次调试/继续时调用）。</summary>
        public void ClearRuntimeErrorLine()
        {
            if (_diagBackground != null)
            {
                _diagBackground.SetErrorLines(null);
            }
        }

        /// <summary>只清除诊断标记，保留断点/当前行标记。</summary>
        private void ClearDiagMarkers()
        {
            _markerService.RemoveAll(m => Equals(m.Tag, "error") || Equals(m.Tag, "warning"));
            if (_diagBackground != null)
            {
                _diagBackground.Clear();
            }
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

        /// <summary>当前文件是不是 C#（对外暴露给"整理 using / 实现接口 / 签名帮助"等命令判断）。</summary>
        public bool IsCSharpFile
        {
            get { return IsCSharp(); }
        }

        private bool IsCSharp()        {
            IHighlightingDefinition def = SyntaxHighlighting;
            return def != null && def.Name == "C#";
        }

        private bool IsLisp()
        {
            IHighlightingDefinition def = SyntaxHighlighting;
            return def != null && def.Name == "AutoLISP";
        }

        /// <summary>C++（ObjectARX / NX Open 二次开发源码）。</summary>
        private bool IsCpp()
        {
            return string.Equals(CodeLanguage, "C++", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsXaml()
        {
            IHighlightingDefinition def = SyntaxHighlighting;
            return def != null && def.Name == "XML";
        }

        private bool IsDcl()
        {
            return string.Equals(CodeLanguage, "DCL", StringComparison.OrdinalIgnoreCase);
        }

        private void StartCompletion()
        {
            if (TextArea.Selection.Length > 0)
            {
                return;
            }
            int offset = TextArea.Caret.Offset;
            string prefix = GetWordBefore(offset);
            List<string> candidates;
            if (IsCSharp())
            {
                candidates = RoslynCompletion.GetCompletion(Document.Text, offset, prefix);
            }
            else if (IsXaml())
            {
                candidates = HandyXamlCompletion.GetCompletion(Document.Text, offset, prefix, prefix);
            }
            else if (IsLisp())
            {
                candidates = GetLispCompletion(prefix);
            }
            else if (IsCpp())
            {
                candidates = GetCppCompletion(prefix);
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
            foreach (string c in candidates)
            {
                _completionWindow.CompletionList.CompletionData.Add(new CompletionData(c));
            }
            _completionWindow.Show();
            _completionWindow.Closed += (s, e) => _completionWindow = null;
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
                var builtins = FreePress.Debugger.Core.LispFunctionDatabase.Instance.GetCompletionItems(prefix, 200);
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
            // 系统变量：与函数分开取，避免把 (clayer) 当成可调用函数
            try
            {
                IList<string> sysvars = FreePress.Debugger.Core.LispFunctionDatabase.Instance.GetSystemVariableCompletions(prefix, 40);
                foreach (string sv in sysvars)
                {
                    if (seen.Add(sv)) list.Add(sv);
                }
            }
            catch { }

            // 反应器事件标识（:vlr-modified 之类），只在输入 : 开头时才提示
            if (prefix.Length > 0 && prefix[0] == ':')
            {
                try
                {
                    IList<string> events = FreePress.Debugger.Core.VlrEventCatalog.Completions(prefix, 200);
                    foreach (string ev in events)
                    {
                        if (seen.Add(ev)) list.Add(ev);
                    }
                }
                catch { }
            }

            if (list.Count > 200)
            {
                list = list.GetRange(0, 200);
            }
            return list;
        }

        /// <summary>LISP 标识符里会出现在中间的字符（fdcl:ui-show、dcl-Form-Show、c:xxx）。</summary>
        private static bool IsLispIdentPart(char c)
        {
            return c == '-' || c == '_' || c == ':' || c == '*' || c == '!' || c == '?' || c == '&';
        }

        private string GetWordBefore(int offset)
        {
            if (offset <= 0)
            {
                return string.Empty;
            }
            bool lisp = IsLisp();
            int start = offset;
            while (start > 0)
            {
                char c = Document.GetCharAt(start - 1);
                if (char.IsLetterOrDigit(c) || (lisp && IsLispIdentPart(c)))
                {
                    start--;
                }
                else
                {
                    break;
                }
            }
            return Document.GetText(start, offset - start);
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

        /// <summary>
        /// 清理异常行终止符（U+2028 / U+2029 / U+0085 等）：这类字符在 AutoLISP/C# 里
        /// 会让整行"看起来正常但解析器当成断行"，编辑器里肉眼不可见。
        /// 返回被替换掉的字符数。
        /// </summary>
        public int NormalizeLineTerminators()
        {
            List<(int offset, char terminator)> found = UnusualLineTerminatorsDetector.Detect(this);
            if (found == null || found.Count == 0)
            {
                return 0;
            }
            UnusualLineTerminatorsDetector.Normalize(this);
            return found.Count;
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return;
            }
            // 保存前补齐末尾换行（InsertFinalNewlineService 之前是孤立实现）。
            // 注意：直接改 Document 会进撤销栈，这里改完立刻标记已保存，避免"保存一次多一步撤销"。
            _finalNewline.EnsureFinalNewline(this);
            File.WriteAllText(FilePath, Text);
            IsDirty = false;
            // 本地历史：每次落盘记一份快照，误改/误删可以直接回滚（LocalHistoryService 之前没人调）。
            try
            {
                LocalHistoryService.Instance.RecordSnapshot(FilePath, Text);
            }
            catch
            {
                // 历史记录失败不影响保存
            }
        }

        /// <summary>打开本地历史：列出该文件的快照，选中可回灌到编辑器（可再撤销）。</summary>
        public void ShowLocalHistory()
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return;
            }
            List<LocalHistoryEntry> history = LocalHistoryService.Instance.GetHistory(FilePath);
            var window = new Window
            {
                Title = "本地历史 — " + System.IO.Path.GetFileName(FilePath) + "（" + history.Count + " 份）",
                Width = 620,
                Height = 460,
                Owner = Window.GetWindow(this),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            Themes.IdeTheme.Apply(window);

            var list = new ListBox { Margin = new Thickness(8), FontFamily = new FontFamily("Consolas") };
            foreach (LocalHistoryEntry entry in history)
            {
                list.Items.Add(entry.Timestamp.ToString("MM-dd HH:mm:ss")
                    + "  " + entry.LineCount + " 行  " + (entry.Label ?? string.Empty));
            }
            list.SelectedIndex = 0;

            var restore = new Button { Content = "恢复到编辑器", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 3, 12, 3) };
            var hint = new TextBlock
            {
                Margin = new Thickness(8, 2, 8, 8),
                TextWrapping = TextWrapping.Wrap,
                Text = "恢复只改编辑器内容，不落盘；确认无误后再 Ctrl+S。"
            };

            restore.Click += (s, e) =>
            {
                int index = list.SelectedIndex;
                if (index < 0 || index >= history.Count)
                {
                    return;
                }
                string content = LocalHistoryService.Instance.RestoreSnapshot(history[index]);
                if (content == null)
                {
                    return;
                }
                SelectAll();
                SelectedText = content;
                CaretOffset = 0;
                window.Close();
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 8) };
            buttons.Children.Add(restore);

            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            DockPanel.SetDock(hint, Dock.Bottom);
            root.Children.Add(hint);
            root.Children.Add(list);
            window.Content = root;
            window.ShowDialog();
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
            else if (ext == ".cpp" || ext == ".cxx" || ext == ".cc" || ext == ".c"
                || ext == ".h" || ext == ".hpp" || ext == ".def" || ext == ".idl")
            {
                SyntaxHighlighting = manager.GetDefinition("C++");
                CodeLanguage = "C++";
            }
            else if (ext == ".xaml" || ext == ".xml" || ext == ".config" || ext == ".csproj" || ext == ".sln" || ext == ".dlx")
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
                else if (IsCpp())
                {
                    // 大括号 + #region / 块注释 两套折叠合起来
                    _braceFolding.UpdateFoldings(_foldingManager, Document);
                    List<NewFolding> extra = BuildFoldings(_cppFolding.GetFoldings(Text));
                    if (extra.Count > 0)
                    {
                        List<NewFolding> merged = _foldingManager.AllFoldings
                            .Select(f => new NewFolding(f.StartOffset, f.EndOffset) { Name = f.Title })
                            .ToList();
                        merged = MergeFoldings(merged, extra);
                        _foldingManager.UpdateFoldings(merged, -1);
                    }
                }
                else if (IsCSharp())
                {
                    List<NewFolding> folds = BuildFoldings(_csharpFolding.GetFoldings(Text));
                    _foldingManager.UpdateFoldings(folds, -1);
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

        /// <summary>把 (起始行, 结束行, 标题) 折成 AvalonEdit 的 NewFolding（按行号换算偏移）。</summary>
        private List<NewFolding> BuildFoldings(List<(int startLine, int endLine, string title)> ranges)
        {
            var list = new List<NewFolding>();
            if (ranges == null || Document == null)
            {
                return list;
            }
            foreach (var r in ranges)
            {
                if (r.endLine <= r.startLine || r.startLine < 1 || r.endLine > Document.LineCount)
                {
                    continue;
                }
                int start = Document.GetLineByNumber(r.startLine).Offset;
                int end = Document.GetLineByNumber(r.endLine).EndOffset;
                list.Add(new NewFolding(start, end)
                {
                    Name = string.IsNullOrWhiteSpace(r.title) ? "…" : r.title
                });
            }
            return list;
        }

        /// <summary>合并两组折叠区，重叠的保留外层（AvalonEdit 不接受嵌套冲突）。</summary>
        private static List<NewFolding> MergeFoldings(List<NewFolding> first, List<NewFolding> second)
        {
            var result = new List<NewFolding>(first);
            foreach (NewFolding fold in second.OrderBy(f => f.StartOffset))
            {
                bool overlaps = result.Any(f => fold.StartOffset < f.EndOffset && f.StartOffset < fold.EndOffset);
                if (!overlaps)
                {
                    result.Add(fold);
                }
            }
            return result.OrderBy(f => f.StartOffset).ToList();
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
            if ((!IsLisp() && !IsCpp()) || Document == null)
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
                string tip;
                if (IsCpp())
                {
                    // C++：ObjectARX / UF / NXOpen 的签名来自本机 SDK 头文件索引
                    tip = FreePressIde.Cpp.CppLanguageService.HoverAt(Text, offset, FilePath);
                }
                else
                {
                    string symbol = Lisp.LispEditorServices.SymbolAt(Text, offset);
                    if (string.IsNullOrEmpty(symbol))
                    {
                        return;
                    }
                    tip = BuildLispTooltip(symbol);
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

        /// <summary>有选区时 Tab / Shift+Tab 整块缩进；Tab 焦点模式下 Tab 改为移动焦点。</summary>
        private void HandleTabIndent(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Tab || TextArea == null)
            {
                return;
            }
            // Tab 焦点模式（命令 view.toggleTabFocus / 无障碍场景）：Tab 不在正文里插入制表符
            if (TabFocusModeController.Instance.TabMovesFocus && TextArea.Selection.Length == 0)
            {
                MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                e.Handled = true;
                return;
            }
            if (TextArea.Selection.Length == 0)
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
                var fn = FreePress.Debugger.Core.LispFunctionDatabase.Instance.Find(symbol);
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
        /// <summary>基准字号：100% 缩放对应的字号，重置字号时回到这个值。</summary>
        public double BaseFontSize
        {
            get { return _baseFontSize; }
        }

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
