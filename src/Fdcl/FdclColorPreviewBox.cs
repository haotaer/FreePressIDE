using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 颜色预览框：根据颜色参数自动变更预览色块。
    /// 用于在设计器中预览 Fdcl 硬编码颜色效果。
    ///
    /// 颜色参数格式：
    ///   "#RRGGBB" — 十六进制颜色
    ///   "#AARRGGBB" — 带透明度的十六进制颜色
    ///   "Red"/"Blue"/"Green"/… — 命名颜色
    ///   "R,G,B" — 十进制 RGB
    ///   "R,G,B,A" — 十进制 RGBA
    /// </summary>
    public sealed class FdclColorPreviewBox : UserControl
    {
        private readonly Rectangle _preview;
        private readonly TextBlock _label;
        private readonly StackPanel _panel;

        /// <summary>当前颜色值（字符串形式）。</summary>
        public static readonly DependencyProperty ColorTextProperty =
            DependencyProperty.Register("ColorText", typeof(string), typeof(FdclColorPreviewBox),
                new PropertyMetadata("#FFFFFF", OnColorChanged));

        /// <summary>颜色标签文本（显示颜色名或十六进制值）。</summary>
        public static readonly DependencyProperty LabelProperty =
            DependencyProperty.Register("Label", typeof(string), typeof(FdclColorPreviewBox),
                new PropertyMetadata("颜色"));

        public string ColorText
        {
            get => (string)GetValue(ColorTextProperty);
            set => SetValue(ColorTextProperty, value);
        }

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public FdclColorPreviewBox()
        {
            _panel = new StackPanel { Orientation = Orientation.Horizontal };
            _preview = new Rectangle
            {
                Width = 28,
                Height = 22,
                Stroke = Brushes.Gray,
                StrokeThickness = 1,
                Fill = Brushes.White,
                Margin = new Thickness(0, 0, 4, 0)
            };
            _label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            _panel.Children.Add(_preview);
            _panel.Children.Add(_label);
            Content = _panel;
        }

        private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var box = (FdclColorPreviewBox)d;
            string colorStr = e.NewValue as string ?? "#FFFFFF";
            Brush brush = ParseColor(colorStr);
            if (brush != null)
            {
                box._preview.Fill = brush;
                box._label.Text = (box.Label ?? "颜色") + ": " + colorStr;
            }
            else
            {
                box._preview.Fill = Brushes.White;
                box._label.Text = (box.Label ?? "颜色") + ": (无效颜色)";
            }
        }

        /// <summary>解析颜色字符串为 Brush。支持多种格式。</summary>
        public static Brush ParseColor(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;

            // 十六进制格式 #RRGGBB 或 #AARRGGBB
            if (s.StartsWith("#"))
            {
                try
                {
                    string hex = s.Substring(1);
                    if (hex.Length == 6)
                    {
                        byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                        byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                        byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                        return new SolidColorBrush(Color.FromRgb(r, g, b));
                    }
                    if (hex.Length == 8)
                    {
                        byte a = Convert.ToByte(hex.Substring(0, 2), 16);
                        byte r = Convert.ToByte(hex.Substring(2, 2), 16);
                        byte g = Convert.ToByte(hex.Substring(4, 2), 16);
                        byte b = Convert.ToByte(hex.Substring(6, 2), 16);
                        return new SolidColorBrush(Color.FromArgb(a, r, g, b));
                    }
                }
                catch { }
                return null;
            }

            // 十进制 RGB 或 RGBA 格式 "R,G,B" 或 "R,G,B,A"
            if (s.Contains(","))
            {
                try
                {
                    string[] parts = s.Split(',');
                    if (parts.Length >= 3)
                    {
                        byte r = byte.Parse(parts[0].Trim());
                        byte g = byte.Parse(parts[1].Trim());
                        byte b = byte.Parse(parts[2].Trim());
                        byte a = parts.Length >= 4 ? byte.Parse(parts[3].Trim()) : (byte)255;
                        return new SolidColorBrush(Color.FromArgb(a, r, g, b));
                    }
                }
                catch { }
                return null;
            }

            // 命名颜色
            try
            {
                object c = ColorConverter.ConvertFromString(s);
                if (c is Color color) return new SolidColorBrush(color);
            }
            catch { }
            return null;
        }
    }

    /// <summary>
    /// Fdcl 主题色面板：展示当前主题的所有颜色参数。
    /// 颜色参数来自 Fdcl 硬编码或 C#net4.8FreePresstools 的 ThemeManager。
    /// </summary>
    public sealed class FdclThemeColorPanel : UserControl
    {
        private readonly StackPanel _panel;
        private readonly Dictionary<string, FdclColorPreviewBox> _previews = new Dictionary<string, FdclColorPreviewBox>(StringComparer.OrdinalIgnoreCase);

        /// <summary>主题颜色参数字典（参数名 → 颜色值字符串）。</summary>
        public static readonly DependencyProperty ColorsProperty =
            DependencyProperty.Register("Colors", typeof(System.Collections.Generic.Dictionary<string, string>),
                typeof(FdclThemeColorPanel),
                new PropertyMetadata(null, OnColorsChanged));

        public System.Collections.Generic.Dictionary<string, string> Colors
        {
            get => (System.Collections.Generic.Dictionary<string, string>)GetValue(ColorsProperty);
            set => SetValue(ColorsProperty, value);
        }

        public FdclThemeColorPanel()
        {
            _panel = new StackPanel { Margin = new Thickness(8) };
            Content = new ScrollViewer { Content = _panel };
            // 初始化默认颜色
            SetDefaultColors();
        }

        private void SetDefaultColors()
        {
            var defaults = new System.Collections.Generic.Dictionary<string, string>
            {
                { "Background", "#1E1E1E" },
                { "Foreground", "#E0E0E0" },
                { "Accent", "#0078D4" },
                { "Border", "#444444" },
                { "Highlight", "#3F3F46" },
                { "Text", "#E0E0E0" },
                { "Disabled", "#666666" },
                { "Success", "#107C10" },
                { "Warning", "#FFB900" },
                { "Error", "#E81123" },
                { "Info", "#0078D4" },
                { "Card", "#252526" },
                { "Overlay", "#80000000" },
            };
            UpdateColors(defaults);
        }

        private static void OnColorsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var panel = (FdclThemeColorPanel)d;
            var colors = e.NewValue as System.Collections.Generic.Dictionary<string, string>;
            if (colors != null) panel.UpdateColors(colors);
        }

        /// <summary>更新颜色面板显示。</summary>
        public void UpdateColors(System.Collections.Generic.Dictionary<string, string> colors)
        {
            _panel.Children.Clear();
            _previews.Clear();
            _panel.Children.Add(new TextBlock
            {
                Text = "主题颜色参数",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            });
            foreach (var pair in colors)
            {
                var box = new FdclColorPreviewBox
                {
                    Label = pair.Key,
                    ColorText = pair.Value,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                _previews[pair.Key] = box;
                _panel.Children.Add(box);
            }
        }

        /// <summary>设置单个颜色参数并更新预览。</summary>
        public void SetColor(string name, string value)
        {
            if (_previews.TryGetValue(name, out FdclColorPreviewBox box))
            {
                box.ColorText = value;
            }
        }
    }
}
