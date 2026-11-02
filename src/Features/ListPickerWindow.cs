using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Features
{
    /// <summary>选择器的一行：Label 主文本，Detail 右侧说明，Tag 携带原对象，Preview 右侧预览（文档/代码）。</summary>
    public sealed class PickItem
    {
        public string Label { get; set; }
        public string Detail { get; set; }
        public string Preview { get; set; }
        public object Tag { get; set; }
        public int Score { get; set; }

        public override string ToString()
        {
            return Label ?? string.Empty;
        }
    }

    /// <summary>
    /// 通用"输入即筛选"选择器（VS Code Quick Pick 的等价物）：
    /// 命令面板、快速打开文件、大纲、代码片段、函数库全部复用它，行为一致。
    /// </summary>
    public sealed class ListPickerWindow : Window
    {
        private readonly TextBox _input;
        private readonly ListBox _list;
        private readonly TextBox _preview;
        private readonly TextBlock _status;
        private readonly Grid _previewHost;
        private readonly TextBlock _placeholderText;
        private readonly List<PickItem> _items;
        private readonly string _placeholder;

        public PickItem Selected { get; private set; }

        public ListPickerWindow(string title, string placeholder, IEnumerable<PickItem> items, bool showPreview)
        {
            Title = title;
            Width = showPreview ? 880 : 720;
            // 高度：输入框 32 + 列表区 + 状态行 22 + 上下内边距 20 + 标题栏/边框 ~38
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            _items = items != null ? items.ToList() : new List<PickItem>();
            _placeholder = placeholder ?? "输入以筛选";
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            // 注意：这里**不能**给 root 加 Margin。Window 的 client 高度是固定的，
            // root 再带 Margin 就会要求比 client 更多的空间，底部状态行被挤出去裁掉半行。
            // 内边距一律分给子元素。
            var root = new Grid();
            // 显式设底色：Grid 默认透明，离屏渲染时透明会变黑，看起来像上下多出黑边
            IdeTheme.Bind(root, Panel.BackgroundProperty, IdeTheme.BackgroundKey);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _input = new TextBox
            {
                Height = 32,
                FontSize = 14,
                Padding = new Thickness(8, 4, 8, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(_input);
            IdeTheme.Bind(_input, Control.BorderBrushProperty, IdeTheme.AccentKey);

            // 占位提示：空输入时显示灰字，输入后隐藏。
            // （_placeholder 这个字段早就存下来了，但以前从没真正显示过 —— 输入框一直是空的，
            //   用户不知道这里能打字筛选。）
            _placeholderText = new TextBlock
            {
                Text = _placeholder,
                Margin = new Thickness(11, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                FontSize = 13.5
            };
            IdeTheme.ForeDim(_placeholderText);

            var inputHost = new Grid { Margin = new Thickness(10, 10, 10, 0) };
            inputHost.Children.Add(_input);
            inputHost.Children.Add(_placeholderText);
            root.Children.Add(inputHost);

            _input.TextChanged += (s, e) =>
            {
                _placeholderText.Visibility = string.IsNullOrEmpty(_input.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
                RefreshList();
            };
            _input.PreviewKeyDown += Input_PreviewKeyDown;

            var content = new Grid { Margin = new Thickness(10, 0, 10, 0) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(showPreview ? 300 : 0) });

            _list = new ListBox
            {
                Margin = new Thickness(0, 8, 0, 0),
                BorderThickness = new Thickness(0)
            };
            IdeTheme.List(_list);
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            _list.ItemTemplate = BuildTemplate();
            _list.MouseDoubleClick += (s, e) => Accept();
            _list.SelectionChanged += List_SelectionChanged;
            content.Children.Add(_list);

            var splitter = new GridSplitter
            {
                Width = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            content.Children.Add(splitter);

            _previewHost = new Grid { Margin = new Thickness(8, 8, 0, 0) };
            IdeTheme.FillPanel(_previewHost);
            _preview = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            IdeTheme.Back(_preview);
            _previewHost.Children.Add(_preview);
            Grid.SetColumn(_previewHost, 2);
            content.Children.Add(_previewHost);

            root.Children.Add(content);
            Grid.SetRow(content, 1);

            _status = new TextBlock
            {
                Margin = new Thickness(12, 6, 12, 10),
                FontSize = 11.5,
                Text = "↑↓ 选择    Enter 确认    Esc 取消"
            };
            IdeTheme.ForeDim(_status);
            root.Children.Add(_status);
            Grid.SetRow(_status, 2);

            Content = root;

            RefreshList();
            Loaded += (s, e) => _input.Focus();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    DialogResult = false;
                }
            };
        }

        private static DataTemplate BuildTemplate()
        {
            // 单行两列：主文本 + 右侧灰色说明
            var stack = new FrameworkElementFactory(typeof(DockPanel));
            var detail = new FrameworkElementFactory(typeof(TextBlock));
            detail.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Detail"));
            detail.SetResourceReference(TextBlock.ForegroundProperty, "ThirdlyTextBrush");
            detail.SetValue(TextBlock.FontSizeProperty, 11.5);
            detail.SetValue(DockPanel.DockProperty, Dock.Right);
            detail.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 4, 0));
            detail.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            stack.AppendChild(detail);

            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Label"));
            label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            // 必须是 double：写成 13（int）会被装箱成 object，WPF 的 SetValue 不做类型转换，
            // 直接抛 ArgumentException「13 不是属性 FontSize 的有效值」—— 那样命令面板/快速打开
            // /大纲/函数库/片段/扩展命令/打开最近 这些入口全都会一点就崩。
            label.SetValue(TextBlock.FontSizeProperty, 13.0);
            stack.AppendChild(label);

            return new DataTemplate { VisualTree = stack };
        }

        private void RefreshList()
        {
            string query = _input.Text;
            List<PickItem> filtered;
            if (string.IsNullOrWhiteSpace(query))
            {
                filtered = _items.ToList();
                for (int i = 0; i < filtered.Count; i++)
                {
                    filtered[i].Score = 0;
                }
            }
            else
            {
                filtered = new List<PickItem>();
                foreach (PickItem item in _items)
                {
                    string haystack = item.Label + " " + item.Detail;
                    int score = CommandRegistry.Score(query, haystack);
                    if (score > 0)
                    {
                        item.Score = score;
                        filtered.Add(item);
                    }
                }
                filtered = filtered.OrderByDescending(i => i.Score).ToList();
            }

            _list.ItemsSource = null;
            _list.ItemsSource = filtered;
            if (filtered.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            else
            {
                _preview.Text = string.Empty;
            }
            _status.Text = filtered.Count == 0
                ? "没有匹配项    Esc 取消"
                : filtered.Count + " 项    ↑↓ 选择    Enter 确认    Esc 取消";
            if (string.IsNullOrEmpty(_input.Text))
            {
                _input.ToolTip = _placeholder;
            }
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var item = _list.SelectedItem as PickItem;
            if (item == null)
            {
                return;
            }
            _preview.Text = item.Preview ?? string.Empty;
        }

        private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down)
            {
                if (_list.SelectedIndex < _list.Items.Count - 1)
                {
                    _list.SelectedIndex++;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                if (_list.SelectedIndex > 0)
                {
                    _list.SelectedIndex--;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                Accept();
                e.Handled = true;
            }
            else if (e.Key == Key.PageDown)
            {
                _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 8);
                e.Handled = true;
            }
            else if (e.Key == Key.PageUp)
            {
                _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 8);
                e.Handled = true;
            }
        }

        private void Accept()
        {
            Selected = _list.SelectedItem as PickItem;
            if (Selected == null)
            {
                return;
            }
            DialogResult = true;
        }
    }
}
