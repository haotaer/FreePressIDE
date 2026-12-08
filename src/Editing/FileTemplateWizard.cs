using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "New File" + JetBrains "New > File/Class/Interface"
    //  参考: src/vs/workbench/contrib/files/
    //
    //  文件模板与新建文件向导：提供常用文件类型的模板，
    //  支持类/接口/Lisp/FDCL/XAML 等。
    // ════════════════════════════════════════════════════════════════

    /// <summary>文件模板定义。</summary>
    public sealed class FileTemplateDef
    {
        public string Name { get; set; }
        public string Extension { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string Content { get; set; }

        public string Expand(string projectName, string namespaceName, string fileName)
        {
            if (string.IsNullOrEmpty(Content)) return "";
            return Content
                .Replace("$PROJECT$", projectName ?? "MyProject")
                .Replace("$NAMESPACE$", namespaceName ?? "MyNamespace")
                .Replace("$FILENAME$", fileName ?? "NewFile")
                .Replace("$DATE$", DateTime.Now.ToString("yyyy-MM-dd"))
                .Replace("$YEAR$", DateTime.Now.Year.ToString());
        }
    }

    /// <summary>
    /// 文件模板服务。对应 VS Code 的 File Templates。
    /// </summary>
    public sealed class FileTemplateService
    {
        private static readonly Lazy<FileTemplateService> _instance =
            new Lazy<FileTemplateService>(() => new FileTemplateService());
        public static FileTemplateService Instance => _instance.Value;

        private readonly List<FileTemplateDef> _templates;

        private FileTemplateService()
        {
            _templates = new List<FileTemplateDef>
            {
                new FileTemplateDef
                {
                    Name = "C# 类", Extension = ".cs", Category = "C#", Description = "创建一个 C# 类文件",
                    Content = "using System;\n\nnamespace $NAMESPACE$\n{\n    public class $FILENAME$\n    {\n    }\n}\n"
                },
                new FileTemplateDef
                {
                    Name = "C# 接口", Extension = ".cs", Category = "C#", Description = "创建一个 C# 接口",
                    Content = "using System;\n\nnamespace $NAMESPACE$\n{\n    public interface I$FILENAME$\n    {\n    }\n}\n"
                },
                new FileTemplateDef
                {
                    Name = "C# 结构体", Extension = ".cs", Category = "C#", Description = "创建一个 C# 结构体",
                    Content = "using System;\n\nnamespace $NAMESPACE$\n{\n    public struct $FILENAME$\n    {\n    }\n}\n"
                },
                new FileTemplateDef
                {
                    Name = "C# 枚举", Extension = ".cs", Category = "C#", Description = "创建一个 C# 枚举",
                    Content = "using System;\n\nnamespace $NAMESPACE$\n{\n    public enum $FILENAME$\n    {\n        \n    }\n}\n"
                },
                new FileTemplateDef
                {
                    Name = "AutoLISP 文件", Extension = ".lsp", Category = "LISP", Description = "创建一个 AutoLISP 源文件",
                    Content = ";;; $FILENAME$.lsp\n;;; 创建日期: $DATE$\n;;; 描述: \n\n(defun c:$FILENAME$ ()\n    (princ \"\\n$FILENAME$ 命令执行。\")\n    (princ)\n)\n\n(princ \"\\n>> $FILENAME$ 已加载。输入 $FILENAME$ 执行。\")\n"
                },
                new FileTemplateDef
                {
                    Name = "DCL 对话框", Extension = ".dcl", Category = "DCL", Description = "创建一个 DCL 对话框定义",
                    Content = "$FILENAME$_dialog : dialog {\n    label = \"$FILENAME$ 对话框\";\n    : column {\n        : text { label = \"欢迎使用\"; }\n    }\n    ok_cancel;\n}\n"
                },
                new FileTemplateDef
                {
                    Name = "WPF XAML 窗口", Extension = ".xaml", Category = "XAML", Description = "创建一个 WPF XAML 窗口",
                    Content = "<Window x:Class=\"$NAMESPACE$.$FILENAME$\"\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n        Title=\"$FILENAME$\" Height=\"450\" Width=\"800\">\n    <Grid>\n        \n    </Grid>\n</Window>\n"
                },
                new FileTemplateDef
                {
                    Name = "文本文件", Extension = ".txt", Category = "通用", Description = "创建一个纯文本文件",
                    Content = ""
                },
                new FileTemplateDef
                {
                    Name = "JSON 文件", Extension = ".json", Category = "通用", Description = "创建一个 JSON 文件",
                    Content = "{\n    \n}\n"
                },
                new FileTemplateDef
                {
                    Name = "XML 文件", Extension = ".xml", Category = "通用", Description = "创建一个 XML 文件",
                    Content = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n    \n</root>\n"
                },
            };
        }

        public IReadOnlyList<FileTemplateDef> Templates => _templates;

        public IEnumerable<string> Categories => _templates.Select(t => t.Category).Distinct();

        public IEnumerable<FileTemplateDef> GetByCategory(string category)
        {
            return _templates.Where(t => t.Category == category);
        }
    }

    /// <summary>
    /// 新建文件向导对话框。
    /// </summary>
    public sealed class NewFileWizardDialog : Window
    {
        public string SelectedPath { get; private set; }
        public string FileContent { get; private set; }

        private readonly ComboBox _categoryCombo;
        private readonly ListBox _templateList;
        private readonly TextBox _nameBox;
        private readonly TextBox _namespaceBox;
        private readonly TextBlock _preview;
        private FileTemplateDef _selectedTemplate;

        public NewFileWizardDialog(string targetDirectory, string projectName = null)
        {
            Title = "新建文件";
            Width = 700;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var grid = new Grid { Margin = new Thickness(8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 标题
            var title = new TextBlock { Text = "新建文件向导", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            Grid.SetColumnSpan(title, 2);
            grid.Children.Add(title);

            // 左侧：模板选择
            var leftPanel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetRow(leftPanel, 1);

            leftPanel.Children.Add(new TextBlock { Text = "类别：" });
            _categoryCombo = new ComboBox { Margin = new Thickness(0, 2, 0, 8) };
            _categoryCombo.ItemsSource = FileTemplateService.Instance.Categories.ToList();
            _categoryCombo.SelectedIndex = 0;
            leftPanel.Children.Add(_categoryCombo);

            leftPanel.Children.Add(new TextBlock { Text = "模板：" });
            _templateList = new ListBox { Height = 200, Margin = new Thickness(0, 2, 0, 0) };
            _templateList.DisplayMemberPath = "Name";
            leftPanel.Children.Add(_templateList);

            grid.Children.Add(leftPanel);

            // 右侧：文件信息与预览
            var rightPanel = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(rightPanel, 1);
            Grid.SetRow(rightPanel, 1);

            rightPanel.Children.Add(new TextBlock { Text = "文件名（不含扩展名）：" });
            _nameBox = new TextBox { Margin = new Thickness(0, 2, 0, 8) };
            rightPanel.Children.Add(_nameBox);

            rightPanel.Children.Add(new TextBlock { Text = "命名空间（C# 模板）：" });
            _namespaceBox = new TextBox { Margin = new Thickness(0, 2, 0, 8), Text = projectName ?? "MyNamespace" };
            rightPanel.Children.Add(_namespaceBox);

            rightPanel.Children.Add(new TextBlock { Text = "预览：" });
            _preview = new TextBlock
            {
                Margin = new Thickness(0, 2, 0, 0),
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap
            };
            var scrollViewer = new ScrollViewer { Content = _preview, Height = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            rightPanel.Children.Add(scrollViewer);

            grid.Children.Add(rightPanel);

            // 底部
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnOk = new Button { Content = "创建", Padding = new Thickness(16, 3, 16, 3), Margin = new Thickness(0, 0, 8, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(16, 3, 16, 3) };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            Grid.SetColumnSpan(btnPanel, 2);
            Grid.SetRow(btnPanel, 3);
            grid.Children.Add(btnPanel);

            Content = grid;

            // 事件
            _categoryCombo.SelectionChanged += (s, e) => UpdateTemplateList();
            _templateList.SelectionChanged += (s, e) => UpdatePreview();
            _nameBox.TextChanged += (s, e) => UpdatePreview();
            _namespaceBox.TextChanged += (s, e) => UpdatePreview();

            btnOk.Click += (s, e) =>
            {
                var name = _nameBox.Text.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    MessageBox.Show("请输入文件名。", "新建文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (_selectedTemplate == null)
                {
                    MessageBox.Show("请选择一个模板。", "新建文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var fileName = name + _selectedTemplate.Extension;
                SelectedPath = Path.Combine(targetDirectory, fileName);
                FileContent = _selectedTemplate.Expand(projectName, _namespaceBox.Text.Trim(), name);
                DialogResult = true;
                Close();
            };

            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };

            // 初始化
            UpdateTemplateList();
        }

        private void UpdateTemplateList()
        {
            var category = _categoryCombo.SelectedItem?.ToString();
            if (category != null)
            {
                _templateList.ItemsSource = FileTemplateService.Instance.GetByCategory(category).ToList();
                if (_templateList.Items.Count > 0)
                    _templateList.SelectedIndex = 0;
            }
        }

        private void UpdatePreview()
        {
            _selectedTemplate = _templateList.SelectedItem as FileTemplateDef;
            if (_selectedTemplate == null) { _preview.Text = ""; return; }

            var name = _nameBox.Text.Trim();
            if (string.IsNullOrEmpty(name)) name = "NewFile";
            _preview.Text = _selectedTemplate.Expand("", _namespaceBox.Text.Trim(), name);
        }
    }
}
