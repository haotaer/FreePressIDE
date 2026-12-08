using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace FreePressIde.Dcl
{
    /// <summary>渲染参数（设计器要把控件"冻住"以便点击选中，预览要可交互）。</summary>
    public sealed class DclRenderOptions
    {
        public double Scale = 1.0;
        /// <summary>true：控件可交互（输入、勾选、点击触发事件）；false：整块不可点，只用于设计态选中。</summary>
        public bool Interactive = true;
        public DclTile Selected;
        public Action<DclTile> OnSelect;
        /// <summary>控件取值表（key → 当前值），预览时会随输入实时更新。</summary>
        public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>交互回调：瓦片 + 事件名（click / change / select）。</summary>
        public Action<DclTile, string> OnEvent;
    }

    /// <summary>
    /// DCL → WPF 视觉树。
    ///
    /// 尺寸单位换算：DCL 的 width/height/edit_width 都是"字符宽/行高"，
    /// 这里按 7.4px/字符、18px/行 折算，缩放只作用于视觉尺寸，不改 DCL 源码。
    /// 每个瓦片外面套一层固定 2px 的透明 Border：选中时只改画刷不改厚度，
    /// 避免"点一下控件就位移 1px"这种抖动。
    /// </summary>
    public static class DclRenderer
    {
        private static readonly Brush FaceBrush = Freeze(Color.FromRgb(0xF0, 0xF0, 0xF0));
        private static readonly Brush FaceDarkBrush = Freeze(Color.FromRgb(0xE4, 0xE4, 0xE4));
        private static readonly Brush EdgeDarkBrush = Freeze(Color.FromRgb(0x70, 0x70, 0x70));
        private static readonly Brush EdgeLightBrush = Freeze(Color.FromRgb(0xA0, 0xA0, 0xA0));
        private static readonly Brush WhiteBrush = Freeze(Colors.White);
        private static readonly Brush TextBrush = Freeze(Color.FromRgb(0x1A, 0x1A, 0x1A));
        private static readonly Brush DimTextBrush = Freeze(Color.FromRgb(0x77, 0x77, 0x77));
        private static readonly Brush AccentBrush = Freeze(Color.FromRgb(0x0A, 0x84, 0xFF));
        private static readonly Brush HoverBrush = Freeze(Color.FromRgb(0x9C, 0xC8, 0xFF));
        private static readonly Brush TransparentBrush = Brushes.Transparent;

        private static Brush Freeze(Color color)
        {
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private sealed class Ctx
        {
            public DclRenderOptions Opt;
            public double Scale;
            public int RadioGroupSeed;

            public double CharW { get { return 7.4 * Scale; } }
            public double CharH { get { return 18.0 * Scale; } }
            public double Gap { get { return 4.0 * Scale; } }
            public double Pad { get { return 6.0 * Scale; } }
            public double FontSize { get { return 12.0 * Scale; } }

            public double Chars(int count, double fallbackChars)
            {
                double chars = count > 0 ? count : fallbackChars;
                return Math.Max(12 * Scale, chars * CharW);
            }
        }

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        public static FrameworkElement Render(DclTile dialog, DclRenderOptions options)
        {
            if (dialog == null)
            {
                return new Border
                {
                    Background = FaceBrush,
                    Padding = new Thickness(12),
                    Child = new TextBlock { Text = "（没有可渲染的 dialog）", Foreground = DimTextBrush }
                };
            }
            if (options == null)
            {
                options = new DclRenderOptions();
            }
            Ctx ctx = new Ctx { Opt = options, Scale = options.Scale <= 0 ? 1.0 : options.Scale };

            // 对话框外壳：标题栏 + 内容区
            Grid frame = new Grid { Background = FaceBrush };
            frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            string title = dialog.Get("label");
            if (string.IsNullOrEmpty(title))
            {
                title = string.IsNullOrEmpty(dialog.Name) ? "dialog" : dialog.Name;
            }

            Border titleBar = new Border
            {
                Background = Freeze(Color.FromRgb(0xF7, 0xF7, 0xF7)),
                BorderBrush = Freeze(Color.FromRgb(0xD8, 0xD8, 0xD8)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(ctx.Pad + 2, ctx.Pad - 2, ctx.Pad + 2, ctx.Pad - 2),
                Tag = dialog,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            DockPanel titleDock = new DockPanel { LastChildFill = true };
            TextBlock close = new TextBlock
            {
                Text = "✕",
                Foreground = DimTextBrush,
                FontSize = ctx.FontSize,
                Margin = new Thickness(ctx.Gap * 2, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(close, Dock.Right);
            titleDock.Children.Add(close);
            TextBlock titleText = new TextBlock
            {
                Text = title,
                FontSize = ctx.FontSize + 0.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleDock.Children.Add(titleText);
            titleBar.Child = titleDock;
            // 点标题栏选中 dialog 本身（这样就能编辑 label 属性了）
            titleBar.MouseLeftButtonDown += (s, e) =>
            {
                if (options.OnSelect != null)
                {
                    options.OnSelect(dialog);
                    e.Handled = true;
                }
            };
            Grid.SetRow(titleBar, 0);
            frame.Children.Add(titleBar);

            FrameworkElement body = BuildChildrenHost(dialog, ctx, string.Empty);
            Border bodyHost = new Border { Padding = new Thickness(ctx.Pad), Child = body };
            Grid.SetRow(bodyHost, 1);
            frame.Children.Add(bodyHost);

            Border outer = new Border
            {
                Background = FaceBrush,
                BorderBrush = EdgeDarkBrush,
                BorderThickness = new Thickness(1),
                Child = frame,
                Tag = dialog,
                MinWidth = ctx.Chars(dialog.GetInt("width", 0), 0) + ctx.Pad * 2
            };
            return AttachTile(outer, dialog, ctx);
        }

        // ------------------------------------------------------------------
        // 瓦片分派
        // ------------------------------------------------------------------

        private static FrameworkElement RenderTile(DclTile tile, Ctx ctx, string radioGroup)
        {
            FrameworkElement body;
            try
            {
                body = BuildBody(tile, ctx, radioGroup);
            }
            catch (Exception ex)
            {
                body = new TextBlock
                {
                    Text = ": " + tile.Type + " 渲染失败: " + ex.Message,
                    Foreground = Brushes.Firebrick,
                    TextWrapping = TextWrapping.Wrap
                };
            }

            // 设计态：内部控件全部不可点，点击一律落到这层包装上
            if (!ctx.Opt.Interactive && body != null)
            {
                DisableHitTest(body);
            }

            Border wrapper = new Border
            {
                Child = body,
                BorderThickness = new Thickness(2),
                BorderBrush = TransparentBrush,
                Margin = new Thickness(0, 0, ctx.Gap, ctx.Gap),
                Tag = tile,
                Background = TransparentBrush,
                // 设计态给 padding 让点击区域更大（文本/checkbox 这种小控件尤其需要）
                Padding = ctx.Opt.Interactive ? new Thickness(0) : new Thickness(1)
            };
            return AttachTile(wrapper, tile, ctx);
        }

        /// <summary>递归禁用元素及其所有逻辑子元素的命中测试（设计态用）。</summary>
        private static void DisableHitTest(DependencyObject element)
        {
            if (element == null) return;
            UIElement ui = element as UIElement;
            if (ui != null)
            {
                ui.IsHitTestVisible = false;
            }
            // 逻辑树比视觉树更可靠：渲染时视觉树可能还没建完
            foreach (object child in LogicalTreeHelper.GetChildren(element))
            {
                DependencyObject childObj = child as DependencyObject;
                if (childObj != null)
                {
                    DisableHitTest(childObj);
                }
            }
        }

        private static FrameworkElement AttachTile(FrameworkElement element, DclTile tile, Ctx ctx)
        {
            DclRenderOptions opt = ctx.Opt;
            if (opt.Selected == tile && opt.OnSelect != null)
            {
                if (element is Border border)
                {
                    border.BorderBrush = AccentBrush;
                }
            }
            if (opt.OnSelect != null)
            {
                element.MouseLeftButtonDown += (s, e) =>
                {
                    opt.OnSelect(tile);
                    e.Handled = true;
                };
                element.MouseEnter += (s, e) =>
                {
                    if (opt.Selected != tile && element is Border hovered)
                    {
                        hovered.BorderBrush = HoverBrush;
                    }
                };
                element.MouseLeave += (s, e) =>
                {
                    if (opt.Selected != tile && element is Border left)
                    {
                        left.BorderBrush = TransparentBrush;
                    }
                };
            }
            return element;
        }

        private static FrameworkElement BuildBody(DclTile tile, Ctx ctx, string radioGroup)
        {
            string type = (tile.Type ?? string.Empty).ToLowerInvariant();
            switch (type)
            {
                case "row":
                case "radio_row":
                    return BuildLinear(tile, ctx, Orientation.Horizontal, radioGroup, false);
                case "column":
                case "radio_column":
                    return BuildLinear(tile, ctx, Orientation.Vertical, radioGroup, false);
                case "boxed_row":
                case "boxed_radio_row":
                    return BuildBoxed(tile, ctx, Orientation.Horizontal, radioGroup);
                case "boxed_column":
                case "boxed_radio_column":
                    return BuildBoxed(tile, ctx, Orientation.Vertical, radioGroup);
                case "dialog":
                    return BuildChildrenHost(tile, ctx, radioGroup);
                case "edit_box":
                    return BuildEditBox(tile, ctx);
                case "text":
                    return BuildText(tile, ctx, tile.Get("label"));
                case "text_part":
                    return BuildText(tile, ctx, tile.Get("value") ?? tile.Get("label"));
                case "paragraph":
                    return BuildParagraph(tile, ctx);
                case "button":
                    return BuildButton(tile, ctx, tile.Label ?? "按钮", tile.Key, tile.GetBool("is_default", false));
                case "toggle":
                    return BuildToggle(tile, ctx);
                case "radio_button":
                    return BuildRadio(tile, ctx, radioGroup);
                case "list_box":
                    return BuildListBox(tile, ctx);
                case "popup_list":
                    return BuildPopup(tile, ctx);
                case "slider":
                    return BuildSlider(tile, ctx);
                case "image_button":
                    return BuildImageButton(tile, ctx);
                case "image":
                    return BuildImage(tile, ctx);
                case "spacer":
                case "spacer_0":
                case "spacer_1":
                    return BuildSpacer(tile, ctx);
                case "errtile":
                    return BuildErrorTile(tile, ctx);
                case "concatenate":
                    return BuildLinear(tile, ctx, Orientation.Horizontal, radioGroup, true);
                case "ok_only":
                    return BuildButtonStrip(ctx, true, false, false);
                case "ok_cancel":
                    return BuildButtonStrip(ctx, true, true, false);
                case "ok_cancel_help":
                    return BuildButtonStrip(ctx, true, true, true);
                case "ok_cancel_ertile":
                    return BuildButtonStrip(ctx, true, true, false);
                default:
                    // OpenDCL 扩展控件（grid / tree / list_view / date_picker / slider_ext …）
                    // 走 OpenDclControls 的工厂，预览里也能看到真实的 WPF 控件而不是一行占位文字。
                    if (OpenDclControls.IsExtendedType(type))
                    {
                        FrameworkElement extended = OpenDclControls.CreateExtendedControl(type, tile);
                        if (extended != null)
                        {
                            extended.Margin = new Thickness(2);
                            extended.MinHeight = 24;
                            extended.ToolTip = "ODCL 扩展控件：" + type;
                            return extended;
                        }
                    }
                    // 未知瓦片：把子节点照渲染，至少不丢内容
                    if (tile.Children.Count > 0)
                    {
                        return BuildLinear(tile, ctx, Orientation.Vertical, radioGroup, false);
                    }
                    return new TextBlock
                    {
                        Text = ":" + tile.Type,
                        Foreground = DimTextBrush,
                        FontStyle = FontStyles.Italic,
                        FontSize = ctx.FontSize
                    };
            }
        }

        private static FrameworkElement BuildChildrenHost(DclTile tile, Ctx ctx, string radioGroup)
        {
            StackPanel panel = new StackPanel { Orientation = Orientation.Vertical };
            string group = NewRadioGroup(tile, ctx, radioGroup);
            for (int i = 0; i < tile.Children.Count; i++)
            {
                panel.Children.Add(RenderTile(tile.Children[i], ctx, group));
            }
            return panel;
        }

        private static FrameworkElement BuildLinear(DclTile tile, Ctx ctx, Orientation orientation,
            string radioGroup, bool inline)
        {
            StackPanel panel = new StackPanel { Orientation = orientation };
            string group = NewRadioGroup(tile, ctx, radioGroup);
            for (int i = 0; i < tile.Children.Count; i++)
            {
                FrameworkElement child = RenderTile(tile.Children[i], ctx, group);
                if (orientation == Orientation.Horizontal)
                {
                    child.VerticalAlignment = VerticalAlignment.Center;
                }
                panel.Children.Add(child);
            }
            if (orientation == Orientation.Vertical || panel.Children.Count == 0)
            {
                panel.HorizontalAlignment = HorizontalAlignment.Left;
            }
            if (inline && panel.Children.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = " ", FontSize = ctx.FontSize });
            }
            return panel;
        }

        private static string NewRadioGroup(DclTile tile, Ctx ctx, string inherited)
        {
            if (!DclTileTypes.IsRadioGroup(tile.Type))
            {
                return inherited;
            }
            string name = tile.Key;
            if (string.IsNullOrEmpty(name))
            {
                name = tile.Label;
            }
            if (string.IsNullOrEmpty(name))
            {
                name = "rg" + (++ctx.RadioGroupSeed);
            }
            return "radiogroup_" + name;
        }

        private static FrameworkElement BuildBoxed(DclTile tile, Ctx ctx, Orientation orientation, string radioGroup)
        {
            Grid grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            string label = tile.Label;
            TextBlock header = new TextBlock
            {
                Text = string.IsNullOrEmpty(label) ? "分组" : label,
                FontSize = ctx.FontSize,
                Foreground = TextBrush,
                Margin = new Thickness(ctx.Pad + 2, 0, 0, 1),
                FontWeight = FontWeights.SemiBold
            };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            StackPanel panel = new StackPanel { Orientation = orientation };
            string group = NewRadioGroup(tile, ctx, radioGroup);
            for (int i = 0; i < tile.Children.Count; i++)
            {
                FrameworkElement child = RenderTile(tile.Children[i], ctx, group);
                if (orientation == Orientation.Horizontal)
                {
                    child.VerticalAlignment = VerticalAlignment.Center;
                }
                panel.Children.Add(child);
            }

            Border box = new Border
            {
                BorderBrush = EdgeLightBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(ctx.Pad - 2),
                Child = panel,
                Background = TransparentBrush
            };
            Grid.SetRow(box, 1);
            grid.Children.Add(box);
            return grid;
        }

        // ------------------------------------------------------------------
        // 具体控件
        // ------------------------------------------------------------------

        private static string CurrentValue(DclTile tile, Ctx ctx, string attribute, string fallback)
        {
            string key = tile.Key;
            if (ctx.Opt.Values != null && !string.IsNullOrEmpty(key))
            {
                string value;
                if (ctx.Opt.Values.TryGetValue(key, out value))
                {
                    return value ?? string.Empty;
                }
            }
            string raw = tile.Get(attribute);
            return raw ?? fallback ?? string.Empty;
        }

        private static Border Sunken(FrameworkElement inner, double width, double height)
        {
            Border border = new Border
            {
                Background = WhiteBrush,
                BorderBrush = EdgeDarkBrush,
                BorderThickness = new Thickness(1),
                Child = inner
            };
            if (width > 0)
            {
                border.Width = width;
            }
            if (height > 0)
            {
                border.Height = height;
            }
            return border;
        }

        private static FrameworkElement BuildEditBox(DclTile tile, Ctx ctx)
        {
            int chars = tile.GetInt("edit_width", tile.GetInt("width", 16));
            double width = ctx.Chars(chars, 16);
            TextBox box = new TextBox
            {
                Text = CurrentValue(tile, ctx, "value", string.Empty),
                BorderThickness = new Thickness(0),
                Background = TransparentBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = ctx.FontSize,
                Padding = new Thickness(2 * ctx.Scale, 1 * ctx.Scale, 2 * ctx.Scale, 1 * ctx.Scale),
                MinHeight = ctx.CharH
            };
            string key = tile.Key;
            if (!string.IsNullOrEmpty(key) && ctx.Opt.Values != null)
            {
                box.TextChanged += (s, e) =>
                {
                    ctx.Opt.Values[key] = box.Text;
                    if (ctx.Opt.OnEvent != null)
                    {
                        ctx.Opt.OnEvent(tile, "change");
                    }
                };
            }
            return Sunken(box, width, 0);
        }

        private static FrameworkElement BuildText(DclTile tile, Ctx ctx, string text)
        {
            return new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = ctx.FontSize,
                Foreground = TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 0, ctx.Gap, 0)
            };
        }

        private static FrameworkElement BuildParagraph(DclTile tile, Ctx ctx)
        {
            string text = tile.Get("value") ?? tile.Get("label") ?? string.Empty;
            int width = tile.GetInt("width", 32);
            return new TextBlock
            {
                Text = text,
                FontSize = ctx.FontSize,
                Foreground = TextBrush,
                TextWrapping = TextWrapping.Wrap,
                Width = ctx.Chars(width, 32)
            };
        }

        private static FrameworkElement BuildButton(DclTile tile, Ctx ctx, string label, string key, bool isDefault)
        {
            int width = tile.GetInt("width", 0);
            // 没有显式 width 时按文字估宽：中文一个字约等于字号，ASCII 约 0.55 字号，
            // 原来的 label.Length * CharW 会把「选物定图层」算成 5 个 ASCII 宽度而被截断。
            double estimated = EstimateTextWidth(label, ctx.FontSize) + ctx.Pad * 2.6;
            double pixelWidth = width > 0
                ? ctx.Chars(width, 10)
                : Math.Max(ctx.Chars(0, 8), estimated);

            Border button = new Border
            {
                Background = FaceBrush,
                BorderBrush = isDefault ? EdgeDarkBrush : EdgeLightBrush,
                BorderThickness = new Thickness(1),
                Width = pixelWidth,
                MinHeight = Math.Max(ctx.CharH, 22 * ctx.Scale),
                Child = new TextBlock
                {
                    Text = label ?? string.Empty,
                    FontSize = ctx.FontSize,
                    Foreground = TextBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(ctx.Pad, 0, ctx.Pad, 0)
                },
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (isDefault)
            {
                button.BorderThickness = new Thickness(2);
            }
            if (ctx.Opt.Interactive)
            {
                button.MouseEnter += (s, e) => button.Background = FaceDarkBrush;
                button.MouseLeave += (s, e) => button.Background = FaceBrush;
                button.MouseLeftButtonUp += (s, e) =>
                {
                    if (ctx.Opt.OnEvent != null)
                    {
                        ctx.Opt.OnEvent(tile, "click");
                    }
                    e.Handled = true;
                };
            }
            else
            {
                button.Cursor = null;
            }
            return button;
        }

        private static FrameworkElement BuildToggle(DclTile tile, Ctx ctx)
        {
            bool isChecked = ParseBool(CurrentValue(tile, ctx, "value", "0"));
            CheckBox box = new CheckBox
            {
                Content = tile.Label ?? string.Empty,
                IsChecked = isChecked,
                FontSize = ctx.FontSize,
                Foreground = TextBrush,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = ctx.CharH,
                // 设计态不可点：IsHitTestVisible=false 让点击穿透到外层 wrapper Border，
                // 由 wrapper 的 OnSelect 回调选中控件（和其它控件行为一致）。
                // 以前这里写 IsHitTestVisible = ctx.Opt.Interactive，
                // CheckBox 自身的 Click handler 会 toggle 视觉状态但不通知 OnSelect，
                // 用户看到勾选框"咔哒"一下但属性面板没变 —— 以为"点不动"。
                IsHitTestVisible = ctx.Opt.Interactive,
                IsEnabled = ctx.Opt.Interactive
            };
            string key = tile.Key;
            if (ctx.Opt.Interactive)
            {
                box.Click += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(key) && ctx.Opt.Values != null)
                    {
                        ctx.Opt.Values[key] = box.IsChecked == true ? "1" : "0";
                    }
                    if (ctx.Opt.OnEvent != null)
                    {
                        ctx.Opt.OnEvent(tile, "click");
                    }
                };
            }
            return box;
        }

        private static FrameworkElement BuildRadio(DclTile tile, Ctx ctx, string group)
        {
            bool isChecked = ParseBool(CurrentValue(tile, ctx, "value", "0"));
            RadioButton button = new RadioButton
            {
                Content = tile.Label ?? string.Empty,
                IsChecked = isChecked,
                GroupName = string.IsNullOrEmpty(group) ? "radiogroup_default" : group,
                FontSize = ctx.FontSize,
                Foreground = TextBrush,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = ctx.CharH,
                Margin = new Thickness(0, 0, ctx.Gap * 2, 0),
                IsHitTestVisible = ctx.Opt.Interactive,
                IsEnabled = ctx.Opt.Interactive
            };
            string key = tile.Key;
            if (ctx.Opt.Interactive)
            {
                button.Click += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(key) && ctx.Opt.Values != null)
                    {
                        ctx.Opt.Values[key] = "1";
                    }
                    if (ctx.Opt.OnEvent != null)
                    {
                        ctx.Opt.OnEvent(tile, "click");
                    }
                };
            }
            return button;
        }

        private static FrameworkElement BuildListBox(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("width", 24);
            int height = tile.GetInt("height", 4);
            ListBox list = new ListBox
            {
                BorderThickness = new Thickness(0),
                FontSize = ctx.FontSize,
                Background = TransparentBrush,
                MinHeight = Math.Max(ctx.CharH * Math.Min(height, 12), ctx.CharH)
            };
            foreach (string item in SplitItems(CurrentValue(tile, ctx, "value", string.Empty)))
            {
                list.Items.Add(item);
            }
            if (list.Items.Count == 0)
            {
                list.Items.Add("（列表项运行期填充）");
            }
            return Sunken(list, ctx.Chars(width, 24), ctx.CharH * Math.Min(height, 12) + 2);
        }

        private static FrameworkElement BuildPopup(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("edit_width", tile.GetInt("width", 16));
            ComboBox combo = new ComboBox
            {
                FontSize = ctx.FontSize,
                IsEditable = false,
                MinHeight = ctx.CharH
            };
            foreach (string item in SplitItems(CurrentValue(tile, ctx, "value", string.Empty)))
            {
                combo.Items.Add(item);
            }
            if (combo.Items.Count > 0)
            {
                combo.SelectedIndex = 0;
            }
            else
            {
                combo.Items.Add("（运行期填充）");
                combo.SelectedIndex = 0;
            }
            return new Border { Width = ctx.Chars(width, 16), Child = combo };
        }

        private static FrameworkElement BuildSlider(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("width", 24);
            int min = tile.GetInt("min_value", 0);
            int max = tile.GetInt("max_value", 100);
            if (max <= min)
            {
                max = min + 100;
            }
            double value;
            if (!double.TryParse(CurrentValue(tile, ctx, "value", "50"), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value))
            {
                value = min;
            }
            Slider slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Min(Math.Max(value, min), max),
                Width = ctx.Chars(width, 24),
                IsSnapToTickEnabled = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            string key = tile.Key;
            slider.ValueChanged += (s, e) =>
            {
                if (!string.IsNullOrEmpty(key) && ctx.Opt.Values != null)
                {
                    ctx.Opt.Values[key] = ((int)slider.Value).ToString(CultureInfo.InvariantCulture);
                }
            };
            return slider;
        }

        private static FrameworkElement BuildImageButton(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("width", 8);
            int height = tile.GetInt("height", 4);
            Border button = new Border
            {
                Background = FaceBrush,
                BorderBrush = EdgeLightBrush,
                BorderThickness = new Thickness(1),
                Width = ctx.Chars(width, 8),
                Height = ctx.CharH * Math.Max(2, height),
                Child = BuildImageGlyph(ctx, 0.6),
                Cursor = ctx.Opt.Interactive ? System.Windows.Input.Cursors.Hand : null
            };
            if (ctx.Opt.Interactive)
            {
                button.MouseEnter += (s, e) => button.Background = FaceDarkBrush;
                button.MouseLeave += (s, e) => button.Background = FaceBrush;
                button.MouseLeftButtonUp += (s, e) =>
                {
                    if (ctx.Opt.OnEvent != null)
                    {
                        ctx.Opt.OnEvent(tile, "click");
                    }
                    e.Handled = true;
                };
            }
            return button;
        }

        private static FrameworkElement BuildImage(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("width", 12);
            int height = tile.GetInt("height", 6);
            return new Border
            {
                Background = WhiteBrush,
                BorderBrush = EdgeLightBrush,
                BorderThickness = new Thickness(1),
                Width = ctx.Chars(width, 12),
                Height = ctx.CharH * Math.Max(2, height),
                Child = BuildImageGlyph(ctx, 0.8)
            };
        }

        /// <summary>DCL 的 image/image_button 是运行期用 vector_image 画的，静态预览只能给个占位图形。</summary>
        private static FrameworkElement BuildImageGlyph(Ctx ctx, double ratio)
        {
            Canvas canvas = new Canvas { ClipToBounds = true };
            double w = 40 * ctx.Scale * ratio;
            double h = 24 * ctx.Scale * ratio;
            Line line1 = new Line { X1 = 2, Y1 = 2, X2 = w - 2, Y2 = h - 2, Stroke = EdgeLightBrush, StrokeThickness = 1 };
            Line line2 = new Line { X1 = w - 2, Y1 = 2, X2 = 2, Y2 = h - 2, Stroke = EdgeLightBrush, StrokeThickness = 1 };
            Rectangle rect = new Rectangle { Width = w, Height = h, Stroke = EdgeLightBrush, StrokeThickness = 1 };
            canvas.Children.Add(rect);
            canvas.Children.Add(line1);
            canvas.Children.Add(line2);
            canvas.Width = w;
            canvas.Height = h;
            return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxWidth = w, MaxHeight = h };
        }

        private static FrameworkElement BuildSpacer(DclTile tile, Ctx ctx)
        {
            int width = tile.GetInt("width", 1);
            int height = tile.GetInt("height", 1);
            return new Border
            {
                Width = Math.Max(ctx.CharW * Math.Max(0, width), 2),
                Height = Math.Max(ctx.CharH * Math.Max(0, height), 2),
                Background = TransparentBrush
            };
        }

        private static FrameworkElement BuildErrorTile(DclTile tile, Ctx ctx)
        {
            return new Border
            {
                Background = FaceBrush,
                BorderBrush = EdgeLightBrush,
                BorderThickness = new Thickness(1),
                MinWidth = ctx.Chars(30, 30),
                MinHeight = ctx.CharH,
                Child = new TextBlock
                {
                    Text = "（errtile：运行期显示错误信息）",
                    FontSize = ctx.FontSize - 1,
                    Foreground = DimTextBrush,
                    Margin = new Thickness(2 * ctx.Scale, 0, 2 * ctx.Scale, 0),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        private static FrameworkElement BuildButtonStrip(Ctx ctx, bool ok, bool cancel, bool help)
        {
            StackPanel panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            if (ok)
            {
                panel.Children.Add(RenderTile(MakeButtonTile("accept", "确定", true), ctx, string.Empty));
            }
            if (cancel)
            {
                panel.Children.Add(RenderTile(MakeButtonTile("cancel", "取消", false), ctx, string.Empty));
            }
            if (help)
            {
                panel.Children.Add(RenderTile(MakeButtonTile("help", "帮助", false), ctx, string.Empty));
            }
            return panel;
        }

        private static DclTile MakeButtonTile(string key, string label, bool isDefault)
        {
            DclTile tile = new DclTile("button");
            tile.Set("key", key, true);
            tile.Set("label", label, true);
            if (isDefault)
            {
                tile.Set("is_default", "true", false);
            }
            else if (key == "cancel")
            {
                tile.Set("is_cancel", "true", false);
            }
            return tile;
        }

        /// <summary>粗略估算文字像素宽：中日韩字符按一个字号，其余按 0.55 字号。</summary>
        private static double EstimateTextWidth(string text, double fontSize)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            double width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                width += c >= 0x2E80 ? fontSize : fontSize * 0.55;
            }
            return width;
        }

        private static bool ParseBool(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            text = text.Trim();
            return text == "1"
                || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "yes", StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<string> SplitItems(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                yield break;
            }
            string[] parts = value.Replace("\r\n", "\n").Split(new[] { '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (item.Length > 0)
                {
                    yield return item;
                }
            }
        }

        // ------------------------------------------------------------------
        // 取值 / 导出
        // ------------------------------------------------------------------

        /// <summary>收集所有带 key 的控制默认值（对应 new_dialog + set_tile 的初始状态）。</summary>
        public static Dictionary<string, string> CollectValues(DclTile dialog)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Walk(dialog, values);
            return values;
        }

        private static void Walk(DclTile tile, Dictionary<string, string> values)
        {
            string key = tile.Key;
            if (!string.IsNullOrEmpty(key) && !values.ContainsKey(key))
            {
                string type = (tile.Type ?? string.Empty).ToLowerInvariant();
                string value = tile.Get("value");
                if (string.IsNullOrEmpty(value))
                {
                    value = (type == "toggle" || type == "radio_button" || type == "check_box") ? "0" : string.Empty;
                }
                values[key] = value;
            }
            for (int i = 0; i < tile.Children.Count; i++)
            {
                Walk(tile.Children[i], values);
            }
        }

        /// <summary>
        /// 离屏渲染成 PNG。WPF 的 RenderTargetBitmap 要求 STA 线程，
        /// 而 MCP/CLI 进程没有 UI 线程，所以单独起一个 STA 线程渲染完再返回。
        /// </summary>
        public static void ExportPng(DclTile dialog, string path, double scale, bool transparentBackground)
        {
            Exception failure = null;
            Thread thread = new Thread(() =>
            {
                try
                {
                    FrameworkElement root = Render(dialog, new DclRenderOptions
                    {
                        Scale = scale <= 0 ? 1.0 : scale,
                        Interactive = false
                    });
                    Border host = new Border
                    {
                        Background = transparentBackground ? Brushes.Transparent : Brushes.White,
                        Padding = new Thickness(16),
                        Child = root
                    };
                    host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    host.Arrange(new Rect(0, 0, Math.Max(1, host.DesiredSize.Width), Math.Max(1, host.DesiredSize.Height)));
                    host.UpdateLayout();

                    int width = (int)Math.Ceiling(host.ActualWidth);
                    int height = (int)Math.Ceiling(host.ActualHeight);
                    width = Math.Max(1, Math.Min(width, 8000));
                    height = Math.Max(1, Math.Min(height, 8000));

                    RenderTargetBitmap bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(host);
                    PngBitmapEncoder encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    using (FileStream stream = File.Create(path))
                    {
                        encoder.Save(stream);
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join(30000);
            if (failure != null)
            {
                throw new InvalidOperationException("DCL 渲染 PNG 失败: " + failure.Message, failure);
            }
        }

        /// <summary>给 AI/CLI 用的纯文本描述（不依赖 WPF 渲染，便于模型理解结构）。</summary>
        public static string Describe(DclTile dialog)
        {
            StringBuilder sb = new StringBuilder();
            Describe(dialog, sb, 0);
            return sb.ToString();
        }

        private static void Describe(DclTile tile, StringBuilder sb, int depth)
        {
            sb.Append(new string(' ', depth * 2)).Append(tile.DisplayName);
            List<string> extras = new List<string>();
            for (int i = 0; i < tile.Attributes.Count; i++)
            {
                DclAttribute attr = tile.Attributes[i];
                if (string.Equals(attr.Name, "key", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(attr.Name, "label", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                extras.Add(attr.ToString());
            }
            if (extras.Count > 0)
            {
                sb.Append("   (").Append(string.Join(", ", extras)).Append(')');
            }
            sb.AppendLine();
            for (int i = 0; i < tile.Children.Count; i++)
            {
                Describe(tile.Children[i], sb, depth + 1);
            }
        }
    }
}

