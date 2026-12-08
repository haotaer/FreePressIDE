using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/markers/browser/markersView.ts
    //  VS Code 的 Problems 面板是一个树/表视图，汇总所有诊断（错误/警告/信息），
    //  支持按文件分组、过滤、点击跳转到对应行。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 问题面板。对应 VS Code 的 MarkersView (Problems)。
    /// 汇总 DiagnosticCollection 中的诊断，按文件分组展示，点击跳转。
    /// </summary>
    public sealed class ProblemsViewPanel : UserControl
    {
        private readonly TreeView _tree;
        private readonly TextBox _filter;
        private readonly TextBlock _summary;
        private int _errorCount;
        private int _warningCount;
        private int _infoCount;

        /// <summary>创建问题面板。</summary>
        public ProblemsViewPanel()
        {
            var root = new DockPanel();

            // 顶部工具栏
            var toolbar = new Border { Padding = new Thickness(4, 2, 4, 2) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var filterPanel = new DockPanel();

            _summary = new TextBlock
            {
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 8, 0)
            };
            IdeTheme.ForeDim(_summary);
            DockPanel.SetDock(_summary, Dock.Right);
            filterPanel.Children.Add(_summary);

            _filter = new TextBox
            {
                FontSize = 12,
                Padding = new Thickness(4, 2, 4, 2)
            };
            IdeTheme.Bind(_filter, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_filter, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _filter.TextChanged += (s, e) => Refresh();
            filterPanel.Children.Add(_filter);
            toolbar.Child = filterPanel;
            root.Children.Add(toolbar);

            // 树视图
            _tree = new TreeView
            {
                FontSize = 12,
                BorderThickness = new Thickness(0)
            };
            IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_tree, TreeView.ForegroundProperty, IdeTheme.ForegroundKey);
            _tree.MouseDoubleClick += OnItemDoubleClick;
            root.Children.Add(_tree);

            Content = root;

            // 订阅诊断变化
            Editing.DiagnosticCollection.Instance.OnDidChange += file => Dispatcher.BeginInvoke(new Action(Refresh));
        }

        /// <summary>刷新问题列表。</summary>
        public void Refresh()
        {
            _tree.Items.Clear();
            _errorCount = 0;
            _warningCount = 0;
            _infoCount = 0;

            string filter = _filter?.Text?.Trim() ?? "";

            // 按文件分组
            var allDiags = Editing.DiagnosticCollection.Instance.GetAll();
            var byFile = allDiags
                .GroupBy(d => d.Source ?? "未知来源")
                .OrderBy(g => g.Key);

            foreach (var fileGroup in byFile)
            {
                var diags = fileGroup.ToList();
                if (!string.IsNullOrEmpty(filter))
                {
                    diags = diags.Where(d =>
                        d.Message.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        || fileGroup.Key.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    ).ToList();
                }
                if (diags.Count == 0) continue;

                // 统计
                _errorCount += diags.Count(d => d.Severity == Editing.MarkerSeverity.Error);
                _warningCount += diags.Count(d => d.Severity == Editing.MarkerSeverity.Warning);
                _infoCount += diags.Count(d => d.Severity == Editing.MarkerSeverity.Info);

                // 文件节点
                var fileNode = new TreeViewItem
                {
                    Header = string.Format("{0}  ({1})", Path.GetFileName(fileGroup.Key), diags.Count),
                    Tag = fileGroup.Key,
                    FontWeight = FontWeights.SemiBold
                };
                IdeTheme.ForeDim(fileNode);

                foreach (var diag in diags.OrderBy(d => d.StartLine))
                {
                    string icon = diag.Severity == Editing.MarkerSeverity.Error ? "✗"
                        : diag.Severity == Editing.MarkerSeverity.Warning ? "⚠"
                        : "ℹ";

                    Color color = diag.Severity == Editing.MarkerSeverity.Error
                        ? Color.FromRgb(0xF4, 0x8B, 0x71)
                        : diag.Severity == Editing.MarkerSeverity.Warning
                            ? Color.FromRgb(0xCC, 0xA7, 0x70)
                            : Color.FromRgb(0x75, 0xBE, 0xFF);

                    var item = new TreeViewItem
                    {
                        Header = string.Format("{0}  [{1}:{2}]  {3}", icon, diag.StartLine, diag.StartColumn, diag.Message),
                        Tag = diag,
                        FontWeight = FontWeights.Normal
                    };
                    fileNode.Items.Add(item);
                }

                fileNode.IsExpanded = true;
                _tree.Items.Add(fileNode);
            }

            // 更新摘要
            _summary.Text = string.Format("✗ {0}  ⚠ {1}  ℹ {2}",
                _errorCount, _warningCount, _infoCount);
        }

        /// <summary>双击跳转到错误位置。</summary>
        public event Action<string, int, int> OnNavigateToDiagnostic;

        private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_tree.SelectedItem is TreeViewItem item && item.Tag is Editing.Diagnostic diag)
            {
                OnNavigateToDiagnostic?.Invoke(diag.Source, diag.StartLine, diag.StartColumn);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/terminal/browser/terminalService.ts
    //  VS Code 的 Terminal 是内嵌的伪终端（xterm.js），支持：
    //    - 多终端实例（可创建/切换/关闭）
    //    - 命令交互（stdin/stdout）
    //    - 当前工作目录
    //    - 终端面板的 Tab 切换
    //
    //  本实现用 WPF + Process 做轻量终端：
    //    - 可输入命令并执行
    //    - 显示输出
    //    - 支持多实例（Tab 切换）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 终端面板。对应 VS Code 的 Terminal。
    /// 用 Process + TextBox 实现轻量命令行。
    /// </summary>
    public sealed class TerminalPanel : UserControl
    {
        private readonly TabControl _terminalTabs;
        private readonly List<TerminalInstance> _terminals = new List<TerminalInstance>();

        /// <summary>创建终端面板。</summary>
        public TerminalPanel()
        {
            var root = new DockPanel();

            // 顶部工具栏
            var toolbar = new Border { Padding = new Thickness(4, 2, 4, 2) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };

            var newBtn = new Button
            {
                Content = "+ 新终端",
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11
            };
            newBtn.Click += (s, e) => CreateTerminal();
            bar.Children.Add(newBtn);

            var killBtn = new Button
            {
                Content = "✕ 关闭当前",
                Padding = new Thickness(8, 2, 8, 2),
                FontSize = 11,
                Margin = new Thickness(4, 0, 0, 0)
            };
            killBtn.Click += (s, e) => CloseCurrentTerminal();
            bar.Children.Add(killBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            // 终端 Tab
            _terminalTabs = new TabControl
            {
                BorderThickness = new Thickness(0)
            };
            IdeTheme.Bind(_terminalTabs, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_terminalTabs, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            root.Children.Add(_terminalTabs);

            Content = root;

            // 默认创建一个终端
            CreateTerminal();
        }

        /// <summary>创建新终端。</summary>
        public void CreateTerminal(string workingDir = null)
        {
            var terminal = new TerminalInstance(workingDir ?? Environment.CurrentDirectory);
            _terminals.Add(terminal);

            var tab = new TabItem
            {
                Header = "终端 " + _terminals.Count,
                Content = terminal.Control
            };
            _terminalTabs.Items.Add(tab);
            _terminalTabs.SelectedItem = tab;
        }

        /// <summary>关闭当前终端。</summary>
        public void CloseCurrentTerminal()
        {
            if (_terminalTabs.SelectedItem is TabItem tab)
            {
                var terminal = _terminals.FirstOrDefault(t => ReferenceEquals(t.Control, tab.Content));
                if (terminal != null)
                {
                    terminal.Dispose();
                    _terminals.Remove(terminal);
                }
                _terminalTabs.Items.Remove(tab);
            }
        }
    }

    /// <summary>
    /// 单个终端实例。对应 VS Code 的 TerminalInstance。
    /// </summary>
    public sealed class TerminalInstance : IDisposable
    {
        private readonly TextBox _output;
        private readonly TextBox _input;
        private string _workingDir;

        public FrameworkElement Control { get; }

        /// <summary>创建终端实例。</summary>
        public TerminalInstance(string workingDir)
        {
            _workingDir = workingDir;

            var panel = new DockPanel();

            // 输出区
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
            IdeTheme.Bind(_output, System.Windows.Controls.Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_output, System.Windows.Controls.Control.ForegroundProperty, IdeTheme.ForegroundKey);
            panel.Children.Add(_output);

            // 输入区
            _input = new TextBox
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Padding = new Thickness(4, 2, 4, 2)
            };
            IdeTheme.Bind(_input, System.Windows.Controls.Control.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(_input, System.Windows.Controls.Control.ForegroundProperty, IdeTheme.ForegroundKey);
            DockPanel.SetDock(_input, Dock.Bottom);
            panel.Children.Add(_input);

            _input.KeyDown += OnInputKeyDown;

            Control = panel;

            WriteOutput("FreePress IDE 终端 (cwd: " + _workingDir + ")");
            WriteOutput("输入命令并按 Enter 执行。输入 'cd <path>' 切换目录。");
        }

        /// <summary>写入输出文本。</summary>
        public void WriteOutput(string text)
        {
            _output.AppendText(text + Environment.NewLine);
            _output.ScrollToEnd();
        }

        /// <summary>写入输出（带颜色）。</summary>
        public void WriteError(string text)
        {
            // 简单方案：错误前加一个标记
            _output.AppendText("[ERROR] " + text + Environment.NewLine);
            _output.ScrollToEnd();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                string command = _input.Text.Trim();
                _input.Clear();

                if (string.IsNullOrEmpty(command)) return;

                WriteOutput("> " + command);

                // 处理 cd
                if (command.StartsWith("cd ", StringComparison.OrdinalIgnoreCase))
                {
                    string path = command.Substring(3).Trim().Trim('"');
                    if (Directory.Exists(path))
                    {
                        _workingDir = Path.GetFullPath(path);
                        WriteOutput("目录切换到: " + _workingDir);
                    }
                    else
                    {
                        WriteError("目录不存在: " + path);
                    }
                    return;
                }

                // 处理 cls / clear
                if (command == "cls" || command == "clear")
                {
                    _output.Clear();
                    return;
                }

                // 执行命令
                ExecuteCommand(command);
            }
        }

        private void ExecuteCommand(string command)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c " + command,
                    WorkingDirectory = _workingDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8
                };

                using (var proc = Process.Start(psi))
                {
                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(30000);

                    if (!string.IsNullOrEmpty(stdout))
                        WriteOutput(stdout.TrimEnd());
                    if (!string.IsNullOrEmpty(stderr))
                        WriteError(stderr.TrimEnd());
                    WriteOutput("(exit code: " + proc.ExitCode + ")");
                }
            }
            catch (Exception ex)
            {
                WriteError(ex.Message);
            }
        }

        public void Dispose()
        {
            // 清理
        }
    }
}
