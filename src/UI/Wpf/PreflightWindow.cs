using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Project;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// 工程体检窗口：列出 SDK / 工具链 / 工程引用问题，可一键修复。
    /// </summary>
    public sealed class PreflightWindow : Window
    {
        private readonly string _projectPath;
        private readonly ListBox _list = new ListBox();
        private readonly TextBlock _summary = new TextBlock();
        private readonly TextBox _detail = new TextBox();
        private List<PreflightIssue> _issues = new List<PreflightIssue>();

        public PreflightWindow(string projectPath)
        {
            _projectPath = projectPath;
            Title = "工程体检 — " + (projectPath ?? string.Empty);
            Width = 760;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(90) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _summary.FontSize = 15;
            _summary.FontWeight = FontWeights.SemiBold;
            _summary.Margin = new Thickness(0, 0, 0, 8);
            _summary.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(_summary);

            Grid.SetRow(_list, 1);
            _list.FontSize = 13;
            _list.Margin = new Thickness(0, 0, 0, 8);
            _list.SelectionChanged += (s, e) => ShowDetail();
            root.Children.Add(_list);

            Grid.SetRow(_detail, 2);
            _detail.IsReadOnly = true;
            _detail.TextWrapping = TextWrapping.Wrap;
            _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));
            _detail.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
            _detail.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(_detail);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Button recheck = new Button { Content = "重新检测", Width = 96, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            recheck.Click += (s, e) => Reload();
            buttons.Children.Add(recheck);

            Button fix = new Button { Content = "一键修复", Width = 96, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            fix.Click += (s, e) => FixSelected();
            buttons.Children.Add(fix);

            Button reveal = new Button { Content = "打开目录", Width = 96, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            reveal.Click += (s, e) => Reveal();
            buttons.Children.Add(reveal);

            Button close = new Button { Content = "关闭", Width = 88, Height = 28, IsCancel = true };
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);

            Grid.SetRow(buttons, 3);
            root.Children.Add(buttons);
            Content = root;

            Reload();
        }

        private void Reload()
        {
            _issues = ProjectPreflight.Check(_projectPath);
            _list.Items.Clear();
            int errors = 0, warnings = 0;
            foreach (PreflightIssue issue in _issues)
            {
                if (issue.Severity == PreflightSeverity.Error) { errors++; }
                if (issue.Severity == PreflightSeverity.Warning) { warnings++; }
                ListBoxItem row = new ListBoxItem { Content = issue.ToString(), Tag = issue };
                if (issue.Severity == PreflightSeverity.Error)
                {
                    row.Foreground = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
                }
                else if (issue.Severity == PreflightSeverity.Warning)
                {
                    row.Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0x7A, 0x00));
                }
                _list.Items.Add(row);
            }
            _summary.Text = errors == 0 && warnings == 0
                ? "✔ 没有发现阻塞问题"
                : "发现 " + errors + " 个错误、" + warnings + " 个警告";
            if (_list.Items.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            else
            {
                _detail.Text = string.Empty;
            }
        }

        private void ShowDetail()
        {
            PreflightIssue issue = SelectedIssue();
            if (issue == null)
            {
                _detail.Text = string.Empty;
                return;
            }
            _detail.Text = issue.Title + Environment.NewLine + Environment.NewLine
                + (string.IsNullOrEmpty(issue.Detail) ? "（无更多信息）" : issue.Detail)
                + (string.IsNullOrEmpty(issue.FixId) ? string.Empty : Environment.NewLine + Environment.NewLine + "可自动修复：" + issue.FixLabel);
        }

        private PreflightIssue SelectedIssue()
        {
            ListBoxItem row = _list.SelectedItem as ListBoxItem;
            return row != null ? row.Tag as PreflightIssue : null;
        }

        private void FixSelected()
        {
            PreflightIssue issue = SelectedIssue();
            if (issue == null)
            {
                MessageBox.Show(this, "先选择一条问题。", "工程体检", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.IsNullOrEmpty(issue.FixId))
            {
                MessageBox.Show(this, "这条问题需要手动处理：" + issue.Title + "\n\n" + issue.Detail,
                    "工程体检", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string result = ProjectPreflight.ApplyFix(issue, _projectPath);
            MessageBox.Show(this, result, "工程体检 · 一键修复", MessageBoxButton.OK, MessageBoxImage.Information);
            Reload();
        }

        private void Reveal()
        {
            try
            {
                string dir = Directory.Exists(_projectPath) ? _projectPath : Path.GetDirectoryName(_projectPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开目录失败：" + ex.Message, "工程体检",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
