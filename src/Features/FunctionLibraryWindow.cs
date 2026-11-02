using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePress.LispDebugger.Core;
using FreePressIde.Themes;

namespace FreePressIde.Features
{
    /// <summary>
    /// 用户函数库编辑器（AutoLISP 函数目录 + 自定义覆盖）。
    ///
    /// 为什么要有这个窗口：之前"函数库"只是一个选择器（搜到就插入），
    /// 用户没法补充自己项目里的函数说明、也没法纠正内置说明；
    /// LispDebugger 里本来有 <c>LispFunctionLibraryWindow</c>，迁到 IDE 时被砍成了选择器。
    ///
    /// 数据落地：<c>%APPDATA%\FreePress\LispFunctions.user.tsv</c>
    /// （走 LispCore 的 AddUserFunctionOverride / DeleteUserFunctionOverride，
    ///   写完立刻 Reload，补全和悬停马上生效）。
    /// </summary>
    public sealed class FunctionLibraryWindow : Window
    {
        private readonly TextBox _search;
        private readonly ListBox _list;
        private readonly TextBlock _status;
        private readonly TextBlock _listCount;
        private readonly TextBlock _categoryCaption;

        private readonly TextBox _name;
        private readonly TextBox _signature;
        private readonly TextBox _category;
        private readonly TextBox _returnType;
        private readonly TextBox _description;
        private readonly TextBox _parameters;
        private readonly TextBox _example;

        private List<LispBuiltinFunction> _all = new List<LispBuiltinFunction>();
        private List<LispBuiltinFunction> _shown = new List<LispBuiltinFunction>();
        private LispBuiltinFunction _current;
        private bool _suppressSelection;

        /// <summary>用户点了"插入到编辑器"后置 true，并带上要插入的文本。</summary>
        public string InsertText { get; private set; }

        public FunctionLibraryWindow()
        {
            Title = "AutoLISP 函数库";
            Width = 1000;
            Height = 660;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid();
            IdeTheme.Bind(root, Panel.BackgroundProperty, IdeTheme.BackgroundKey);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---------- 顶部：搜索 ----------
            var top = new Grid { Margin = new Thickness(12, 12, 12, 6) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var caption = new TextBlock
            {
                Text = "搜索（函数名 / 分类 / 说明）",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12
            };
            IdeTheme.ForeDim(caption);
            top.Children.Add(caption);

            _search = new TextBox
            {
                Height = 28,
                FontSize = 13,
                Padding = new Thickness(6, 3, 6, 3),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(_search);
            _search.TextChanged += (s, e) => ApplyFilter();
            Grid.SetColumn(_search, 1);
            top.Children.Add(_search);

            _listCount = new TextBlock { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
            IdeTheme.ForeDim(_listCount);
            Grid.SetColumn(_listCount, 2);
            top.Children.Add(_listCount);

            root.Children.Add(top);

            // ---------- 主体：列表 + 编辑表单 ----------
            var body = new Grid { Margin = new Thickness(12, 0, 12, 0) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _list = new ListBox { BorderThickness = new Thickness(1) };
            IdeTheme.List(_list);
            Style itemStyle = Application.Current != null ? Application.Current.TryFindResource("IdeFlatListItem") as Style : null;
            if (itemStyle != null)
            {
                _list.ItemContainerStyle = itemStyle;
            }
            _list.DisplayMemberPath = "Name";
            _list.SelectionChanged += (s, e) => OnSelected();
            _list.MouseDoubleClick += (s, e) => InsertCurrent();
            body.Children.Add(_list);

            var splitter = new GridSplitter { Width = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            body.Children.Add(splitter);

            var form = new Grid { Margin = new Thickness(10, 0, 0, 0) };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 8; i++)
            {
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _categoryCaption = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2) };
            IdeTheme.ForeDim(_categoryCaption);
            Grid.SetRow(_categoryCaption, 0);
            Grid.SetColumnSpan(_categoryCaption, 2);
            form.Children.Add(_categoryCaption);

            _name = AddField(form, 1, "名称", false);
            _signature = AddField(form, 2, "签名", false);
            _category = AddField(form, 3, "分类", false);
            _returnType = AddField(form, 4, "返回类型", false);
            _description = AddField(form, 5, "中文说明", true);
            _parameters = AddField(form, 6, "中文参数", true);
            _example = AddField(form, 7, "示例", true);

            var hint = new TextBlock
            {
                Text = "提示：对内置函数点「保存覆盖」会写进用户库（不改内置数据）；「删除」只是标记，可再「保存覆盖」恢复。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Margin = new Thickness(0, 8, 0, 0)
            };
            IdeTheme.ForeDim(hint);
            Grid.SetRow(hint, 8);
            Grid.SetColumnSpan(hint, 2);
            form.Children.Add(hint);

            Grid.SetColumn(form, 2);
            body.Children.Add(form);
            root.Children.Add(body);
            Grid.SetRow(body, 1);

            // ---------- 底部：状态行 + 按钮 ----------
            _status = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 6, 12, 0)
            };
            IdeTheme.ForeDim(_status);

            var bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 6, 12, 10)
            };
            bar.Children.Add(MakeButton("插入到编辑器", InsertCurrent, true));
            bar.Children.Add(MakeButton("保存覆盖", SaveCurrent, false));
            bar.Children.Add(MakeButton("删除（标记）", DeleteCurrent, false));
            bar.Children.Add(MakeButton("新建", NewFunction, false));
            bar.Children.Add(MakeButton("关闭", Close, false));

            var footer = new StackPanel();
            footer.Children.Add(_status);
            footer.Children.Add(bar);
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;

            Loaded += (s, e) =>
            {
                ReloadData();
                _search.Focus();
            };
        }

        // ------------------------------------------------------------------
        // 数据
        // ------------------------------------------------------------------

        private void ReloadData()
        {
            try
            {
                LispFunctionDatabase.Instance.Reload();
                _all = LispFunctionDatabase.Instance.All
                    .OrderBy(f => f.Category, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                _all = new List<LispBuiltinFunction>();
                SetStatus("函数库载入失败: " + ex.Message);
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string query = (_search.Text ?? string.Empty).Trim();
            if (query.Length == 0)
            {
                _shown = _all;
            }
            else
            {
                _shown = _all.Where(f =>
                    Contains(f.Name, query)
                    || Contains(f.Category, query)
                    || Contains(f.DescriptionZh, query)
                    || Contains(f.Description, query)
                    || Contains(f.Signature, query)).ToList();
            }

            _suppressSelection = true;
            _list.ItemsSource = null;
            _list.ItemsSource = _shown;
            _suppressSelection = false;
            _listCount.Text = _shown.Count + " / " + _all.Count;

            if (_shown.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            else
            {
                _current = null;
                ClearForm();
                SetStatus("没有匹配的函数");
            }
        }

        private static bool Contains(string text, string query)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void OnSelected()
        {
            if (_suppressSelection)
            {
                return;
            }
            var fn = _list.SelectedItem as LispBuiltinFunction;
            if (fn == null)
            {
                return;
            }
            _current = fn;
            _name.Text = fn.Name;
            _signature.Text = fn.Signature;
            _category.Text = fn.Category;
            _returnType.Text = fn.ReturnType;
            _description.Text = fn.DisplayDescription;
            _parameters.Text = fn.DisplayParameters;
            _example.Text = fn.Example;
            _name.IsReadOnly = true;
            _categoryCaption.Text = "来源：" + (string.IsNullOrEmpty(fn.Source) ? "内置" : fn.Source)
                + "    分类：" + (string.IsNullOrEmpty(fn.Category) ? "（未分类）" : fn.Category);
            SetStatus(fn.Name + "  " + (string.IsNullOrEmpty(fn.Signature) ? "" : fn.Signature));
        }

        private void SaveCurrent()
        {
            if (_current == null)
            {
                SetStatus("先选一个函数（或点「新建」）");
                return;
            }
            try
            {
                var fn = new LispBuiltinFunction
                {
                    Name = (_name.Text ?? string.Empty).Trim(),
                    Signature = (_signature.Text ?? string.Empty).Trim(),
                    Category = (_category.Text ?? string.Empty).Trim(),
                    ReturnType = (_returnType.Text ?? string.Empty).Trim(),
                    DescriptionZh = (_description.Text ?? string.Empty).Trim(),
                    ParametersZh = (_parameters.Text ?? string.Empty).Trim(),
                    Example = (_example.Text ?? string.Empty).Trim(),
                    Source = "用户"
                };
                if (fn.Name.Length == 0)
                {
                    SetStatus("名称不能为空");
                    return;
                }
                if (fn.Signature.Length == 0)
                {
                    fn.Signature = "(" + fn.Name + " ...)";
                }
                LispFunctionDatabase.AddUserFunctionOverride(fn);
                SetStatus("已保存到用户库：" + fn.Name + "（补全/悬停已刷新）");
                ReloadData();
                SelectByName(fn.Name);
            }
            catch (Exception ex)
            {
                SetStatus("保存失败: " + ex.Message);
            }
        }

        private void DeleteCurrent()
        {
            if (_current == null)
            {
                SetStatus("先选一个函数");
                return;
            }
            MessageBoxResult answer = MessageBox.Show(
                "把 " + _current.Name + " 标记为删除？\n\n内置条目会被从补全里移除，但内置数据文件不动，随时可以再「保存覆盖」恢复。",
                "函数库", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.OK)
            {
                return;
            }
            try
            {
                LispFunctionDatabase.DeleteUserFunctionOverride(_current.Name);
                SetStatus("已标记删除：" + _current.Name);
                ReloadData();
            }
            catch (Exception ex)
            {
                SetStatus("删除失败: " + ex.Message);
            }
        }

        private void NewFunction()
        {
            _current = new LispBuiltinFunction { Name = string.Empty, Source = "用户" };
            ClearForm();
            _name.IsReadOnly = false;
            _name.Focus();
            _categoryCaption.Text = "新建用户函数（填名称后点「保存覆盖」）";
            SetStatus("新建：填好后点「保存覆盖」");
        }

        private void InsertCurrent()
        {
            if (_current == null)
            {
                SetStatus("先选一个函数");
                return;
            }
            string text = string.IsNullOrEmpty(_signature.Text) ? _current.Name : _current.Name;
            InsertText = text;
            DialogResult = true;
        }

        private void SelectByName(string name)
        {
            int index = _shown.FindIndex(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _list.SelectedIndex = index;
                _list.ScrollIntoView(_list.SelectedItem);
            }
        }

        private void ClearForm()
        {
            _name.Text = string.Empty;
            _signature.Text = string.Empty;
            _category.Text = string.Empty;
            _returnType.Text = string.Empty;
            _description.Text = string.Empty;
            _parameters.Text = string.Empty;
            _example.Text = string.Empty;
        }

        private void SetStatus(string text)
        {
            _status.Text = text;
        }

        // ------------------------------------------------------------------
        // 控件构造
        // ------------------------------------------------------------------

        private TextBox AddField(Grid form, int row, string label, bool multiline)
        {
            var caption = new TextBlock
            {
                Text = label,
                FontSize = 12,
                Margin = new Thickness(0, 6, 8, 0),
                VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
            };
            IdeTheme.ForeDim(caption);
            Grid.SetRow(caption, row);
            Grid.SetColumn(caption, 0);
            form.Children.Add(caption);

            var box = new TextBox
            {
                FontSize = 13,
                Padding = new Thickness(6, 3, 6, 3),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 4, 0, 0),
                AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                MinHeight = multiline ? 62 : 28,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
            };
            IdeTheme.Input(box);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            form.Children.Add(box);
            return box;
        }

        private Button MakeButton(string text, Action action, bool primary)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 96,
                Height = 30,
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12.5
            };
            if (primary)
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.AccentKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.BackgroundKey);
            }
            else
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.SectionKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            }
            button.Click += (s, e) => action();
            return button;
        }
    }
}
