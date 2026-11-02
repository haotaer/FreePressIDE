using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Editing;
using FreePressIde.Themes;

namespace FreePressIde
{
    /// <summary>
    /// 新建文件对话框：先选语言分类，再选模板，右侧实时预览，可选保存目录。
    /// 之前"新建"只生成 .cs，这里统一成按语言/模板创建。
    /// </summary>
    public sealed class NewFileDialog : Window
    {
        private readonly ListBox _categoryList;
        private readonly ListBox _templateList;
        private readonly TextBox _preview;
        private readonly TextBox _fileName;
        private readonly TextBox _folder;
        private readonly CheckBox _createOnDisk;

        public FileTemplate SelectedTemplate { get; private set; }
        public string FileName { get; private set; }
        public string Folder { get; private set; }
        public bool CreateOnDisk { get; private set; }
        public string FileContent { get; private set; }

        public NewFileDialog(string defaultFolder, string projectName)
        {
            Title = "新建文件";
            Width = 880;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid { Margin = new Thickness(12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- 左：语言分类 ----
            var left = new DockPanel();
            left.Children.Add(Header("语言 / 分类"));
            _categoryList = new ListBox { BorderThickness = new Thickness(0) };
            _categoryList.ItemsSource = FileTemplates.Categories;
            _categoryList.SelectionChanged += (s, e) => FillTemplates();
            left.Children.Add(_categoryList);
            root.Children.Add(left);

            root.Children.Add(MakeSplitter());
            Grid.SetColumn(root.Children[root.Children.Count - 1], 1);

            // ---- 中：模板 ----
            var mid = new DockPanel();
            mid.Children.Add(Header("模板"));
            _templateList = new ListBox { BorderThickness = new Thickness(0) };
            _templateList.SelectionChanged += (s, e) => UpdatePreview();
            _templateList.MouseDoubleClick += (s, e) => Accept();
            mid.Children.Add(_templateList);
            root.Children.Add(mid);
            Grid.SetColumn(mid, 2);

            root.Children.Add(MakeSplitter());
            Grid.SetColumn(root.Children[root.Children.Count - 1], 3);

            // ---- 右：预览 ----
            var right = new DockPanel();
            right.Children.Add(Header("预览（文件名/日期占位符已替换）"));
            _preview = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(_preview);
            right.Children.Add(_preview);
            root.Children.Add(right);
            Grid.SetColumn(right, 4);

            // ---- 文件名 / 目录 ----
            var fileRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            fileRow.Children.Add(new TextBlock { Text = "文件名：", VerticalAlignment = VerticalAlignment.Center });
            _fileName = new TextBox { Height = 26, Margin = new Thickness(0, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center };
            _fileName.TextChanged += (s, e) => UpdatePreview();
            Grid.SetColumn(_fileName, 1);
            fileRow.Children.Add(_fileName);

            var folderLabel = new TextBlock { Text = "目录：", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(folderLabel, 2);
            fileRow.Children.Add(folderLabel);

            _folder = new TextBox
            {
                Height = 26,
                Text = defaultFolder ?? string.Empty,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(_folder, 3);
            fileRow.Children.Add(_folder);

            var browse = new Button { Content = "浏览...", Width = 72, Height = 26 };
            browse.Click += (s, e) =>
            {
                var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择新文件保存目录" };
                if (Directory.Exists(_folder.Text))
                {
                    dlg.SelectedPath = _folder.Text;
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _folder.Text = dlg.SelectedPath;
                }
            };
            Grid.SetColumn(browse, 4);
            fileRow.Children.Add(browse);

            root.Children.Add(fileRow);
            Grid.SetRow(fileRow, 1);
            Grid.SetColumnSpan(fileRow, 5);

            // ---- 底部按钮 ----
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            _createOnDisk = new CheckBox
            {
                Content = "立即在磁盘创建该文件（加入当前工程目录）",
                IsChecked = !string.IsNullOrEmpty(defaultFolder) && Directory.Exists(defaultFolder),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0)
            };
            buttons.Children.Add(_createOnDisk);

            var ok = new Button { Content = "创建", Width = 88, Height = 28, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            ok.Click += (s, e) => Accept();
            var cancel = new Button { Content = "取消", Width = 88, Height = 28, IsCancel = true };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Grid.SetRow(buttons, 2);
            Grid.SetColumnSpan(buttons, 5);

            Content = (object)root;

            // 默认选第一个分类/模板
            _categoryList.SelectedIndex = 0;
            _fileName.Text = "untitled";
            _fileName.SelectAll();
            _fileName.Focus();

            _projectName = projectName;
        }

        private readonly string _projectName;

        private static TextBlock Header(string text)
        {
            TextBlock block = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(2, 0, 0, 6)
            };
            IdeTheme.Fore(block);
            return block;
        }

        /// <summary>列之间的竖分隔条。颜色必须跟主题走，写死 Gainsboro 在深色下是一条亮白线。</summary>
        private static GridSplitter MakeSplitter()
        {
            var splitter = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent
            };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            return splitter;
        }

        private void FillTemplates()
        {
            string category = _categoryList.SelectedItem as string;
            _templateList.ItemsSource = FileTemplates.ByCategory(category);
            if (_templateList.Items.Count > 0)
            {
                _templateList.SelectedIndex = 0;
            }
        }

        private void UpdatePreview()
        {
            var template = _templateList.SelectedItem as FileTemplate;
            if (template == null)
            {
                _preview.Text = string.Empty;
                return;
            }
            string name = _fileName.Text;
            if (string.IsNullOrEmpty(name) || name == "untitled")
            {
                name = FileTemplates.SanitizeSymbol(_projectName) + "-new";
            }
            string fileName = name;
            if (!string.Equals(Path.GetExtension(fileName), template.Extension, StringComparison.OrdinalIgnoreCase))
            {
                fileName = Path.GetFileNameWithoutExtension(fileName) + template.Extension;
            }
            _preview.Text = FileTemplates.Render(template, fileName, _projectName);
        }

        private void Accept()
        {
            var template = _templateList.SelectedItem as FileTemplate;
            if (template == null)
            {
                MessageBox.Show(this, "请先选择模板。", "新建文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string name = _fileName.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(this, "请输入文件名。", "新建文件", MessageBoxButton.OK, MessageBoxImage.Information);
                _fileName.Focus();
                return;
            }
            if (!string.Equals(Path.GetExtension(name), template.Extension, StringComparison.OrdinalIgnoreCase))
            {
                name = Path.GetFileNameWithoutExtension(name) + template.Extension;
            }
            string folder = _folder.Text.Trim();
            bool create = _createOnDisk.IsChecked == true;
            if (create)
            {
                if (folder.Length == 0 || !Directory.Exists(folder))
                {
                    MessageBox.Show(this, "保存目录不存在，请重新选择。", "新建文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string target = Path.Combine(folder, name);
                if (File.Exists(target))
                {
                    var res = MessageBox.Show(this, "文件已存在，是否覆盖？\n" + target, "新建文件",
                        MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes)
                    {
                        return;
                    }
                }
            }

            SelectedTemplate = template;
            FileName = name;
            Folder = folder;
            CreateOnDisk = create;
            FileContent = FileTemplates.Render(template, name, _projectName);
            DialogResult = true;
        }
    }
}
