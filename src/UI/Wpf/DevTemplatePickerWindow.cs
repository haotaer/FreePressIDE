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
    /// 从 CAD / UG 模板新建工程：左侧分类、中间模板、右侧说明与将生成的文件。
    /// 模板内容由 <see cref="DevProjectTemplates"/> 生成（含多版本构建脚本）。
    /// </summary>
    public sealed class DevTemplatePickerWindow : Window
    {
        private static readonly string[] CadVersions =
        {
            "2018", "2020", "2022", "2024", "2025", "2026"
        };

        private readonly ListBox _categoryList;
        private readonly ListBox _templateList;
        private readonly TextBox _projectName;
        private readonly TextBox _folder;
        private readonly ComboBox _cadVersion;
        private readonly TextBlock _languageText;
        private readonly TextBox _filePreview;

        /// <summary>创建成功后的工程根目录；取消或失败时为 null。</summary>
        public string CreatedDirectory { get; private set; }

        /// <summary>创建时选中的模板 id（用于显示"下一步"清单）。</summary>
        public string CreatedTemplateId { get; private set; }
        /// <summary>创建成功后的文件列表。</summary>
        public IList<string> CreatedFiles { get; private set; }

        public DevTemplatePickerWindow(string defaultFolder)
        {
            Title = "从模板新建工程";
            Width = 960;
            Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid { Margin = new Thickness(12) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- 左：分类 ----
            var left = new DockPanel();
            left.Children.Add(Header("分类"));
            _categoryList = new ListBox { BorderThickness = new Thickness(0) };
            _categoryList.ItemsSource = DevProjectTemplates.Categories;
            _categoryList.SelectionChanged += (s, e) => FillTemplates();
            left.Children.Add(_categoryList);
            root.Children.Add(left);

            root.Children.Add(MakeSplitter());
            Grid.SetColumn(root.Children[root.Children.Count - 1], 1);

            // ---- 中：模板 ----
            var mid = new DockPanel();
            mid.Children.Add(Header("模板"));
            _templateList = new ListBox { BorderThickness = new Thickness(0) };
            _templateList.SelectionChanged += (s, e) => UpdateDetails();
            _templateList.MouseDoubleClick += (s, e) => Accept();
            mid.Children.Add(_templateList);
            root.Children.Add(mid);
            Grid.SetColumn(mid, 2);

            root.Children.Add(MakeSplitter());
            Grid.SetColumn(root.Children[root.Children.Count - 1], 3);

            // ---- 右：说明 + 生成文件 ----
            var right = new DockPanel();
            right.Children.Add(Header("说明"));
            _languageText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 2, 8)
            };
            IdeTheme.Fore(_languageText);
            right.Children.Add(_languageText);

            _filePreview = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(_filePreview);
            right.Children.Add(_filePreview);
            root.Children.Add(right);
            Grid.SetColumn(right, 4);

            // ---- 工程名 / 目录 / 版本 ----
            var form = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });

            form.Children.Add(new TextBlock { Text = "工程名：", VerticalAlignment = VerticalAlignment.Center });
            _projectName = new TextBox { Height = 26, Margin = new Thickness(0, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_projectName, 1);
            _projectName.TextChanged += (s, e) => UpdateDetails();
            form.Children.Add(_projectName);

            form.Children.Add(new TextBlock { Text = "目录：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 0) });
            Grid.SetColumn(form.Children[form.Children.Count - 1], 2);
            _folder = new TextBox
            {
                Height = 26,
                Text = defaultFolder ?? string.Empty,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(_folder, 3);
            form.Children.Add(_folder);

            var browse = new Button { Content = "浏览...", Width = 72, Height = 26, Margin = new Thickness(0, 0, 12, 0) };
            browse.Click += (s, e) =>
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择工程保存目录" })
                {
                    if (Directory.Exists(_folder.Text)) dlg.SelectedPath = _folder.Text;
                    if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _folder.Text = dlg.SelectedPath;
                }
            };
            Grid.SetColumn(browse, 4);
            form.Children.Add(browse);

            form.Children.Add(new TextBlock { Text = "CAD 版本：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            Grid.SetColumn(form.Children[form.Children.Count - 1], 5);
            _cadVersion = new ComboBox { Height = 26, Width = 96 };
            _cadVersion.ItemsSource = CadVersions;
            _cadVersion.SelectedItem = "2024";
            _cadVersion.SelectedIndex = 3;
            Grid.SetColumn(_cadVersion, 6);
            form.Children.Add(_cadVersion);

            root.Children.Add(form);
            Grid.SetRow(form, 1);
            Grid.SetColumnSpan(form, 5);

            // ---- 底部按钮 ----
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var ok = new Button { Content = "创建", Width = 88, Height = 28, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            ok.Click += (s, e) => Accept();
            var cancel = new Button { Content = "取消", Width = 88, Height = 28, IsCancel = true };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Grid.SetRow(buttons, 2);
            Grid.SetColumnSpan(buttons, 5);

            Content = root;

            _categoryList.SelectedIndex = 0;
            _projectName.Text = DevProjectTemplates.All.Count > 0
                ? DevProjectTemplates.All[0].DefaultProjectName
                : "MyProject";
            _projectName.SelectAll();
            _projectName.Focus();
        }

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
            _templateList.ItemsSource = DevProjectTemplates.ByCategory(category);
            if (_templateList.Items.Count > 0) _templateList.SelectedIndex = 0;
        }

        private void UpdateDetails()
        {
            DevProjectTemplate template = _templateList.SelectedItem as DevProjectTemplate;
            if (template == null)
            {
                _languageText.Text = string.Empty;
                _filePreview.Text = string.Empty;
                return;
            }

            _cadVersion.IsEnabled = template.NeedsCadVersion;
            DevTemplateGuide guide = DevTemplateGuides.For(template.Id,
                (_projectName.Text ?? string.Empty).Trim());
            _languageText.Text = template.Description + "\n\n语言：" + template.Language
                + (template.NeedsCadVersion ? "\n编译：按所选版本及 build-multi.ps1 循环多版本" : string.Empty)
                + "\n\n" + guide.Describe()
                + "\n工程名：" + (_projectName.Text ?? string.Empty);

            var lines = new List<string>();
            string entered = (_projectName.Text ?? string.Empty).Trim();
            string safeName = DevProjectTemplates.DirectoryNameFor(
                entered.Length > 0 ? entered : template.DefaultProjectName);
            lines.Add("将生成到：" + Path.Combine(_folder.Text ?? string.Empty, safeName));
            lines.Add(string.Empty);
            foreach (string file in template.Files)
            {
                lines.Add("  " + file.Replace(template.DefaultProjectName, safeName));
            }
            _filePreview.Text = string.Join(Environment.NewLine, lines.ToArray());
        }

        private void Accept()
        {
            DevProjectTemplate template = _templateList.SelectedItem as DevProjectTemplate;
            if (template == null)
            {
                MessageBox.Show(this, "请先选择模板。", "新建工程", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string name = (_projectName.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(this, "请输入工程名。", "新建工程", MessageBoxButton.OK, MessageBoxImage.Information);
                _projectName.Focus();
                return;
            }

            string folder = (_folder.Text ?? string.Empty).Trim();
            if (folder.Length == 0 || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "保存目录不存在，请重新选择。", "新建工程", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string version = template.NeedsCadVersion ? (_cadVersion.SelectedItem as string ?? "2024") : "2024";

            try
            {
                List<string> created;
                string dir = DevProjectTemplates.Create(template.Id, folder, name, version, out created);
                CreatedDirectory = dir;
                CreatedFiles = created;
                CreatedTemplateId = template.Id;
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "创建工程失败: " + ex.Message, "新建工程", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
