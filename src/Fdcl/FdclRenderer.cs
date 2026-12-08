using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 渲染选项。
    /// </summary>
    public sealed class FdclRenderOptions
    {
        public bool Interactive = true;
        public FdclControl Selected;
        public Action<FdclControl> OnSelect;
        public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Action<FdclControl, string> OnEvent;
        /// <summary>是否使用 HandyControl 控件（false 则用原生 WPF 控件）。</summary>
        public bool UseHandyControl = true;
    }

    /// <summary>
    /// Fdcl → WPF 视觉树渲染器。
    /// 优先使用 HandyControl.dll 的控件实现（hc:Button, hc:TextBox, hc:DataGrid 等）。
    /// 通过反射创建 HandyControl 控件，避免硬引用特定版本的 API。
    /// </summary>
    public static class FdclRenderer
    {
        /// <summary>设计器专用：元素 → 它对应的 FdclControl，用于画布上点选/命中测试。</summary>
        public static readonly DependencyProperty DesignerControlProperty =
            DependencyProperty.RegisterAttached("DesignerControl", typeof(object), typeof(FdclRenderer),
                new PropertyMetadata(null));

        public static void SetDesignerControl(DependencyObject element, object value)
        {
            if (element != null) element.SetValue(DesignerControlProperty, value);
        }

        public static FdclControl GetDesignerControl(DependencyObject element)
        {
            return element == null ? null : element.GetValue(DesignerControlProperty) as FdclControl;
        }

        /// <summary>
        /// 把 FdclControl 渲染为 WPF FrameworkElement。
        /// </summary>
        public static FrameworkElement Render(FdclControl control, FdclRenderOptions opt)
        {
            if (control == null) return null;
            FrameworkElement element = CreateControl(control, opt);
            if (element != null)
            {
                ApplyProperties(element, control);
                SetDesignerControl(element, control);
                if (!string.IsNullOrEmpty(control.Key))
                    element.Tag = control.Key;
                if (control.IsContainer)
                {
                    Panel panel = element as Panel;
                    if (panel != null)
                    {
                        // 子控件带 Left/Top 时改成绝对定位画布，和运行时 FdclUiBuilder 一致
                        Panel target = panel;
                        bool absolute = HasAnyBounds(control);
                        if (absolute && !(panel is Canvas))
                        {
                            var canvas = new Canvas { ClipToBounds = false };
                            panel.Children.Add(canvas);
                            target = canvas;
                        }
                        foreach (FdclControl child in control.Children)
                        {
                            FrameworkElement childEl = Render(child, opt);
                            if (childEl != null)
                            {
                                target.Children.Add(childEl);
                                if (target is Canvas)
                                {
                                    Canvas.SetLeft(childEl, Bounds(child, "Left", "left", "X"));
                                    Canvas.SetTop(childEl, Bounds(child, "Top", "top", "Y"));
                                }
                            }
                        }
                    }
                    ItemsControl items = element as ItemsControl;
                    if (items != null && panel == null)
                    {
                        foreach (FdclControl child in control.Children)
                        {
                            FrameworkElement childEl = Render(child, opt);
                            if (childEl != null) items.Items.Add(childEl);
                        }
                    }
                    TabControl tabCtrl = element as TabControl;
                    if (tabCtrl != null && panel == null)
                    {
                        foreach (FdclControl child in control.Children)
                        {
                            FrameworkElement childEl = Render(child, opt);
                            if (childEl is TabItem tabItem) tabCtrl.Items.Add(tabItem);
                        }
                    }
                }
            }
            return element;
        }

        /// <summary>
        /// 创建 WPF 控件，优先使用 HandyControl。
        /// 通过反射尝试创建 HandyControl 版本，失败则回退到 WPF 原生控件。
        /// </summary>
        private static FrameworkElement CreateControl(FdclControl control, FdclRenderOptions opt)
        {
            Type hcType = null;
            if (opt.UseHandyControl)
            {
                hcType = TryGetHandyControlType(control.Type);
            }
            return hcType != null
                ? (FrameworkElement)Activator.CreateInstance(hcType)
                : CreateWpfControl(control.Type);
        }

        /// <summary>尝试获取 HandyControl 控件类型（反射，不硬编码命名空间）。</summary>
        private static Type TryGetHandyControlType(FdclControlType type)
        {
            string typeName = GetHandyControlTypeName(type);
            if (typeName == null) return null;
            try
            {
                return Type.GetType("HandyControl.Controls." + typeName + ", HandyControl");
            }
            catch { return null; }
        }

        /// <summary>HandyControl 控件类型名映射。</summary>
        private static string GetHandyControlTypeName(FdclControlType type)
        {
            switch (type)
            {
                case FdclControlType.Button: return "Button";
                case FdclControlType.TextBox: return "TextBox";
                case FdclControlType.ComboBox: return "ComboBox";
                case FdclControlType.CheckBox: return "CheckBox";
                case FdclControlType.RadioButton: return "RadioButton";
                case FdclControlType.ListBox: return "ListBox";
                case FdclControlType.TabControl: return "TabControl";
                case FdclControlType.TabItem: return "TabItem";
                case FdclControlType.Label: return "TextBlock";
                case FdclControlType.Slider: return "Slider";
                case FdclControlType.ProgressBar: return "ProgressBar";
                case FdclControlType.DatePicker: return "DatePicker";
                case FdclControlType.TimePicker: return "TimePicker";
                case FdclControlType.Rating: return "Rate";
                case FdclControlType.ColorPicker: return "ColorPicker";
                case FdclControlType.PropertyGrid: return "PropertyGrid";
                case FdclControlType.Badge: return "Badge";
                case FdclControlType.Card: return "Card";
                case FdclControlType.Transfer: return "Transfer";
                case FdclControlType.StepBar: return "StepBar";
                case FdclControlType.TimeLine: return "Timeline";
                case FdclControlType.ToggleButton: return "ToggleButton";
                case FdclControlType.Image: return "Image";
                case FdclControlType.ScrollViewer: return "ScrollViewer";
                case FdclControlType.Expander: return "Expander";
                case FdclControlType.ToolBar: return "ToolBar";
                case FdclControlType.GroupBox: return "GroupBox";
                default: return null;
            }
        }

        /// <summary>创建 WPF 原生控件（HandyControl 不可用时的回退）。</summary>
        private static FrameworkElement CreateWpfControl(FdclControlType type)
        {
            switch (type)
            {
                case FdclControlType.Dialog: return new Grid();
                case FdclControlType.Grid: return new Grid();
                case FdclControlType.StackPanel: return new StackPanel();
                case FdclControlType.TabControl: return new TabControl();
                case FdclControlType.TabItem: return new TabItem();
                case FdclControlType.GroupBox: return new GroupBox();
                case FdclControlType.Expander: return new Expander();
                case FdclControlType.ScrollViewer: return new ScrollViewer();
                case FdclControlType.TextBox: return new TextBox();
                case FdclControlType.NumericBox: return new TextBox();
                case FdclControlType.PasswordBox: return new PasswordBox();
                case FdclControlType.RichTextBox: return new RichTextBox();
                case FdclControlType.ComboBox: return new ComboBox();
                case FdclControlType.CheckBox: return new CheckBox();
                case FdclControlType.RadioButton: return new RadioButton();
                case FdclControlType.ToggleButton: return new ToggleButton();
                case FdclControlType.ListBox: return new ListBox();
                case FdclControlType.ListView: return new ListView();
                case FdclControlType.TreeView: return new TreeView();
                case FdclControlType.DataGrid: return new DataGrid();
                case FdclControlType.Button: return new Button();
                case FdclControlType.ImageButton: return new Button();
                case FdclControlType.LinkButton: return new TextBlock();
                case FdclControlType.Slider: return new Slider();
                case FdclControlType.ProgressBar: return new ProgressBar();
                case FdclControlType.DatePicker: return new DatePicker();
                case FdclControlType.Calendar: return new Calendar();
                case FdclControlType.Label: return new Label();
                case FdclControlType.TextBlock: return new TextBlock();
                case FdclControlType.Image: return new Image();
                case FdclControlType.Separator: return new Separator();
                case FdclControlType.Spacer: return new Border();
                case FdclControlType.ColorPicker: return CreateColorPickerFallback();
                case FdclControlType.FilePicker: return CreateFilePickerFallback();
                case FdclControlType.FontPicker: return CreateFontPickerFallback();
                case FdclControlType.Canvas: return new Canvas();
                case FdclControlType.Menu: return new Menu();
                case FdclControlType.ContextMenu: return new Border
                {
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(4, 2, 4, 2),
                    Child = new TextBlock { Text = "上下文菜单（运行时挂到父控件）", FontSize = 11, Opacity = 0.7 }
                };
                case FdclControlType.WebBrowser: return new WebBrowser();
                case FdclControlType.ToolBar: return new ToolBar();
                case FdclControlType.AutoCompleteBox: return new ComboBox { IsEditable = true, IsTextSearchEnabled = true };
                case FdclControlType.CheckedListBox: return new ListBox();
                case FdclControlType.SplitButton: return new Button { Content = "操作 ▾" };
                case FdclControlType.Hyperlink: return CreateHyperlink();
                case FdclControlType.FolderPicker: return CreateFolderPicker();
                case FdclControlType.StatusBar: return CreateStatusBar();
                case FdclControlType.ImageIcon: return new Image { Stretch = System.Windows.Media.Stretch.Uniform };
                case FdclControlType.Card: return CreateCard();
                case FdclControlType.TimePicker: return new ComboBox { IsEditable = true };
                case FdclControlType.Rating: return new TextBlock { Text = "★★★★★" };
                case FdclControlType.Badge:
                case FdclControlType.Badge2:
                case FdclControlType.Shield: return CreateBadge();
                case FdclControlType.Transfer: return CreateTransfer();
                case FdclControlType.StepBar: return CreateStepBar();
                case FdclControlType.TimeLine: return new TextBlock { Text = "● 节点1\r\n● 节点2" };
                case FdclControlType.OkOnly: return CreateButtonRow("确定", null, null);
                case FdclControlType.OkCancel: return CreateButtonRow("确定", "取消", null);
                case FdclControlType.OkCancelHelp: return CreateButtonRow("确定", "取消", "帮助");
                case FdclControlType.OkCancelError: return CreateButtonRow("确定", "取消", null);
                case FdclControlType.PropertyGrid:
                    // 尝试 HandyControl PropertyGrid
                    Type pgType = Type.GetType("HandyControl.Controls.PropertyGrid, HandyControl");
                    if (pgType != null) return (FrameworkElement)Activator.CreateInstance(pgType);
                    return new Label { Content = "[PropertyGrid 需要 HandyControl]" };
                default: return new Label { Content = "[" + type + "]" };
            }
        }

        /// <summary>任一子控件带 Left/Top 就按绝对定位排版（和 OpenDCL 存储方式一致）。</summary>
        private static FrameworkElement CreateHyperlink()
        {
            return new TextBlock
            {
                Text = "链接",
                Foreground = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)),
                TextDecorations = TextDecorations.Underline,
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static FrameworkElement CreateFolderPicker()
        {
            var grid = new Grid { MinWidth = 160, MinHeight = 26 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var box = new TextBox { MinWidth = 100, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            var btn = new Button { Content = "…", MinWidth = 28, Padding = new Thickness(4, 1, 4, 1) };
            Grid.SetColumn(box, 0);
            Grid.SetColumn(btn, 1);
            grid.Children.Add(box);
            grid.Children.Add(btn);
            return grid;
        }

        private static FrameworkElement CreateStatusBar()
        {
            var border = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(6, 3, 6, 3),
                Child = new TextBlock { Text = "就绪", FontSize = 12, Opacity = 0.85 }
            };
            border.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            return border;
        }

        private static FrameworkElement CreateCard()
        {
            var stack = new StackPanel { Margin = new Thickness(2) };
            stack.Children.Add(new TextBlock
            {
                Text = "卡片",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 0, 2, 4)
            });
            var border = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Child = stack
            };
            // 容器子项由 Render 追加到 border.Child 的 StackPanel 上；这里返回 Border 时
            // Render 走不到 Panel 分支，所以直接用 StackPanel 作为根并只做视觉外框
            stack.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "IdeBorderBrush");
            return stack;
        }

        private static FrameworkElement CreateBadge()
        {
            var text = new TextBlock { Text = "99+", FontSize = 10, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            return new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1, 6, 1),
                Child = text,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static FrameworkElement CreateTransfer()
        {
            var grid = new Grid { MinWidth = 260, MinHeight = 100 };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new ListBox { Margin = new Thickness(0, 0, 4, 0) };
            var right = new ListBox { Margin = new Thickness(4, 0, 0, 0) };
            var mid = new TextBlock { Text = "→\r\n←", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2) };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(mid, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(mid);
            grid.Children.Add(right);
            return grid;
        }

        private static FrameworkElement CreateStepBar()
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 1; i <= 3; i++)
            {
                bar.Children.Add(new TextBlock
                {
                    Text = (i > 1 ? "  →  " : string.Empty) + i + ". 步骤" + i,
                    Margin = new Thickness(2, 4, 2, 4),
                    FontSize = 12
                });
            }
            return bar;
        }

        private static FrameworkElement CreateButtonRow(string accept, string cancel, string help)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };
            if (!string.IsNullOrEmpty(accept))
                row.Children.Add(new Button { Content = accept, MinWidth = 72, Margin = new Thickness(3), IsDefault = true });
            if (!string.IsNullOrEmpty(cancel))
                row.Children.Add(new Button { Content = cancel, MinWidth = 72, Margin = new Thickness(3), IsCancel = true });
            if (!string.IsNullOrEmpty(help))
                row.Children.Add(new Button { Content = help, MinWidth = 72, Margin = new Thickness(3) });
            return row;
        }

        private static bool HasAnyBounds(FdclControl control)
        {
            if (control == null) return false;
            foreach (FdclControl child in control.Children)
            {
                if (child.Get("Left") != null || child.Get("left") != null
                    || child.Get("Top") != null || child.Get("top") != null
                    || child.Get("X") != null || child.Get("Y") != null) return true;
            }
            return false;
        }

        private static double Bounds(FdclControl control, params string[] names)
        {
            foreach (string name in names)
            {
                FdclProperty p = control.Get(name);
                if (p == null || p.Value == null) continue;
                double d;
                if (double.TryParse(Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture),
                                    System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
            }
            return 0.0;
        }

        /// <summary>应用 FdclControl 属性到 WPF 控件。</summary>
        private static void ApplyProperties(FrameworkElement element, FdclControl control)
        {
            foreach (FdclProperty p in control.Properties)
            {
                try { ApplyProperty(element, NormalizePropertyName(p.Name), p.Value); }
                catch { }
            }
            // 默认尺寸
            if (control.GetValue("Width", 0.0) <= 0 && !control.IsContainer)
                element.MinWidth = 40;
            FillItems(element, control);
        }

        /// <summary>把 Items 属性灌进下拉/列表；勾选列表的每一项带一个 CheckBox。</summary>
        private static void FillItems(FrameworkElement element, FdclControl control)
        {
            string items = control.GetText("Items") ?? control.GetText("items");
            if (string.IsNullOrEmpty(items)) return;
            string[] parts = items.Split(new[] { '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            bool check = control.Type == FdclControlType.CheckedListBox;
            if (element is ComboBox combo)
            {
                foreach (string part in parts)
                {
                    string text = part.Trim();
                    if (text.Length > 0) combo.Items.Add(text);
                }
                int index = control.GetValue("SelectedIndex", 0);
                if (combo.Items.Count > 0 && index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
            }
            else if (element is ListBox list)
            {
                foreach (string part in parts)
                {
                    string text = part.Trim();
                    if (text.Length == 0) continue;
                    list.Items.Add(check
                        ? (object)new CheckBox { Content = text, Margin = new Thickness(2, 1, 2, 1) }
                        : text);
                }
            }
        }

        /// <summary>
        /// 把 DCL / OpenDCL 的属性别名归一到 Fdcl 的 PascalCase 名称，
        /// 使 .dcl / .odcl 转换来的小写属性也能正确渲染。
        /// </summary>
        private static string NormalizePropertyName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string n = name.Trim().Replace('-', '_');
            switch (n.ToLowerInvariant())
            {
                case "width": return "Width";
                case "height": return "Height";
                case "min_width": return "MinWidth";
                case "min_height": return "MinHeight";
                case "max_width": return "MaxWidth";
                case "max_height": return "MaxHeight";
                case "margin": return "Margin";
                case "padding": return "Padding";
                case "enabled":
                case "is_enabled": return "IsEnabled";
                case "visible": return "Visible";
                case "visibility": return "Visibility";
                case "tooltip": return "ToolTip";
                case "label":
                case "caption":
                case "content": return "Content";
                case "text": return "Text";
                case "value": return "Value";
                case "title":
                case "header": return "Header";
                case "background":
                case "background_color":
                case "color": return "Background";
                case "foreground":
                case "fore_color":
                case "text_color": return "Foreground";
                case "font_size": return "FontSize";
                case "font_weight": return "FontWeight";
                case "horizontal_alignment":
                case "alignment": return "HorizontalAlignment";
                case "vertical_alignment": return "VerticalAlignment";
                case "checked":
                case "is_checked": return "IsChecked";
                case "minimum": return "Minimum";
                case "maximum": return "Maximum";
                case "orientation": return "Orientation";
                case "opacity": return "Opacity";
                case "edit_limit":
                case "max_length": return "MaxLength";
                default: return name;
            }
        }

        /// <summary>把 Fdcl 属性名映射到 WPF 依赖属性。</summary>
        private static void ApplyProperty(FrameworkElement element, string name, object value)
        {
            if (element == null || string.IsNullOrEmpty(name) || value == null) return;
            string s = value.ToString();
            switch (name)
            {
                case "Width": if (double.TryParse(s, out double w)) element.Width = w; break;
                case "Height": if (double.TryParse(s, out double h)) element.Height = h; break;
                case "MinWidth": if (double.TryParse(s, out double mw)) element.MinWidth = mw; break;
                case "MinHeight": if (double.TryParse(s, out double mh)) element.MinHeight = mh; break;
                case "Margin": element.Margin = ParseThickness(s); break;
                case "Padding": if (element is Control ctrl) ctrl.Padding = ParseThickness(s); break;
                case "IsEnabled": element.IsEnabled = ParseBool(s); break;
                case "Visibility": element.Visibility = ParseBool(s) ? Visibility.Visible : Visibility.Collapsed; break;
                case "Visible": element.Visibility = ParseBool(s) ? Visibility.Visible : Visibility.Collapsed; break;
                case "Opacity": if (double.TryParse(s, out double op)) element.Opacity = Math.Max(0, Math.Min(1, op)); break;
                case "MaxLength":
                    if (element is TextBox mlt) mlt.MaxLength = int.TryParse(s, out int ml) ? ml : 0;
                    else if (element is PasswordBox mpb) mpb.MaxLength = int.TryParse(s, out int ml2) ? ml2 : 0;
                    break;
                case "ToolTip": element.ToolTip = s; break;
                case "Content": SetContent(element, s); break;
                case "Text": SetText(element, s); break;
                case "Header": SetHeader(element, s); break;
                case "Title": SetHeader(element, s); break;
                case "Background":
                    if (element is Control bgCtrl) bgCtrl.Background = ParseBrush(s);
                    else if (element is Panel bgPanel) bgPanel.Background = ParseBrush(s);
                    else if (element is Border bgBorder) bgBorder.Background = ParseBrush(s);
                    break;
                case "Foreground":
                    if (element is Control fgCtrl) fgCtrl.Foreground = ParseBrush(s);
                    else if (element is TextBlock fgTb) fgTb.Foreground = ParseBrush(s);
                    break;
                case "FontSize": if (double.TryParse(s, out double fs)) element.SetValue(Control.FontSizeProperty, fs); break;
                case "FontWeight": if (element is Control fc) fc.FontWeight = s == "Bold" ? FontWeights.Bold : FontWeights.Normal; break;
                case "HorizontalAlignment": element.HorizontalAlignment = ParseHAlign(s); break;
                case "VerticalAlignment": element.VerticalAlignment = ParseVAlign(s); break;
                case "IsChecked": if (element is ToggleButton tb) tb.IsChecked = ParseBool(s); break;
                case "Value": SetValue(element, s); break;
                case "Minimum": if (element is RangeBase rb) rb.Minimum = double.TryParse(s, out double min) ? min : 0; break;
                case "Maximum": if (element is RangeBase rb2) rb2.Maximum = double.TryParse(s, out double max) ? max : 100; break;
                case "Orientation": if (element is Slider sl) sl.Orientation = s == "Vertical" ? Orientation.Vertical : Orientation.Horizontal; break;
                case "PasswordChar":
                    if (element is PasswordBox pb && !string.IsNullOrEmpty(s)) pb.PasswordChar = s[0];
                    break;
                case "IsReadOnly":
                case "ReadOnly":
                    if (element is TextBox roBox) roBox.IsReadOnly = ParseBool(s);
                    break;
                case "TextAlignment":
                case "TextAlignment2":
                    if (element is TextBox taBox) taBox.TextAlignment = ParseHAlign(s) == HorizontalAlignment.Right ? TextAlignment.Right
                        : ParseHAlign(s) == HorizontalAlignment.Center ? TextAlignment.Center : TextAlignment.Left;
                    break;
                case "IsDefault": if (element is Button defBtn) defBtn.IsDefault = ParseBool(s); break;
                case "IsCancel": if (element is Button cancelBtn) cancelBtn.IsCancel = ParseBool(s); break;
                case "SelectedIndex":
                    if (element is ComboBox selCombo && int.TryParse(s, out int ci) && ci >= 0 && ci < selCombo.Items.Count) selCombo.SelectedIndex = ci;
                    else if (element is ListBox selList && int.TryParse(s, out int li) && li >= 0 && li < selList.Items.Count) selList.SelectedIndex = li;
                    break;
                case "SelectedDate":
                    if (element is DatePicker dp && !string.IsNullOrEmpty(s) && DateTime.TryParse(s, out DateTime day)) dp.SelectedDate = day;
                    break;
                case "Source":
                    if (element is Image srcImage && !string.IsNullOrEmpty(s))
                    {
                        try { srcImage.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(s, UriKind.RelativeOrAbsolute)); }
                        catch { }
                    }
                    break;
                case "Url":
                    if (element is WebBrowser browser && !string.IsNullOrEmpty(s))
                    {
                        try { browser.Navigate(s); } catch { }
                    }
                    break;
                case "TextWrapping":
                    if (element is TextBlock wrapBlock) wrapBlock.TextWrapping = s == "Wrap" ? TextWrapping.Wrap : TextWrapping.NoWrap;
                    break;
                case "IsSelected":
                    if (element is TabItem tabItem) tabItem.IsSelected = ParseBool(s);
                    break;
                case "IsThreeState":
                    if (element is System.Windows.Controls.Primitives.ToggleButton threeTb) threeTb.IsThreeState = ParseBool(s);
                    break;
                case "AcceptsTab":
                    if (element is TextBox tabBox) tabBox.AcceptsTab = ParseBool(s);
                    break;
                case "CornerRadius":
                    if (element is Border radiusBorder && double.TryParse(s, out double cr))
                        radiusBorder.CornerRadius = new CornerRadius(cr);
                    break;
                case "ScrollBars":
                    if (element is ScrollViewer svScroll)
                        svScroll.VerticalScrollBarVisibility = ParseBool(s) ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
                    break;
            }
        }

        // --- 属性解析辅助 ---

        private static void SetContent(FrameworkElement el, string s)
        {
            if (el is ContentControl cc) cc.Content = s;
            else if (el is TextBlock tb) tb.Text = s;
        }

        private static void SetText(FrameworkElement el, string s)
        {
            if (el is TextBox tb) tb.Text = s;
            else if (el is TextBlock tbk) tbk.Text = s;
            else SetContent(el, s);
        }

        private static void SetHeader(FrameworkElement el, string s)
        {
            if (el is GroupBox gb) gb.Header = s;
            else if (el is Expander ex) ex.Header = s;
            else if (el is TabItem ti) ti.Header = s;
            else SetContent(el, s);
        }

        private static void SetValue(FrameworkElement el, string s)
        {
            if (el is RangeBase rb && double.TryParse(s, out double d)) rb.Value = d;
            else if (el is TextBox tb) tb.Text = s;
        }

        private static bool ParseBool(string s) =>
            string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1" || s == "yes";

        private static Thickness ParseThickness(string s)
        {
            if (string.IsNullOrEmpty(s)) return new Thickness(0);
            var parts = s.Split(',');
            if (parts.Length == 1 && double.TryParse(parts[0], out double a)) return new Thickness(a);
            if (parts.Length == 4 &&
                double.TryParse(parts[0], out double l) &&
                double.TryParse(parts[1], out double t) &&
                double.TryParse(parts[2], out double r) &&
                double.TryParse(parts[3], out double b))
                return new Thickness(l, t, r, b);
            return new Thickness(0);
        }

        private static Brush ParseBrush(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.StartsWith("#"))
            {
                try
                {
                    string hex = s.Substring(1);
                    byte a = hex.Length >= 8 ? Convert.ToByte(hex.Substring(0, 2), 16) : (byte)255;
                    int offset = hex.Length >= 8 ? 2 : 0;
                    byte r = Convert.ToByte(hex.Substring(offset, 2), 16);
                    byte g = Convert.ToByte(hex.Substring(offset + 2, 2), 16);
                    byte b = Convert.ToByte(hex.Substring(offset + 4, 2), 16);
                    return new SolidColorBrush(Color.FromArgb(a, r, g, b));
                }
                catch { }
            }
            try
            {
                object color = ColorConverter.ConvertFromString(s);
                if (color is Color c) return new SolidColorBrush(c);
            }
            catch { }
            return null;
        }

        private static HorizontalAlignment ParseHAlign(string s) =>
            string.Equals(s, "Center", StringComparison.OrdinalIgnoreCase) ? HorizontalAlignment.Center :
            string.Equals(s, "Right", StringComparison.OrdinalIgnoreCase) ? HorizontalAlignment.Right :
            string.Equals(s, "Stretch", StringComparison.OrdinalIgnoreCase) ? HorizontalAlignment.Stretch :
            HorizontalAlignment.Left;

        private static VerticalAlignment ParseVAlign(string s) =>
            string.Equals(s, "Center", StringComparison.OrdinalIgnoreCase) ? VerticalAlignment.Center :
            string.Equals(s, "Bottom", StringComparison.OrdinalIgnoreCase) ? VerticalAlignment.Bottom :
            string.Equals(s, "Stretch", StringComparison.OrdinalIgnoreCase) ? VerticalAlignment.Stretch :
            VerticalAlignment.Top;

        // --- HandyControl 不可用时的回退控件 ---

        private static FrameworkElement CreateColorPickerFallback()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var preview = new Rectangle { Width = 28, Height = 22, Stroke = Brushes.Gray, Fill = Brushes.White };
            var btn = new Button { Content = "…", Width = 24, Height = 22, Margin = new Thickness(2, 0, 0, 0) };
            panel.Children.Add(preview);
            panel.Children.Add(btn);
            return panel;
        }

        private static FrameworkElement CreateFilePickerFallback()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var box = new TextBox { MinWidth = 120 };
            var btn = new Button { Content = "浏览…", Margin = new Thickness(2, 0, 0, 0) };
            btn.Click += (s, e) =>
            {
                var ofd = new Microsoft.Win32.OpenFileDialog();
                if (ofd.ShowDialog() == true) box.Text = ofd.FileName;
            };
            panel.Children.Add(box);
            panel.Children.Add(btn);
            return panel;
        }

        private static FrameworkElement CreateFontPickerFallback()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var box = new TextBox { MinWidth = 100, Text = "微软雅黑,12" };
            var btn = new Button { Content = "Aa", Margin = new Thickness(2, 0, 0, 0) };
            panel.Children.Add(box);
            panel.Children.Add(btn);
            return panel;
        }
    }
}
