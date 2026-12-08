﻿﻿﻿using System;

using System.Collections.Generic;

using System.Collections.ObjectModel;

using System.Diagnostics;

using System.IO;

using System.Linq;

using System.Text;

using System.Text.RegularExpressions;

using System.Threading;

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

    //  59. Debug Adapter Protocol 客户端 — 参考: src/vs/workbench/contrib/debug/

    //  VS Code: DAP 协议客户端，支持 launch/attach、断点、步进、变量查看。

    // ════════════════════════════════════════════════════════════════



    /// <summary>DAP 断点信息。</summary>

    public sealed class DapBreakpoint

    {

        public string FilePath { get; set; }

        public int Line { get; set; }

        public bool Enabled { get; set; } = true;

        public string Condition { get; set; }

        public string LogMessage { get; set; }

        public int HitCount { get; set; }

    }



    /// <summary>DAP 变量信息。</summary>

    public sealed class DapVariable

    {

        public string Name { get; set; }

        public string Value { get; set; }

        public string Type { get; set; }

        public int VariablesReference { get; set; }

    }



    /// <summary>DAP 堆栈帧。</summary>

    public sealed class DapStackFrame

    {

        public int Id { get; set; }

        public string Name { get; set; }

        public string Source { get; set; }

        public int Line { get; set; }

        public int Column { get; set; }

    }



    /// <summary>

    /// Debug Adapter Protocol 客户端。

    /// 对应 VS Code 的 DebugService + DebugSession。

    /// 支持 launch/attach、断点管理、步进、变量查看。

    /// </summary>




    /// <summary>

    /// 断点装饰器。在编辑器 Gutter 上显示断点标记。

    /// 对应 VS Code 的 BreakpointDecorator。

    /// </summary>

    public sealed class BreakpointDecorator

    {

        private readonly TextEditor _editor;

        private readonly DebugSession _session;

        private readonly HashSet<int> _breakpointLines = new HashSet<int>();

        private readonly Image _breakpointIcon;



        public BreakpointDecorator(TextEditor editor, DebugSession session)

        {

            _editor = editor ?? throw new ArgumentNullException(nameof(editor));

            _session = session ?? throw new ArgumentNullException(nameof(session));

        }



        public void ToggleBreakpoint(int line)

        {

            string file = (_editor as CodeEditor)?.FilePath;

            if (string.IsNullOrEmpty(file)) return;



            if (_breakpointLines.Contains(line))

            {

                _breakpointLines.Remove(line);

                _session.RemoveBreakpoint(file, line);

            }

            else

            {

                _breakpointLines.Add(line);

                _session.SetBreakpoint(file, line);

            }



            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);

        }



        public bool HasBreakpoint(int line) => _breakpointLines.Contains(line);



        public HashSet<int> GetBreakpointLines() => new HashSet<int>(_breakpointLines);

    }



    // ════════════════════════════════════════════════════════════════

    //  60. Task 任务运行系统 — 参考: src/vs/workbench/contrib/tasks/

    //  VS Code: tasks.json 定义构建/运行/测试任务，Ctrl+Shift+B 执行。

    // ════════════════════════════════════════════════════════════════



    /// <summary>任务定义。</summary>




    /// <summary>任务执行结果。</summary>

    public sealed class TaskResult

    {

        public bool Success { get; set; }

        public int ExitCode { get; set; }

        public string Output { get; set; }

        public List<(int line, int col, string file, string message, string severity)> Problems { get; } = new List<(int, int, string, string, string)>();

    }



    /// <summary>

    /// 任务运行服务。对应 VS Code 的 TaskService。

    /// 读取 tasks.json，执行任务，解析输出中的问题。

    /// </summary>




    /// <summary>

    /// 任务选择器窗口。对应 VS Code 的 TaskQuickPick。

    /// </summary>

    public sealed class TaskPickerWindow : Window

    {

        private readonly TaskService _service;

        private readonly ListBox _list;



        public TaskPickerWindow(TaskService service)

        {

            _service = service ?? throw new ArgumentNullException(nameof(service));

            Title = "运行任务";

            Width = 400; Height = 400;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            var panel = new DockPanel { Margin = new Thickness(8) };

            var hint = new TextBlock { Text = "选择要运行的任务:", FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };

            IdeTheme.Fore(hint);

            DockPanel.SetDock(hint, Dock.Top);

            panel.Children.Add(hint);



            _list = new ListBox { FontSize = 12 };

            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);

            panel.Children.Add(_list);

            Content = panel;



            var tasks = _service.GetAllTasks();

            foreach (var t in tasks) _list.Items.Add(string.Format("[{0}] {1} — {2} {3}", t.Group, t.Label, t.Command, t.Args));



            if (tasks.Count == 0) _list.Items.Add("（未找到任务，请在 .vscode/tasks.json 中配置）");



            _list.MouseDoubleClick += (s, e) =>

            {

                int idx = _list.SelectedIndex;

                if (idx >= 0 && idx < tasks.Count) { _service.RunTask(tasks[idx]); Close(); }

            };

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  61. Problems 面板增强 — 参考: src/vs/editor/contrib/gotoError/

    //  VS Code: 底部 Problems 面板汇总所有编译/分析错误。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// Problems 面板。对应 VS Code 的 ProblemsView。

    /// 汇总编译错误、分析结果，支持点击跳转。

    /// </summary>

    public sealed class ProblemsPanelEnhanced : UserControl

    {

        private readonly ObservableCollection<ProblemItem> _items = new ObservableCollection<ProblemItem>();

        private readonly DataGrid _grid;



        public Action<string, int, int> OnNavigate { get; set; }



        public ProblemsPanelEnhanced()

        {

            var panel = new DockPanel { Margin = new Thickness(4) };



            // 顶部统计栏

            var statsBar = new Border { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 4) };

            IdeTheme.Bind(statsBar, Border.BackgroundProperty, IdeTheme.PanelKey);

            var statsText = new TextBlock { FontSize = 12 };

            IdeTheme.ForeDim(statsText);

            statsBar.Child = statsText;

            DockPanel.SetDock(statsBar, Dock.Top);

            panel.Children.Add(statsBar);



            // 问题列表

            _grid = new DataGrid

            {

                AutoGenerateColumns = false,

                IsReadOnly = true,

                HeadersVisibility = DataGridHeadersVisibility.None,

                GridLinesVisibility = DataGridGridLinesVisibility.None,

                SelectionMode = DataGridSelectionMode.Single

            };

            IdeTheme.Bind(_grid, DataGrid.BackgroundProperty, IdeTheme.PanelKey);



            var severityCol = new DataGridTextColumn { Binding = new System.Windows.Data.Binding("SeverityIcon"), Width = 30 };

            var fileCol = new DataGridTextColumn { Binding = new System.Windows.Data.Binding("FileDisplay"), Width = 200 };

            var msgCol = new DataGridTextColumn { Binding = new System.Windows.Data.Binding("Message"), Width = 400 };

            _grid.Columns.Add(severityCol);

            _grid.Columns.Add(fileCol);

            _grid.Columns.Add(msgCol);

            _grid.ItemsSource = _items;



            _grid.MouseDoubleClick += (s, e) =>

            {

                var item = _grid.SelectedItem as ProblemItem;

                if (item != null) OnNavigate?.Invoke(item.File, item.Line, item.Column);

            };



            panel.Children.Add(_grid);

            Content = panel;



            _items.CollectionChanged += (s, e) => UpdateStats(statsText);

        }



        private void UpdateStats(TextBlock tb)

        {

            int errors = _items.Count(i => i.Severity == "error");

            int warnings = _items.Count(i => i.Severity == "warning");

            int infos = _items.Count(i => i.Severity == "info");

            tb.Text = string.Format("错误: {0}  警告: {1}  信息: {2}  — 共 {3} 个问题", errors, warnings, infos, _items.Count);

        }



        public void SetProblems(List<ProblemItem> problems)

        {

            _items.Clear();

            foreach (var p in problems) _items.Add(p);

        }



        public void AddProblem(ProblemItem item) => _items.Add(item);

        public void Clear() => _items.Clear();

        public int Count => _items.Count;

    }






    // ════════════════════════════════════════════════════════════════

    //  62. Terminal 终端面板 — 参考: src/vs/workbench/contrib/terminal/

    //  VS Code: 内嵌终端，支持命令交互。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// 内嵌终端面板。对应 VS Code 的 TerminalInstance。

    /// 在 IDE 内部运行 shell 交互。

    /// </summary>

    public sealed class TerminalPanelEnhanced : UserControl

    {

        private readonly TextBox _output;

        private readonly TextBox _input;

        private Process _shellProcess;

        private readonly StringBuilder _buffer = new StringBuilder();

        private string _cwd;



        public string Cwd

        {

            get => _cwd;

            set { _cwd = value; StartShell(); }

        }



        public TerminalPanelEnhanced()

        {

            _output = new TextBox

            {

                IsReadOnly = true,

                FontFamily = new FontFamily("Consolas"),

                FontSize = 12,

                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,

                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,

                TextWrapping = TextWrapping.NoWrap,

                AcceptsReturn = true

            };

            IdeTheme.Bind(_output, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);

            IdeTheme.Fore(_output);



            _input = new TextBox

            {

                FontFamily = new FontFamily("Consolas"),

                FontSize = 12,

                BorderThickness = new Thickness(0, 1, 0, 0)

            };

            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);

            IdeTheme.Fore(_input);



            var panel = new DockPanel { Margin = new Thickness(2) };

            DockPanel.SetDock(_input, Dock.Bottom);

            panel.Children.Add(_input);

            panel.Children.Add(_output);

            Content = panel;



            _input.KeyDown += (s, e) =>

            {

                if (e.Key == Key.Enter)

                {

                    string cmd = _input.Text;

                    _input.Clear();

                    ExecuteCommand(cmd);

                    e.Handled = true;

                }

            };

        }



        private void StartShell()

        {

            if (_shellProcess != null && !_shellProcess.HasExited) return;



            try

            {

                var psi = new ProcessStartInfo

                {

                    FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",

                    UseShellExecute = false,

                    RedirectStandardInput = true,

                    RedirectStandardOutput = true,

                    RedirectStandardError = true,

                    CreateNoWindow = true,

                    WorkingDirectory = _cwd ?? Environment.CurrentDirectory

                };

                _shellProcess = Process.Start(psi);

                _shellProcess.OutputDataReceived += (s, e) => { if (e.Data != null) AppendOutput(e.Data); };

                _shellProcess.ErrorDataReceived += (s, e) => { if (e.Data != null) AppendOutput("[err] " + e.Data); };

                _shellProcess.BeginOutputReadLine();

                _shellProcess.BeginErrorReadLine();

                AppendOutput("终端已启动: " + psi.FileName);

                AppendOutput("工作目录: " + psi.WorkingDirectory);

                AppendOutput("");

            }

            catch (Exception ex)

            {

                AppendOutput("启动终端失败: " + ex.Message);

            }

        }



        private void ExecuteCommand(string cmd)

        {

            AppendOutput("> " + cmd);

            if (_shellProcess != null && !_shellProcess.HasExited)

            {

                _shellProcess.StandardInput.WriteLine(cmd);

                _shellProcess.StandardInput.Flush();

            }

        }



        private void AppendOutput(string text)

        {

            Dispatcher.BeginInvoke(new Action(() =>

            {

                _buffer.AppendLine(text);

                _output.Text = _buffer.ToString();

                _output.ScrollToEnd();

            }));

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  63. Settings 编辑器 — 参考: src/vs/workbench/contrib/preferences/

    //  VS Code: Ctrl+, 打开设置编辑器，分组显示配置项。

    // ════════════════════════════════════════════════════════════════



    /// <summary>设置项定义。</summary>




    /// <summary>

    /// 设置编辑器窗口。对应 VS Code 的 SettingsEditor2。

    /// </summary>

    public sealed class SettingsEditorWindow : Window

    {

        private readonly List<SettingItem> _settings = new List<SettingItem>();

        private readonly ListBox _categoryList;

        private readonly StackPanel _settingsPanel;

        private string _settingsFile;



        public SettingsEditorWindow()

        {

            Title = "设置";

            Width = 900; Height = 600;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            _settingsFile = Path.Combine(

                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),

                "FreePressIDE", "settings.json");

            LoadSettings();



            var grid = new Grid { Margin = new Thickness(8) };

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });



            // 左侧分类

            _categoryList = new ListBox { FontSize = 12 };

            IdeTheme.Bind(_categoryList, ListBox.BackgroundProperty, IdeTheme.PanelKey);

            var categories = _settings.Select(s => s.Category).Distinct().ToList();

            foreach (var c in categories) _categoryList.Items.Add(c);

            _categoryList.SelectedIndex = 0;

            Grid.SetColumn(_categoryList, 0);

            grid.Children.Add(_categoryList);



            // 右侧设置项

            var scrollViewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            _settingsPanel = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };

            scrollViewer.Content = _settingsPanel;

            Grid.SetColumn(scrollViewer, 1);

            grid.Children.Add(scrollViewer);



            Content = grid;



            _categoryList.SelectionChanged += (s, e) => RefreshSettings();

            RefreshSettings();



            Closing += (s, e) => SaveSettings();

        }



        private void LoadSettings()

        {

            // 内置设置项

            _settings.AddRange(new[]

            {

                new SettingItem { Key = "editor.fontSize", Label = "字体大小", Description = "编辑器字体大小", Category = "编辑器", Type = "int", Default = 13, Current = 13 },

                new SettingItem { Key = "editor.fontFamily", Label = "字体族", Description = "编辑器字体", Category = "编辑器", Type = "string", Default = "Consolas", Current = "Consolas" },

                new SettingItem { Key = "editor.wordWrap", Label = "自动换行", Description = "是否启用自动换行", Category = "编辑器", Type = "bool", Default = false, Current = false },

                new SettingItem { Key = "editor.tabSize", Label = "Tab 大小", Description = "缩进空格数", Category = "编辑器", Type = "int", Default = 4, Current = 4 },

                new SettingItem { Key = "editor.minimap.enabled", Label = "缩略图", Description = "显示代码缩略图", Category = "编辑器", Type = "bool", Default = true, Current = true },

                new SettingItem { Key = "editor.renderIndentGuides", Label = "缩进引导线", Description = "显示缩进引导线", Category = "编辑器", Type = "bool", Default = true, Current = true },

                new SettingItem { Key = "editor.formatOnSave", Label = "保存时格式化", Description = "保存文件时自动格式化", Category = "编辑器", Type = "bool", Default = false, Current = false },

                new SettingItem { Key = "editor.bracketPairColorization", Label = "括号着色", Description = "括号对颜色化", Category = "编辑器", Type = "bool", Default = true, Current = true },

                new SettingItem { Key = "files.autoSave", Label = "自动保存", Description = "自动保存文件", Category = "文件", Type = "choice", Default = "off", Current = "off", Choices = new[] { "off", "afterDelay", "onFocusChange" } },

                new SettingItem { Key = "files.encoding", Label = "文件编码", Description = "默认文件编码", Category = "文件", Type = "choice", Default = "utf8", Current = "utf8", Choices = new[] { "utf8", "gbk", "ascii" } },

                new SettingItem { Key = "git.autofetch", Label = "自动拉取", Description = "自动 git fetch", Category = "Git", Type = "bool", Default = false, Current = false },

                new SettingItem { Key = "git.enableSmartCommit", Label = "智能提交", Description = "无暂存时直接提交全部", Category = "Git", Type = "bool", Default = false, Current = false },

                new SettingItem { Key = "terminal.integrated.fontSize", Label = "终端字体大小", Description = "终端字体大小", Category = "终端", Type = "int", Default = 12, Current = 12 },

                new SettingItem { Key = "terminal.integrated.shell", Label = "终端 Shell", Description = "终端使用的 shell", Category = "终端", Type = "choice", Default = "cmd.exe", Current = "cmd.exe", Choices = new[] { "cmd.exe", "powershell.exe", "bash" } },

                new SettingItem { Key = "ai.model", Label = "AI 模型", Description = "AI 助手使用的模型", Category = "AI", Type = "choice", Default = "gpt-4", Current = "gpt-4", Choices = new[] { "gpt-4", "gpt-3.5-turbo", "claude-3" } },

                new SettingItem { Key = "ai.temperature", Label = "AI 温度", Description = "AI 生成温度 (0-1)", Category = "AI", Type = "int", Default = 7, Current = 7 },

            });



            // 从文件加载

            if (File.Exists(_settingsFile))

            {

                try

                {

                    var json = File.ReadAllText(_settingsFile);

                    foreach (var s in _settings)

                    {

                        var m = System.Text.RegularExpressions.Regex.Match(json, "\"" + System.Text.RegularExpressions.Regex.Escape(s.Key) + "\"\\s*:\\s*\"?([^\",}]*)\"?");

                        if (m.Success)

                        {

                            string val = m.Groups[1].Value;

                            if (s.Type == "bool") s.Current = val == "true";

                            else if (s.Type == "int") { if (int.TryParse(val, out int iv)) s.Current = iv; }

                            else s.Current = val;

                        }

                    }

                }

                catch { }

            }

        }



        private void RefreshSettings()

        {

            string category = _categoryList.SelectedItem as string;

            if (category == null) return;



            _settingsPanel.Children.Clear();

            foreach (var s in _settings.Where(x => x.Category == category))

            {

                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };



                var label = new TextBlock { Text = s.Label, FontSize = 13, FontWeight = FontWeights.SemiBold };

                IdeTheme.Fore(label);

                item.Children.Add(label);



                var desc = new TextBlock { Text = s.Description, FontSize = 11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };

                IdeTheme.ForeDim(desc);

                item.Children.Add(desc);



                var key = new TextBlock { Text = s.Key, FontSize = 10, Opacity = 0.5, FontFamily = new FontFamily("Consolas") };

                IdeTheme.ForeDim(key);

                item.Children.Add(key);



                FrameworkElement editor;

                if (s.Type == "bool")

                {

                    var cb = new CheckBox { Content = "启用", IsChecked = (bool)(s.Current ?? s.Default), Margin = new Thickness(0, 4, 0, 0) };

                    IdeTheme.Fore(cb);

                    cb.Checked += (s2, e2) => s.Current = true;

                    cb.Unchecked += (s2, e2) => s.Current = false;

                    editor = cb;

                }

                else if (s.Type == "choice")

                {

                    var combo = new ComboBox { Margin = new Thickness(0, 4, 0, 0) };

                    foreach (var c in s.Choices ?? new[] { "" }) combo.Items.Add(c);

                    combo.SelectedItem = s.Current ?? s.Default;

                    IdeTheme.Bind(combo, ComboBox.BackgroundProperty, IdeTheme.BackgroundKey);

                    combo.SelectionChanged += (s2, e2) => s.Current = combo.SelectedItem?.ToString();

                    editor = combo;

                }

                else

                {

                    var tb = new TextBox { Text = (s.Current ?? s.Default)?.ToString(), Margin = new Thickness(0, 4, 0, 0), FontFamily = new FontFamily("Consolas") };

                    IdeTheme.Bind(tb, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);

                    tb.TextChanged += (s2, e2) =>

                    {

                        if (s.Type == "int") { if (int.TryParse(tb.Text, out int v)) s.Current = v; }

                        else s.Current = tb.Text;

                    };

                    editor = tb;

                }

                item.Children.Add(editor);



                _settingsPanel.Children.Add(item);

            }

        }



        private void SaveSettings()

        {

            try

            {

                Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile));

                var sb = new StringBuilder();

                sb.AppendLine("{");

                bool first = true;

                foreach (var s in _settings)

                {

                    if (!first) sb.AppendLine(",");

                    first = false;

                    sb.Append("  \"").Append(s.Key).Append("\": ");

                    if (s.Type == "bool") sb.Append((bool)(s.Current ?? s.Default) ? "true" : "false");

                    else if (s.Type == "int") sb.Append(s.Current ?? s.Default);

                    else sb.Append("\"").Append(s.Current ?? s.Default).Append("\"");

                }

                sb.AppendLine();

                sb.AppendLine("}");

                File.WriteAllText(_settingsFile, sb.ToString());

            }

            catch { }

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  64. Keybindings 编辑器 — 参考: src/vs/workbench/contrib/preferences/

    //  VS Code: Ctrl+K Ctrl+S 打开快捷键编辑器。

    // ════════════════════════════════════════════════════════════════



    /// <summary>快捷键定义。</summary>




    /// <summary>

    /// 快捷键编辑器窗口。对应 VS Code 的 KeybindingsEditor。

    /// </summary>

    public sealed class KeybindingsEditorWindow : Window

    {

        private readonly List<KeybindingItem> _bindings = new List<KeybindingItem>();

        private readonly DataGrid _grid;

        private readonly TextBox _searchBox;



        public KeybindingsEditorWindow()

        {

            Title = "快捷键";

            Width = 800; Height = 600;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            LoadBindings();



            var panel = new DockPanel { Margin = new Thickness(8) };

            _searchBox = new TextBox { FontSize = 12, Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 8) };

            IdeTheme.Bind(_searchBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);

            DockPanel.SetDock(_searchBox, Dock.Top);

            panel.Children.Add(_searchBox);



            _grid = new DataGrid

            {

                AutoGenerateColumns = false,

                IsReadOnly = true,

                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal

            };

            IdeTheme.Bind(_grid, DataGrid.BackgroundProperty, IdeTheme.PanelKey);



            _grid.Columns.Add(new DataGridTextColumn { Header = "命令", Binding = new System.Windows.Data.Binding("Label"), Width = 250 });

            _grid.Columns.Add(new DataGridTextColumn { Header = "快捷键", Binding = new System.Windows.Data.Binding("Key"), Width = 150 });

            _grid.Columns.Add(new DataGridTextColumn { Header = "来源", Binding = new System.Windows.Data.Binding("Source"), Width = 80 });

            _grid.Columns.Add(new DataGridTextColumn { Header = "命令ID", Binding = new System.Windows.Data.Binding("Command"), Width = 200 });

            _grid.ItemsSource = _bindings;

            panel.Children.Add(_grid);

            Content = panel;



            _searchBox.TextChanged += (s, e) =>

            {

                string q = _searchBox.Text;

                var filtered = string.IsNullOrEmpty(q) ? _bindings

                    : _bindings.Where(b => (b.Label?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)

                        || (b.Command?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)

                        || (b.Key?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

                _grid.ItemsSource = filtered;

            };

        }



        private void LoadBindings()

        {

            _bindings.AddRange(new[]

            {

                new KeybindingItem { Command = "editor.action.formatDocument", Key = "Shift+Alt+F", Label = "格式化文档", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.rename", Key = "F2", Label = "重命名符号", Category = "编辑器" },

                new KeybindingItem { Command = "workbench.action.gotoSymbol", Key = "Ctrl+Shift+O", Label = "跳转到符号", Category = "导航" },

                new KeybindingItem { Command = "editor.action.marker.next", Key = "F8", Label = "下一个错误", Category = "导航" },

                new KeybindingItem { Command = "editor.action.marker.prev", Key = "Shift+F8", Label = "上一个错误", Category = "导航" },

                new KeybindingItem { Command = "editor.action.moveLinesUp", Key = "Alt+Up", Label = "上移行", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.moveLinesDown", Key = "Alt+Down", Label = "下移行", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.copyLinesDown", Key = "Shift+Alt+Down", Label = "复制行到下方", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.deleteLines", Key = "Ctrl+Shift+K", Label = "删除行", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.commentLine", Key = "Ctrl+/", Label = "注释切换", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.blockComment", Key = "Ctrl+Shift+/", Label = "块注释", Category = "编辑器" },

                new KeybindingItem { Command = "editor.action.fontZoomIn", Key = "Ctrl+=", Label = "放大字体", Category = "视图" },

                new KeybindingItem { Command = "editor.action.fontZoomOut", Key = "Ctrl+-", Label = "缩小字体", Category = "视图" },

                new KeybindingItem { Command = "editor.action.fontZoomReset", Key = "Ctrl+0", Label = "重置字体", Category = "视图" },

                new KeybindingItem { Command = "workbench.action.tasks.build", Key = "Ctrl+Shift+B", Label = "运行构建任务", Category = "任务" },

                new KeybindingItem { Command = "workbench.action.terminal.toggle", Key = "Ctrl+`", Label = "切换终端", Category = "终端" },

                new KeybindingItem { Command = "workbench.action.openSettings", Key = "Ctrl+,", Label = "打开设置", Category = "全局" },

                new KeybindingItem { Command = "workbench.action.openKeybindings", Key = "Ctrl+K Ctrl+S", Label = "打开快捷键设置", Category = "全局" },

                new KeybindingItem { Command = "workbench.action.quickOpen", Key = "Ctrl+P", Label = "快速打开文件", Category = "导航" },

                new KeybindingItem { Command = "workbench.action.showCommands", Key = "Ctrl+Shift+P", Label = "命令面板", Category = "全局" },

                new KeybindingItem { Command = "git.commit", Key = "Ctrl+Alt+G", Label = "打开 Git 管理", Category = "Git" },

                new KeybindingItem { Command = "git.advanced", Key = "Ctrl+Alt+Y", Label = "Git 高级操作", Category = "Git" },

                new KeybindingItem { Command = "git.history", Key = "Ctrl+Alt+R", Label = "Git 历史", Category = "Git" },

                new KeybindingItem { Command = "timeline.open", Key = "Ctrl+Alt+T", Label = "时间线", Category = "导航" },

                new KeybindingItem { Command = "testing.open", Key = "Ctrl+Alt+Q", Label = "测试面板", Category = "测试" },

                new KeybindingItem { Command = "extensions.open", Key = "Ctrl+Alt+M", Label = "扩展市场", Category = "扩展" },

                new KeybindingItem { Command = "snippet.manage", Key = "Ctrl+Alt+S", Label = "代码片段管理", Category = "编辑器" },

            });

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  65. Diff 编辑器 — 参考: src/vs/editor/browser/widget/diffEditor/

    //  VS Code: 并排差异视图，左侧/右侧对比。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// Diff 编辑器窗口。对应 VS Code 的 DiffEditor。

    /// 并排显示两个文件的差异。

    /// </summary>

    public sealed class DiffEditorWindow : Window

    {

        private readonly TextEditor _leftEditor;

        private readonly TextEditor _rightEditor;



        public DiffEditorWindow(string leftFile, string rightFile, string leftLabel = null, string rightLabel = null)

        {

            Title = "差异对比" + (leftFile != null ? " — " + Path.GetFileName(leftFile) : "");

            Width = 1200; Height = 800;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            var grid = new Grid { Margin = new Thickness(4) };

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });



            // 左侧

            var leftPanel = new DockPanel();

            var leftHeader = new Border { Padding = new Thickness(8, 4, 8, 4) };

            IdeTheme.Bind(leftHeader, Border.BackgroundProperty, IdeTheme.PanelKey);

            var leftTitle = new TextBlock { Text = leftLabel ?? Path.GetFileName(leftFile) ?? "左侧", FontSize = 12 };

            IdeTheme.Fore(leftTitle);

            leftHeader.Child = leftTitle;

            DockPanel.SetDock(leftHeader, Dock.Top);

            leftPanel.Children.Add(leftHeader);



            _leftEditor = new TextEditor

            {

                FontFamily = new FontFamily("Consolas"),

                FontSize = 12,

                IsReadOnly = true,

                ShowLineNumbers = true

            };

            IdeTheme.Bind(_leftEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);

            if (leftFile != null && File.Exists(leftFile)) _leftEditor.Text = File.ReadAllText(leftFile);

            leftPanel.Children.Add(_leftEditor);

            Grid.SetColumn(leftPanel, 0);

            grid.Children.Add(leftPanel);



            // 中间分隔

            var divider = new Border { Width = 4 };

            IdeTheme.Bind(divider, Border.BackgroundProperty, IdeTheme.BorderKey);

            Grid.SetColumn(divider, 1);

            grid.Children.Add(divider);



            // 右侧

            var rightPanel = new DockPanel();

            var rightHeader = new Border { Padding = new Thickness(8, 4, 8, 4) };

            IdeTheme.Bind(rightHeader, Border.BackgroundProperty, IdeTheme.PanelKey);

            var rightTitle = new TextBlock { Text = rightLabel ?? Path.GetFileName(rightFile) ?? "右侧", FontSize = 12 };

            IdeTheme.Fore(rightTitle);

            rightHeader.Child = rightTitle;

            DockPanel.SetDock(rightHeader, Dock.Top);

            rightPanel.Children.Add(rightHeader);



            _rightEditor = new TextEditor

            {

                FontFamily = new FontFamily("Consolas"),

                FontSize = 12,

                IsReadOnly = true,

                ShowLineNumbers = true

            };

            IdeTheme.Bind(_rightEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);

            if (rightFile != null && File.Exists(rightFile)) _rightEditor.Text = File.ReadAllText(rightFile);

            rightPanel.Children.Add(_rightEditor);

            Grid.SetColumn(rightPanel, 2);

            grid.Children.Add(rightPanel);



            Content = grid;

        }



        /// <summary>从文本内容创建 Diff。</summary>

        public DiffEditorWindow(string leftText, string rightText)

        {

            Title = "差异对比";

            Width = 1200; Height = 800;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            var grid = new Grid { Margin = new Thickness(4) };

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });



            _leftEditor = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, IsReadOnly = true, ShowLineNumbers = true };

            _leftEditor.Text = leftText ?? "";

            IdeTheme.Bind(_leftEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);

            Grid.SetColumn(_leftEditor, 0);

            grid.Children.Add(_leftEditor);



            var divider = new Border { Width = 4 };

            IdeTheme.Bind(divider, Border.BackgroundProperty, IdeTheme.BorderKey);

            Grid.SetColumn(divider, 1);

            grid.Children.Add(divider);



            _rightEditor = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, IsReadOnly = true, ShowLineNumbers = true };

            _rightEditor.Text = rightText ?? "";

            IdeTheme.Bind(_rightEditor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);

            Grid.SetColumn(_rightEditor, 2);

            grid.Children.Add(_rightEditor);



            Content = grid;

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  66. Webview 容器 — 参考: src/vs/workbench/contrib/webview/

    //  VS Code: Webview 用于扩展渲染自定义 HTML 内容。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// Webview 容器。对应 VS Code 的 WebviewEditor。

    /// 简化版：使用 WPF WebBrowser 控件渲染 HTML。

    /// </summary>

    public sealed class WebviewWindow : Window

    {

        private readonly System.Windows.Controls.WebBrowser _browser;



        public WebviewWindow(string title, string htmlContent = null, string url = null)

        {

            Title = title ?? "Webview";

            Width = 900; Height = 700;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            _browser = new System.Windows.Controls.WebBrowser();

            if (!string.IsNullOrEmpty(url))

                _browser.Navigate(url);

            else if (!string.IsNullOrEmpty(htmlContent))

                _browser.NavigateToString(htmlContent);

            else

                _browser.NavigateToString("<html><body style='font-family:sans-serif;padding:20px'><h2>Webview</h2><p>这是一个 Webview 容器，扩展可以在这里渲染 HTML 内容。</p></body></html>");



            Content = _browser;

        }



        public void SetHtml(string html)

        {

            _browser.NavigateToString(html);

        }



        public void NavigateTo(string url)

        {

            _browser.Navigate(url);

        }

    }



    // ════════════════════════════════════════════════════════════════

    //  67. Walkthrough 欢迎引导 — 参考: src/vs/workbench/contrib/welcome/

    //  VS Code: 首次打开显示欢迎页面和新手指引。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// Walkthrough 引导窗口。对应 VS Code 的 WalkthroughPage。

    /// </summary>




    // ════════════════════════════════════════════════════════════════

    //  68. Notification Center 通知中心 — 参考: src/vs/workbench/api/common/

    //  VS Code: 右下角通知中心，支持多种通知级别。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// 通知中心窗口。对应 VS Code 的 NotificationsCenter。

    /// 汇总所有通知历史。

    /// </summary>

    public sealed class NotificationCenterWindow : Window

    {

        private readonly ObservableCollection<NotificationEntry> _notifications = new ObservableCollection<NotificationEntry>();

        private readonly ListBox _list;



        public NotificationCenterWindow()

        {

            Title = "通知中心";

            Width = 500; Height = 400;

            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            IdeTheme.Apply(this);



            var panel = new DockPanel { Margin = new Thickness(8) };



            // 工具栏

            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };

            var clearBtn = new Button { Content = "清除全部", Padding = new Thickness(8, 2, 8, 2) };

            clearBtn.Click += (s, e) => _notifications.Clear();

            toolbar.Children.Add(clearBtn);

            DockPanel.SetDock(toolbar, Dock.Top);

            panel.Children.Add(toolbar);



            _list = new ListBox { FontSize = 12 };

            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);

            _list.ItemsSource = _notifications;

            panel.Children.Add(_list);



            Content = panel;

        }



        public void AddNotification(string message, string severity = "info")

        {

            Dispatcher.BeginInvoke(new Action(() =>

            {

                _notifications.Insert(0, new NotificationEntry

                {

                    Message = message,

                    Severity = severity,

                    Timestamp = DateTime.Now.ToString("HH:mm:ss")

                });

            }));

        }

    }



    public sealed class NotificationEntry

    {

        public string Message { get; set; }

        public string Severity { get; set; } = "info";

        public string Timestamp { get; set; }

        public string SeverityIcon => Severity == "error" ? "✗" : Severity == "warning" ? "⚠" : Severity == "success" ? "✓" : "ℹ";

        public override string ToString() => string.Format("[{0}] {1} {2}", Timestamp, SeverityIcon, Message);

    }



    // ════════════════════════════════════════════════════════════════

    //  69. Command Registry 命令注册表 — 参考: src/vs/platform/commands/

    //  VS Code: 全局命令注册系统，扩展可以注册命令。

    // ════════════════════════════════════════════════════════════════



    /// <summary>命令信息。</summary>

    public sealed class CommandInfo

    {

        public string Id { get; set; }

        public string Title { get; set; }

        public string Category { get; set; }

        public Action<object[]> Handler { get; set; }

    }



    /// <summary>

    /// 命令注册表。对应 VS Code 的 CommandRegistry。

    /// 全局命令注册与执行。

    /// </summary>




    // ════════════════════════════════════════════════════════════════

    //  70. Configuration 配置服务 — 参考: src/vs/platform/configuration/

    //  VS Code: 配置管理服务，支持 workspace/user 级别配置。

    // ════════════════════════════════════════════════════════════════



    /// <summary>

    /// 配置服务。对应 VS Code 的 ConfigurationService。

    /// 管理 user/workspace 级别配置。

    /// </summary>

    public sealed class ConfigurationService

    {

        private static readonly Lazy<ConfigurationService> _instance = new Lazy<ConfigurationService>(() => new ConfigurationService());

        public static ConfigurationService Instance => _instance.Value;



        private readonly Dictionary<string, object> _userConfig = new Dictionary<string, object>();

        private readonly Dictionary<string, object> _workspaceConfig = new Dictionary<string, object>();

        private string _userConfigPath;

        private string _workspaceConfigPath;



        public Action OnDidChange { get; set; }



        private ConfigurationService()

        {

            _userConfigPath = Path.Combine(

                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),

                "FreePressIDE", "settings.json");

            LoadConfig(_userConfigPath, _userConfig);

        }



        public void SetWorkspacePath(string workspaceRoot)

        {

            _workspaceConfigPath = Path.Combine(workspaceRoot, ".vscode", "settings.json");

            _workspaceConfig.Clear();

            LoadConfig(_workspaceConfigPath, _workspaceConfig);

            OnDidChange?.Invoke();

        }



        public T GetValue<T>(string key, T defaultValue = default)

        {

            // workspace 优先于 user

            if (_workspaceConfig.TryGetValue(key, out var v)) return ConvertValue<T>(v);

            if (_userConfig.TryGetValue(key, out var v2)) return ConvertValue<T>(v2);

            return defaultValue;

        }



        public void SetValue(string key, object value, bool workspace = false)

        {

            var dict = workspace ? _workspaceConfig : _userConfig;

            dict[key] = value;

            SaveConfig(workspace ? _workspaceConfigPath : _userConfigPath, workspace ? _workspaceConfig : _userConfig);

            OnDidChange?.Invoke();

        }



        private static T ConvertValue<T>(object v)

        {

            if (v is T t) return t;

            try { return (T)Convert.ChangeType(v, typeof(T)); }

            catch { return default; }

        }



        private static void LoadConfig(string path, Dictionary<string, object> dict)

        {

            if (!File.Exists(path)) return;

            try

            {

                var json = File.ReadAllText(path);

                var matches = System.Text.RegularExpressions.Regex.Matches(json, @"""([^""]+)""\s*:\s*(""?[^"",}]*""?)");

                foreach (System.Text.RegularExpressions.Match m in matches)

                {

                    string key = m.Groups[1].Value;

                    string val = m.Groups[2].Value.Trim('"');

                    if (bool.TryParse(val, out bool b)) dict[key] = b;

                    else if (int.TryParse(val, out int i)) dict[key] = i;

                    else if (double.TryParse(val, out double d)) dict[key] = d;

                    else dict[key] = val;

                }

            }

            catch { }

        }



        private static void SaveConfig(string path, Dictionary<string, object> dict)

        {

            try

            {

                Directory.CreateDirectory(Path.GetDirectoryName(path));

                var sb = new StringBuilder();

                sb.AppendLine("{");

                bool first = true;

                foreach (var kv in dict)

                {

                    if (!first) sb.AppendLine(",");

                    first = false;

                    sb.Append("  \"").Append(kv.Key).Append("\": ");

                    if (kv.Value is bool b) sb.Append(b ? "true" : "false");

                    else if (kv.Value is int || kv.Value is double) sb.Append(kv.Value);

                    else sb.Append("\"").Append(kv.Value).Append("\"");

                }

                sb.AppendLine();

                sb.AppendLine("}");

                File.WriteAllText(path, sb.ToString());

            }

            catch { }

        }

    }

}
