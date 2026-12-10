using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Diagnostics;
using FreePressIde.Editing;
using FreePressIde.Themes;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// 统一诊断中心：构建、加载、运行、调试四个阶段的错误都看这一张表。
    ///
    /// 解决的问题：C# 异常在“运行期错误”页、构建错误在“输出”页、LISP 语法在“问题”页，
    /// 排查一个跨语言问题要来回切。这里按语言/宿主/阶段过滤，双击直接跳源码。
    /// </summary>
    public sealed class DiagnosticCenterWindow : Window
    {
        private readonly Action<string, int, int> _navigate;
        private readonly ListView _list = new ListView();
        private readonly TextBox _search = new TextBox();
        private readonly ComboBox _severity = new ComboBox();
        private readonly ComboBox _language = new ComboBox();
        private readonly ComboBox _host = new ComboBox();
        private readonly TextBlock _summary = new TextBlock();
        private readonly TextBox _detail = new TextBox();
        private readonly Action _onChanged;

        public DiagnosticCenterWindow(Action<string, int, int> navigate)
        {
            _navigate = navigate;
            Title = "诊断中心 — 全语言 / 全宿主";
            Width = 1180;
            Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Bind(this, Window.BackgroundProperty, IdeTheme.BackgroundKey);

            var root = new DockPanel { Margin = new Thickness(10) };

            var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            _search.Width = 220;
            _search.FontSize = 12;
            _search.ToolTip = "搜索消息、文件、代码、栈";
            _search.TextChanged += (s, e) => Refresh();
            toolbar.Children.Add(new TextBlock { Text = "搜索", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            toolbar.Children.Add(_search);

            AddCombo(toolbar, "级别", _severity, new[] { "全部", "错误", "警告", "信息" });
            AddCombo(toolbar, "语言", _language, new[] { "全部" });
            AddCombo(toolbar, "宿主", _host, new[] { "全部" });

            var refresh = new Button { Content = "刷新", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
            refresh.Click += (s, e) => Refresh();
            toolbar.Children.Add(refresh);
            var copy = new Button { Content = "复制详情", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            copy.Click += (s, e) => CopySelected();
            toolbar.Children.Add(copy);
            var export = new Button { Content = "导出 Markdown", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            export.Click += (s, e) => ExportMarkdown();
            toolbar.Children.Add(export);
            var clear = new Button { Content = "清空", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            clear.Click += (s, e) => { DiagnosticHub.Clear(); Refresh(); };
            toolbar.Children.Add(clear);

            _summary.FontSize = 12;
            _summary.Margin = new Thickness(0, 0, 0, 6);
            IdeTheme.ForeDim(_summary);

            var top = new StackPanel();
            top.Children.Add(toolbar);
            top.Children.Add(_summary);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _list.FontSize = 12;
            _list.SelectionMode = SelectionMode.Single;
            _list.MouseDoubleClick += (s, e) => NavigateSelected();
            _list.SelectionChanged += (s, e) => ShowSelected();
            IdeTheme.Bind(_list, ListView.BackgroundProperty, IdeTheme.PanelKey);
            IdeTheme.Bind(_list, ListView.ForegroundProperty, IdeTheme.ForegroundKey);

            var view = new GridView();
            view.Columns.Add(Column("时间", "Time", 60));
            view.Columns.Add(Column("级别", "Level", 46));
            view.Columns.Add(Column("语言", "Language", 76));
            view.Columns.Add(Column("宿主", "Host", 82));
            view.Columns.Add(Column("阶段", "Phase", 50));
            view.Columns.Add(Column("代码", "Code", 82));
            view.Columns.Add(Column("位置", "Location", 250));
            view.Columns.Add(Column("消息", "Message", 420));
            _list.View = view;
            Grid.SetColumn(_list, 0);
            grid.Children.Add(_list);

            _detail.IsReadOnly = true;
            _detail.AcceptsReturn = true;
            _detail.TextWrapping = TextWrapping.Wrap;
            _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.FontFamily = new FontFamily("Consolas");
            _detail.FontSize = 12;
            _detail.Margin = new Thickness(8, 0, 0, 0);
            IdeTheme.Bind(_detail, TextBox.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(_detail, TextBox.ForegroundProperty, IdeTheme.ForegroundKey);
            Grid.SetColumn(_detail, 2);
            grid.Children.Add(_detail);

            root.Children.Add(grid);
            Content = root;

            _onChanged = () => Dispatcher.BeginInvoke(new Action(Refresh));
            DiagnosticHub.Changed += _onChanged;
            Closed += (s, e) => DiagnosticHub.Changed -= _onChanged;

            RefreshFilters();
            Refresh();
        }

        private static void AddCombo(Panel host, string label, ComboBox combo, string[] items)
        {
            host.Children.Add(new TextBlock
            {
                Text = label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 4, 0)
            });
            combo.Width = 92;
            combo.FontSize = 12;
            foreach (string item in items) combo.Items.Add(item);
            combo.SelectedIndex = 0;
            combo.SelectionChanged += (s, e) => { };
            host.Children.Add(combo);
        }

        private static GridViewColumn Column(string header, string path, double width)
        {
            return new GridViewColumn
            {
                Header = header,
                Width = width,
                DisplayMemberBinding = new System.Windows.Data.Binding(path)
            };
        }

        private void RefreshFilters()
        {
            var snapshot = DiagnosticHub.Snapshot();
            string selectedLanguage = _language.SelectedItem as string ?? "全部";
            string selectedHost = _host.SelectedItem as string ?? "全部";

            _language.Items.Clear();
            _language.Items.Add("全部");
            foreach (string lang in snapshot.Select(d => d.Language).Where(l => !string.IsNullOrEmpty(l)).Distinct().OrderBy(l => l))
                _language.Items.Add(lang);
            _language.SelectedItem = _language.Items.Contains(selectedLanguage) ? selectedLanguage : "全部";

            _host.Items.Clear();
            _host.Items.Add("全部");
            foreach (string h in snapshot.Select(d => d.Host).Where(h => !string.IsNullOrEmpty(h)).Distinct().OrderBy(h => h))
                _host.Items.Add(h);
            _host.SelectedItem = _host.Items.Contains(selectedHost) ? selectedHost : "全部";

            // 选项变化后挂刷新（避免初始化时重复触发）
            _severity.SelectionChanged -= OnFilterChanged;
            _language.SelectionChanged -= OnFilterChanged;
            _host.SelectionChanged -= OnFilterChanged;
            _severity.SelectionChanged += OnFilterChanged;
            _language.SelectionChanged += OnFilterChanged;
            _host.SelectionChanged += OnFilterChanged;
        }

        private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
        {
            Refresh();
        }

        private void Refresh()
        {
            var snapshot = DiagnosticHub.Snapshot();
            string severity = _severity.SelectedItem as string ?? "全部";
            string language = _language.SelectedItem as string ?? "全部";
            string host = _host.SelectedItem as string ?? "全部";
            string query = (_search.Text ?? string.Empty).Trim();

            IEnumerable<Diagnostic> filtered = snapshot;
            if (severity == "错误") filtered = filtered.Where(d => d.Severity == MarkerSeverity.Error);
            else if (severity == "警告") filtered = filtered.Where(d => d.Severity == MarkerSeverity.Warning);
            else if (severity == "信息") filtered = filtered.Where(d => d.Severity == MarkerSeverity.Info || d.Severity == MarkerSeverity.Hint);
            if (language != "全部") filtered = filtered.Where(d => string.Equals(d.Language, language, StringComparison.OrdinalIgnoreCase));
            if (host != "全部") filtered = filtered.Where(d => string.Equals(d.Host, host, StringComparison.OrdinalIgnoreCase));
            if (query.Length > 0)
            {
                filtered = filtered.Where(d =>
                    Contains(d.Message, query) || Contains(d.FilePath, query) || Contains(d.Code, query)
                    || Contains(d.StackTrace, query) || Contains(d.Details, query));
            }

            var rows = filtered.OrderByDescending(d => d.TimestampUtc).Select(d => new Row(d)).ToList();
            _list.ItemsSource = rows;
            _summary.Text = string.Format("共 {0} 条（错误 {1}，警告 {2}）；全部缓存 {3} 条",
                rows.Count,
                rows.Count(r => r.Diagnostic.Severity == MarkerSeverity.Error),
                rows.Count(r => r.Diagnostic.Severity == MarkerSeverity.Warning),
                snapshot.Count);

            if (snapshot.Count == 0)
            {
                _detail.Text = "还没有诊断。\r\n\r\n构建、运行、调试任意语言的工程后，错误会自动汇总到这里；"
                    + "AutoCAD / ZWCAD / GstarCAD 里的 LISP/.NET 运行期错误也会进来。";
            }
        }

        private static bool Contains(string text, string query)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ShowSelected()
        {
            Row row = _list.SelectedItem as Row;
            _detail.Text = row == null ? string.Empty : DiagnosticHub.Format(row.Diagnostic);
        }

        private void NavigateSelected()
        {
            Row row = _list.SelectedItem as Row;
            if (row == null) return;
            if (!string.IsNullOrEmpty(row.Diagnostic.FilePath) && row.Diagnostic.Line > 0 && _navigate != null)
            {
                _navigate(row.Diagnostic.FilePath, row.Diagnostic.Line, row.Diagnostic.Column);
            }
        }

        private void CopySelected()
        {
            Row row = _list.SelectedItem as Row;
            if (row == null) return;
            try { Clipboard.SetText(DiagnosticHub.Format(row.Diagnostic)); } catch { }
        }

        private void ExportMarkdown()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Markdown (*.md)|*.md",
                FileName = "FreePressDiagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".md"
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dialog.FileName, DiagnosticHub.ExportMarkdown(), new System.Text.UTF8Encoding(false));
                _summary.Text = "已导出：" + dialog.FileName;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：" + ex.Message, "诊断中心", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private sealed class Row
        {
            public readonly Diagnostic Diagnostic;
            public Row(Diagnostic diagnostic) { Diagnostic = diagnostic; }

            public string Time { get { return Diagnostic.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"); } }
            public string Level
            {
                get
                {
                    switch (Diagnostic.Severity)
                    {
                        case MarkerSeverity.Error: return "✗ 错误";
                        case MarkerSeverity.Warning: return "⚠ 警告";
                        case MarkerSeverity.Info: return "ℹ 信息";
                        default: return "·";
                    }
                }
            }
            public string Language { get { return Diagnostic.Language; } }
            public string Host { get { return Diagnostic.Host; } }
            public string Phase { get { return Diagnostic.Phase; } }
            public string Code { get { return Diagnostic.Code; } }
            public string Location
            {
                get
                {
                    if (string.IsNullOrEmpty(Diagnostic.FilePath)) return "(无文件)";
                    return Diagnostic.FilePath + (Diagnostic.Line > 0
                        ? ":" + Diagnostic.Line + (Diagnostic.Column > 0 ? ":" + Diagnostic.Column : string.Empty)
                        : string.Empty);
                }
            }
            public string Message
            {
                get
                {
                    return Diagnostic.RepeatCount > 1
                        ? Diagnostic.Message + "  (×" + Diagnostic.RepeatCount + ")"
                        : Diagnostic.Message;
                }
            }
        }
    }
}
