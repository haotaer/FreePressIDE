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
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  27. Timeline 时间线视图 — 参考: src/vs/workbench/contrib/timeline/
    //  整合 Git History + Local History，按时间排序展示文件编辑历史。
    // ════════════════════════════════════════════════════════════════════



    // ════════════════════════════════════════════════════════════════════
    //  28. Emmet 缩写展开 — 参考: src/vs/workbench/contrib/emmet/
    // ════════════════════════════════════════════════════════════════════


    // ════════════════════════════════════════════════════════════════════
    //  29. Output 面板 — 参考: src/vs/workbench/contrib/output/
    // ════════════════════════════════════════════════════════════════════



    // ════════════════════════════════════════════════════════════════════
    //  30. Markdown 预览 — 参考: src/vs/workbench/contrib/markdown/
    // ════════════════════════════════════════════════════════════════════


    // ════════════════════════════════════════════════════════════════════
    //  31. Getting Started 欢迎页 — 参考: src/vs/workbench/contrib/welcomeGettingStarted/
    // ════════════════════════════════════════════════════════════════════


    // ════════════════════════════════════════════════════════════════════
    //  32. Status Bar Items 注册 — 参考: src/vs/platform/statusbar/
    // ════════════════════════════════════════════════════════════════════

    public enum StatusBarAlignment { Left, Right }


    public sealed class StatusbarService
    {
        private static StatusbarService _instance;
        public static StatusbarService Instance => _instance ?? (_instance = new StatusbarService());

        private readonly List<StatusBarItem> _items = new List<StatusBarItem>();
        public event Action Changed;

        public void AddItem(StatusBarItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            _items.RemoveAll(x => x.Id == item.Id);
            _items.Add(item);
            _items.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            Changed?.Invoke();
        }

        public void RemoveItem(string id)
        {
            _items.RemoveAll(x => x.Id == id);
            Changed?.Invoke();
        }

        public List<StatusBarItem> GetItems(StatusBarAlignment alignment)
        {
            return _items.Where(x => x.IsVisible && x.Alignment == alignment).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  33. Progress 进度指示 — 参考: src/vs/platform/progress/
    // ════════════════════════════════════════════════════════════════════


    // ════════════════════════════════════════════════════════════════════
    //  34. Comment Thread 代码评论 — 参考: src/vs/workbench/contrib/comments/
    // ════════════════════════════════════════════════════════════════════

    public sealed class CodeComment
    {
        public int Line { get; set; }
        public string Author { get; set; }
        public string Body { get; set; }
        public DateTime Timestamp { get; set; }
    }



    // ════════════════════════════════════════════════════════════════════
    //  35. Snippet 管理 UI — 参考: src/vs/workbench/contrib/snippets/
    // ════════════════════════════════════════════════════════════════════

    public sealed class SnippetManagerWindow : Window
    {
        private ListBox _snippetList;
        private TextBox _prefixBox;
        private TextBox _descriptionBox;
        private TextBox _bodyBox;
        private TextBox _scopeBox;

        public SnippetManagerWindow()
        {
            Title = "代码片段管理";
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            LoadSnippets();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var addBtn = new Button { Content = "+ 新建", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            addBtn.Click += (s, e) => AddNew();
            bar.Children.Add(addBtn);

            var deleteBtn = new Button { Content = "x 删除", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            deleteBtn.Click += (s, e) => DeleteSelected();
            bar.Children.Add(deleteBtn);

            var saveBtn = new Button { Content = "保存", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            saveBtn.Click += (s, e) => SaveSelected();
            bar.Children.Add(saveBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _snippetList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_snippetList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _snippetList.SelectionChanged += (s, e) => ShowSelected();
            Grid.SetColumn(_snippetList, 0);
            grid.Children.Add(_snippetList);

            var editPanel = new StackPanel { Margin = new Thickness(8) };

            editPanel.Children.Add(new TextBlock { Text = "前缀", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _prefixBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_prefixBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_prefixBox);

            editPanel.Children.Add(new TextBlock { Text = "描述", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _descriptionBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_descriptionBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_descriptionBox);

            editPanel.Children.Add(new TextBlock { Text = "语言范围 (逗号分隔，空=全部)", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _scopeBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_scopeBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_scopeBox);

            editPanel.Children.Add(new TextBlock { Text = "片段体 ($1/$2 Tab Stop, $0 终点)", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _bodyBox = new TextBox
            {
                FontSize = 12,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                Height = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            IdeTheme.Bind(_bodyBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_bodyBox);

            Grid.SetColumn(editPanel, 1);
            grid.Children.Add(editPanel);

            root.Children.Add(grid);
            Content = root;
        }

        private void LoadSnippets()
        {
            _snippetList.Items.Clear();
            foreach (var s in SnippetController.BuiltInSnippets)
                _snippetList.Items.Add(s.Prefix + " - " + s.Description);
        }

        private void ShowSelected()
        {
            int idx = _snippetList.SelectedIndex;
            if (idx < 0 || idx >= SnippetController.BuiltInSnippets.Count) return;
            var s = SnippetController.BuiltInSnippets[idx];
            _prefixBox.Text = s.Prefix;
            _descriptionBox.Text = s.Description;
            _scopeBox.Text = s.Scope ?? "";
            _bodyBox.Text = s.Body;
        }

        private void AddNew()
        {
            _prefixBox.Text = "";
            _descriptionBox.Text = "";
            _scopeBox.Text = "";
            _bodyBox.Text = "";
            _prefixBox.Focus();
        }

        private void DeleteSelected()
        {
            int idx = _snippetList.SelectedIndex;
            if (idx < 0 || idx >= SnippetController.BuiltInSnippets.Count) return;
            SnippetController.BuiltInSnippets.RemoveAt(idx);
            LoadSnippets();
        }

        private void SaveSelected()
        {
            if (string.IsNullOrEmpty(_prefixBox.Text)) return;
            var snippet = new SnippetDefinition
            {
                Prefix = _prefixBox.Text,
                Description = _descriptionBox.Text,
                Scope = _scopeBox.Text,
                Body = _bodyBox.Text
            };

            int idx = _snippetList.SelectedIndex;
            if (idx >= 0 && idx < SnippetController.BuiltInSnippets.Count)
                SnippetController.BuiltInSnippets[idx] = snippet;
            else
                SnippetController.BuiltInSnippets.Add(snippet);

            LoadSnippets();
            NotificationService.Instance.Info("代码片段已保存");
        }
    }
}
