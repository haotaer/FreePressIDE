using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Dcl;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// DCL / Fdcl 控件树 → WPF 视觉树（唯一显示层实现）。
    ///
    /// CAD 运行时（ODCL 兼容层 + FDCL 扩展）、独立宿主 FreeFdclHost、IDE 设计器预览
    /// 与预览运行都编译并调用这同一份代码（IDE 里旧的 FdclRenderer 只是薄适配层）：
    ///   · Dialog 只负责承载，不把 row/column 拍平成一堆重叠的子控件；
    ///   · row → 横向 StackPanel，column → 纵向 StackPanel，boxed_* → GroupBox；
    ///   · 每个带 key 的控件都登记到表单宿主，事件按 ODCL 命名派发回 LISP。
    /// </summary>
    internal static class FdclUiBuilder
    {
        /// <summary>
        /// 构建期分阶段计时（只给 UiPreview perf 诊断用；Profiling=false 时每个阶段只多一次静态 bool 判断）。
        /// 计数单位是 Stopwatch 时间戳，换算成毫秒乘 1000/Stopwatch.Frequency。
        /// </summary>
        internal static class FdclPerf
        {
            internal static bool Profiling;
            internal static long TCreate, TCommon, TWire, TControls, TCanvas, TThemeApply, TReapply, TAbsRest, TAbsReal, TAbsSize, TAbsAdd;
        }

        // ---------------- DCL 文本 → FdclDocument ----------------

        public static FdclDocument FromDclText(string dclText)
        {
            var result = new FdclDocument();
            DclDocument parsed;
            string error;
            if (!DclParser.TryParse(dclText, out parsed, out error) || parsed == null)
                return result;

            foreach (DclTile dialog in parsed.Dialogs)
            {
                FdclControl converted = ConvertTile(dialog);
                if (converted == null) continue;
                converted.Type = FdclControlType.Dialog;
                if (string.IsNullOrEmpty(converted.Name))
                    converted.Name = "Form" + (result.Dialogs.Count + 1);
                result.Dialogs.Add(converted);
            }
            return result;
        }

        public static FdclControl ConvertTile(DclTile tile)
        {
            if (tile == null) return null;

            var control = new FdclControl(MapType(tile.Type))
            {
                Key = tile.Key ?? string.Empty,
                Name = tile.Name ?? string.Empty,
                Line = tile.Line
            };
            control.Set("__dclType", tile.Type ?? string.Empty, "meta");

            foreach (DclAttribute attr in tile.Attributes)
            {
                if (string.Equals(attr.Name, "key", StringComparison.OrdinalIgnoreCase)) continue;
                control.Properties.Add(new FdclProperty(attr.Name, attr.Value, "common"));
            }

            string dclType = (tile.Type ?? string.Empty).Trim().ToLowerInvariant();
            switch (dclType)
            {
                case "row":
                case "boxed_row":
                case "radio_row":
                case "boxed_radio_row":
                    control.Set("Orientation", "Horizontal", "layout");
                    break;
                case "column":
                case "boxed_column":
                case "radio_column":
                case "boxed_radio_column":
                    control.Set("Orientation", "Vertical", "layout");
                    break;
                case "dialog":
                    control.Set("Orientation", "Vertical", "layout");
                    break;
            }

            // 标准按钮组：展开成三个按钮瓦片
            if (dclType == "ok_only" || dclType == "ok_cancel" || dclType == "ok_cancel_help"
                || dclType == "ok_cancel_errtile")
            {
                control.Type = FdclControlType.StackPanel;
                control.Set("Orientation", "Horizontal", "layout");
                control.Set("Spacer", "True", "layout");
                control.Children.Add(CreateStdButton("accept", "确定"));
                if (dclType != "ok_only")
                    control.Children.Add(CreateStdButton("cancel", "取消"));
                if (dclType == "ok_cancel_help")
                    control.Children.Add(CreateStdButton("help", "帮助"));
                if (dclType == "ok_cancel_errtile")
                    control.Children.Add(CreateStdButton("errtile", "错误信息"));
                return control;
            }

            foreach (DclTile child in tile.Children)
            {
                FdclControl childControl = ConvertTile(child);
                if (childControl != null) control.Children.Add(childControl);
            }
            return control;
        }

        private static FdclControl CreateStdButton(string key, string label)
        {
            var button = new FdclControl(FdclControlType.Button)
            {
                Key = key,
                Name = key
            };
            button.Set("label", label, "common");
            button.Set("fixed_width", "78", "layout");
            return button;
        }

        public static FdclControlType MapType(string dclType)
        {
            if (string.IsNullOrEmpty(dclType)) return FdclControlType.Label;
            switch (dclType.Trim().ToLowerInvariant())
            {
                case "dialog": return FdclControlType.Dialog;
                case "row":
                case "column":
                case "radio_row":
                case "radio_column":
                    return FdclControlType.StackPanel;
                case "boxed_row":
                case "boxed_column":
                case "boxed_radio_row":
                case "boxed_radio_column":
                case "group_box":
                    return FdclControlType.GroupBox;
                case "edit_box": return FdclControlType.TextBox;
                case "list_box": return FdclControlType.ListBox;
                case "popup_list": return FdclControlType.ComboBox;
                case "toggle": return FdclControlType.CheckBox;
                case "radio_button": return FdclControlType.RadioButton;
                case "slider": return FdclControlType.Slider;
                case "scrollbar":
                case "scroll_bar":
                case "hscrollbar":
                case "vscrollbar": return FdclControlType.ScrollBar;
                case "button": return FdclControlType.Button;
                case "image_button": return FdclControlType.Button;
                case "text": return FdclControlType.TextBlock;
                case "paragraph": return FdclControlType.TextBlock;
                case "image": return FdclControlType.Image;
                case "errtile": return FdclControlType.TextBlock;
                case "spacer":
                case "spacer_0":
                case "spacer_1": return FdclControlType.Spacer;
                // ODCL 扩展
                case "tree": return FdclControlType.TreeView;
                case "tab_control": return FdclControlType.TabControl;
                case "tab_page": return FdclControlType.TabItem;
                case "grid": return FdclControlType.DataGrid;
                case "date_picker": return FdclControlType.DatePicker;
                case "numeric_box": return FdclControlType.NumericBox;
                case "rich_edit": return FdclControlType.RichTextBox;
                case "progress_bar": return FdclControlType.ProgressBar;
                case "color_picker": return FdclControlType.ColorPicker;
                case "file_picker": return FdclControlType.FilePicker;
                case "font_picker": return FdclControlType.FontPicker;
                case "link_label": return FdclControlType.Hyperlink;
                case "check_list": return FdclControlType.CheckedListBox;
                case "list_view": return FdclControlType.ListView;
                case "property_grid": return FdclControlType.PropertyGrid;
                case "status_bar": return FdclControlType.StatusBar;
                case "tool_bar": return FdclControlType.ToolBar;
                default: return FdclControlType.Label;
            }
        }

        // ---------------- FdclControl → WPF ----------------

        public static FrameworkElement Build(FdclControl dialog, FdclFormHost host)
        {
            long p0 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var root = new Grid();
            root.Background = Brushes.Transparent;

            // 主题：.odcl 用运行时共享主题，.dcl 用 Classic，.fdcl 用当前皮肤
            FdclTheme theme = (host != null ? host.Theme : null)
                              ?? FdclDefaults.ThemeFor(host != null ? host.Format : null);
            _buildingTheme = theme;

            // 表单底色跟主题走（控件没指定颜色时就是主题底色）
            if (theme != null) root.Background = FdclTheme.CachedBrush(theme.Background);

            // 滚动条改用主题色（隐式样式，模板内部后创建的滚动条也吃得到）
            if (theme != null)
            {
                Style scrollBar = theme.StyleFor("ScrollBar");
                if (scrollBar != null) root.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = scrollBar;
            }

            if (HasAbsoluteBounds(dialog))
            {
                // .fdcl / 动态创建的表单自带 Left/Top/Width/Height（DIP），按原版绝对定位摆放。
                // 没有坐标的老 DCL 表单走下面的流式布局，保持兼容。
                var canvas = BuildAbsolute(dialog, host, dialog.Name, "radio");
                if (dialog.GetValue("Width", 0.0) > 0) canvas.Width = dialog.GetValue("Width", 0.0);
                if (dialog.GetValue("Height", 0.0) > 0) canvas.Height = dialog.GetValue("Height", 0.0);
                root.Children.Add(canvas);
            }
            else
            {
                var panel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(10) };
                foreach (FdclControl child in dialog.Children)
                {
                    FrameworkElement element = BuildControl(child, host, dialog.Name, "radio");
                    if (element != null) panel.Children.Add(element);
                }
                root.Children.Add(panel);
            }

            // 统一上主题：字体/圆角/强调色/前景色（Classic = ODCL 原版观感，ODCL = 共享主题）
            long p1 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try { theme.Apply(root); }
            catch { }

            // 主题会把前景色整体刷一遍；源文件里显式写的控件色/文字色必须在主题之后再落一次
            long p2 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try { ReapplyExplicitColors(root); }
            catch { }
            if (FdclPerf.Profiling)
            {
                long p3 = System.Diagnostics.Stopwatch.GetTimestamp();
                FdclPerf.TCanvas += p1 - p0;
                FdclPerf.TThemeApply += p2 - p1;
                FdclPerf.TReapply += p3 - p2;
            }
            _buildingTheme = null;
            return root;
        }

        /// <summary>最近一次 Build 用的主题（ApplyModern 取圆角等默认值）。</summary>
        [ThreadStatic]
        private static FdclTheme _buildingTheme;

        private static FdclTheme BuildingTheme
        {
            get { return _buildingTheme ?? FdclTheme.Current; }
        }

        /// <summary>说明：element → 对应 FdclControl，用于主题后再落一次显式颜色。</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, FdclControl> Owners =
            new System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, FdclControl>();

        /// <summary>
        /// 已构建元素 → 它对应的 FdclControl。设计器点选命中与预览共用这一份映射，
        /// 不再另建一套视觉树。
        /// </summary>
        internal static FdclControl OwnerOf(DependencyObject node)
        {
            FrameworkElement element = node as FrameworkElement;
            FdclControl control;
            return element != null && Owners.TryGetValue(element, out control) ? control : null;
        }

        internal static void ReapplyExplicitColors(DependencyObject node)
        {
            if (node == null) return;
            var element = node as FrameworkElement;
            if (element != null)
            {
                FdclControl control;
                if (Owners.TryGetValue(element, out control))
                {
                    ApplyControlColors(element, control);
                    // 主题是在建完之后才套的，会把渐变底色刷回纯色；这里补一遍特效，
                    // 让 gradient / border / glow / shadow 仍然是最后说话的那个。
                    // （没有渐变时 ApplyEffects 不会改写底色，安全。）
                    ApplyEffects(element, control);
                }
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var childElement = child as DependencyObject;
                if (childElement != null) ReapplyExplicitColors(childElement);
            }
        }

        /// <summary>
        /// 源文件给的颜色优先：
        ///   有色 + 有文字色 → 都用指定的；
        ///   有色 + 无文字色 → 文字按底色自动取黑/白，保证看得清；
        ///   都没色 → 完全交给主题。
        /// </summary>
        private static void ApplyControlColors(FrameworkElement element, FdclControl control)
        {
            string background = Text(control, "background", "background_color", "color");
            string foreground = Text(control, "foreground", "foreground_color", "font_color", "text_color");

            Brush back = ParseBrush(background);
            if (back != null) SetBrush(element, back, true);

            Brush fore = ParseBrush(foreground);
            if (fore == null && back != null)
            {
                var solid = back as SolidColorBrush;
                if (solid != null) fore = FdclTheme.CachedBrush(FdclSharedTheme.ContrastText(solid.Color));
            }
            if (fore != null) SetBrush(element, fore, false);
        }

        /// <summary>
        /// 刷底色只作用在元素自身，**不向下递归**：否则一个带底色的分组框会把里面所有控件都染成同一色。
        /// 刷文字色才递归（字在子元素里）。
        /// </summary>
        private static void SetBrush(DependencyObject node, Brush brush, bool background)
        {
            var control = node as Control;
            if (control != null)
            {
                if (background) control.Background = brush; else control.Foreground = brush;
                return;
            }
            var text = node as TextBlock;
            if (text != null)
            {
                if (background) text.Background = brush; else text.Foreground = brush;
                return;
            }
            var border = node as Border;
            if (border != null)
            {
                if (background) border.Background = brush;
                else if (border.Child != null) SetBrush(border.Child, brush, false);
                return;
            }
            var panel = node as Panel;
            if (panel != null && background)
            {
                panel.Background = brush;
                return;
            }

            if (background || node == null) return;
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var childElement = child as DependencyObject;
                if (childElement != null) SetBrush(childElement, brush, false);
            }
        }

        /// <summary>子控件里只要有人带 left/top，就按绝对定位布局。</summary>
        private static bool HasAbsoluteBounds(FdclControl container)
        {
            foreach (FdclControl child in container.Children)
            {
                if (HasValue(child, "left") || HasValue(child, "Left")
                    || HasValue(child, "top") || HasValue(child, "Top")) return true;
            }
            return false;
        }

        private static bool HasValue(FdclControl control, string name)
        {
            FdclProperty p = control.Get(name);
            return p != null && p.Value != null;
        }

        /// <summary>ApplyModern 的默认值（来自 FdclDefaults 的表，进程内不变）：放到静态字段里，别每个控件都解析一遍。</summary>
        private static readonly double DefaultCornerRadius = FdclDefaults.GetReal("corner_radius", -1);
        private static readonly double DefaultOpacity = FdclDefaults.GetReal("opacity", 1);

        /// <summary>绝对定位容器：把子控件按 Left/Top 放到 Canvas，并算出内容尺寸。</summary>
        private static Canvas BuildAbsolute(FdclControl container, FdclFormHost host, string radioGroup, string groupSuffix)
        {
            var canvas = new Canvas { Background = Brushes.Transparent };
            double right = 0, bottom = 0;
            foreach (FdclControl child in container.Children)
            {
                long a0 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                FrameworkElement element = BuildControl(child, host, radioGroup, groupSuffix);
                long a1 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                if (element == null) continue;

                double x = Real(child, "left", "Left", 0);
                long a2 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                double y = Real(child, "top", "Top", 0);
                double w = Real(child, "width", "Width", 0);
                double h = Real(child, "height", "Height", 0);
                long a3 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

                // 绝对定位时以文件坐标为准：清掉控件自带的最小尺寸，否则会互相压盖
                if (w > 0) { element.MinWidth = 0; element.Width = w; }
                if (h > 0) { element.MinHeight = 0; element.Height = h; }

                Canvas.SetLeft(element, x);
                Canvas.SetTop(element, y);
                long a4 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                canvas.Children.Add(element);
                if (FdclPerf.Profiling)
                {
                    long a5 = System.Diagnostics.Stopwatch.GetTimestamp();
                    FdclPerf.TAbsRest += a5 - a1;
                    FdclPerf.TAbsReal += a3 - a2;
                    FdclPerf.TAbsSize += a4 - a3;
                    FdclPerf.TAbsAdd += a5 - a4;
                }

                double ew = w > 0 ? w : element.Width;
                if (double.IsNaN(ew) || ew <= 0) ew = 120;
                double eh = h > 0 ? h : element.Height;
                if (double.IsNaN(eh) || eh <= 0) eh = 24;

                if (x + ew > right) right = x + ew;
                if (y + eh > bottom) bottom = y + eh;
            }
            canvas.Width = right + 8;
            canvas.Height = bottom + 8;
            return canvas;
        }

        private static FrameworkElement BuildControl(FdclControl control, FdclFormHost host,
                                                     string radioGroup, string groupSuffix)
        {
            long t0 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            FrameworkElement element;
            string label = Text(control, "label", "Label", "text", "caption", "Title");
            string value = Text(control, "value", "Value");

            switch (control.Type)
            {
                case FdclControlType.StackPanel:
                {
                    var panel = new StackPanel { Orientation = OrientationOf(control) };
                    if (IsTrue(control, "Spacer")) panel.HorizontalAlignment = HorizontalAlignment.Right;
                    foreach (FdclControl child in control.Children)
                    {
                        FrameworkElement childElement = BuildControl(child, host, radioGroup, groupSuffix);
                        if (childElement != null) panel.Children.Add(childElement);
                    }
                    element = panel;
                    break;
                }

                case FdclControlType.GroupBox:
                {
                    var box = new GroupBox
                    {
                        Header = label ?? control.Name ?? string.Empty,
                        Padding = new Thickness(6),
                        Margin = new Thickness(4)
                    };
                    string group = string.IsNullOrEmpty(control.Key) ? (radioGroup + "/" + groupSuffix) : control.Key;
                    box.Content = BuildContainerContent(control, host, group, groupSuffix + "r");
                    element = box;
                    break;
                }

                case FdclControlType.TabControl:
                {
                    var tabs = new TabControl();
                    foreach (FdclControl child in control.Children)
                    {
                        FrameworkElement childElement = BuildControl(child, host, radioGroup, groupSuffix);
                        if (childElement is TabItem) tabs.Items.Add(childElement);
                    }
                    element = tabs;
                    break;
                }

                case FdclControlType.TabItem:
                {
                    var tab = new TabItem { Header = label ?? control.Name ?? "页" };
                    tab.Content = BuildContainerContent(control, host, radioGroup, groupSuffix);
                    element = tab;
                    break;
                }

                case FdclControlType.ImageButton:
                {
                    var button = new Button
                    {
                        Content = label,
                        Padding = new Thickness(0),
                        Margin = new Thickness(0),
                        MinWidth = 16,
                        MinHeight = 16
                    };
                    string imagePath = Text(control, "image", "image_path", "picture");
                    if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
                    {
                        try
                        {
                            button.Content = new Image
                            {
                                Source = OdclPictures.LoadFile(imagePath),
                                Stretch = Stretch.Uniform
                            };
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("图形按钮图片加载失败：" + ex.Message); }
                    }
                    element = button;
                    break;
                }

                case FdclControlType.Button:
                    element = new Button
                    {
                        Content = label ?? control.Name ?? "按钮",
                        Padding = new Thickness(10, 3, 10, 3),
                        Margin = new Thickness(3),
                        MinWidth = 72,
                        MinHeight = 24
                    };
                    break;

                case FdclControlType.TextBox:
                case FdclControlType.NumericBox:
                case FdclControlType.PasswordBox:
                {
                    var tb = new TextBox
                    {
                        Text = value ?? label ?? string.Empty,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        BorderThickness = new Thickness(1)
                    };
                    // 占位提示：走主题模板里的 watermark（Text 为空时显示 Tag）
                    string placeholder = Text(control, "placeholder", "Placeholder", "hint", "Hint");
                    if (!string.IsNullOrEmpty(placeholder)) tb.Tag = placeholder;
                    int editWidth = Int(control, "edit_width", "EditWidth", 0);
                    tb.MinWidth = editWidth > 0 ? editWidth * 9 : 120;
                    tb.MinHeight = 22;
                    element = tb;
                    break;
                }

                case FdclControlType.RichTextBox:
                {
                    var rtb = new RichTextBox { MinHeight = 80 };
                    if (!string.IsNullOrEmpty(value)) rtb.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(value)));
                    element = rtb;
                    break;
                }

                case FdclControlType.ComboBox:
                {
                    var combo = new ComboBox { MinWidth = 120, MinHeight = 22 };
                    FillItems(control, combo);
                    element = combo;
                    break;
                }

                case FdclControlType.ListBox:
                {
                    var list = new ListBox { MinWidth = 140, MinHeight = 90 };
                    int lines = Int(control, "height", "Height", 0);
                    if (lines > 0) list.Height = lines * 18;
                    FillItems(control, list);
                    element = list;
                    break;
                }

                case FdclControlType.CheckedListBox:
                {
                    var list = new ListBox { MinWidth = 140, MinHeight = 90 };
                    int lines = Int(control, "height", "Height", 0);
                    if (lines > 0) list.Height = lines * 18;
                    string items = Text(control, "items", "Items") ?? string.Empty;
                    var checkedSet = new HashSet<int>();
                    foreach (string part in (Text(control, "checked_indices", "CheckedIndices") ?? string.Empty)
                        .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int index;
                        if (int.TryParse(part.Trim(), out index)) checkedSet.Add(index);
                    }
                    int i = 0;
                    foreach (string part in items.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        list.Items.Add(new CheckBox
                        {
                            Content = part.Trim(),
                            IsChecked = checkedSet.Contains(i),
                            Margin = new Thickness(2, 1, 2, 1)
                        });
                        i++;
                    }
                    element = list;
                    break;
                }

                case FdclControlType.ListView:
                    element = new ListView { MinHeight = 90, MinWidth = 200 };
                    break;

                case FdclControlType.TreeView:
                    element = new TreeView { MinHeight = 90, MinWidth = 160 };
                    break;

                case FdclControlType.DataGrid:
                {
                    var grid = new DataGrid
                    {
                        AutoGenerateColumns = false,
                        CanUserAddRows = false,
                        MinHeight = 100,
                        MinWidth = 240,
                        HeadersVisibility = DataGridHeadersVisibility.Column
                    };
                    element = grid;
                    break;
                }

                case FdclControlType.CheckBox:
                    element = new CheckBox
                    {
                        Content = label ?? string.Empty,
                        IsChecked = ParseToggleValue(value),
                        Margin = new Thickness(2, 3, 2, 3),
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    break;

                case FdclControlType.RadioButton:
                    element = new RadioButton
                    {
                        Content = label ?? string.Empty,
                        GroupName = radioGroup ?? "radio",
                        IsChecked = ParseToggleValue(value),
                        Margin = new Thickness(2, 3, 2, 3)
                    };
                    break;

                case FdclControlType.Slider:
                {
                    var slider = new Slider
                    {
                        Minimum = Real(control, "min_value", "Minimum", 0),
                        Maximum = Real(control, "max_value", "Maximum", 100),
                        Value = Real(control, "value", "Value", 0),
                        MinWidth = 120,
                        Margin = new Thickness(2, 4, 2, 4)
                    };
                    element = slider;
                    break;
                }

                case FdclControlType.ScrollBar:
                {
                    // 真实滚动条语义：横向/纵向可选，Min/Max/Value/SmallChange/LargeChange/ViewportSize 全部生效，
                    // 拖动滑块触发 Scroll，值变化触发 ValueChanged（宿主两侧都映射为 scroll / change 事件）。
                    string orient = Text(control, "orientation", "Orientation") ?? string.Empty;
                    bool horizontal = orient.StartsWith("h", StringComparison.OrdinalIgnoreCase)
                        || Bool(control, false, "horizontal", "Horizontal");
                    var scrollBar = new System.Windows.Controls.Primitives.ScrollBar
                    {
                        Orientation = horizontal
                            ? System.Windows.Controls.Orientation.Horizontal
                            : System.Windows.Controls.Orientation.Vertical,
                        Minimum = Real(control, "min_value", "Minimum", 0),
                        Maximum = Real(control, "max_value", "Maximum", 100),
                        Value = Real(control, "value", "Value", 0),
                        SmallChange = Math.Max(1, Real(control, "small_change", "SmallChange", 1)),
                        LargeChange = Math.Max(1, Real(control, "large_change", "LargeChange", 10)),
                        Margin = new Thickness(2)
                    };
                    double viewport = Real(control, "viewport_size", "ViewportSize", -1);
                    if (viewport > 0) scrollBar.ViewportSize = viewport;
                    if (horizontal)
                    {
                        scrollBar.MinWidth = 120;
                        scrollBar.Height = 18;
                    }
                    else
                    {
                        scrollBar.MinHeight = 80;
                        scrollBar.Width = 18;
                    }
                    element = scrollBar;
                    break;
                }

                case FdclControlType.ProgressBar:
                {
                    var bar = new ProgressBar
                    {
                        Minimum = Real(control, "min_value", "Minimum", 0),
                        Maximum = Real(control, "max_value", "Maximum", 100),
                        Value = Real(control, "value", "Value", 0),
                        Height = 18,
                        MinWidth = 120
                    };
                    element = bar;
                    break;
                }

                case FdclControlType.DatePicker:
                    element = new DatePicker { MinWidth = 130 };
                    break;

                case FdclControlType.Image:
                {
                    var image = new Border { MinWidth = 32, MinHeight = 32, Background = Brushes.Transparent };
                    string file = label ?? Text(control, "image", "image_path");
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        try
                        {
                            var bitmap = OdclPictures.LoadFile(file);
                            if (bitmap != null)
                                image.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                        }
                        catch { }
                    }
                    element = image;
                    break;
                }

                case FdclControlType.Spacer:
                    element = new Border
                    {
                        MinWidth = 8,
                        MinHeight = 8,
                        Background = Brushes.Transparent
                    };
                    break;

                case FdclControlType.Separator:
                    if (Bool(control, false, "Splitter", "splitter"))
                        element = new Thumb
                        {
                            Height = 6,
                            MinHeight = 4,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            VerticalAlignment = VerticalAlignment.Center,
                            Cursor = Cursors.SizeNS,
                            Background = ParseBrush(Text(control, "background", "Background")) ?? Brushes.Transparent
                        };
                    else
                        element = new Separator { Margin = new Thickness(2, 4, 2, 4) };
                    break;

                case FdclControlType.ScrollViewer:
                {
                    var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
                    scroll.Content = BuildContainerContent(control, host, radioGroup, groupSuffix);
                    element = scroll;
                    break;
                }

                case FdclControlType.Expander:
                {
                    var expander = new Expander { Header = label ?? control.Name ?? "展开" };
                    expander.Content = BuildContainerContent(control, host, radioGroup, groupSuffix);
                    element = expander;
                    break;
                }

                case FdclControlType.Label:
                case FdclControlType.TextBlock:
                case FdclControlType.Hyperlink:
                {
                    bool isParagraph = string.Equals(Text(control, "__dclType"), "paragraph", StringComparison.OrdinalIgnoreCase);
                    var text = new TextBlock
                    {
                        Text = label ?? value ?? string.Empty,
                        TextWrapping = isParagraph ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(2, 3, 2, 3)
                    };
                    if (control.Type == FdclControlType.Hyperlink)
                    {
                        text.Foreground = ParseBrush(Text(control, "foreground", "Foreground") ?? "#2563EB");
                        text.TextDecorations = System.Windows.TextDecorations.Underline;
                        text.Cursor = System.Windows.Input.Cursors.Hand;
                    }
                    element = text;
                    break;
                }

                case FdclControlType.ToggleButton:
                    element = new ToggleButton
                    {
                        Content = label ?? string.Empty,
                        IsChecked = ParseToggleValue(value),
                        Margin = new Thickness(2, 3, 2, 3)
                    };
                    break;

                case FdclControlType.AutoCompleteBox:
                {
                    var combo = new ComboBox { IsEditable = true, IsTextSearchEnabled = true, MinWidth = 120, MinHeight = 22 };
                    FillItems(control, combo);
                    element = combo;
                    break;
                }

                case FdclControlType.SplitButton:
                {
                    var split = new Button
                    {
                        Content = (label ?? "操作") + " ▾",
                        MinWidth = 72,
                        Margin = new Thickness(2)
                    };
                    element = split;
                    break;
                }

                case FdclControlType.FolderPicker:
                {
                    var grid = new Grid { MinWidth = 160, MinHeight = 24 };
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var box = new TextBox
                    {
                        Text = Text(control, "path", "Path", "value", "Value") ?? string.Empty,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 4, 0)
                    };
                    var browse = new Button { Content = "…", MinWidth = 26, Padding = new Thickness(3, 0, 3, 0) };
                    var dialog = new global::System.Windows.Forms.FolderBrowserDialog();
                    browse.Click += (s, e) =>
                    {
                        try
                        {
                            if (dialog.ShowDialog() == global::System.Windows.Forms.DialogResult.OK) box.Text = dialog.SelectedPath;
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("选择文件夹失败：" + ex.Message); }
                    };
                    Grid.SetColumn(box, 0);
                    Grid.SetColumn(browse, 1);
                    grid.Children.Add(box);
                    grid.Children.Add(browse);
                    element = grid;
                    break;
                }

                case FdclControlType.StatusBar:
                {
                    element = new Border
                    {
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Padding = new Thickness(6, 3, 6, 3),
                        Child = new TextBlock { Text = label ?? "就绪", FontSize = 12, Opacity = 0.85 }
                    };
                    break;
                }

                case FdclControlType.ImageIcon:
                {
                    var icon = new System.Windows.Controls.Image { Stretch = Stretch.Uniform, Width = 16, Height = 16 };
                    string file = Text(control, "source", "Source", "image", "icon");
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        try { icon.Source = OdclPictures.LoadFile(file); }
                        catch { }
                    }
                    element = icon;
                    break;
                }

                case FdclControlType.Card:
                {
                    var stack = new StackPanel { Margin = new Thickness(2) };
                    stack.Children.Add(new TextBlock
                    {
                        Text = label ?? control.Name ?? "卡片",
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(2, 0, 2, 4)
                    });
                    foreach (FdclControl child in control.Children)
                    {
                        FrameworkElement childElement = BuildControl(child, host, radioGroup, groupSuffix);
                        if (childElement != null) stack.Children.Add(childElement);
                    }
                    element = new Border
                    {
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(Real(control, "corner_radius", "CornerRadius", 6)),
                        Padding = new Thickness(8),
                        Child = stack
                    };
                    break;
                }

                case FdclControlType.TimePicker:
                {
                    var combo = new ComboBox { IsEditable = true, MinWidth = 90, MinHeight = 22 };
                    for (int h = 0; h < 24; h++)
                    {
                        combo.Items.Add(h.ToString("00") + ":00");
                        combo.Items.Add(h.ToString("00") + ":30");
                    }
                    string initial = Text(control, "value", "Value");
                    if (!string.IsNullOrEmpty(initial)) combo.Text = initial;
                    element = combo;
                    break;
                }

                case FdclControlType.Rating:
                {
                    int max = Math.Max(1, Int(control, "maximum", "Maximum", 5));
                    int score = Math.Max(0, Math.Min(max, Int(control, "value", "Value", 3)));
                    var stars = new System.Text.StringBuilder();
                    for (int i = 0; i < max; i++) stars.Append(i < score ? '★' : '☆');
                    element = new TextBlock { Text = stars.ToString(), FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
                    break;
                }

                case FdclControlType.Badge:
                case FdclControlType.Badge2:
                case FdclControlType.Shield:
                {
                    var badge = new Border
                    {
                        Background = ParseBrush(Text(control, "background", "Background") ?? "#E5484D"),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(6, 1, 6, 1),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = label ?? "99+",
                            FontSize = 10,
                            Foreground = Brushes.White
                        }
                    };
                    element = badge;
                    break;
                }

                case FdclControlType.Transfer:
                {
                    var grid = new Grid { MinWidth = 260, MinHeight = 100 };
                    grid.ColumnDefinitions.Add(new ColumnDefinition());
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition());
                    var left = new ListBox { Margin = new Thickness(0, 0, 4, 0) };
                    var right = new ListBox { Margin = new Thickness(4, 0, 0, 0) };
                    var arrows = new TextBlock { Text = "⇄", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3) };
                    FillItems(control, left);
                    Grid.SetColumn(left, 0);
                    Grid.SetColumn(arrows, 1);
                    Grid.SetColumn(right, 2);
                    grid.Children.Add(left);
                    grid.Children.Add(arrows);
                    grid.Children.Add(right);
                    element = grid;
                    break;
                }

                case FdclControlType.StepBar:
                {
                    var bar = new StackPanel { Orientation = Orientation.Horizontal };
                    string steps = Text(control, "steps", "Steps") ?? "步骤1|步骤2|步骤3";
                    int current = Int(control, "current", "Current", 0);
                    string[] parts = steps.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        bar.Children.Add(new TextBlock
                        {
                            Text = (i > 0 ? "  →  " : string.Empty) + (i + 1) + ". " + parts[i].Trim(),
                            FontWeight = i <= current ? FontWeights.SemiBold : FontWeights.Normal,
                            Opacity = i <= current ? 1.0 : 0.5,
                            FontSize = 12,
                            Margin = new Thickness(2, 4, 2, 4)
                        });
                    }
                    element = bar;
                    break;
                }

                case FdclControlType.TimeLine:
                {
                    var list = new StackPanel();
                    string items = Text(control, "items", "Items") ?? "节点1|节点2";
                    foreach (string part in items.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        list.Children.Add(new TextBlock { Text = "● " + part.Trim(), Margin = new Thickness(2, 2, 2, 2), FontSize = 12 });
                    }
                    element = list;
                    break;
                }

                case FdclControlType.OkOnly:
                case FdclControlType.OkCancel:
                case FdclControlType.OkCancelHelp:
                case FdclControlType.OkCancelError:
                {
                    var row = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 4, 0, 0)
                    };
                    row.Children.Add(StdButton(control, host, "accept",
                        Text(control, "accept_text", "AcceptText") ?? "确定"));
                    if (control.Type != FdclControlType.OkOnly)
                    {
                        row.Children.Add(StdButton(control, host, "cancel",
                            Text(control, "cancel_text", "CancelText") ?? "取消"));
                    }
                    if (control.Type == FdclControlType.OkCancelHelp)
                    {
                        row.Children.Add(StdButton(control, host, "help",
                            Text(control, "help_text", "HelpText") ?? "帮助"));
                    }
                    if (control.Type == FdclControlType.OkCancelError)
                    {
                        row.Children.Insert(0, new TextBlock
                        {
                            Text = Text(control, "error_text", "ErrorText") ?? string.Empty,
                            Foreground = Brushes.Firebrick,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(4, 0, 8, 0)
                        });
                    }
                    element = row;
                    break;
                }

                case FdclControlType.ContextMenu:
                {
                    // ContextMenu 不能作为可视子元素；设计/运行时只放一个占位说明，菜单项由宿主按需挂载
                    element = new Border
                    {
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(4, 2, 4, 2),
                        Child = new TextBlock { Text = "上下文菜单", FontSize = 11, Opacity = 0.7 }
                    };
                    break;
                }

                case FdclControlType.Menu:
                {
                    var menu = new Menu();
                    string items = Text(control, "items", "Items") ?? "菜单项1|菜单项2";
                    foreach (string part in items.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        menu.Items.Add(new MenuItem { Header = part.Trim() });
                    }
                    element = menu;
                    break;
                }

                case FdclControlType.LinkButton:
                {
                    var link = new Button
                    {
                        Content = label ?? "链接",
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Foreground = FdclTheme.CachedBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
                        Cursor = System.Windows.Input.Cursors.Hand,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(2, 1, 2, 1)
                    };
                    string url = Text(control, "url", "navigateurl", "NavigateUrl");
                    if (!string.IsNullOrEmpty(url))
                        link.Click += (s, e) => { try { System.Diagnostics.Process.Start(url); } catch { } };
                    element = link;
                    break;
                }

                case FdclControlType.Calendar:
                {
                    var calendar = new System.Windows.Controls.Calendar { Margin = new Thickness(2) };
                    string selected = Text(control, "selecteddate", "SelectedDate");
                    if (DateTime.TryParse(selected, out DateTime date)) calendar.SelectedDate = date;
                    string mode = Text(control, "displaymode", "DisplayMode") ?? "Month";
                    if (mode == "Year") calendar.DisplayMode = System.Windows.Controls.CalendarMode.Year;
                    else if (mode == "Decade") calendar.DisplayMode = System.Windows.Controls.CalendarMode.Decade;
                    if (!IsTrue(control, "showtoday")) calendar.IsTodayHighlighted = false;
                    element = calendar;
                    break;
                }

                case FdclControlType.ColorPicker:
                {
                    string hex = Text(control, "color", "Color") ?? "#2563EB";
                    Brush brush = ParseBrush(hex) ?? Brushes.DodgerBlue;
                    var swatch = new Border
                    {
                        Width = 28,
                        Height = 22,
                        CornerRadius = new CornerRadius(4),
                        BorderThickness = new Thickness(1),
                        BorderBrush = Brushes.Gray,
                        Background = brush,
                        Margin = new Thickness(0, 0, 6, 0)
                    };
                    var hexText = new TextBox { Text = hex, VerticalAlignment = VerticalAlignment.Center };
                    var pick = new Button { Content = "…", MinWidth = 28, Margin = new Thickness(4, 0, 0, 0) };
                    var dock = new DockPanel();
                    DockPanel.SetDock(swatch, Dock.Left);
                    DockPanel.SetDock(pick, Dock.Right);
                    dock.Children.Add(swatch);
                    dock.Children.Add(pick);
                    dock.Children.Add(hexText);
                    pick.Click += (s, e) =>
                    {
                        try
                        {
                            using (var dialog = new global::System.Windows.Forms.ColorDialog())
                            {
                                if (dialog.ShowDialog() == global::System.Windows.Forms.DialogResult.OK)
                                {
                                    string picked = "#" + dialog.Color.R.ToString("X2") +
                                                    dialog.Color.G.ToString("X2") +
                                                    dialog.Color.B.ToString("X2");
                                    hexText.Text = picked;
                                    swatch.Background = FdclTheme.CachedBrush(
                                        Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B));
                                }
                            }
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("ColorPicker 失败：" + ex.Message); }
                    };
                    element = dock;
                    break;
                }

                case FdclControlType.FilePicker:
                {
                    var pathBox = new TextBox { Text = Text(control, "path", "Path") ?? string.Empty };
                    var browse = new Button { Content = "浏览…", MinWidth = 64, Margin = new Thickness(4, 0, 0, 0) };
                    var dock = new DockPanel();
                    DockPanel.SetDock(browse, Dock.Right);
                    dock.Children.Add(browse);
                    dock.Children.Add(pathBox);
                    browse.Click += (s, e) =>
                    {
                        try
                        {
                            using (var dialog = new global::System.Windows.Forms.OpenFileDialog())
                            {
                                dialog.Title = Text(control, "title", "Title") ?? "选择文件";
                                string filter = Text(control, "filter", "Filter");
                                if (!string.IsNullOrEmpty(filter)) dialog.Filter = filter;
                                if (dialog.ShowDialog() == global::System.Windows.Forms.DialogResult.OK)
                                    pathBox.Text = dialog.FileName;
                            }
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("FilePicker 失败：" + ex.Message); }
                    };
                    element = dock;
                    break;
                }

                case FdclControlType.FontPicker:
                {
                    string fontName = Text(control, "fontname", "FontName") ?? "宋体";
                    var fontText = new TextBlock
                    {
                        Text = fontName,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(2, 0, 4, 0)
                    };
                    var pick = new Button { Content = "选择…", MinWidth = 64 };
                    var dock = new DockPanel();
                    DockPanel.SetDock(pick, Dock.Right);
                    dock.Children.Add(pick);
                    dock.Children.Add(fontText);
                    pick.Click += (s, e) =>
                    {
                        try
                        {
                            using (var dialog = new global::System.Windows.Forms.FontDialog())
                            {
                                if (dialog.ShowDialog() == global::System.Windows.Forms.DialogResult.OK)
                                    fontText.Text = dialog.Font.Name;
                            }
                        }
                        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("FontPicker 失败：" + ex.Message); }
                    };
                    element = dock;
                    break;
                }

                case FdclControlType.ToolBar:
                {
                    var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2) };
                    string items = Text(control, "items", "Items") ?? "新建|打开|保存";
                    foreach (string part in items.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        bar.Children.Add(new Button
                        {
                            Content = part.Trim(),
                            MinWidth = 56,
                            MinHeight = 24,
                            Margin = new Thickness(2)
                        });
                    }
                    element = bar;
                    break;
                }

                case FdclControlType.PropertyGrid:
                {
                    var grid = new DataGrid
                    {
                        AutoGenerateColumns = false,
                        CanUserAddRows = false,
                        HeadersVisibility = DataGridHeadersVisibility.Column,
                        MinHeight = 80
                    };
                    grid.Columns.Add(new DataGridTextColumn { Header = "属性", Binding = new Binding("Key"), Width = 140 });
                    grid.Columns.Add(new DataGridTextColumn
                    {
                        Header = "值",
                        Binding = new Binding("Value"),
                        Width = new DataGridLength(1, DataGridLengthUnitType.Star)
                    });
                    var rows = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
                    string selected = Text(control, "selectedobject", "SelectedObject");
                    if (!string.IsNullOrEmpty(selected))
                        rows.Add(new System.Collections.Generic.KeyValuePair<string, string>("选中对象", selected));
                    grid.ItemsSource = rows;
                    element = grid;
                    break;
                }

                case FdclControlType.WebBrowser:
                {
                    var browser = new WebBrowser { MinHeight = 60 };
                    string urlText = Text(control, "url", "Url");
                    if (!string.IsNullOrEmpty(urlText) && urlText != "about:blank")
                    {
                        try { browser.Navigate(urlText); } catch { }
                    }
                    element = browser;
                    break;
                }

                case FdclControlType.NotifyIcon:
                {
                    // 托盘图标不是可视控件：设计/运行时给一个说明块，真正的托盘实例由宿主按需创建
                    element = new Border
                    {
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 2, 6, 2),
                        Child = new TextBlock { Text = "托盘图标", FontSize = 11, Opacity = 0.75 }
                    };
                    break;
                }

                case FdclControlType.Grid:
                case FdclControlType.Canvas:
                {
                    // 两种容器都按子控件 Left/Top 绝对摆放（Grid 的行列约束布局暂不实现）
                    element = BuildContainerContent(control, host, radioGroup, groupSuffix);
                    break;
                }

                default:
                    element = new TextBlock
                    {
                        Text = "[" + control.Type + "] " + (label ?? string.Empty),
                        Foreground = Brushes.Gray,
                        Margin = new Thickness(2)
                    };
                    break;
            }

            long t1 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            ApplyCommon(element, control);
            long t2 = FdclPerf.Profiling ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

            if (!string.IsNullOrEmpty(control.Key))
            {
                host.RegisterTile(control.Key, element);
                WireEvents(element, control, host);
            }
            if (FdclPerf.Profiling)
            {
                long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                FdclPerf.TCreate += t1 - t0;
                FdclPerf.TCommon += t2 - t1;
                FdclPerf.TWire += t3 - t2;
                FdclPerf.TControls++;
            }
            return element;
        }

        /// <summary>标准按钮行里的一个按钮：accept 默认键、cancel 取消键，点击即关表单并带上 CloseReason。</summary>
        private static Button StdButton(FdclControl owner, FdclFormHost host, string role, string text)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 72,
                MinHeight = 24,
                Margin = new Thickness(3)
            };
            if (role == "accept") button.IsDefault = true;
            if (role == "cancel") button.IsCancel = true;
            button.Click += (s, e) =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(owner.Key)) host.RegisterTile(owner.Key + "/" + role, button);
                    host.Close(role);
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("标准按钮关闭失败：" + ex.Message); }
            };
            return button;
        }

        /// <summary>容器内容：有坐标用 Canvas 绝对布局，没有坐标退回流式 StackPanel。</summary>
        private static FrameworkElement BuildContainerContent(FdclControl container, FdclFormHost host,
                                                              string radioGroup, string groupSuffix)
        {
            if (HasAbsoluteBounds(container))
            {
                return BuildAbsolute(container, host, radioGroup, groupSuffix);
            }
            var panel = new StackPanel { Orientation = OrientationOf(container) };
            if (container.Type == FdclControlType.TabItem) panel.Margin = new Thickness(6);
            foreach (FdclControl child in container.Children)
            {
                FrameworkElement childElement = BuildControl(child, host, radioGroup, groupSuffix);
                if (childElement != null) panel.Children.Add(childElement);
            }
            return panel;
        }

        private static void ApplyCommon(FrameworkElement element, FdclControl control)
        {
            double fixedWidth = Real(control, "fixed_width", "FixedWidth", 0);
            double fixedHeight = Real(control, "fixed_height", "FixedHeight", 0);
            double width = Real(control, "width", "Width", 0);
            double height = Real(control, "height", "Height", 0);

            if (fixedWidth > 0) element.Width = fixedWidth;
            else if (width > 0 && element is TextBlock)
                element.MinWidth = width * 8;

            if (fixedHeight > 0) element.Height = fixedHeight;
            if (element.MinWidth <= 0 && element.Width <= 0 && element is TextBlock)
                element.MinWidth = 10;

            bool enabled = Bool(control, true, "is_enabled", "IsEnabled", "enabled");
            if (!enabled) element.IsEnabled = false;

            bool visible = Bool(control, true, "visible", "Visible", "is_visible");
            if (!visible) element.Visibility = Visibility.Collapsed;

            string tooltip = Text(control, "tooltip", "ToolTip");
            if (!string.IsNullOrEmpty(tooltip)) element.ToolTip = tooltip;

            // 源文件显式给的控件底色/文字色（ODCL 的 BackgroundColor/ForegroundColor/FontColor）
            Owners.Remove(element);
            Owners.Add(element, control);
            ApplyControlColors(element, control);

            // 绝对定位（自带 Left/Top）的控件不能再吃流式边距，否则整体偏移
            element.Margin = (HasValue(control, "left") || HasValue(control, "Left")
                              || HasValue(control, "top") || HasValue(control, "Top"))
                ? new Thickness(0) : new Thickness(3);

            // 现代化属性：圆角、内边距、强调色、占位提示（Fdcl 专有，DCL/ODCL 没有）
            ApplyModern(element, control);

            // 按钮层级：主按钮（强调色）/ 次按钮（描边），取消、关闭默认走次按钮
            var button = element as Button;
            if (button != null)
            {
                string variant = Text(control, "variant", "Variant", "kind");
                string lowerKey = (control.Key ?? string.Empty).ToLowerInvariant();
                if (string.IsNullOrEmpty(variant) && (lowerKey == "cancel" || lowerKey == "close"))
                    variant = "secondary";
                if (string.Equals(variant, "secondary", StringComparison.OrdinalIgnoreCase))
                    button.Tag = "secondary";
            }
        }

        /// <summary>
        /// Fdcl 专有外观属性：
        ///   corner_radius / padding / accent / placeholder / font_size / font_weight / opacity。
        /// 这些属性 .fdcl 文件与 LISP 动态建界面都能用，DCL/ODCL 里写不写都不影响。
        /// </summary>
        private static void ApplyModern(FrameworkElement element, FdclControl control)
        {
            double radius = Real(control, "corner_radius", "CornerRadius", DefaultCornerRadius);
            if (radius < 0) radius = BuildingTheme.Radius;   // 原版没有该参数时用主题默认（Classic=0 直角）
            if (radius >= 0)
            {
                var border = element as Border;
                if (border != null) border.CornerRadius = new CornerRadius(radius);
            }

            double opacity = Real(control, "opacity", "Opacity", DefaultOpacity);
            if (opacity >= 0 && opacity < 1) element.Opacity = opacity;

            string padding = Text(control, "padding", "Padding");
            if (!string.IsNullOrEmpty(padding))
            {
                var c = element as Control;
                if (c != null)
                {
                    var parts = padding.Split(',');
                    double v;
                    if (parts.Length == 1 && double.TryParse(parts[0], out v)) c.Padding = new Thickness(v);
                    else if (parts.Length == 4)
                    {
                        double l, t, rr, b;
                        if (double.TryParse(parts[0], out l) && double.TryParse(parts[1], out t)
                            && double.TryParse(parts[2], out rr) && double.TryParse(parts[3], out b))
                            c.Padding = new Thickness(l, t, rr, b);
                    }
                }
            }

            string accent = Text(control, "accent", "Accent", "accent_color");
            Brush accentBrush = ParseBrush(accent);
            if (accentBrush != null)
            {
                var btn = element as Button;
                if (btn != null) btn.Background = accentBrush;
            }

            double size = Real(control, "font_size", "FontSize", 0);
            if (size > 0) element.SetValue(TextBlock.FontSizeProperty, size);

            string weight = Text(control, "font_weight", "FontWeight");
            if (!string.IsNullOrEmpty(weight))
            {
                FontWeight fw = string.Equals(weight, "bold", StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal;
                element.SetValue(TextBlock.FontWeightProperty, fw);
            }
            if (Bool(control, false, "font_bold", "FontBold", "bold"))
                element.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);

            string family = Text(control, "font_family", "font_name", "FontFamily");
            if (!string.IsNullOrEmpty(family))
            {
                try { element.SetValue(TextBlock.FontFamilyProperty, new FontFamily(family)); }
                catch { }
            }
            if (Bool(control, false, "font_italic", "FontItalic", "italic"))
                element.SetValue(TextBlock.FontStyleProperty, FontStyles.Italic);
            if (Bool(control, false, "font_underline", "FontUnderline", "underline"))
                element.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
            if (Bool(control, false, "font_strikeout", "FontStrikeout", "strikeout"))
                element.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Strikethrough);

            ApplyEffects(element, control);
        }

        /// <summary>
        /// 外观特效（Fdcl 扩展，DCL/ODCL 里没有）：
        ///   gradient="#FF5F6D|#FFC371"  渐变底色，gradient_angle=45（度）
        ///   shadow="#000000,8,0.35,4"   投影：颜色,模糊,不透明度,偏移
        ///   glow="#22C55E,12,0.8"       外发光：颜色,模糊,不透明度（shadow 之后生效，优先级更高）
        ///   border_color / border_thickness 边框
        /// </summary>
        private static void ApplyEffects(FrameworkElement element, FdclControl control)
        {
            // ① 渐变底色：两个颜色用 | 分隔，角度默认 45°
            string gradient = Text(control, "gradient", "Gradient", "gradient_colors");
            if (!string.IsNullOrEmpty(gradient))
            {
                string[] stops = gradient.Split('|');
                Color from, to;
                if (stops.Length >= 2 && TryColor(stops[0], out from) && TryColor(stops[1], out to))
                {
                    double angle = Real(control, "gradient_angle", "GradientAngle", 45);
                    var brush = new LinearGradientBrush(from, to, angle);
                    var control2 = element as Control;
                    if (control2 != null) control2.Background = brush;
                    else
                    {
                        var border = element as Border;
                        if (border != null) border.Background = brush;
                    }
                }
            }

            // ② 边框
            string borderColor = Text(control, "border_color", "BorderColor", "border");
            double thickness = Real(control, "border_thickness", "BorderThickness", 0);
            if (!string.IsNullOrEmpty(borderColor) || thickness > 0)
            {
                Brush brush = ParseBrush(borderColor);
                var control3 = element as Control;
                if (control3 != null)
                {
                    if (brush != null) control3.BorderBrush = brush;
                    if (thickness > 0) control3.BorderThickness = new Thickness(thickness);
                }
                else
                {
                    var border = element as Border;
                    if (border != null)
                    {
                        if (brush != null) border.BorderBrush = brush;
                        if (thickness > 0) border.BorderThickness = new Thickness(thickness);
                    }
                }
            }

            // ③ 投影 / ④ 外发光
            string shadow = Text(control, "shadow", "Shadow");
            if (!string.IsNullOrEmpty(shadow) && !IsOff(shadow))
                element.Effect = BuildShadow(shadow, false);

            string glow = Text(control, "glow", "Glow");
            if (!string.IsNullOrEmpty(glow) && !IsOff(glow))
                element.Effect = BuildShadow(glow, true);
        }

        private static bool IsOff(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            string t = text.Trim().ToLowerInvariant();
            return t == "0" || t == "off" || t == "none" || t == "false" || t == "no";
        }

        private static bool TryColor(string text, out Color color)
        {
            color = Colors.Black;
            Brush brush = ParseBrush(text);
            var solid = brush as SolidColorBrush;
            if (solid == null) return false;
            color = solid.Color;
            return true;
        }

        private static System.Windows.Media.Effects.Effect BuildShadow(string spec, bool glow)
        {
            string[] parts = (spec ?? string.Empty).Split(',');
            Color color = glow ? Colors.DeepSkyBlue : Color.FromArgb(90, 0, 0, 0);
            double blur = glow ? 12 : 8;
            double opacity = glow ? 0.7 : 0.35;
            double depth = glow ? 0 : 3;
            double direction = 315;

            if (parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]))
            {
                Color parsed;
                if (TryColor(parts[0].Trim(), out parsed)) color = parsed;
            }
            if (parts.Length > 1) double.TryParse(parts[1], out blur);
            if (parts.Length > 2) double.TryParse(parts[2], out opacity);
            if (parts.Length > 3) double.TryParse(parts[3], out depth);
            if (glow) depth = 0;

            return new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = color,
                BlurRadius = blur,
                Opacity = opacity,
                ShadowDepth = depth,
                Direction = direction,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
            };
        }

        private static void WireEvents(FrameworkElement element, FdclControl control, FdclFormHost host)
        {
            string key = control.Key;

            // FDCL 专有：显式写 on_clicked="c:MyFunc" 时直接调这个 LISP 函数，
            // 不再套 ODCL 的 c:<项目>/<表单>/<控件>#OnClicked 命名约定。
            string custom = Text(control, "on_clicked", "onclicked", "action", "onAction");
            if (!string.IsNullOrEmpty(custom))
            {
                WireCustomEvent(element, custom, host);
                return;
            }

            // 通用事件先挂：鼠标进出/按下抬起/滚轮/右键/焦点/键盘。
            // 控件自己的选择、编辑、点击事件随后再挂，互不覆盖。
            WireCommonEvents(element, control, key, host);

            var splitter = element as Thumb;
            if (splitter != null)
            {
                splitter.DragDelta += delegate(object sender, DragDeltaEventArgs e)
                {
                    ResizePreviousSibling(splitter, e.VerticalChange);
                };
                splitter.DragCompleted += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnSplitterMove", null);
                    if (HasEvent(host.Dialog, "OnSplitterMove")) host.RaiseEvent("*", "#OnSplitterMove", null);
                };
                return;
            }

            var button = element as Button;
            if (button != null)
            {
                string lowerKey = key.ToLowerInvariant();
                bool closes = lowerKey == "accept" || lowerKey == "ok"
                             || lowerKey == "cancel" || lowerKey == "close";
                button.Click += delegate
                {
                    host.RaiseEvent(key, "#OnClicked", closes ? "CLOSE" : null);
                    // ODCL 属性页的系统按钮：用户常常把 Apply/Cancel/OK 直接做成普通按钮，
                    // 这里在点击后额外派发表单级 Options*，属性页逻辑无需再自己判断 key。
                    if (lowerKey == "apply" || lowerKey.EndsWith("optionsapply"))
                    {
                        if (HasEvent(host.Dialog, "OnOptionsApply")) host.RaiseEvent("*", "#OnOptionsApply", null);
                    }
                    else if (lowerKey == "cancel" || lowerKey.EndsWith("optionscancel"))
                    {
                        if (HasEvent(host.Dialog, "OnOptionsCancel")) host.RaiseEvent("*", "#OnOptionsCancel", null);
                    }
                    else if (lowerKey == "ok" || lowerKey.EndsWith("optionsok"))
                    {
                        if (HasEvent(host.Dialog, "OnOptionsOk")) host.RaiseEvent("*", "#OnOptionsOk", null);
                    }
                };
                return;
            }

            var check = element as CheckBox;
            if (check != null)
            {
                check.Click += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnClicked", null);
                };
                return;
            }

            var radio = element as RadioButton;
            if (radio != null)
            {
                radio.Click += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnClicked", null);
                };
                return;
            }

            var grid = element as DataGrid;
            if (grid != null)
            {
                // ODCL Grid 的事件：OnSelChanged（选中行/单元格变化）、OnButtonClicked（单元格按钮）
                grid.SelectionChanged += delegate { host.RaiseEvent(key, "#OnSelChanged", null); };
                grid.MouseDoubleClick += delegate { host.RaiseEvent(key, "#OnDblClicked", null); };
                grid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate
                {
                    host.RaiseEvent(key, "#OnButtonClicked", null);
                }));
                return;
            }

            var tabs = element as TabControl;
            if (tabs != null)
            {
                // TabStrip 切页：ODCL 的 SelChanged；页内容控件仍按自己的 key 派发。
                tabs.SelectionChanged += delegate { host.RaiseEvent(key, "#OnSelChanged", null); };
                return;
            }

            var listView = element as ListView;
            if (listView != null)
            {
                listView.SelectionChanged += delegate { host.RaiseEvent(key, "#OnSelChanged", null); };
                listView.MouseDoubleClick += delegate { host.RaiseEvent(key, "#OnDblClicked", null); };
                listView.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(delegate
                {
                    host.RaiseEvent(key, "#OnColumnClick", null);
                }));
                return;
            }

            var tree = element as TreeView;
            if (tree != null)
            {
                tree.SelectedItemChanged += delegate { host.RaiseEvent(key, "#OnSelChanged", null); };
                tree.MouseDoubleClick += delegate { host.RaiseEvent(key, "#OnDblClicked", null); };
                // 节点点击：只有点到 TreeViewItem 才派发，空白区不触发。
                tree.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    TreeViewItem item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
                    if (item != null) host.RaiseEvent(key, "#OnNodeClicked", null);
                };
                tree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(delegate
                {
                    host.RaiseEvent(key, "#OnItemExpanded", null);
                }));
                tree.AddHandler(TreeViewItem.CollapsedEvent, new RoutedEventHandler(delegate
                {
                    // WPF 没有独立 Collapsed 的 ODCL 对等事件；用扩展名让 LISP 能区分，
                    // 标准 OnItemExpanded 仍只在展开时触发。
                    host.RaiseEvent(key, "#OnItemCollapsed", null);
                }));
                return;
            }

            var combo = element as ComboBox;
            if (combo != null)
            {
                combo.SelectionChanged += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnSelChanged", null);
                };
                combo.DropDownOpened += delegate { host.RaiseEvent(key, "#OnDropDown", null); };
                return;
            }

            var list = element as ListBox;
            if (list != null)
            {
                list.SelectionChanged += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnSelChanged", null);
                };
                list.MouseDoubleClick += delegate { host.RaiseEvent(key, "#OnDblClicked", null); };
                return;
            }

            var textBox = element as TextBox;
            if (textBox != null)
            {
                // 与 OpenDCL 的编辑事件语义对齐：输入内容变化就派发，不再等失焦。
                // FdclFormHost 对 #OnEditChanged 做了 60ms 尾部去抖，最终只回调一次，
                // 既不会每敲一个字塞一条 CAD 命令，也不会等到失焦才更新联动界面。
                textBox.TextChanged += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnEditChanged", null);
                };
                textBox.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) host.RaiseEvent(key, "#OnReturnPressed", null);
                };
                return;
            }

            var slider = element as Slider;
            if (slider != null)
            {
                slider.ValueChanged += delegate
                {
                    host.SyncValue(key);
                    host.RaiseEvent(key, "#OnChanged", null);
                };
                slider.PreviewMouseLeftButtonUp += delegate { host.RaiseEvent(key, "#OnScroll", null); };
            }
        }

        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null && !(node is T))
            {
                try { node = VisualTreeHelper.GetParent(node); }
                catch { return null; }
            }
            return node as T;
        }

        /// <summary>Splitter 拖动时调整前一个兄弟元素高度；StackPanel/Grid 两种容器都可用。</summary>
        private static void ResizePreviousSibling(Thumb splitter, double delta)
        {
            if (splitter == null || Math.Abs(delta) < 0.1) return;
            Panel parent;
            try { parent = VisualTreeHelper.GetParent(splitter) as Panel; }
            catch { return; }
            if (parent == null) return;
            int index = parent.Children.IndexOf(splitter);
            if (index <= 0) return;
            var previous = parent.Children[index - 1] as FrameworkElement;
            if (previous == null || previous.ActualHeight <= 0) return;
            double height = double.IsNaN(previous.Height) ? previous.ActualHeight : previous.Height;
            previous.Height = Math.Max(previous.MinHeight, height + delta);
        }

        /// <summary>
        /// 所有控件共用的 ODCL 事件。只给文件里真正配置了对应事件的控件挂回调，
        /// 避免一个普通表单的每个控件都往 CAD 命令队列里塞 MouseMove/KeyDown。
        /// 高频的 MouseMove/Size/Move 由 FdclFormHost 做 60ms 尾部去抖。
        /// </summary>
        private static void WireCommonEvents(FrameworkElement element, FdclControl control, string key, FdclFormHost host)
        {
            if (element == null || host == null) return;

            if (HasEvent(control, "OnMouseEntered"))
                element.MouseEnter += delegate { host.RaiseEvent(key, "#OnMouseEntered", null); };
            if (HasEvent(control, "OnMouseMovedOff"))
                element.MouseLeave += delegate { host.RaiseEvent(key, "#OnMouseMovedOff", null); };
            if (HasEvent(control, "OnMouseMove"))
                element.MouseMove += delegate { host.RaiseEvent(key, "#OnMouseMove", null); };
            if (HasEvent(control, "OnMouseDown") || HasEvent(control, "OnMouseDblClick"))
            {
                element.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (HasEvent(control, "OnMouseDown")) host.RaiseEvent(key, "#OnMouseDown", null);
                    if (e.ClickCount >= 2 && HasEvent(control, "OnMouseDblClick"))
                        host.RaiseEvent(key, "#OnMouseDblClick", null);
                };
            }
            if (HasEvent(control, "OnMouseUp"))
                element.PreviewMouseLeftButtonUp += delegate { host.RaiseEvent(key, "#OnMouseUp", null); };
            if (HasEvent(control, "OnRightClick") || HasEvent(control, "OnRightDblClick"))
            {
                element.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (HasEvent(control, "OnRightClick")) host.RaiseEvent(key, "#OnRightClick", null);
                    if (e.ClickCount >= 2 && HasEvent(control, "OnRightDblClick"))
                        host.RaiseEvent(key, "#OnRightDblClick", null);
                };
            }
            if (HasEvent(control, "OnMouseWheel"))
                element.PreviewMouseWheel += delegate { host.RaiseEvent(key, "#OnMouseWheel", null); };
            if (HasEvent(control, "OnSetFocus"))
                element.GotKeyboardFocus += delegate { host.RaiseEvent(key, "#OnSetFocus", null); };
            if (HasEvent(control, "OnKillFocus"))
                element.LostKeyboardFocus += delegate { host.RaiseEvent(key, "#OnKillFocus", null); };
            if (HasEvent(control, "OnKeyDown"))
                element.KeyDown += delegate { host.RaiseEvent(key, "#OnKeyDown", null); };
            if (HasEvent(control, "OnKeyUp"))
                element.KeyUp += delegate { host.RaiseEvent(key, "#OnKeyUp", null); };
            if (HasEvent(control, "OnScrolled"))
            {
                element.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate
                {
                    host.RaiseEvent(key, "#OnScrolled", null);
                }));
            }
            WireDragDrop(element, control, key, host);
        }

        /// <summary>
        /// ODCL 拖放事件。只对显式配置了 DragnDrop* 的控件挂拖动，
        /// 并且允许通过 DragnDropAllowBegin / DragnDropAllowDrop 属性关闭。
        /// 真正的 AutoCAD 图元写入不在 WPF 层做，Drop 时派发 ToAutoCAD 通知由扩展处理。
        /// </summary>
        private static void WireDragDrop(FrameworkElement element, FdclControl control, string key, FdclFormHost host)
        {
            bool begin = HasEvent(control, "OnDragnDropBegin");
            bool fromControl = HasEvent(control, "OnDragnDropFromControl");
            bool fromOther = HasEvent(control, "OnDragnDropFromOther");
            bool toCad = HasEvent(control, "OnDragnDropToAutoCAD");
            if (!begin && !fromControl && !fromOther && !toCad) return;

            bool allowBegin = Bool(control, true, "DragnDropAllowBegin", "EventOnDragnDropAllowBegin");
            bool allowDrop = Bool(control, true, "DragnDropAllowDrop", "EventOnDragnDropAllowDrop");
            Point origin = default(Point);
            bool armed = false;

            if (allowBegin && begin)
            {
                element.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    origin = e.GetPosition(element);
                    armed = true;
                };
                element.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
                {
                    if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
                    Point now = e.GetPosition(element);
                    if (Math.Abs(now.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance
                        && Math.Abs(now.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    armed = false;
                    host.SyncValue(key);
                    object value = host.ReadValue(key);
                    string text = value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
                    host.RaiseEvent(key, "#OnDragnDropBegin", text);
                    try
                    {
                        DragDrop.DoDragDrop(element, new DataObject(DataFormats.UnicodeText, text),
                                            DragDropEffects.Copy | DragDropEffects.Move);
                    }
                    catch (Exception ex) { FdclSession.Log("拖放启动失败：" + ex.Message); }
                };
            }

            if (allowDrop)
            {
                element.AllowDrop = true;
                element.DragOver += delegate(object sender, DragEventArgs e)
                {
                    e.Effects = e.Data.GetDataPresent(DataFormats.UnicodeText)
                        ? DragDropEffects.Copy | DragDropEffects.Move
                        : DragDropEffects.None;
                    e.Handled = true;
                };
                element.Drop += delegate(object sender, DragEventArgs e)
                {
                    string text = e.Data.GetDataPresent(DataFormats.UnicodeText)
                        ? Convert.ToString(e.Data.GetData(DataFormats.UnicodeText), CultureInfo.InvariantCulture)
                        : string.Empty;
                    if (fromControl) host.RaiseEvent(key, "#OnDragnDropFromControl", text);
                    if (fromOther) host.RaiseEvent(key, "#OnDragnDropFromOther", text);
                    if (toCad) host.RaiseEvent(key, "#OnDragnDropToAutoCAD", text);
                    e.Handled = true;
                };
            }
        }

        /// <summary>判断控件的模型上是否保存了某个事件（ODCL 的 EventOnXxx / fdcl 的 OnXxx）。</summary>
        internal static bool HasEvent(FdclControl control, string eventName)
        {
            if (control == null || string.IsNullOrEmpty(eventName)) return false;
            string name = eventName.TrimStart('#');
            if (!string.IsNullOrEmpty(control.GetText("Event" + name))) return true;
            if (!string.IsNullOrEmpty(control.GetText(name))) return true;
            string snake = "on_" + ToSnake(name);
            return !string.IsNullOrEmpty(control.GetText(snake));
        }

        private static string ToSnake(string name)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (i > 0 && char.IsUpper(c)) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>FDCL 专有：把控件主事件直接派发给指定 LISP 函数。</summary>
        private static void WireCustomEvent(FrameworkElement element, string handler, FdclFormHost host)
        {
            string key = element.Tag as string ?? string.Empty;
            Action fire = delegate
            {
                try
                {
                    FdclSession.DispatchEvent(handler, host.FullPath, null);
                }
                catch (Exception ex)
                {
                    FdclSession.Log("派发 " + handler + " 失败：" + ex.Message);
                }
            };

            var button = element as ButtonBase;
            if (button != null) { button.Click += delegate { fire(); }; return; }
            var selector = element as Selector;
            if (selector != null) { selector.SelectionChanged += delegate { fire(); }; return; }
            var textBox = element as TextBox;
            if (textBox != null) { textBox.LostFocus += delegate { fire(); }; return; }
            var slider = element as Slider;
            if (slider != null) { slider.PreviewMouseLeftButtonUp += delegate { fire(); }; return; }
        }

        // ---------------- 属性小工具 ----------------

        /// <summary>把 Items / List / Strings 属性灌进下拉框或列表框。</summary>
        private static void FillItems(FdclControl control, System.Windows.Controls.ItemsControl target)
        {
            FdclProperty prop = control.Get("Items") ?? control.Get("List") ?? control.Get("Strings");
            if (prop == null || prop.Value == null) return;
            string text = prop.Value as string;
            if (text != null)
            {
                // 大列表（几百项）逐项 Add 很慢：走批量灌入（BeginInit/EndInit），语义不变
                string[] parts = text.Split('\n');
                var items = new System.Collections.Generic.List<string>(parts.Length);
                foreach (string part in parts)
                {
                    if (part.Length > 0) items.Add(part);
                }
                FdclFormHost.FillItemsBulk(target, items, false);
                return;
            }
            var list = prop.Value as System.Collections.IEnumerable;
            if (list == null) return;
            foreach (object item in list)
            {
                if (item != null) target.Items.Add(item);
            }
        }

        private static string Text(FdclControl control, params string[] names)        {
            foreach (string name in names)
            {
                string v = control.GetText(name);
                if (!string.IsNullOrEmpty(v)) return v;
            }
            return null;
        }

        private static int Int(FdclControl control, string a, string b, int fallback)
        {
            double d = Real(control, a, b, fallback);
            return (int)Math.Round(d);
        }

        private static double Real(FdclControl control, string a, string b, double fallback)
        {
            double d = control.GetValue(a, double.MinValue);
            if (d != double.MinValue) return d;
            d = control.GetValue(b, double.MinValue);
            return d != double.MinValue ? d : fallback;
        }

        private static double Real(FdclControl control, string a, double fallback)
        {
            return control.GetValue(a, fallback);
        }

        private static bool Bool(FdclControl control, bool fallback, params string[] names)
        {
            foreach (string name in names)
            {
                string v = control.GetText(name);
                if (string.IsNullOrEmpty(v)) continue;
                v = v.Trim().ToUpperInvariant();
                if (v == "1" || v == "TRUE" || v == "T" || v == "YES") return true;
                if (v == "0" || v == "FALSE" || v == "NIL") return false;
            }
            return fallback;
        }

        private static bool IsTrue(FdclControl control, string name)
        {
            string v = control.GetText(name);
            return !string.IsNullOrEmpty(v) && v != "0";
        }

        private static Orientation OrientationOf(FdclControl control)
        {
            string orientation = control.GetText("Orientation");
            if (!string.IsNullOrEmpty(orientation)
                && orientation.StartsWith("H", StringComparison.OrdinalIgnoreCase))
                return Orientation.Horizontal;
            return Orientation.Vertical;
        }

        private static bool ParseToggleValue(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            value = value.Trim().ToUpperInvariant();
            return value == "1" || value == "T" || value == "TRUE" || value == "YES";
        }

        public static Brush ParseBrush(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            text = text.Trim();

            // "R,G,B"
            if (text.IndexOf(',') > 0)
            {
                string[] parts = text.Split(',');
                if (parts.Length >= 3)
                {
                    byte r, g, b;
                    if (byte.TryParse(parts[0].Trim(), out r)
                        && byte.TryParse(parts[1].Trim(), out g)
                        && byte.TryParse(parts[2].Trim(), out b))
                        return FdclTheme.CachedBrush(Color.FromRgb(r, g, b));
                }
            }

            if (text.StartsWith("#"))
            {
                try
                {
                    object converted = ColorConverter.ConvertFromString(text);
                    if (converted is Color color) return FdclTheme.CachedBrush(color);
                }
                catch { }
            }

            // DCL 的整数颜色是 Windows COLORREF：0x00BBGGRR
            int numeric;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric))
            {
                int value = numeric & 0xFFFFFF;
                byte r = (byte)(value & 0xFF);
                byte g = (byte)((value >> 8) & 0xFF);
                byte b = (byte)((value >> 16) & 0xFF);
                return FdclTheme.CachedBrush(Color.FromRgb(r, g, b));
            }

            try
            {
                object converted = ColorConverter.ConvertFromString(text);
                if (converted is Color color) return FdclTheme.CachedBrush(color);
            }
            catch { }
            return null;
        }
    }
}
