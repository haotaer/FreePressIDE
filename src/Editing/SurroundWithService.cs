using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "Surround With Snippet" + JetBrains "Surround With"
    //  参考: src/vs/workbench/contrib/codeEditor/
    //
    //  环绕代码段：将选中代码包裹在结构化代码块中。
    //  支持 if / for / foreach / while / try-catch / region / using 等。
    // ════════════════════════════════════════════════════════════════

    /// <summary>环绕代码段定义。</summary>
    public sealed class SurroundWithTemplate
    {
        public string Name { get; set; }
        public string Prefix { get; set; }
        public string Template { get; set; }
        public string Description { get; set; }

        /// <summary>$SELECTED$ = 选中文本, $INDENT$ = 自动缩进</summary>
        public string Expand(string selectedText, string indent)
        {
            return Template
                .Replace("$INDENT$", indent)
                .Replace("$SELECTED$", selectedText);
        }
    }

    /// <summary>
    /// 环绕代码段服务。对应 VS Code 的 Surround With Snippet。
    /// </summary>
    public sealed class SurroundWithService
    {
        private static readonly Lazy<SurroundWithService> _instance =
            new Lazy<SurroundWithService>(() => new SurroundWithService());
        public static SurroundWithService Instance => _instance.Value;

        private readonly List<SurroundWithTemplate> _templates;

        private SurroundWithService()
        {
            _templates = new List<SurroundWithTemplate>
            {
                new SurroundWithTemplate
                {
                    Name = "if", Prefix = "if", Description = "if 语句",
                    Template = "if (condition)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "if-else", Prefix = "ife", Description = "if-else 语句",
                    Template = "if (condition)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}\n$INDENT$else\n$INDENT${\n$INDENT$    \n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "for", Prefix = "for", Description = "for 循环",
                    Template = "for (int i = 0; i < count; i++)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "foreach", Prefix = "each", Description = "foreach 循环",
                    Template = "foreach (var item in collection)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "while", Prefix = "while", Description = "while 循环",
                    Template = "while (condition)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "do-while", Prefix = "do", Description = "do-while 循环",
                    Template = "do\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$} while (condition);"
                },
                new SurroundWithTemplate
                {
                    Name = "try-catch", Prefix = "try", Description = "try-catch",
                    Template = "try\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}\n$INDENT$catch (Exception ex)\n$INDENT${\n$INDENT$    \n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "try-finally", Prefix = "tryf", Description = "try-finally",
                    Template = "try\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}\n$INDENT$finally\n$INDENT${\n$INDENT$    \n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "using", Prefix = "using", Description = "using 语句",
                    Template = "using (var resource = new())\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "lock", Prefix = "lock", Description = "lock 语句",
                    Template = "lock (obj)\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
                new SurroundWithTemplate
                {
                    Name = "region", Prefix = "#region", Description = "#region 折叠",
                    Template = "#region 名称\n$INDENT$$SELECTED$\n$INDENT$#endregion"
                },
                new SurroundWithTemplate
                {
                    Name = "lambda", Prefix = "=>", Description = "Lambda 表达式",
                    Template = "() =>\n$INDENT${\n$INDENT$    $SELECTED$\n$INDENT$}"
                },
            };
        }

        public IReadOnlyList<SurroundWithTemplate> Templates => _templates;

        /// <summary>获取匹配前缀的模板。</summary>
        public SurroundWithTemplate FindByPrefix(string prefix)
        {
            return _templates.FirstOrDefault(t => t.Prefix == prefix);
        }

        /// <summary>在编辑器中执行环绕。</summary>
        public void Surround(TextEditor editor, SurroundWithTemplate template)
        {
            if (editor == null || editor.Document == null || template == null) return;

            var area = editor.TextArea;
            if (area.Selection.IsEmpty) return;

            var segment = area.Selection.SurroundingSegment;
            if (segment == null) return;

            var startLine = editor.Document.GetLineByOffset(segment.Offset);
            var selectedText = editor.Document.GetText(segment);

            // 获取缩进
            var lineText = editor.Document.GetText(startLine);
            var indent = Regex.Match(lineText, @"^(\s*)").Groups[1].Value;
            if (string.IsNullOrEmpty(indent)) indent = "    ";

            // 对选中内容添加额外缩进
            var indentedSelected = IndentText(selectedText, indent);

            var expanded = template.Expand(indentedSelected, indent);

            // 替换选中内容
            editor.Document.Replace(segment.Offset, segment.Length, expanded);
        }

        private string IndentText(string text, string indent)
        {
            var lines = text.Split('\n');
            for (int i = 1; i < lines.Length; i++)
                lines[i] = indent + lines[i];
            return string.Join("\n", lines);
        }
    }

    /// <summary>
    /// 环绕代码段选择对话框。
    /// </summary>
    public sealed class SurroundWithDialog : Window
    {
        public SurroundWithTemplate SelectedTemplate { get; private set; }
        private readonly ListBox _list;

        public SurroundWithDialog()
        {
            Title = "环绕代码段";
            Width = 300;
            Height = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock
            {
                Text = "选择环绕代码段：",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            _list = new ListBox { Height = 340, Margin = new Thickness(0, 0, 0, 8) };
            _list.DisplayMemberPath = "Description";
            _list.ItemsSource = SurroundWithService.Instance.Templates;
            panel.Children.Add(_list);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnOk = new Button { Content = "确定", Padding = new Thickness(16, 3, 16, 3), Margin = new Thickness(0, 0, 8, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(16, 3, 16, 3) };
            btnOk.Click += (s, e) =>
            {
                SelectedTemplate = _list.SelectedItem as SurroundWithTemplate;
                DialogResult = true;
                Close();
            };
            btnCancel.Click += (s, e) => { DialogResult = false; Close(); };
            btnPanel.Children.Add(btnOk);
            btnPanel.Children.Add(btnCancel);
            panel.Children.Add(btnPanel);

            Content = panel;

            _list.MouseDoubleClick += (s, e) =>
            {
                SelectedTemplate = _list.SelectedItem as SurroundWithTemplate;
                if (SelectedTemplate != null)
                {
                    DialogResult = true;
                    Close();
                }
            };
        }
    }
}
