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
    //  266. Debug Adapter Protocol 调试适配协议 — 参考: debug/common/debugProtocol
    //  VS Code: DAP protocol for communication with debug adapters.
    // ════════════════════════════════════════════════════════════════

    /// <summary>DAP 客户端。对应 VS Code 的 DebugAdapter。</summary>
    public sealed class DAPClient : IDisposable
    {
        private Process _adapterProcess;
        private readonly string _adapterPath;
        public Action<string> OnEvent { get; set; }
        public Action<string> OnOutput { get; set; }
        private int _seq = 0;

        public DAPClient(string adapterPath) { _adapterPath = adapterPath ?? throw new ArgumentNullException(nameof(adapterPath)); }

        public void Start(string program, string args = null)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = _adapterPath, Arguments = args ?? "", RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                _adapterProcess = Process.Start(psi);
                Task.Run(() => ReadLoop());
                SendRequest("initialize", new { clientID = "FreePressIDE", adapterID = "default" });
                SendRequest("launch", new { program = program });
                OnOutput?.Invoke("调试适配器已启动: " + program + "\n");
            }
            catch (Exception ex) { OnOutput?.Invoke("调试适配器启动失败: " + ex.Message + "\n"); }
        }

        public void SendRequest(string command, object args)
        {
            if (_adapterProcess?.HasExited != false) return;
            try { var msg = new { seq = ++_seq, type = "request", command = command, arguments = args }; var json = SimpleSerialize(msg); var header = "Content-Length: " + json.Length + "\r\n\r\n"; _adapterProcess.StandardInput.Write(header + json); _adapterProcess.StandardInput.Flush(); }
            catch { }
        }

        public void Continue() => SendRequest("continue", new { threadId = 1 });
        public void StepOver(int threadId) => SendRequest("next", new { threadId = threadId });
        public void StepInto(int threadId) => SendRequest("stepIn", new { threadId = threadId });
        public void StepOut(int threadId) => SendRequest("stepOut", new { threadId = threadId });
        public void SetBreakpoint(string file, int line) => SendRequest("setBreakpoints", new { source = new { path = file }, breakpoints = new[] { new { line = line } } });
        public void GetStackTrace(int threadId) => SendRequest("stackTrace", new { threadId = threadId });
        public void GetVariables(int variablesReference) => SendRequest("variables", new { variablesReference = variablesReference });
        public void Evaluate(string expression) => SendRequest("evaluate", new { expression = expression, frameId = 0, context = "watch" });

        private void ReadLoop()
        {
            try
            {
                while (!_adapterProcess.HasExited)
                {
                    var headerSb = new StringBuilder();
                    while (true) { int b = _adapterProcess.StandardOutput.BaseStream.ReadByte(); if (b < 0) return; headerSb.Append((char)b); if (headerSb.ToString().EndsWith("\r\n\r\n")) break; }
                    var match = Regex.Match(headerSb.ToString(), @"Content-Length:\s*(\d+)");
                    if (!match.Success) continue;
                    int len = int.Parse(match.Groups[1].Value);
                    var bodyBuf = new byte[len]; int read = 0;
                    while (read < len) { int n = _adapterProcess.StandardOutput.BaseStream.Read(bodyBuf, read, len - read); if (n <= 0) break; read += n; }
                    OnEvent?.Invoke(Encoding.UTF8.GetString(bodyBuf, 0, read));
                }
            }
            catch { }
        }

        private static string SimpleSerialize(object obj)
        {
            if (obj == null) return "null";
            var type = obj.GetType();
            if (type == typeof(string)) return "\"" + obj + "\"";
            if (type.IsPrimitive || type == typeof(decimal)) return obj.ToString();
            if (type == typeof(bool)) return obj.ToString().ToLower();
            var sb = new StringBuilder("{"); var props = type.GetProperties(); bool first = true;
            foreach (var p in props) { if (!first) sb.Append(","); first = false; sb.Append("\"" + p.Name + "\":" + SimpleSerialize(p.GetValue(obj))); }
            sb.Append("}"); return sb.ToString();
        }

        public void Dispose() { try { _adapterProcess?.Kill(); _adapterProcess?.Dispose(); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  267. Debug Console 调试控制台 — 参考: debug/browser/repl
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugConsole : UserControl
    {
        private readonly TextBox _input;
        private readonly TextBlock _output;
        private readonly ScrollViewer _scroll;
        public Action<string> OnEvaluate { get; set; }

        public DebugConsole()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            _input = new TextBox { FontSize = 12, Padding = new Thickness(4) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { var text = _input.Text.Trim(); if (!string.IsNullOrEmpty(text)) { Append("> " + text + "\n"); OnEvaluate?.Invoke(text); _input.Clear(); } } };
            DockPanel.SetDock(_input, Dock.Bottom); panel.Children.Add(_input);
            _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _output = new TextBlock { FontSize = 12, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(_output);
            _scroll.Content = _output; panel.Children.Add(_scroll);
            Content = panel;
        }

        public void Append(string text) { _output.Text += text; _scroll.ScrollToBottom(); }
        public void Clear() { _output.Text = ""; }
    }

    // ════════════════════════════════════════════════════════════════
    //  268. Variable Explorer 变量浏览器 — 参考: debug/browser/variablesView
    // ════════════════════════════════════════════════════════════════

    public sealed class VariableExplorerPanel : UserControl
    {
        private readonly TreeView _tree;

        public VariableExplorerPanel()
        {
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            Content = _tree;
        }

        public void Update(List<DebugVariable> variables)
        {
            _tree.Items.Clear();
            foreach (var v in variables ?? new List<DebugVariable>()) { var item = new TreeViewItem { Header = v.Name + " = " + v.Value + "  (" + v.Type + ")" }; _tree.Items.Add(item); }
        }

        private void AddChildren(TreeViewItem parent, List<DebugVariable> children) { foreach (var child in children) { var item = new TreeViewItem { Header = child.Name + " = " + child.Value + "  (" + child.Type + ")" }; parent.Items.Add(item); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  269. Watch Expressions 监视表达式 — 参考: debug/browser/watchExpressionsView
    // ════════════════════════════════════════════════════════════════

    public sealed class WatchExpressionsPanel : UserControl
    {
        private readonly ListBox _list;
        private readonly TextBox _input;
        public Action<string> OnAddWatch { get; set; }

        public WatchExpressionsPanel()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var topBar = new DockPanel();
            _input = new TextBox { FontSize = 12, Padding = new Thickness(2) }; IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(_input.Text)) { OnAddWatch?.Invoke(_input.Text.Trim()); _input.Clear(); } };
            var btnAdd = new Button { Content = "+", Padding = new Thickness(6, 1, 6, 1) };
            btnAdd.Click += (s, e) => { if (!string.IsNullOrWhiteSpace(_input.Text)) { OnAddWatch?.Invoke(_input.Text.Trim()); _input.Clear(); } };
            DockPanel.SetDock(btnAdd, Dock.Right); topBar.Children.Add(btnAdd); topBar.Children.Add(_input);
            DockPanel.SetDock(topBar, Dock.Top); panel.Children.Add(topBar);
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_list); Content = panel;
        }

        public void Update(List<DebugVariable> watches) { _list.Items.Clear(); foreach (var w in watches ?? new List<DebugVariable>()) _list.Items.Add(w.Name + " = " + w.Value + "  (" + w.Type + ")"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  270. Code Action Provider 代码操作 — 参考: editor/contrib/codeAction
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CodeAction
    public sealed class CodeAction
    {
        public string Title { get; set; }
        public string Kind { get; set; } = "quickfix";
        public bool IsPreferred { get; set; }
        public Action Execute { get; set; }
    }
#endif // CodeAction

    public sealed class CodeActionService
    {
        private static readonly Lazy<CodeActionService> _instance = new Lazy<CodeActionService>(() => new CodeActionService());
        public static CodeActionService Instance => _instance.Value;
        private readonly List<Func<TextEditor, int, List<CodeAction>>> _providers = new List<Func<TextEditor, int, List<CodeAction>>>();
        private CodeActionService() { }

        public void RegisterProvider(Func<TextEditor, int, List<CodeAction>> provider) { _providers.Add(provider); }

        public List<CodeAction> GetActions(TextEditor editor, int offset)
        {
            var actions = new List<CodeAction>();
            foreach (var provider in _providers) { try { var result = provider(editor, offset); if (result != null) actions.AddRange(result); } catch { } }
            return actions;
        }

        public void ShowActions(TextEditor editor, int offset)
        {
            var actions = GetActions(editor, offset);
            if (actions.Count == 0) return;
            var popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = editor.TextArea, StaysOpen = true, AllowsTransparency = true };
            var border = new Border { Padding = new Thickness(4) }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            border.BorderBrush = Brushes.Gray; border.BorderThickness = new Thickness(1); border.CornerRadius = new CornerRadius(4);
            var sp = new StackPanel();
            foreach (var action in actions) { var btn = new Button { Content = action.Title, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(1), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch }; btn.Click += (s, e) => { action.Execute?.Invoke(); popup.IsOpen = false; }; sp.Children.Add(btn); }
            border.Child = sp; popup.Child = border; popup.IsOpen = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  271. Indentation Controller 缩进控制器 — 参考: editor/contrib/indentation
    // ════════════════════════════════════════════════════════════════

    public sealed class IndentationController
    {
        private readonly TextEditor _editor;
        public int TabSize { get; set; } = 4;
        public bool UseSpaces { get; set; } = true;

        public IndentationController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextEntering += (s, e) => { if (e.Text == "\n") AutoIndent(); };
            editor.TextArea.PreviewKeyDown += (s, ev) => { if (ev.Key == Key.I && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) { ReindentDocument(); ev.Handled = true; } };
        }

        private void AutoIndent() { var doc = _editor.Document; int caret = _editor.TextArea.Caret.Offset; var line = doc.GetLineByOffset(caret - 1); if (line.LineNumber < 1) return; var prevLine = doc.GetLineByNumber(line.LineNumber); string prevText = doc.GetText(prevLine); string indent = GetIndent(prevText); if (prevText.TrimEnd().EndsWith("{")) indent += UseSpaces ? new string(' ', TabSize) : "\t"; doc.Insert(caret, indent); }
        private static string GetIndent(string s) { var sb = new StringBuilder(); foreach (char c in s) { if (c == ' ' || c == '\t') sb.Append(c); else break; } return sb.ToString(); }

        public void ReindentDocument()
        {
            var doc = _editor.Document; int depth = 0;
            for (int i = 1; i <= doc.LineCount; i++) { var line = doc.GetLineByNumber(i); string text = doc.GetText(line); int openBraces = text.Count(c => c == '{'); int closeBraces = text.Count(c => c == '}'); if (text.TrimStart().StartsWith("}")) depth = Math.Max(0, depth - 1); string newIndent = new string(UseSpaces ? ' ' : '\t', depth * TabSize); string trimmed = text.TrimStart(); if (trimmed != text) doc.Replace(line.Offset, line.Length, newIndent + trimmed); depth += openBraces - closeBraces; if (depth < 0) depth = 0; }
        }

        public void ConvertTabToSpaces() { var doc = _editor.Document; doc.Text = doc.Text.Replace("\t", new string(' ', TabSize)); }
        public void ConvertSpacesToTabs() { var doc = _editor.Document; doc.Text = doc.Text.Replace(new string(' ', TabSize), "\t"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  272. Multi Diff Editor 多重差异编辑器 — 参考: workbench/contrib/multiDiffEditor
    // ════════════════════════════════════════════════════════════════

    public sealed class MultiDiffEditorPanel : UserControl
    {
        private readonly StackPanel _diffList;

        public MultiDiffEditorPanel()
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _diffList = new StackPanel { Margin = new Thickness(4) };
            scroll.Content = _diffList; Content = scroll;
        }

        public void AddDiff(string fileName, string leftContent, string rightContent)
        {
            var expander = new Expander { Header = fileName, Margin = new Thickness(0, 0, 0, 4), IsExpanded = false };
            var changes = DiffComputer.ComputeDiff(leftContent, rightContent);
            var sp = new StackPanel { Margin = new Thickness(4) };
            foreach (var change in changes)
            {
                var tb = new TextBlock { FontSize = 11, FontFamily = new FontFamily("Consolas") };
                string prefix = change.Type == DiffChangeType.Inserted ? "+ " : change.Type == DiffChangeType.Deleted ? "- " : "  ";
                tb.Text = prefix + change.Text;
                if (change.Type == DiffChangeType.Inserted) tb.Foreground = new SolidColorBrush(Color.FromRgb(80, 200, 80));
                else if (change.Type == DiffChangeType.Deleted) tb.Foreground = new SolidColorBrush(Color.FromRgb(220, 80, 80));
                sp.Children.Add(tb);
            }
            expander.Content = sp; _diffList.Children.Add(expander);
        }

        public void Clear() { _diffList.Children.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  273. Process Explorer 进程浏览器 — 参考: workbench/contrib/processExplorer
    // ════════════════════════════════════════════════════════════════

    public sealed class ProcessExplorerPanel : UserControl
    {
        private readonly DataGrid _grid;
        private readonly DispatcherTimer _timer;

        public ProcessExplorerPanel()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnRefresh = new Button { Content = "⟳ 刷新", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnKill = new Button { Content = "结束进程", Padding = new Thickness(6, 1, 6, 1) };
            btnRefresh.Click += (s, e) => Refresh();
            btnKill.Click += (s, e) => KillSelected();
            toolbar.Children.Add(btnRefresh); toolbar.Children.Add(btnKill);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, FontSize = 11 };
            _grid.Columns.Add(new DataGridTextColumn { Header = "PID", Binding = new System.Windows.Data.Binding("Id"), Width = 60 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "进程名", Binding = new System.Windows.Data.Binding("ProcessName"), Width = 200 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "内存(MB)", Binding = new System.Windows.Data.Binding("MemoryMB"), Width = 80 });
            panel.Children.Add(_grid); Content = panel;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _timer.Tick += (s, e) => Refresh();
            _timer.Start(); Refresh();
        }

        private void Refresh() { var procs = Process.GetProcesses().Select(p => new { Id = p.Id, ProcessName = p.ProcessName, MemoryMB = Math.Round(p.WorkingSet64 / 1024.0 / 1024.0, 1) }).OrderBy(p => p.ProcessName).ToList(); _grid.ItemsSource = procs; }

        private void KillSelected() { if (_grid.SelectedItem != null) { try { dynamic sel = _grid.SelectedItem; Process.GetProcessById((int)sel.Id).Kill(); Refresh(); NotificationService.Instance.Info("进程已结束"); } catch (Exception ex) { NotificationService.Instance.Info("无法结束进程: " + ex.Message); } } }
    }

    // ════════════════════════════════════════════════════════════════
    //  274. Performance Monitor 性能监视器 — 参考: workbench/contrib/performance
    // ════════════════════════════════════════════════════════════════

    public sealed class PerformanceMonitor
    {
        private static readonly Lazy<PerformanceMonitor> _instance = new Lazy<PerformanceMonitor>(() => new PerformanceMonitor());
        public static PerformanceMonitor Instance => _instance.Value;
        private readonly List<(DateTime time, string label, long ms)> _marks = new List<(DateTime, string, long)>();
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private PerformanceMonitor() { }

        public void Mark(string label) { _marks.Add((DateTime.Now, label, _sw.ElapsedMilliseconds)); }
        public List<(DateTime time, string label, long ms)> GetMarks() => _marks.ToList();
        public void Reset() { _marks.Clear(); _sw.Restart(); }

        public (long workingSet, int threadCount, int handleCount) GetCurrentMetrics() { var p = Process.GetCurrentProcess(); return (p.WorkingSet64, p.Threads.Count, p.HandleCount); }

        public string GetReport()
        {
            var sb = new StringBuilder(); sb.AppendLine("=== 性能报告 ===");
            foreach (var m in _marks) sb.AppendLine(string.Format("[{0}ms] {1}", m.ms, m.label));
            var (ws, threads, handles) = GetCurrentMetrics();
            sb.AppendLine(string.Format("\n当前内存: {0:F1} MB", ws / 1024.0 / 1024.0));
            sb.AppendLine(string.Format("线程数: {0}", threads));
            sb.AppendLine(string.Format("句柄数: {0}", handles));
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  275. Welcome Walkthrough 欢迎引导 — 参考: workbench/contrib/welcomeWalkthrough
    // ════════════════════════════════════════════════════════════════

    public sealed class WelcomeWalkthroughWindow : Window
    {
        public WelcomeWalkthroughWindow()
        {
            Title = "欢迎使用 FreePressIDE"; Width = 700; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(24) };
            var title = new TextBlock { Text = "FreePressIDE", FontSize = 32, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(title); panel.Children.Add(title);
            var subtitle = new TextBlock { Text = "强大的代码编辑器，融合 VS Code 核心机制", FontSize = 14, Margin = new Thickness(0, 0, 0, 24) }; IdeTheme.Fore(subtitle); panel.Children.Add(subtitle);
            var items = new[] { ("📁", "打开文件夹", "按 Ctrl+K Ctrl+O 打开项目文件夹"), ("🔍", "全局搜索", "按 Ctrl+Shift+F 在工作区中搜索"), ("⚡", "快速打开", "按 Ctrl+P 快速打开文件"), ("🔧", "命令面板", "按 Ctrl+Shift+P 查看所有命令"), ("🐛", "调试", "按 F5 启动调试会话"), ("🤖", "AI 助手", "按 Ctrl+I 打开内联 AI 对话"), ("⌨️", "快捷键", "按 Ctrl+K Ctrl+S 查看快捷键设置"), ("🎨", "主题", "按 Ctrl+K Ctrl+T 切换主题") };
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            for (int i = 0; i < 2; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < items.Length; i++)
            {
                var itemPanel = new StackPanel { Margin = new Thickness(8) };
                itemPanel.Children.Add(new TextBlock { Text = items[i].Item1, FontSize = 24, Margin = new Thickness(0, 0, 0, 4) });
                var itemTitle = new TextBlock { Text = items[i].Item2, FontSize = 14, FontWeight = FontWeights.Bold }; IdeTheme.Fore(itemTitle); itemPanel.Children.Add(itemTitle);
                var desc = new TextBlock { Text = items[i].Item3, FontSize = 11, TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(desc); itemPanel.Children.Add(desc);
                Grid.SetRow(itemPanel, i / 2); Grid.SetColumn(itemPanel, i % 2); grid.Children.Add(itemPanel);
            }
            panel.Children.Add(grid);
            var btnClose = new Button { Content = "开始编码", Padding = new Thickness(24, 8, 24, 8), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 14 };
            btnClose.Click += (s, e) => Close();
            panel.Children.Add(btnClose); Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  276. User Data Profile 用户数据配置 — 参考: workbench/contrib/userDataProfile
    // ════════════════════════════════════════════════════════════════

    public sealed class UserDataProfile
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public bool IsDefault { get; set; }
        public string Settings { get; set; }
    }

    public sealed class UserDataProfileService
    {
        private static readonly Lazy<UserDataProfileService> _instance = new Lazy<UserDataProfileService>(() => new UserDataProfileService());
        public static UserDataProfileService Instance => _instance.Value;
        private readonly List<UserDataProfile> _profiles = new List<UserDataProfile>();
        public UserDataProfile CurrentProfile { get; private set; }
        public Action OnDidChange { get; set; }
        private UserDataProfileService() { var defaultProfile = new UserDataProfile { Name = "默认", Id = "default", IsDefault = true }; _profiles.Add(defaultProfile); CurrentProfile = defaultProfile; }

        public List<UserDataProfile> GetProfiles() => _profiles.ToList();
        public void CreateProfile(string name) { var p = new UserDataProfile { Name = name, Id = Guid.NewGuid().ToString("N").Substring(0, 8) }; _profiles.Add(p); OnDidChange?.Invoke(); }
        public void SwitchProfile(string id) { CurrentProfile = _profiles.FirstOrDefault(p => p.Id == id) ?? CurrentProfile; OnDidChange?.Invoke(); }
        public void RemoveProfile(string id) { var p = _profiles.FirstOrDefault(x => x.Id == id); if (p != null && !p.IsDefault) { _profiles.Remove(p); if (CurrentProfile == p) CurrentProfile = _profiles[0]; OnDidChange?.Invoke(); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  277. Edit Sessions 编辑会话 — 参考: workbench/contrib/editSessions
    // ════════════════════════════════════════════════════════════════

    public sealed class EditSessionsService
    {
        private static readonly Lazy<EditSessionsService> _instance = new Lazy<EditSessionsService>(() => new EditSessionsService());
        public static EditSessionsService Instance => _instance.Value;
        private readonly Dictionary<string, string> _sessionState = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private EditSessionsService() { }

        public void SaveState(string filePath, string content) { _sessionState[filePath] = content; }
        public string GetState(string filePath) => _sessionState.TryGetValue(filePath, out var c) ? c : null;
        public void ClearState() { _sessionState.Clear(); }
        public List<string> GetFiles() => _sessionState.Keys.ToList();

        public string ExportSession() { var sb = new StringBuilder(); foreach (var kv in _sessionState) sb.AppendLine("--- " + kv.Key + " ---\n" + kv.Value); return sb.ToString(); }
        public void ImportSession(string data) { var parts = data.Split(new[] { "--- " }, StringSplitOptions.RemoveEmptyEntries); foreach (var part in parts) { var lines = part.Split('\n'); if (lines.Length < 2) continue; var file = lines[0].Trim().TrimEnd(' ', '-'); _sessionState[file] = string.Join("\n", lines.Skip(1)); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  278. Share Service 分享服务 — 参考: workbench/contrib/share
    // ════════════════════════════════════════════════════════════════

    public sealed class ShareService
    {
        private static readonly Lazy<ShareService> _instance = new Lazy<ShareService>(() => new ShareService());
        public static ShareService Instance => _instance.Value;
        private ShareService() { }

        public void CopyToClipboard(string text) { try { Clipboard.SetText(text); NotificationService.Instance.Info("已复制到剪贴板"); } catch (Exception ex) { NotificationService.Instance.Info("复制失败: " + ex.Message); } }

        public void ExportToFile(string text, string defaultName = "export.txt") { var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "文本文件|*.txt|所有文件|*.*", FileName = defaultName }; if (dlg.ShowDialog() == true) { try { File.WriteAllText(dlg.FileName, text); NotificationService.Instance.Info("已导出到: " + dlg.FileName); } catch (Exception ex) { NotificationService.Instance.Info("导出失败: " + ex.Message); } } }

        public string WrapInMarkdownCodeBlock(string code, string language = "") => "```" + language + "\n" + code + "\n```";
    }

    // ════════════════════════════════════════════════════════════════
    //  279. Policy Service 策略服务 — 参考: workbench/contrib/policyExport
    // ════════════════════════════════════════════════════════════════

    public sealed class PolicyService
    {
        private static readonly Lazy<PolicyService> _instance = new Lazy<PolicyService>(() => new PolicyService());
        public static PolicyService Instance => _instance.Value;
        private readonly Dictionary<string, object> _policies = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private PolicyService() { }

        public void SetPolicy(string name, object value) { _policies[name] = value; }
        public T GetPolicy<T>(string name, T defaultValue = default) => _policies.TryGetValue(name, out var v) ? (T)v : defaultValue;
        public Dictionary<string, object> GetAllPolicies() => new Dictionary<string, object>(_policies);
        public void ApplyToPreferences() { foreach (var p in _policies) PreferencesService.Instance.Set(p.Key, p.Value); }
    }

    // ════════════════════════════════════════════════════════════════
    //  280. Relauncher 重启服务 — 参考: workbench/contrib/relauncher
    // ════════════════════════════════════════════════════════════════

    public sealed class RelauncherService
    {
        private static readonly Lazy<RelauncherService> _instance = new Lazy<RelauncherService>(() => new RelauncherService());
        public static RelauncherService Instance => _instance.Value;
        private RelauncherService() { }

        public void Relaunch(string[] args = null)
        {
            try
            {
                var exePath = Process.GetCurrentProcess().MainModule.FileName;
                Process.Start(exePath, string.Join(" ", args ?? new string[0]));
                Application.Current?.Shutdown();
            }
            catch (Exception ex) { NotificationService.Instance.Info("重启失败: " + ex.Message); }
        }

        public void RelaunchWithElevation(string[] args = null)
        {
            try { var exePath = Process.GetCurrentProcess().MainModule.FileName; var psi = new ProcessStartInfo { FileName = exePath, Arguments = string.Join(" ", args ?? new string[0]), Verb = "runas", UseShellExecute = true }; Process.Start(psi); Application.Current?.Shutdown(); }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  281. Limit Indicator 限制指示器 — 参考: workbench/contrib/limitIndicator
    // ════════════════════════════════════════════════════════════════

    public sealed class LimitIndicatorService
    {
        private static readonly Lazy<LimitIndicatorService> _instance = new Lazy<LimitIndicatorService>(() => new LimitIndicatorService());
        public static LimitIndicatorService Instance => _instance.Value;
        public int MaxFileSizeKB { get; set; } = 51200;
        public int MaxOpenEditors { get; set; } = 20;
        public int MaxSearchResults { get; set; } = 10000;
        private LimitIndicatorService() { }

        public bool CheckFileSize(string path) { try { return new FileInfo(path).Length <= MaxFileSizeKB * 1024; } catch { return false; } }
        public bool CheckOpenEditors(int count) => count < MaxOpenEditors;
        public bool CheckSearchResults(int count) => count < MaxSearchResults;
    }

    // ════════════════════════════════════════════════════════════════
    //  282. Logs Service 日志服务 — 参考: workbench/contrib/logs
    // ════════════════════════════════════════════════════════════════

    public sealed class LogEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Level { get; set; } = "info";
        public string Source { get; set; }
        public string Message { get; set; }
    }

    public sealed class LogsService
    {
        private static readonly Lazy<LogsService> _instance = new Lazy<LogsService>(() => new LogsService());
        public static LogsService Instance => _instance.Value;
        private readonly List<LogEntry> _logs = new List<LogEntry>();
        private readonly int _maxLogs = 10000;
        private readonly string _logsDir;
        public Action<LogEntry> OnLog { get; set; }
        private LogsService() { _logsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "logs"); try { Directory.CreateDirectory(_logsDir); } catch { } }

        public void Log(string level, string source, string message)
        {
            var entry = new LogEntry { Level = level, Source = source, Message = message };
            _logs.Add(entry); OnLog?.Invoke(entry);
            if (_logs.Count > _maxLogs) _logs.RemoveRange(0, _logs.Count - _maxLogs);
            try { File.AppendAllText(Path.Combine(_logsDir, DateTime.Now.ToString("yyyy-MM-dd") + ".log"), string.Format("[{0}] [{1}] [{2}] {3}\n", entry.Timestamp.ToString("HH:mm:ss.fff"), level, source, message)); } catch { }
        }

        public void Info(string source, string message) => Log("info", source, message);
        public void Warn(string source, string message) => Log("warn", source, message);
        public void Error(string source, string message) => Log("error", source, message);
        public List<LogEntry> GetLogs(int count = 100) => _logs.Skip(Math.Max(0, _logs.Count - count)).ToList();
        public void Clear() { _logs.Clear(); }
        public string GetLogsDir() => _logsDir;
    }

    // ════════════════════════════════════════════════════════════════
    //  283. Splash Service 启动画面 — 参考: workbench/contrib/splash
    // ════════════════════════════════════════════════════════════════

    public sealed class SplashWindow : Window
    {
        public SplashWindow()
        {
            Title = ""; Width = 500; Height = 300;
            WindowStyle = WindowStyle.None; AllowsTransparency = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = "FreePressIDE", FontSize = 36, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) }); IdeTheme.Fore((TextBlock)panel.Children[0]);
            panel.Children.Add(new TextBlock { Text = "正在加载...", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 20) }); IdeTheme.Fore((TextBlock)panel.Children[1]);
            var progress = new ProgressBar { Width = 300, Height = 4, IsIndeterminate = true }; panel.Children.Add(progress);
            var border = new Border { Child = panel, Padding = new Thickness(40), CornerRadius = new CornerRadius(12) }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.BackgroundKey);
            Content = border;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  284. Survey Service 调查服务 — 参考: workbench/contrib/surveys
    // ════════════════════════════════════════════════════════════════

    public sealed class SurveyService
    {
        private static readonly Lazy<SurveyService> _instance = new Lazy<SurveyService>(() => new SurveyService());
        public static SurveyService Instance => _instance.Value;
        public DateTime? LastSurveyDate { get; private set; }
        public int DaysBetweenSurveys { get; set; } = 90;
        private SurveyService() { }

        public bool ShouldShowSurvey() { return !LastSurveyDate.HasValue || (DateTime.Now - LastSurveyDate.Value).TotalDays >= DaysBetweenSurveys; }
        public void MarkSurveyShown() { LastSurveyDate = DateTime.Now; }

        public void ShowSurvey(Window owner)
        {
            var result = MessageBox.Show(owner, "您愿意花 1 分钟帮助我们改进 FreePressIDE 吗？\n\n您可以将反馈发送至我们的团队。", "用户调查", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes) { MarkSurveyShown(); TelemetryService.Instance.TrackEvent("survey.accepted"); }
            else { TelemetryService.Instance.TrackEvent("survey.declined"); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  285. Update Service 更新服务 — 参考: workbench/contrib/update
    // ════════════════════════════════════════════════════════════════

    public sealed class UpdateService
    {
        private static readonly Lazy<UpdateService> _instance = new Lazy<UpdateService>(() => new UpdateService());
        public static UpdateService Instance => _instance.Value;
        public string CurrentVersion { get; set; } = "1.0.0";
        public string LatestVersion { get; private set; }
        public bool UpdateAvailable { get; private set; }
        public Action<bool, string> OnUpdateChecked { get; set; }
        private UpdateService() { }

        public async Task CheckForUpdatesAsync(string updateUrl = null)
        {
            await Task.Run(() =>
            {
                try
                {
                    // 模拟版本检查
                    LatestVersion = CurrentVersion;
                    UpdateAvailable = false;
                    OnUpdateChecked?.Invoke(false, CurrentVersion);
                }
                catch { UpdateAvailable = false; OnUpdateChecked?.Invoke(false, CurrentVersion); }
            });
        }

        public void DownloadAndInstall() { NotificationService.Instance.Info("正在下载更新..."); }
    }

    // ════════════════════════════════════════════════════════════════
    //  286. Telemetry Service 遥测服务 — 参考: workbench/contrib/telemetry
    // ════════════════════════════════════════════════════════════════

    public sealed class TelemetryEvent
    {
        public string Name { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public Dictionary<string, object> Properties { get; set; } = new Dictionary<string, object>();
    }

    public sealed class TelemetryService
    {
        private static readonly Lazy<TelemetryService> _instance = new Lazy<TelemetryService>(() => new TelemetryService());
        public static TelemetryService Instance => _instance.Value;
        private readonly List<TelemetryEvent> _events = new List<TelemetryEvent>();
        private readonly int _maxEvents = 5000;
        public bool Enabled { get; set; } = true;
        private TelemetryService() { }

        public void TrackEvent(string name, Dictionary<string, object> properties = null)
        {
            if (!Enabled) return;
            var evt = new TelemetryEvent { Name = name, Properties = properties ?? new Dictionary<string, object>() };
            _events.Add(evt);
            if (_events.Count > _maxEvents) _events.RemoveRange(0, _events.Count - _maxEvents);
        }

        public void TrackException(Exception ex, string context = null) { TrackEvent("exception", new Dictionary<string, object> { { "message", ex.Message }, { "type", ex.GetType().Name }, { "context", context ?? "" } }); }

        public List<TelemetryEvent> GetEvents(int count = 100) => _events.Skip(Math.Max(0, _events.Count - count)).ToList();
        public void Clear() { _events.Clear(); }
        public Dictionary<string, int> GetEventCounts() => _events.GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.Count());
    }

    // ════════════════════════════════════════════════════════════════
    //  287. Notification Service 通知服务 — 参考: VS Code NotificationService
    // ════════════════════════════════════════════════════════════════

    public sealed class NotificationService
    {
        private static readonly Lazy<NotificationService> _instance = new Lazy<NotificationService>(() => new NotificationService());
        public static NotificationService Instance => _instance.Value;
        public Action<string, string> OnNotify { get; set; }
        private NotificationService() { }

        public void Info(string message) { OnNotify?.Invoke("info", message); LogsService.Instance.Info("notification", message); }
        public void Warn(string message) { OnNotify?.Invoke("warning", message); LogsService.Instance.Warn("notification", message); }
        public void Error(string message) { OnNotify?.Invoke("error", message); LogsService.Instance.Error("notification", message); }
    }

    // ════════════════════════════════════════════════════════════════
    //  288. Marker Service 标记管理服务 — 参考: workbench/contrib/markers
    //  VS Code: centralizes diagnostics markers, problems panel data source.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE MarkerService
    public sealed class MarkerService
    {
        private static readonly Lazy<MarkerService> _instance = new Lazy<MarkerService>(() => new MarkerService());
        public static MarkerService Instance => _instance.Value;
        private readonly List<Marker> _markers = new List<Marker>();
        public Action OnMarkersChanged { get; set; }
        private MarkerService() { }

        public void Add(Marker marker) { _markers.Add(marker); OnMarkersChanged?.Invoke(); }
        public void AddRange(List<Marker> markers) { _markers.AddRange(markers); OnMarkersChanged?.Invoke(); }
        public void Remove(string resource, int line) { _markers.RemoveAll(m => m.Resource == resource && m.Line == line); OnMarkersChanged?.Invoke(); }
        public void ClearFile(string resource) { _markers.RemoveAll(m => m.Resource == resource); OnMarkersChanged?.Invoke(); }
        public void Clear() { _markers.Clear(); OnMarkersChanged?.Invoke(); }
        public List<Marker> GetAll() => _markers.ToList();
        public List<Marker> GetByFile(string resource) => _markers.Where(m => m.Resource == resource).ToList();
        public (int errors, int warnings, int infos) GetCounts() { return (_markers.Count(m => m.Severity == "error"), _markers.Count(m => m.Severity == "warning"), _markers.Count(m => m.Severity == "info")); }
    }
#endif // MarkerService

    // ════════════════════════════════════════════════════════════════
    //  289. Symbol Navigator 符号导航器 — 参考: editor/contrib/documentSymbols
    //  VS Code: parse document symbols for outline/navigation.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SymbolInfo
    public sealed class SymbolInfo
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
    }
#endif // SymbolInfo

    public sealed class SymbolNavigator
    {
        private readonly TextEditor _editor;
        private static readonly Regex SymbolRegex = new Regex(@"^\s*(public|private|protected|internal)?\s*(static|sealed|abstract|virtual|override|async)?\s*(class|struct|interface|enum|void|int|string|bool|double|float|decimal|long|object|var)\s+(\w+)|^\s*(public|private|protected|internal)?\s*(\w+)\s+(\w+)\s*\(|^\s*\(\s*defun\s+(\w+)|^\s*\(defun\s+(\w+)|^\s*\(def\s+(\w+)|^\s*\(defmacro\s+(\w+)", RegexOptions.Compiled | RegexOptions.Multiline);

        public SymbolNavigator(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); }

        public List<SymbolInfo> GetSymbols()
        {
            var symbols = new List<SymbolInfo>();
            if (_editor == null) return symbols;
            var doc = _editor.Document;
            for (int i = 1; i <= doc.LineCount; i++)
            {
                var line = doc.GetLineByNumber(i);
                string text = doc.GetText(line);
                if (Regex.IsMatch(text, @"^\s*(public|private|protected|internal)?\s*(static\s+)?(class|struct|interface|enum)\s+(\w+)"))
                { var m = Regex.Match(text, @"(class|struct|interface|enum)\s+(\w+)"); if (m.Success) symbols.Add(new SymbolInfo { Name = m.Groups[2].Value, Kind = SymbolKind.Class, Line = i, Column = m.Groups[2].Index + 1 }); }
                else if (Regex.IsMatch(text, @"^\s*(public|private|protected|internal)?\s*(static\s+)?(async\s+)?(override\s+|virtual\s+)?(\w+)\s+(\w+)\s*\("))
                { var m = Regex.Match(text, @"(\w+)\s+(\w+)\s*\("); if (m.Success) symbols.Add(new SymbolInfo { Name = m.Groups[2].Value, Kind = SymbolKind.Function, Line = i, Column = m.Groups[2].Index + 1 }); }
                else if (Regex.IsMatch(text, @"^\s*\(defun\s+(\w+)"))
                { var m = Regex.Match(text, @"\(defun\s+(\w+)"); if (m.Success) symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Function, Line = i, Column = m.Groups[1].Index + 1 }); }
                else if (Regex.IsMatch(text, @"^\s*\(def\s+(\w+)"))
                { var m = Regex.Match(text, @"\(def\s+(\w+)"); if (m.Success) symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Variable, Line = i, Column = m.Groups[1].Index + 1 }); }
                else if (Regex.IsMatch(text, @"^\s*\(defmacro\s+(\w+)"))
                { var m = Regex.Match(text, @"\(defmacro\s+(\w+)"); if (m.Success) symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Function, Line = i, Column = m.Groups[1].Index + 1 }); }
            }
            return symbols;
        }

        /// <summary>弹出符号选择器（简化版：打印到输出窗口）。</summary>
        public void ShowSymbolPicker()
        {
            var symbols = GetSymbols();
            if (symbols.Count == 0) return;
            // 简化实现：跳转到第一个符号
            var first = symbols[0];
            _editor?.ScrollTo(first.Line, first.Column);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  290. Theme Service 主题服务 — 参考: workbench/contrib/themes
    //  VS Code: color theme management and switching.
    // ════════════════════════════════════════════════════════════════

    public sealed class ColorTheme
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public bool IsDark { get; set; }
        public Dictionary<string, Color> Colors { get; set; } = new Dictionary<string, Color>();
    }

    public sealed class ThemeService
    {
        private static readonly Lazy<ThemeService> _instance = new Lazy<ThemeService>(() => new ThemeService());
        public static ThemeService Instance => _instance.Value;
        private readonly List<ColorTheme> _themes = new List<ColorTheme>();
        public ColorTheme CurrentTheme { get; private set; }
        public Action<ColorTheme> OnThemeChanged { get; set; }
        private ThemeService() { LoadDefaults(); CurrentTheme = _themes.FirstOrDefault(t => t.Id == "dark") ?? _themes[0]; }

        private void LoadDefaults()
        {
            _themes.Add(new ColorTheme { Name = "Dark+", Id = "dark", IsDark = true, Colors = new Dictionary<string, Color> { { "editor.background", Color.FromRgb(30, 30, 30) }, { "editor.foreground", Color.FromRgb(212, 212, 212) }, { "editor.lineHighlightBackground", Color.FromRgb(37, 37, 38) } } });
            _themes.Add(new ColorTheme { Name = "Light+", Id = "light", IsDark = false, Colors = new Dictionary<string, Color> { { "editor.background", Color.FromRgb(255, 255, 255) }, { "editor.foreground", Color.FromRgb(0, 0, 0) }, { "editor.lineHighlightBackground", Color.FromRgb(245, 245, 245) } } });
            _themes.Add(new ColorTheme { Name = "Monokai", Id = "monokai", IsDark = true, Colors = new Dictionary<string, Color> { { "editor.background", Color.FromRgb(39, 40, 34) }, { "editor.foreground", Color.FromRgb(248, 248, 242) } } });
            _themes.Add(new ColorTheme { Name = "Solarized Dark", Id = "solarized-dark", IsDark = true, Colors = new Dictionary<string, Color> { { "editor.background", Color.FromRgb(0, 43, 54) }, { "editor.foreground", Color.FromRgb(131, 148, 150) } } });
        }

        public List<ColorTheme> GetThemes() => _themes.ToList();
        public void SetTheme(string id) { CurrentTheme = _themes.FirstOrDefault(t => t.Id == id) ?? CurrentTheme; OnThemeChanged?.Invoke(CurrentTheme); NotificationService.Instance.Info("主题已切换: " + CurrentTheme.Name); }
        public Color GetColor(string key) => CurrentTheme?.Colors.TryGetValue(key, out var c) == true ? c : Colors.Transparent;
    }
}