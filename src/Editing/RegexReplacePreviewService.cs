using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "Search & Replace with Preview" + JetBrains "Replace in Path"
    //  参考: src/vs/workbench/contrib/search/
    //
    //  正则替换预览：在执行批量替换前，逐项预览每处匹配的
    //  原文 → 替换后文本，支持逐项确认/拒绝。
    // ════════════════════════════════════════════════════════════════

    /// <summary>替换预览项（增强版）。</summary>
    public sealed class RegexReplacePreviewItem
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string OriginalText { get; set; }
        public string ReplacedText { get; set; }
        public bool IsAccepted { get; set; } = true;
        public string DisplayPath => System.IO.Path.GetFileName(FilePath) + $":{Line}";
    }

    /// <summary>
    /// 正则替换预览服务。
    /// </summary>
    public sealed class RegexReplacePreviewService
    {
        private static readonly Lazy<RegexReplacePreviewService> _instance =
            new Lazy<RegexReplacePreviewService>(() => new RegexReplacePreviewService());
        public static RegexReplacePreviewService Instance => _instance.Value;

        private RegexReplacePreviewService() { }

        /// <summary>预览替换结果（不修改文件）。</summary>
        public List<RegexReplacePreviewItem> PreviewReplace(
            List<string> files, string pattern, string replacement,
            bool matchCase = false, bool wholeWord = false, bool useRegex = true)
        {
            var results = new List<RegexReplacePreviewItem>();

            var regex = BuildRegex(pattern, matchCase, wholeWord, useRegex);
            if (regex == null) return results;

            foreach (var filePath in files)
            {
                try
                {
                    var lines = System.IO.File.ReadAllLines(filePath);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        var line = lines[i];
                        if (regex.IsMatch(line))
                        {
                            var replaced = regex.Replace(line, replacement);
                            if (replaced != line)
                            {
                                results.Add(new RegexReplacePreviewItem
                                {
                                    FilePath = filePath,
                                    Line = i + 1,
                                    OriginalText = line,
                                    ReplacedText = replaced
                                });
                            }
                        }
                    }
                }
                catch { }
            }

            return results;
        }

        /// <summary>执行替换（仅替换已接受的项）。</summary>
        public int ApplyReplace(List<RegexReplacePreviewItem> items)
        {
            int count = 0;
            var grouped = items.Where(i => i.IsAccepted).GroupBy(i => i.FilePath);

            foreach (var group in grouped)
            {
                try
                {
                    var filePath = group.Key;
                    var lines = System.IO.File.ReadAllLines(filePath);
                    foreach (var item in group.OrderBy(i => i.Line))
                    {
                        if (item.Line >= 1 && item.Line <= lines.Length)
                        {
                            lines[item.Line - 1] = item.ReplacedText;
                            count++;
                        }
                    }
                    System.IO.File.WriteAllLines(filePath, lines);
                }
                catch { }
            }

            return count;
        }

        private Regex BuildRegex(string pattern, bool matchCase, bool wholeWord, bool useRegex)
        {
            try
            {
                var options = RegexOptions.None;
                if (!matchCase) options |= RegexOptions.IgnoreCase;

                var actualPattern = useRegex ? pattern : Regex.Escape(pattern);
                if (wholeWord) actualPattern = $@"\b{actualPattern}\b";

                return new Regex(actualPattern, options);
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// 替换预览对话框。
    /// </summary>
    public sealed class RegexReplacePreviewDialog : Window
    {
        private readonly DataGrid _grid;
        public List<RegexReplacePreviewItem> Items { get; set; }

        public RegexReplacePreviewDialog(List<RegexReplacePreviewItem> items)
        {
            Title = $"替换预览（{items.Count} 处匹配）";
            Width = 900;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Items = items;

            var grid = new Grid { Margin = new Thickness(4) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 工具栏
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnAll = new Button { Content = "全选", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnNone = new Button { Content = "取消全选", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnApply = new Button { Content = "应用替换", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2) };
            toolbar.Children.Add(btnAll);
            toolbar.Children.Add(btnNone);
            toolbar.Children.Add(btnApply);
            toolbar.Children.Add(btnCancel);
            Grid.SetRow(toolbar, 0);
            grid.Children.Add(toolbar);

            // DataGrid
            _grid = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                IsReadOnly = false,
                ItemsSource = items
            };
            _grid.Columns.Add(new DataGridCheckBoxColumn { Header = "确认", Binding = new System.Windows.Data.Binding("IsAccepted"), Width = 40 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "位置", Binding = new System.Windows.Data.Binding("DisplayPath"), Width = 120 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "原文", Binding = new System.Windows.Data.Binding("OriginalText"), Width = 300 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "替换后", Binding = new System.Windows.Data.Binding("ReplacedText"), Width = 300 });
            Grid.SetRow(_grid, 1);
            grid.Children.Add(_grid);

            var status = new TextBlock
            {
                Text = $"共 {items.Count} 处匹配，{items.Count(i => i.IsAccepted)} 处确认",
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = Brushes.Gray
            };
            Grid.SetRow(status, 2);
            grid.Children.Add(status);

            Content = grid;

            btnAll.Click += (s, e) => { foreach (var i in items) i.IsAccepted = true; _grid.Items.Refresh(); status.Text = $"共 {items.Count} 处匹配，{items.Count(i => i.IsAccepted)} 处确认"; };
            btnNone.Click += (s, e) => { foreach (var i in items) i.IsAccepted = false; _grid.Items.Refresh(); status.Text = $"共 {items.Count} 处匹配，{items.Count(i => i.IsAccepted)} 处确认"; };
            btnApply.Click += (s, e) => { DialogResult = true; Close(); };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
        }
    }
}
