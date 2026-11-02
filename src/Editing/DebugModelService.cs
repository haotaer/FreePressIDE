﻿using System;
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
    //  291. Debug Configuration Manager 调试配置管理器
    //     参考: debug/browser/debugConfigurationManager.ts
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE DebugConfiguration
    public sealed class DebugConfiguration
    {
        public string Name { get; set; }
        public string Type { get; set; } = "coreclr";
        public string Request { get; set; } = "launch";
        public string Program { get; set; }
        public string Args { get; set; }
        public string Cwd { get; set; }
        public string Console { get; set; } = "internalConsole";
        public bool JustMyCode { get; set; } = true;
    }
#endif // DebugConfiguration

    public sealed class DebugCompound { public string Name { get; set; } public List<string> Configurations { get; set; } = new List<string>(); }

    public sealed class DebugConfigurationManager
    {
        private static readonly Lazy<DebugConfigurationManager> _instance = new Lazy<DebugConfigurationManager>(() => new DebugConfigurationManager());
        public static DebugConfigurationManager Instance => _instance.Value;
        private readonly List<DebugConfiguration> _configurations = new List<DebugConfiguration>();
        private readonly List<DebugCompound> _compounds = new List<DebugCompound>();
        private DebugConfiguration _selected;
        public Action<DebugConfiguration> OnConfigurationSelected { get; set; }
        private DebugConfigurationManager() { }

        public List<DebugConfiguration> GetConfigurations() => _configurations.ToList();
        public DebugConfiguration GetSelected() => _selected;
        public void AddConfiguration(DebugConfiguration config) { _configurations.Add(config); }
        public void RemoveConfiguration(string name) { _configurations.RemoveAll(c => c.Name == name); }
        public void SelectConfiguration(string name) { _selected = _configurations.FirstOrDefault(c => c.Name == name); OnConfigurationSelected?.Invoke(_selected); }

        public void LoadFromLaunchJson(string launchJsonPath)
        {
            try
            {
                if (!File.Exists(launchJsonPath)) return;
                var json = File.ReadAllText(launchJsonPath);
                _configurations.Clear();
                var configMatches = Regex.Matches(json, @"""name""\s*:\s*""([^""]+)""[^}]*?""type""\s*:\s*""([^""]+)""[^}]*?""request""\s*:\s*""([^""]+)""");
                foreach (Match m in configMatches) _configurations.Add(new DebugConfiguration { Name = m.Groups[1].Value, Type = m.Groups[2].Value, Request = m.Groups[3].Value });
                NotificationService.Instance.Info(string.Format("已加载 {0} 个调试配置", _configurations.Count));
            }
            catch (Exception ex) { NotificationService.Instance.Info("加载 launch.json 失败: " + ex.Message); }
        }

        public void SaveToLaunchJson(string launchJsonPath)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("{"); sb.AppendLine("  \"version\": \"0.2.0\","); sb.AppendLine("  \"configurations\": [");
                for (int i = 0; i < _configurations.Count; i++)
                {
                    var c = _configurations[i];
                    sb.AppendLine("    {");
                    sb.AppendLine("      \"name\": \"" + c.Name + "\",");
                    sb.AppendLine("      \"type\": \"" + c.Type + "\",");
                    sb.AppendLine("      \"request\": \"" + c.Request + "\",");
                    if (!string.IsNullOrEmpty(c.Program)) sb.AppendLine("      \"program\": \"" + c.Program + "\",");
                    sb.AppendLine("      \"console\": \"" + c.Console + "\",");
                    if (!string.IsNullOrEmpty(c.Cwd)) sb.AppendLine("      \"cwd\": \"" + c.Cwd + "\",");
                    sb.AppendLine(i < _configurations.Count - 1 ? "    }," : "    }");
                }
                sb.AppendLine("  ]"); sb.AppendLine("}");
                Directory.CreateDirectory(Path.GetDirectoryName(launchJsonPath) ?? "");
                File.WriteAllText(launchJsonPath, sb.ToString());
                NotificationService.Instance.Info("已保存 launch.json");
            }
            catch (Exception ex) { NotificationService.Instance.Info("保存 launch.json 失败: " + ex.Message); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  292. Debug Adapter Manager 调试适配器管理器
    //     参考: debug/browser/debugAdapterManager.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebuggerDescriptor
    {
        public string Type { get; set; }
        public string Label { get; set; }
        public string ProgramPath { get; set; }
        public string Runtime { get; set; } = "executable";
        public List<string> Languages { get; set; } = new List<string>();
    }

#if false // DUPLICATE DebugAdapterManager
    public sealed class DebugAdapterManager
    {
        private static readonly Lazy<DebugAdapterManager> _instance = new Lazy<DebugAdapterManager>(() => new DebugAdapterManager());
        public static DebugAdapterManager Instance => _instance.Value;
        private readonly List<DebuggerDescriptor> _debuggers = new List<DebuggerDescriptor>();
        public Action<DebuggerDescriptor> OnDebuggerRegistered { get; set; }
        private DebugAdapterManager() { }

        public void RegisterDebugger(DebuggerDescriptor debugger) { _debuggers.Add(debugger); OnDebuggerRegistered?.Invoke(debugger); }
        public List<DebuggerDescriptor> GetDebuggers() => _debuggers.ToList();
        public DebuggerDescriptor GetDebugger(string type) => _debuggers.FirstOrDefault(d => d.Type == type);
        public bool IsDebuggerAvailable(string type) => _debuggers.Any(d => d.Type == type);

        public DAPClient CreateAdapter(DebuggerDescriptor descriptor)
        {
            if (descriptor == null || !File.Exists(descriptor.ProgramPath)) { NotificationService.Instance.Info("调试器不存在: " + descriptor?.Type); return null; }
            return new DAPClient(descriptor.ProgramPath);
        }

        public List<string> GuessDebuggers(string filePath)
        {
            var result = new List<string>();
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            foreach (var dbg in _debuggers) if (dbg.Languages.Any(l => l.Contains(ext))) result.Add(dbg.Type);
            if (result.Count == 0) { if (ext == ".cs" || ext == ".dll" || ext == ".exe") result.Add("coreclr"); else if (ext == ".js" || ext == ".ts") result.Add("node"); else if (ext == ".py") result.Add("python"); }
            return result;
        }
    }
#endif // DebugAdapterManager

    // ════════════════════════════════════════════════════════════════
    //  293. Exception Widget 异常窗口
    //     参考: debug/browser/exceptionWidget.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ExceptionInfo { public string Id { get; set; } public string Description { get; set; } public string StackTrace { get; set; } public bool ShouldPause { get; set; } }

    public sealed class ExceptionWidget : Window
    {
        public ExceptionWidget(ExceptionInfo info)
        {
            Title = "异常"; Width = 600; Height = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnCopy = new Button { Content = "复制", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnClose = new Button { Content = "关闭", Padding = new Thickness(8, 2, 8, 2) };
            btnCopy.Click += (s, e) => { try { Clipboard.SetText((info?.Id ?? "") + "\n" + (info?.Description ?? "") + "\n" + (info?.StackTrace ?? "")); NotificationService.Instance.Info("已复制异常信息"); } catch { } };
            btnClose.Click += (s, e) => Close();
            toolbar.Children.Add(btnCopy); toolbar.Children.Add(btnClose);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            var title = new TextBlock { Text = "⚠ " + (info?.Id ?? "Exception"), FontSize = 16, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(220, 80, 80)), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(title, Dock.Top); panel.Children.Add(title);
            if (info?.Description != null) { var desc = new TextBlock { Text = info.Description, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(desc); DockPanel.SetDock(desc, Dock.Top); panel.Children.Add(desc); }
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var st = new TextBlock { Text = info?.StackTrace ?? "", FontSize = 11, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(st);
            scroll.Content = st; panel.Children.Add(scroll);
            Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  294. Breakpoint Widget 断点条件窗口
    //     参考: debug/browser/breakpointWidget.ts
    // ════════════════════════════════════════════════════════════════

    public enum BreakpointWidgetMode { Expression, LogMessage, HitCount }

    public sealed class BreakpointWidget : Window
    {
        private readonly ComboBox _modeCombo;
        private readonly TextBox _input;
        public Action<BreakpointWidgetMode, string> OnApply { get; set; }

        public BreakpointWidget(string filePath, int line, Breakpoint existing = null)
        {
            Title = "编辑断点 — " + Path.GetFileName(filePath) + ":" + line; Width = 450; Height = 180;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(12) };
            var modePanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var modeLabel = new TextBlock { Text = "模式: ", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }; IdeTheme.Fore(modeLabel); modePanel.Children.Add(modeLabel);
            _modeCombo = new ComboBox { FontSize = 12, Width = 150, Margin = new Thickness(8, 0, 0, 0) };
            _modeCombo.Items.Add("条件表达式"); _modeCombo.Items.Add("日志消息"); _modeCombo.Items.Add("命中次数"); _modeCombo.SelectedIndex = 0;
            modePanel.Children.Add(_modeCombo); panel.Children.Add(modePanel);
            _input = new TextBox { FontSize = 13, Padding = new Thickness(4) }; IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input);
            if (existing != null)
            {
                if (!string.IsNullOrEmpty(existing.LogMessage)) { _modeCombo.SelectedIndex = 1; _input.Text = existing.LogMessage; }
                else if (!string.IsNullOrEmpty(existing.HitCondition)) { _modeCombo.SelectedIndex = 2; _input.Text = existing.HitCondition; }
                else if (!string.IsNullOrEmpty(existing.Condition)) { _modeCombo.SelectedIndex = 0; _input.Text = existing.Condition; }
            }
            panel.Children.Add(_input);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
            var btnOK = new Button { Content = "确定", Padding = new Thickness(12, 2, 12, 2) };
            btnCancel.Click += (s, e) => Close();
            btnOK.Click += (s, e) => { OnApply?.Invoke((BreakpointWidgetMode)_modeCombo.SelectedIndex, _input.Text); Close(); };
            btnPanel.Children.Add(btnCancel); btnPanel.Children.Add(btnOK);
            panel.Children.Add(btnPanel); Content = panel;
            Loaded += (s, e) => _input.Focus();
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { OnApply?.Invoke((BreakpointWidgetMode)_modeCombo.SelectedIndex, _input.Text); Close(); } if (e.Key == Key.Escape) Close(); };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  295. Call Stack View 调用栈视图
    //     参考: debug/browser/callStackView.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class CallStackView : UserControl
    {
        private readonly TreeView _tree;
        public Action<string, int> OnFrameSelected { get; set; }

        public CallStackView()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnExpand = new Button { Content = "展开全部", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnCollapse = new Button { Content = "折叠全部", Padding = new Thickness(4, 1, 4, 1) };
            btnExpand.Click += (s, e) => ExpandAll(_tree.Items);
            btnCollapse.Click += (s, e) => CollapseAll(_tree.Items);
            toolbar.Children.Add(btnExpand); toolbar.Children.Add(btnCollapse);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is TreeViewItem item && item.Tag is StackFrame frame) OnFrameSelected?.Invoke(frame.SourcePath, frame.Line); };
            panel.Children.Add(_tree); Content = panel;
        }

        public void Update(List<DebugSession> sessions)
        {
            _tree.Items.Clear();
            foreach (var session in sessions ?? new List<DebugSession>())
            {
                var sessionItem = new TreeViewItem { Header = "🔌 " + session.Name + (session.State == DebugState.Running ? " (运行中)" : " (已停止)") };
                foreach (var frame in session.CallStack ?? new List<StackFrame>()) sessionItem.Items.Add(new TreeViewItem { Header = frame.Name + "  " + (frame.SourcePath != null ? Path.GetFileName(frame.SourcePath) : "") + ":" + frame.Line, Tag = frame });
                sessionItem.IsExpanded = true; _tree.Items.Add(sessionItem);
            }
        }

        private static void ExpandAll(ItemCollection items) { foreach (var i in items) if (i is TreeViewItem tvi) { tvi.IsExpanded = true; ExpandAll(tvi.Items); } }
        private static void CollapseAll(ItemCollection items) { foreach (var i in items) if (i is TreeViewItem tvi) { tvi.IsExpanded = false; CollapseAll(tvi.Items); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  296. Breakpoints View 断点视图
    //     参考: debug/browser/breakpointsView.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ExceptionBreakpoint { public string Filter { get; set; } public string Label { get; set; } public bool Enabled { get; set; } = true; }

    public sealed class BreakpointsView : UserControl
    {
        private readonly TreeView _tree;
        public Action<string, int> OnNavigate { get; set; }

        public BreakpointsView()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnEnableAll = new Button { Content = "启用全部", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnDisableAll = new Button { Content = "禁用全部", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnRemoveAll = new Button { Content = "移除全部", Padding = new Thickness(4, 1, 4, 1) };
            btnEnableAll.Click += (s, e) => { foreach (var bp in DebugService.Instance.GetBreakpoints()) bp.Enabled = true; Refresh(); };
            btnDisableAll.Click += (s, e) => { foreach (var bp in DebugService.Instance.GetBreakpoints()) bp.Enabled = false; Refresh(); };
            btnRemoveAll.Click += (s, e) => { var bps = DebugService.Instance.GetBreakpoints(); foreach (var bp in bps) DebugService.Instance.RemoveBreakpoint(bp.File, bp.Line); Refresh(); };
            toolbar.Children.Add(btnEnableAll); toolbar.Children.Add(btnDisableAll); toolbar.Children.Add(btnRemoveAll);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is TreeViewItem item && item.Tag is Breakpoint bp) OnNavigate?.Invoke(bp.File, bp.Line); };
            panel.Children.Add(_tree); Content = panel;
            Refresh();
        }

        public void Refresh()
        {
            _tree.Items.Clear();
            var bps = DebugService.Instance.GetBreakpoints();
            foreach (var g in bps.GroupBy(b => b.File))
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(g.Key) + " (" + g.Count() + ")" };
                foreach (var bp in g.OrderBy(b => b.Line))
                {
                    string icon = bp.Enabled ? "🔴" : "⚪";
                    string label = icon + " 行 " + bp.Line;
                    if (!string.IsNullOrEmpty(bp.Condition)) label += "  [条件]";
                    if (!string.IsNullOrEmpty(bp.LogMessage)) label += "  [日志]";
                    var bpItem = new TreeViewItem { Header = label, Tag = bp };
                    var ctxMenu = new ContextMenu();
                    var miToggle = new MenuItem { Header = "启用/禁用" }; miToggle.Click += (s2, e2) => { bp.Enabled = !bp.Enabled; Refresh(); };
                    var miRemove = new MenuItem { Header = "移除" }; miRemove.Click += (s2, e2) => { DebugService.Instance.RemoveBreakpoint(bp.File, bp.Line); Refresh(); };
                    var miEdit = new MenuItem { Header = "编辑..." }; miEdit.Click += (s2, e2) => { var w = new BreakpointWidget(bp.File, bp.Line, bp); w.OnApply = (mode, text) => { if (mode == BreakpointWidgetMode.Expression) bp.Condition = text; else if (mode == BreakpointWidgetMode.LogMessage) bp.LogMessage = text; else if (mode == BreakpointWidgetMode.HitCount) bp.HitCondition = text; }; w.ShowDialog(); };
                    ctxMenu.Items.Add(miToggle); ctxMenu.Items.Add(miRemove); ctxMenu.Items.Add(miEdit);
                    bpItem.ContextMenu = ctxMenu; fileItem.Items.Add(bpItem);
                }
                fileItem.IsExpanded = true; _tree.Items.Add(fileItem);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  297. Debug Hover 调试悬浮
    //     参考: debug/browser/debugHover.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugHoverController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly DispatcherTimer _debounce;
        public Func<string, int, int, string> EvaluateProvider { get; set; }

        public DebugHoverController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Mouse, StaysOpen = false, AllowsTransparency = true };
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); TryShow(); };
            editor.TextArea.TextView.MouseMove += (s, e) => { if (DebugService.Instance.State == DebugState.Paused) { _debounce.Stop(); _debounce.Start(); } };
            editor.TextArea.TextView.MouseLeave += (s, e) => { _popup.IsOpen = false; };
        }

        private void TryShow()
        {
            if (DebugService.Instance.State != DebugState.Paused || EvaluateProvider == null) return;
            var pos = _editor.TextArea.TextView.GetPosition(Mouse.GetPosition(_editor.TextArea.TextView));
            if (pos == null) return;
            int line = pos.Value.Line; int col = pos.Value.Column;
            var doc = _editor.Document;
            if (line < 1 || line > doc.LineCount) return;
            var docLine = doc.GetLineByNumber(line);
            string text = doc.GetText(docLine);
            int start = col - 1, end = col - 1;
            while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
            if (start == end) { _popup.IsOpen = false; return; }
            string word = text.Substring(start, end - start);
            string value = EvaluateProvider(word, line, col);
            if (string.IsNullOrEmpty(value)) { _popup.IsOpen = false; return; }
            var border = new Border { Padding = new Thickness(8), MaxWidth = 400 }; IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            border.BorderBrush = Brushes.Gray; border.BorderThickness = new Thickness(1);
            var sp = new StackPanel();
            var header = new TextBlock { Text = word, FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(header); sp.Children.Add(header);
            var valTb = new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") }; IdeTheme.Fore(valTb); sp.Children.Add(valTb);
            border.Child = sp; _popup.Child = border; _popup.IsOpen = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  298. Debug ANSI Handling ANSI 转义处理
    //     参考: debug/browser/debugANSIHandling.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class AnsiSpan { public string Text { get; set; } public Color? Foreground { get; set; } public Color? Background { get; set; } public bool Bold { get; set; } public bool Italic { get; set; } public bool Underline { get; set; } }

    public sealed class DebugAnsiHandler
    {
        private static readonly Dictionary<int, Color> AnsiColors = new Dictionary<int, Color>
        {
            {0, Color.FromRgb(0,0,0)}, {1, Color.FromRgb(205,0,0)}, {2, Color.FromRgb(0,205,0)}, {3, Color.FromRgb(205,205,0)},
            {4, Color.FromRgb(0,0,238)}, {5, Color.FromRgb(205,0,205)}, {6, Color.FromRgb(0,205,205)}, {7, Color.FromRgb(229,229,229)},
            {8, Color.FromRgb(127,127,127)}, {9, Color.FromRgb(255,0,0)}, {10, Color.FromRgb(0,255,0)}, {11, Color.FromRgb(255,255,0)},
            {12, Color.FromRgb(92,92,255)}, {13, Color.FromRgb(255,0,255)}, {14, Color.FromRgb(0,255,255)}, {15, Color.FromRgb(255,255,255)},
        };
        private static readonly Regex AnsiRegex = new Regex(@"\x1b\[([\d;]*)m", RegexOptions.Compiled);

        public static List<AnsiSpan> Parse(string text)
        {
            var result = new List<AnsiSpan>();
            if (string.IsNullOrEmpty(text)) return result;
            Color? fg = null; Color? bg = null; bool bold = false, italic = false, underline = false;
            var buffer = new StringBuilder(); int pos = 0;
            foreach (Match m in AnsiRegex.Matches(text))
            {
                if (m.Index > pos) buffer.Append(text.Substring(pos, m.Index - pos));
                FlushBuffer();
                var codes = m.Groups[1].Value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (codes.Length == 0) { fg = null; bg = null; bold = false; italic = false; underline = false; }
                else foreach (var codeStr in codes) { if (!int.TryParse(codeStr, out int code)) continue; if (code == 0) { fg = null; bg = null; bold = false; italic = false; underline = false; } else if (code == 1) bold = true; else if (code == 3) italic = true; else if (code == 4) underline = true; else if (code == 22) bold = false; else if (code == 23) italic = false; else if (code == 24) underline = false; else if (code >= 30 && code <= 37) fg = AnsiColors[code - 30]; else if (code == 39) fg = null; else if (code >= 40 && code <= 47) bg = AnsiColors[code - 40]; else if (code == 49) bg = null; else if (code >= 90 && code <= 97) fg = AnsiColors[code - 90 + 8]; }
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) buffer.Append(text.Substring(pos));
            FlushBuffer();
            return result;
            void FlushBuffer() { if (buffer.Length > 0) { result.Add(new AnsiSpan { Text = buffer.ToString(), Foreground = fg, Background = bg, Bold = bold, Italic = italic, Underline = underline }); buffer.Clear(); } }
        }

        public static string StripAnsi(string text) => AnsiRegex.Replace(text ?? "", "");
    }

    // ════════════════════════════════════════════════════════════════
    //  299. Debug Status 调试状态栏
    //     参考: debug/browser/debugStatus.ts
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE DebugStatusBar
    public sealed class DebugStatusBar
    {
        public string Text { get; set; }
        public string Tooltip { get; set; }
        public bool IsVisible { get; set; } = false;
        public Action OnClick { get; set; }
    }
#endif // DebugStatusBar

    public sealed class DebugStatusController
    {
        private static readonly Lazy<DebugStatusController> _instance = new Lazy<DebugStatusController>(() => new DebugStatusController());
        public static DebugStatusController Instance => _instance.Value;
        public DebugStatusBar StatusBar { get; } = DebugStatusBar.Instance;
        public Action<DebugStatusBar> OnStatusChanged { get; set; }
        private DebugStatusController() { DebugService.Instance.OnStateChanged += UpdateStatus; }

        private void UpdateStatus(DebugState state)
        {
            StatusBar.SetState(state);
            switch (state)
            {
                case DebugState.Running: OnStatusChanged?.Invoke(StatusBar); break;
                case DebugState.Paused: OnStatusChanged?.Invoke(StatusBar); break;
                case DebugState.Stopped: OnStatusChanged?.Invoke(StatusBar); break;
                default: OnStatusChanged?.Invoke(StatusBar); break;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  300. Debug Progress 调试进度
    //     参考: debug/browser/debugProgress.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugProgressService
    {
        private static readonly Lazy<DebugProgressService> _instance = new Lazy<DebugProgressService>(() => new DebugProgressService());
        public static DebugProgressService Instance => _instance.Value;
        public Action<string, int, string> OnProgress { get; set; } // (title, percentage, message)
        private DebugProgressService() { }

        public void ShowProgress(string title, string message = "")
        {
            OnProgress?.Invoke(title, -1, message); // -1 = indeterminate
        }

        public void UpdateProgress(string title, int percentage, string message = "")
        {
            OnProgress?.Invoke(title, percentage, message);
        }

        public void HideProgress(string title)
        {
            OnProgress?.Invoke(title, 100, "");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  301. Loaded Scripts View 已加载脚本视图
    //     参考: debug/browser/loadedScriptsView.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class LoadedScript { public string Name { get; set; } public string Path { get; set; } public string Source { get; set; } }

    public sealed class LoadedScriptsView : UserControl
    {
        private readonly TreeView _tree;
        public Action<string> OnScriptSelected { get; set; }

        public LoadedScriptsView()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var searchBox = new TextBox { FontSize = 12, Padding = new Thickness(2) }; IdeTheme.Bind(searchBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(searchBox);
            searchBox.TextChanged += (s, e) => FilterScripts(searchBox.Text);
            DockPanel.SetDock(searchBox, Dock.Top); panel.Children.Add(searchBox);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is TreeViewItem item && item.Tag is LoadedScript script) OnScriptSelected?.Invoke(script.Path); };
            panel.Children.Add(_tree); Content = panel;
        }

        private List<LoadedScript> _allScripts = new List<LoadedScript>();

        public void Update(List<LoadedScript> scripts)
        {
            _allScripts = scripts ?? new List<LoadedScript>();
            FilterScripts("");
        }

        private void FilterScripts(string query)
        {
            _tree.Items.Clear();
            var filtered = string.IsNullOrEmpty(query) ? _allScripts : _allScripts.Where(s => s.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var grouped = filtered.GroupBy(s => s.Source ?? "Unknown").OrderBy(g => g.Key);
            foreach (var g in grouped)
            {
                var groupItem = new TreeViewItem { Header = g.Key + " (" + g.Count() + ")" };
                foreach (var script in g.OrderBy(s => s.Name))
                    groupItem.Items.Add(new TreeViewItem { Header = script.Name, Tag = script });
                groupItem.IsExpanded = true; _tree.Items.Add(groupItem);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  302. Disassembly View 反汇编视图
    //     参考: debug/browser/disassemblyView.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class Instruction { public string Address { get; set; } public string InstructionText { get; set; } public string Symbol { get; set; } public int? Line { get; set; } }

    public sealed class DisassemblyView : UserControl
    {
        private readonly ListView _list;
        public Action<string> OnInstructionSelected { get; set; }

        public DisassemblyView()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var lblAddr = new TextBlock { Text = "地址:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }; IdeTheme.Fore(lblAddr); toolbar.Children.Add(lblAddr);
            var addrInput = new TextBox { FontSize = 12, Width = 120 }; IdeTheme.Bind(addrInput, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(addrInput);
            var btnGo = new Button { Content = "跳转", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(4, 0, 0, 0) };
            btnGo.Click += (s, e) => { if (!string.IsNullOrEmpty(addrInput.Text)) OnInstructionSelected?.Invoke(addrInput.Text); };
            toolbar.Children.Add(addrInput); toolbar.Children.Add(btnGo);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            var gridView = new GridView();
            gridView.Columns.Add(new GridViewColumn { Header = "地址", Width = 120, DisplayMemberBinding = new System.Windows.Data.Binding("Address") });
            gridView.Columns.Add(new GridViewColumn { Header = "符号", Width = 150, DisplayMemberBinding = new System.Windows.Data.Binding("Symbol") });
            gridView.Columns.Add(new GridViewColumn { Header = "指令", Width = 300, DisplayMemberBinding = new System.Windows.Data.Binding("InstructionText") });
            _list = new ListView { FontSize = 11, FontFamily = new FontFamily("Consolas"), View = gridView };
            IdeTheme.Bind(_list, ListView.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_list); Content = panel;
        }

        public void SetInstructions(List<Instruction> instructions) { _list.ItemsSource = instructions; }
    }

    // ════════════════════════════════════════════════════════════════
    //  303. Debug Memory 调试内存
    //     参考: debug/browser/debugMemory.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class MemoryRegion { public long StartAddress { get; set; } public long EndAddress { get; set; } public bool Writable { get; set; } public string Label { get; set; } }

    public sealed class DebugMemoryService
    {
        private static readonly Lazy<DebugMemoryService> _instance = new Lazy<DebugMemoryService>(() => new DebugMemoryService());
        public static DebugMemoryService Instance => _instance.Value;
        private readonly List<MemoryRegion> _regions = new List<MemoryRegion>();
        private DebugMemoryService() { }

        public void AddRegion(MemoryRegion region) { _regions.Add(region); }
        public List<MemoryRegion> GetRegions() => _regions.ToList();
        public string ReadMemory(long address, int length) { var sb = new StringBuilder(); for (int i = 0; i < length; i++) sb.Append(((address + i) % 256).ToString("X2") + " "); return sb.ToString().TrimEnd(); }
        public string FormatHex(byte[] data, int bytesPerLine = 16)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i += bytesPerLine)
            {
                sb.Append((i).ToString("X8") + ": ");
                for (int j = 0; j < bytesPerLine && i + j < data.Length; j++) sb.Append(data[i + j].ToString("X2") + " ");
                sb.Append(" ");
                for (int j = 0; j < bytesPerLine && i + j < data.Length; j++) { char c = (char)data[i + j]; sb.Append(char.IsControl(c) ? '.' : c); }
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  304. Debug Viewlet 调试视图容器
    //     参考: debug/browser/debugViewlet.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugViewlet : UserControl
    {
        private readonly TabControl _tabs;
        public CallStackView CallStack { get; }
        public BreakpointsView Breakpoints { get; }
        public VariableExplorerPanel Variables { get; }
        public WatchExpressionsPanel Watch { get; }

        public DebugViewlet()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnStart = new Button { Content = "▶ 启动", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnStop = new Button { Content = "⏹ 停止", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnConfig = new Button { Content = "⚙ 配置", Padding = new Thickness(6, 1, 6, 1) };
            btnStart.Click += (s, e) => { var config = DebugConfigurationManager.Instance.GetSelected(); if (config != null) DebugService.Instance.Start(config.Program); else NotificationService.Instance.Info("请先选择调试配置"); };
            btnStop.Click += (s, e) => DebugService.Instance.Stop();
            btnConfig.Click += (s, e) => { NotificationService.Instance.Info("打开调试配置"); };
            toolbar.Children.Add(btnStart); toolbar.Children.Add(btnStop); toolbar.Children.Add(btnConfig);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            CallStack = new CallStackView();
            Breakpoints = new BreakpointsView();
            Variables = new VariableExplorerPanel();
            Watch = new WatchExpressionsPanel();
            _tabs = new TabControl();
            _tabs.Items.Add(new TabItem { Header = "调用栈", Content = CallStack });
            _tabs.Items.Add(new TabItem { Header = "断点", Content = Breakpoints });
            _tabs.Items.Add(new TabItem { Header = "变量", Content = Variables });
            _tabs.Items.Add(new TabItem { Header = "监视", Content = Watch });
            panel.Children.Add(_tabs); Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  305. Debug Lifecycle 调试生命周期
    //     参考: debug/common/debugLifecycle.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugLifecycleService
    {
        private static readonly Lazy<DebugLifecycleService> _instance = new Lazy<DebugLifecycleService>(() => new DebugLifecycleService());
        public static DebugLifecycleService Instance => _instance.Value;
        private readonly List<Action> _onWillStart = new List<Action>();
        private readonly List<Action> _onDidStart = new List<Action>();
        private readonly List<Action> _onWillStop = new List<Action>();
        private readonly List<Action> _onDidStop = new List<Action>();
        private DebugLifecycleService() { }

        public void OnWillStart(Action handler) => _onWillStart.Add(handler);
        public void OnDidStart(Action handler) => _onDidStart.Add(handler);
        public void OnWillStop(Action handler) => _onWillStop.Add(handler);
        public void OnDidStop(Action handler) => _onDidStop.Add(handler);

        public void FireWillStart() { foreach (var h in _onWillStart) try { h(); } catch { } }
        public void FireDidStart() { foreach (var h in _onDidStart) try { h(); } catch { } }
        public void FireWillStop() { foreach (var h in _onWillStop) try { h(); } catch { } }
        public void FireDidStop() { foreach (var h in _onDidStop) try { h(); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  306. Debug Source 调试源码
    //     参考: debug/common/debugSource.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugSource
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Reference { get; set; }
        public string Origin { get; set; } // "internal" | "external"
        public bool IsInMemory { get; set; }
        public string PresentationHint { get; set; }

        public DebugSource(string name, string path = null, string reference = null)
        {
            Name = name; Path = path; Reference = reference; Origin = string.IsNullOrEmpty(path) ? "internal" : "external";
        }

        public static string GetUri(DebugSource source) => source?.Path ?? ("debug:///" + (source?.Name ?? "unknown"));
    }

    // ════════════════════════════════════════════════════════════════
    //  307. Debug Storage 调试存储
    //     参考: debug/common/debugStorage.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugStorage
    {
        private static readonly Lazy<DebugStorage> _instance = new Lazy<DebugStorage>(() => new DebugStorage());
        public static DebugStorage Instance => _instance.Value;
        private readonly string _storageDir;
        private DebugStorage() { _storageDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "debug"); try { Directory.CreateDirectory(_storageDir); } catch { } }

        public void SaveBreakpoints(List<Breakpoint> breakpoints)
        {
            try { var sb = new StringBuilder(); foreach (var bp in breakpoints) sb.AppendLine(bp.File + "|" + bp.Line + "|" + bp.Enabled + "|" + (bp.Condition ?? "") + "|" + (bp.LogMessage ?? "")); File.WriteAllText(Path.Combine(_storageDir, "breakpoints.txt"), sb.ToString()); } catch { }
        }

        public List<Breakpoint> LoadBreakpoints()
        {
            var result = new List<Breakpoint>();
            try { var file = Path.Combine(_storageDir, "breakpoints.txt"); if (File.Exists(file)) { foreach (var line in File.ReadAllLines(file)) { var parts = line.Split('|'); if (parts.Length >= 3) result.Add(new Breakpoint { File = parts[0], Line = int.Parse(parts[1]), Enabled = bool.Parse(parts[2]), Condition = parts.Length > 3 ? parts[3] : null, LogMessage = parts.Length > 4 ? parts[4] : null }); } } } catch { }
            return result;
        }

        public void SaveWatchExpressions(List<string> expressions)
        {
            try { File.WriteAllLines(Path.Combine(_storageDir, "watch.txt"), expressions); } catch { }
        }

        public List<string> LoadWatchExpressions()
        {
            try { var file = Path.Combine(_storageDir, "watch.txt"); return File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>(); } catch { return new List<string>(); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  308. Debug Model 调试模型
    //     参考: debug/common/debugModel.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugThread
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public DebugState State { get; set; }
        public List<StackFrame> Frames { get; set; } = new List<StackFrame>();
        public DebugSession Session { get; set; }
    }

    public sealed class DebugModel
    {
        private static readonly Lazy<DebugModel> _instance = new Lazy<DebugModel>(() => new DebugModel());
        public static DebugModel Instance => _instance.Value;
        private readonly List<DebugSession> _sessions = new List<DebugSession>();
        private readonly List<Breakpoint> _breakpoints = new List<Breakpoint>();
        private readonly List<ExceptionBreakpoint> _exceptionBreakpoints = new List<ExceptionBreakpoint>();
        private readonly List<DebugThread> _threads = new List<DebugThread>();
        public Action OnDidChange { get; set; }
        private DebugModel() { }

        public List<DebugSession> GetSessions() => _sessions.ToList();
        public void AddSession(DebugSession session) { _sessions.Add(session); OnDidChange?.Invoke(); }
        public void RemoveSession(string id) { _sessions.RemoveAll(s => s.Id == id); OnDidChange?.Invoke(); }
        public List<Breakpoint> GetBreakpoints() => _breakpoints.ToList();
        public void AddBreakpoint(Breakpoint bp) { _breakpoints.Add(bp); OnDidChange?.Invoke(); }
        public void RemoveBreakpoint(string file, int line) { _breakpoints.RemoveAll(b => b.File == file && b.Line == line); OnDidChange?.Invoke(); }
        public List<DebugThread> GetThreads() => _threads.ToList();
        public void AddThread(DebugThread thread) { _threads.Add(thread); OnDidChange?.Invoke(); }
        public void ClearThreads() { _threads.Clear(); OnDidChange?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  309. Debug ViewModel 调试视图模型
    //     参考: debug/common/debugViewModel.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugViewModel
    {
        private static readonly Lazy<DebugViewModel> _instance = new Lazy<DebugViewModel>(() => new DebugViewModel());
        public static DebugViewModel Instance => _instance.Value;
        public DebugState State { get; private set; } = DebugState.Inactive;
        public DebugSession FocusedSession { get; private set; }
        public DebugThread FocusedThread { get; private set; }
        public StackFrame FocusedFrame { get; private set; }
        public Action OnDidChangeFocus { get; set; }
        public Action<DebugState> OnDidChangeState { get; set; }
        private DebugViewModel() { }

        public void SetState(DebugState state) { State = state; OnDidChangeState?.Invoke(state); }
        public void FocusSession(DebugSession session) { FocusedSession = session; OnDidChangeFocus?.Invoke(); }
        public void FocusThread(DebugThread thread) { FocusedThread = thread; OnDidChangeFocus?.Invoke(); }
        public void FocusFrame(StackFrame frame) { FocusedFrame = frame; OnDidChangeFocus?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  310. Debug Context 调试上下文
    //     参考: debug/common/debugContext.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugContext
    {
        public bool InDebugMode { get; set; }
        public bool IsPaused { get; set; }
        public bool HasSessions { get; set; }
        public bool HasBreakpoints { get; set; }
        public string DebugType { get; set; }
        public string FocusedSessionName { get; set; }

        public static DebugContext Current
        {
            get
            {
                var state = DebugService.Instance.State;
                return new DebugContext
                {
                    InDebugMode = state != DebugState.Inactive,
                    IsPaused = state == DebugState.Paused,
                    HasSessions = DebugModel.Instance.GetSessions().Count > 0,
                    HasBreakpoints = DebugService.Instance.GetBreakpoints().Count > 0,
                    FocusedSessionName = DebugViewModel.Instance.FocusedSession?.Name
                };
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  311. Debug Content Provider 调试内容提供器
    //     参考: debug/common/debugContentProvider.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugContentProvider
    {
        private static readonly Lazy<DebugContentProvider> _instance = new Lazy<DebugContentProvider>(() => new DebugContentProvider());
        public static DebugContentProvider Instance => _instance.Value;
        private DebugContentProvider() { }

        public string ProvideContent(DebugSource source)
        {
            if (source == null) return "";
            if (source.IsInMemory) return "// 内存中的调试源码: " + source.Name;
            if (!string.IsNullOrEmpty(source.Path) && File.Exists(source.Path)) { try { return File.ReadAllText(source.Path); } catch { } }
            return "// 无法加载源码: " + source.Name;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  312. Debug Task Runner 调试任务运行器
    //     参考: debug/browser/debugTaskRunner.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugTaskRunner
    {
        private static readonly Lazy<DebugTaskRunner> _instance = new Lazy<DebugTaskRunner>(() => new DebugTaskRunner());
        public static DebugTaskRunner Instance => _instance.Value;
        public Action<string> OnOutput { get; set; }
        private DebugTaskRunner() { }

        public void RunTaskBeforeDebug(string taskName, string workingDir = null)
        {
            OnOutput?.Invoke("正在运行预调试任务: " + taskName + "\n");
            TaskService.Instance.Run(taskName, workingDir);
        }

        public void RunDebugWithTask(string taskName, string programPath, string workingDir = null)
        {
            RunTaskBeforeDebug(taskName, workingDir);
            DebugService.Instance.Start(programPath);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  313. Debug Session Picker 调试会话选择器
    //     参考: debug/browser/debugSessionPicker.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugSessionPicker : Window
    {
        private readonly ListBox _list;
        public DebugSession Selected { get; private set; }

        public DebugSessionPicker(List<DebugSession> sessions)
        {
            Title = "选择调试会话"; Width = 400; Height = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(8) };
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            foreach (var s in sessions) _list.Items.Add(s.Name + (s.State == DebugState.Running ? " (运行中)" : " (已停止)"));
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedIndex >= 0) { Selected = sessions[_list.SelectedIndex]; Close(); } };
            panel.Children.Add(_list);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
            var btnOK = new Button { Content = "确定", Padding = new Thickness(12, 2, 12, 2) };
            btnCancel.Click += (s, e) => Close();
            btnOK.Click += (s, e) => { if (_list.SelectedIndex >= 0) { Selected = sessions[_list.SelectedIndex]; Close(); } };
            btnPanel.Children.Add(btnCancel); btnPanel.Children.Add(btnOK);
            panel.Children.Add(btnPanel); Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  314. REPL Filter 过滤器
    //     参考: debug/browser/replFilter.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ReplFilter
    {
        public enum ReplFilterType { All, Debug, Error, Expression, Command, Output }
        public ReplFilterType CurrentFilter { get; set; } = ReplFilterType.All;
        public string SearchText { get; set; } = "";

        public bool Matches(string text, string category)
        {
            if (!string.IsNullOrEmpty(SearchText) && !text.Contains(SearchText, StringComparison.OrdinalIgnoreCase)) return false;
            if (CurrentFilter == ReplFilterType.All) return true;
            return category?.Equals(CurrentFilter.ToString(), StringComparison.OrdinalIgnoreCase) == true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  315. Null Debug Service 空调试服务
    //     参考: debug/common/nullDebugService.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class NullDebugService
    {
        public DebugState State => DebugState.Inactive;
        public List<DebugSession> GetSessions() => new List<DebugSession>();
        public List<Breakpoint> GetBreakpoints() => new List<Breakpoint>();
        public void Start(string program) { NotificationService.Instance.Info("调试功能不可用"); }
        public void Stop() { }
        public void Pause() { }
        public void Continue() { }
        public void StepOver() { }
        public void StepInto() { }
        public void StepOut() { }
        public void AddBreakpoint(Breakpoint bp) { }
        public void RemoveBreakpoint(string file, int line) { }
    }
}