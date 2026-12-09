using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Project;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// 工程调试方案窗口：把“这个工程该怎么调”写清楚——宿主、构建、NETLOAD/加载命令、FDCL 联动。
    /// 可一键构建、启动宿主、复制命令；断点仍回到 IDE/VS，不在本窗口里假装能断。
    /// </summary>
    public sealed class ProjectDebugWindow : Window
    {
        private readonly DebugProjectPlan _plan;
        private readonly Action _build;
        private readonly Action<string> _log;
        private readonly TextBox _text = new TextBox();
        private readonly TextBox _output = new TextBox();

        public ProjectDebugWindow(DebugProjectPlan plan, Action build, Action<string> log)
        {
            _plan = plan ?? new DebugProjectPlan();
            _build = build;
            _log = log;
            Title = "工程调试方案 — " + System.IO.Path.GetFileName(_plan.ProjectPath);
            Width = 780;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _text.IsReadOnly = true;
            _text.AcceptsReturn = true;
            _text.TextWrapping = TextWrapping.Wrap;
            _text.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _text.FontFamily = new FontFamily("Consolas");
            _text.FontSize = 12.5;
            _text.Text = _plan.Summary();
            root.Children.Add(_text);

            _output.IsReadOnly = true;
            _output.AcceptsReturn = true;
            _output.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _output.FontFamily = new FontFamily("Consolas");
            _output.FontSize = 12;
            _output.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));
            _output.Margin = new Thickness(0, 8, 0, 8);
            Grid.SetRow(_output, 1);
            root.Children.Add(_output);

            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(Button("构建", DoBuild));
            buttons.Children.Add(Button("启动宿主", DoLaunch));
            buttons.Children.Add(Button("复制加载命令", CopyCommands));
            buttons.Children.Add(Button("生成 .scr", DoScript));
            buttons.Children.Add(Button("关闭", Close));
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            Content = root;
        }

        private static Button Button(string text, Action click)
        {
            var button = new Button { Content = text, Width = 108, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (s, e) => click();
            return button;
        }

        private void DoBuild()
        {
            if (_build == null)
            {
                _output.AppendText("没有可用的构建入口。" + Environment.NewLine);
                return;
            }
            _output.AppendText("开始构建…" + Environment.NewLine);
            try
            {
                _build();
                _output.AppendText("构建已发起，结果看 IDE 的构建输出。" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _output.AppendText("构建失败：" + ex.Message + Environment.NewLine);
            }
        }

        private void DoLaunch()
        {
            string message;
            int pid = ProjectDebugPlanner.Launch(_plan, _log, out message);
            _output.AppendText(message + Environment.NewLine);
            if (pid > 0 && _plan.LoadCommands.Count > 0)
            {
                _output.AppendText("宿主起来后逐条执行：" + Environment.NewLine);
                foreach (string cmd in _plan.LoadCommands) _output.AppendText("  " + cmd + Environment.NewLine);
            }
        }

        private void DoScript()
        {
            try
            {
                string dir = string.IsNullOrEmpty(_plan.WorkingDir)
                    ? System.IO.Path.GetDirectoryName(_plan.ProjectPath)
                    : _plan.WorkingDir;
                if (string.IsNullOrEmpty(dir)) dir = System.IO.Path.GetTempPath();
                string script = System.IO.Path.Combine(dir, "FreePressDebug.scr");
                string report = System.IO.Path.Combine(dir, "FreePressDebug.report.txt");
                string error = ProjectDebugPlanner.WriteAutoCadScript(_plan, script, report);
                if (!string.IsNullOrEmpty(error))
                {
                    _output.AppendText(error + Environment.NewLine);
                    return;
                }
                _output.AppendText("已生成脚本：" + script + Environment.NewLine);
                _output.AppendText("报告文件：" + report + Environment.NewLine);
                _output.AppendText("启动：" + ProjectDebugPlanner.BuildAutoCadCommandLine(_plan, script) + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _output.AppendText("生成脚本失败：" + ex.Message + Environment.NewLine);
            }
        }

        private void CopyCommands()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (string cmd in _plan.LoadCommands) sb.AppendLine(cmd);
                if (sb.Length == 0)
                {
                    _output.AppendText("没有需要执行的命令。" + Environment.NewLine);
                    return;
                }
                Clipboard.SetText(sb.ToString());
                _output.AppendText("已复制 " + _plan.LoadCommands.Count + " 条命令到剪贴板。" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _output.AppendText("复制失败：" + ex.Message + Environment.NewLine);
            }
        }
    }
}
