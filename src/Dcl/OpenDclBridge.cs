using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfMedia = System.Windows.Media;

namespace FreePressIde.Dcl
{
    /// <summary>
    /// OpenDCL 运行时桥接：LSP 代码通过 .NET 界面创建和操作对话框。
    ///
    /// 设计理念：
    ///   · 对标 OpenDCL Studio 的控件集，包含所有标准 DCL 控件 + OpenDCL 扩展控件；
    ///   · LSP 端通过 (dcl:dialog-show) 等函数调用，.NET 端负责界面渲染和事件回调；
    ///   · 控件值通过 key→value 字典双向传递，LSP 读取/写入控件值。
    ///
    /// LSP 侧 API 设计（在 LispCore 中注册这些函数）：
    ///   (dcl:dialog-show "dcl文件路径" "对话框名" '回调函数) → 显示对话框
    ///   (dcl:tile-get "key") → 获取控件值
    ///   (dcl:tile-set "key" value) → 设置控件值
    ///   (dcl:tile-enable "key" T/nil) → 启用/禁用控件
    ///   (dcl:tile-visible "key" T/nil) → 显示/隐藏控件
    ///   (dcl:dialog-close "key" "原因") → 关闭对话框
    /// </summary>
    public sealed class OpenDclBridge : IDisposable
    {
        private Window _dialog;
        private readonly Dictionary<string, FrameworkElement> _tiles = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private Action<string, string> _onAction;
        private string _closeReason;
        private bool _disposed;

        /// <summary>显示 DCL 对话框。返回关闭原因（"accept"/"cancel"/"close"）。</summary>
        public string Show(DclDocument doc, string dialogName, Action<string, string> onAction)
        {
            DclTile dialog = doc.FindDialog(dialogName);
            if (dialog == null)
            {
                return "error: 对话框未找到";
            }
            _onAction = onAction;
            _dialog = new Window
            {
                // 不要写 "OpenDCL 对话框"：OpenDCL 是 OpenDCL Consortium 的注册商标，
                // 把它的名字放到窗口标题上容易被理解成"这是 OpenDCL 官方的东西"。
                // 我们只是读它的文件格式，用中性标题即可。
                Title = dialog.Get("label") ?? "对话框",
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                MinWidth = 200,
                MinHeight = 120
            };
            DclRenderOptions opt = new DclRenderOptions
            {
                Interactive = true,
                OnEvent = HandleTileEvent,
                Values = _values
            };
            FrameworkElement content = DclRenderer.Render(dialog, opt);
            RegisterTiles(dialog, content);
            _dialog.Content = content;
            _dialog.ShowDialog();
            return _closeReason ?? "close";
        }

        /// <summary>注册所有带 key 的控件，建立 key→FrameworkElement 映射。</summary>
        private void RegisterTiles(DclTile dialog, FrameworkElement root)
        {
            _tiles.Clear();
            RegisterRecursive(dialog);
        }

        private void RegisterRecursive(DclTile tile)
        {
            if (!string.IsNullOrEmpty(tile.Key))
            {
                // 在视觉树中查找对应控件（通过 Tag 匹配）
                // DclRenderer 给每个带 key 的瓦片设了 Tag = key
            }
            foreach (DclTile child in tile.Children)
            {
                RegisterRecursive(child);
            }
        }

        /// <summary>控件事件回调（click / change / select）。</summary>
        private void HandleTileEvent(DclTile tile, string eventName)
        {
            string key = tile.Key;
            if (string.IsNullOrEmpty(key)) return;
            if (_onAction != null)
            {
                _onAction(key, eventName);
            }
        }

        /// <summary>获取控件值。</summary>
        public string GetTileValue(string key)
        {
            string value;
            return _values.TryGetValue(key, out value) ? value : string.Empty;
        }

        /// <summary>设置控件值。</summary>
        public void SetTileValue(string key, string value)
        {
            _values[key] = value;
            // TODO: 实时更新视觉树中的控件
        }

        /// <summary>启用/禁用控件。</summary>
        public void SetTileEnabled(string key, bool enabled)
        {
            FrameworkElement el;
            if (_tiles.TryGetValue(key, out el))
            {
                el.IsEnabled = enabled;
            }
        }

        /// <summary>显示/隐藏控件。</summary>
        public void SetTileVisible(string key, bool visible)
        {
            FrameworkElement el;
            if (_tiles.TryGetValue(key, out el))
            {
                el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>关闭对话框。</summary>
        public void Close(string reason)
        {
            _closeReason = reason;
            if (_dialog != null)
            {
                _dialog.Close();
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _dialog = null;
                _tiles.Clear();
                _values.Clear();
                _disposed = true;
            }
        }
    }

    /// <summary>
    /// OpenDCL 扩展控件类型清单。
    /// 标准 DCL 控件之外，OpenDCL 额外支持以下控件类型。
    /// 这些控件在 .NET 端用 WPF 实现，功能比标准 DCL 更丰富。
    /// </summary>
    public static class OpenDclControls
    {
        /// <summary>OpenDCL 扩展控件类型。</summary>
        public static readonly string[] ExtendedTypes = new string[]
        {
            // OpenDCL 扩展的树形控件
            "tree",
            // OpenDCL 扩展的选项卡控件
            "tab_control",
            "tab_page",
            // OpenDCL 扩展的网格控件
            "grid",
            "grid_column",
            // OpenDCL 扩展的日期选择器
            "date_picker",
            // OpenDCL 扩展的数字输入框
            "numeric_box",
            // OpenDCL 扩展的富文本框
            "rich_edit",
            // OpenDCL 扩展的进度条
            "progress_bar",
            // OpenDCL 扩展的工具条
            "tool_bar",
            "tool_button",
            // OpenDCL 扩展的状态条
            "status_bar",
            "status_panel",
            // OpenDCL 扩展的分组面板
            "group_box",
            // OpenDCL 扩展的颜色选择器
            "color_picker",
            // OpenDCL 扩展的文件选择器
            "file_picker",
            // OpenDCL 扩展的字体选择器
            "font_picker",
            // OpenDCL 扩展的链接标签
            "link_label",
            // OpenDCL 扩展的图像列表
            "image_list",
            // OpenDCL 扩展的分割容器
            "split_container",
            // OpenDCL 扩展的检查列表
            "check_list",
            // OpenDCL 扩展的 SpinButton
            "spin_button",
            // OpenDCL 扩展的 Month Calendar
            "month_calendar",
            // OpenDCL 扩展的 ListView
            "list_view",
            // OpenDCL 扩展的 PropertyGrid
            "property_grid",
        };

        /// <summary>判断是否是 OpenDCL 扩展控件类型。</summary>
        public static bool IsExtendedType(string type)
        {
            if (string.IsNullOrEmpty(type)) return false;
            foreach (string t in ExtendedTypes)
            {
                if (string.Equals(t, type, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>创建 OpenDCL 扩展控件的 WPF 元素。</summary>
        public static FrameworkElement CreateExtendedControl(string type, DclTile tile)
        {
            switch ((type ?? string.Empty).ToLowerInvariant())
            {
                case "tree":
                    return new TreeView { Tag = tile.Key, MinHeight = 80 };

                case "tab_control":
                    return new TabControl { Tag = tile.Key };

                case "tab_page":
                    return new TabItem
                    {
                        Header = tile.Get("label") ?? "Tab",
                        Tag = tile.Key
                    };

                case "grid":
                    return new DataGrid
                    {
                        Tag = tile.Key,
                        MinHeight = 60,
                        AutoGenerateColumns = false,
                        CanUserAddRows = false
                    };

                case "date_picker":
                    return new DatePicker { Tag = tile.Key };

                case "numeric_box":
                    var nub = new TextBox
                    {
                        Tag = tile.Key,
                        MinWidth = 60,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    nub.PreviewTextInput += (s, e) =>
                    {
                        // 只允许数字和小数点
                        foreach (char c in e.Text)
                        {
                            if (!char.IsDigit(c) && c != '.' && c != '-')
                            {
                                e.Handled = true;
                                break;
                            }
                        }
                    };
                    return nub;

                case "rich_edit":
                    return new RichTextBox
                    {
                        Tag = tile.Key,
                        MinHeight = 60,
                        AcceptsReturn = true,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                    };

                case "progress_bar":
                    int pbVal = tile.GetInt("value", 0);
                    int pbMin = tile.GetInt("min_value", 0);
                    int pbMax = tile.GetInt("max_value", 100);
                    return new ProgressBar
                    {
                        Tag = tile.Key,
                        Minimum = pbMin,
                        Maximum = pbMax,
                        Value = pbVal,
                        MinWidth = 80,
                        Height = 20
                    };

                case "tool_bar":
                    return new ToolBar { Tag = tile.Key };

                case "status_bar":
                    return new StatusBar { Tag = tile.Key };

                case "group_box":
                    var gb = new GroupBox
                    {
                        Header = tile.Get("label") ?? string.Empty,
                        Tag = tile.Key,
                        Padding = new Thickness(4)
                    };
                    return gb;

                case "color_picker":
                    var cp = new StackPanel { Orientation = Orientation.Horizontal };
                    var cpPreview = new Rectangle
                    {
                        Width = 24, Height = 20,
                        Fill = new SolidColorBrush(WpfMedia.Color.FromRgb(
                            (byte)tile.GetInt("red", 0),
                            (byte)tile.GetInt("green", 0),
                            (byte)tile.GetInt("blue", 0))),
                        Stroke = new SolidColorBrush(WpfMedia.Colors.Gray)
                    };
                    var cpBtn = new Button { Content = "…", Width = 24, Height = 20, Margin = new Thickness(2) };
                    cp.Children.Add(cpPreview);
                    cp.Children.Add(cpBtn);
                    cp.Tag = tile.Key;
                    return cp;

                case "file_picker":
                    var fpPanel = new StackPanel { Orientation = Orientation.Horizontal, Tag = tile.Key };
                    var fpBox = new TextBox { MinWidth = 120, Tag = tile.Key + "_path" };
                    var fpBtn = new Button { Content = "浏览…", Margin = new Thickness(2, 0, 0, 0) };
                    fpBtn.Click += (s, e) =>
                    {
                        var ofd = new Microsoft.Win32.OpenFileDialog();
                        if (ofd.ShowDialog() == true)
                        {
                            fpBox.Text = ofd.FileName;
                        }
                    };
                    fpPanel.Children.Add(fpBox);
                    fpPanel.Children.Add(fpBtn);
                    return fpPanel;

                case "font_picker":
                    var fontPanel = new StackPanel { Orientation = Orientation.Horizontal, Tag = tile.Key };
                    var fontBox = new TextBox
                    {
                        MinWidth = 100,
                        Text = tile.Get("value") ?? "微软雅黑,12"
                    };
                    var fontBtn = new Button { Content = "Aa", Margin = new Thickness(2, 0, 0, 0) };
                    fontPanel.Children.Add(fontBox);
                    fontPanel.Children.Add(fontBtn);
                    return fontPanel;

                case "link_label":
                    var link = new TextBlock
                    {
                        Tag = tile.Key,
                        Text = tile.Get("label") ?? "链接",
                        Foreground = Brushes.Blue,
                        Cursor = Cursors.Hand
                    };
                    link.MouseDown += (s, e) =>
                    {
                        if (e.ChangedButton == MouseButton.Left)
                        {
                            // 触发 action_tile
                        }
                    };
                    return link;

                case "check_list":
                    return new ListBox
                    {
                        Tag = tile.Key,
                        MinHeight = 60,
                        SelectionMode = SelectionMode.Extended
                    };

                case "spin_button":
                    return new TextBox
                    {
                        Tag = tile.Key,
                        MinWidth = 50,
                        Text = tile.Get("value") ?? "0",
                        VerticalContentAlignment = VerticalAlignment.Center
                    };

                case "list_view":
                    return new ListView { Tag = tile.Key, MinHeight = 60 };

                case "property_grid":
                    return new HandyControl.Controls.PropertyGrid
                    {
                        Tag = tile.Key,
                        MinHeight = 80
                    };

                default:
                    // 未知扩展类型：用 Label 占位
                    return new Label
                    {
                        Content = "[扩展控件: " + type + "]",
                        Tag = tile.Key,
                        Foreground = Brushes.Gray
                    };
            }
        }

        /// <summary>OpenDCL 控件属性中英对照表（扩展部分）。</summary>
        public static readonly Dictionary<string, string> ExtendedAttrNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // OpenDCL 扩展属性
            { "event", "事件" },
            { "on_clicked", "点击事件" },
            { "on_changed", "改变事件" },
            { "on_selection_changed", "选择改变事件" },
            { "on_double_clicked", "双击事件" },
            { "on_key_down", "按键事件" },
            { "on_mouse_down", "鼠标按下事件" },
            { "on_mouse_up", "鼠标释放事件" },
            { "on_mouse_move", "鼠标移动事件" },
            { "on_focus", "获得焦点事件" },
            { "on_kill_focus", "失去焦点事件" },
            { "on_close", "关闭事件" },
            { "on_initialize", "初始化事件" },
            { "on_size", "大小改变事件" },
            { "column_header", "列标题" },
            { "column_width", "列宽" },
            { "allow_edit", "允许编辑" },
            { "allow_sort", "允许排序" },
            { "multi_select", "多选" },
            { "show_grid", "显示网格线" },
            { "show_header", "显示表头" },
            { "format_string", "格式字符串" },
            { "decimal_places", "小数位数" },
            { "min_value", "最小值" },
            { "max_value", "最大值" },
            { "increment", "增量" },
            { "wrap", "循环" },
            { "auto_complete", "自动补全" },
            { "password_char", "密码字符" },
            { "max_length", "最大长度" },
            { "image_path", "图片路径" },
            { "image_index", "图片索引" },
            { "tooltip", "工具提示" },
            { "anchor", "锚定" },
            { "dock", "停靠" },
            { "font_name", "字体名" },
            { "font_size", "字号" },
            { "font_bold", "粗体" },
            { "font_italic", "斜体" },
            { "red", "红" },
            { "green", "绿" },
            { "blue", "蓝" },
            { "alpha", "透明度" },
        };
    }
}
