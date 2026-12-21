using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 视觉主题。
    ///
    /// 两个用途：
    ///   1) <see cref="Classic"/> —— 与 ODCL 原版默认值对齐：
    ///      字体 "MS Shell Dlg"、字号 10（原版 Runtime/ArxWorkspace.cpp:557
    ///      GetDefaultFontSettings() = FontSettings(GetDefaultFontName(), -10, ...)，
    ///      字体名取自 Common/Workspace.h:35 → "MS Shell Dlg"），
    ///      窗体底色用系统对话框色（COLOR_BTNFACE）。
    ///   2) Light/Dark —— 本项目的现代化皮肤：圆角、强调色、悬停反馈、深色模式。
    ///
    /// 所有样式都用 XamlReader 在运行时解析成 Style，不依赖外部 XAML 资源字典，
    /// 这样在 AutoCAD 里 NETLOAD 单 DLL 也能拿到完整视觉。
    /// </summary>
    public sealed class FdclTheme
    {
        public string Name = "Light";

        /// <summary>字体族。Classic 用 "MS Shell Dlg" 才能和 ODCL 字形一致。</summary>
        public string FontFamily = "Microsoft YaHei UI";

        public double FontSize = 12;

        /// <summary>对话框底色。</summary>
        public Color Background = Color.FromRgb(0xF7, 0xF8, 0xFA);

        /// <summary>输入框/卡片面。</summary>
        public Color Surface = Colors.White;

        public Color Foreground = Color.FromRgb(0x1F, 0x23, 0x29);

        public Color MutedForeground = Color.FromRgb(0x6B, 0x72, 0x80);

        public Color Border = Color.FromRgb(0xD0, 0xD7, 0xE2);

        public Color Accent = Color.FromRgb(0x25, 0x63, 0xEB);

        /// <summary>按钮底色。默认跟强调色；主题化 ODCL 时用面底色，避免整片色块。</summary>
        public Color ButtonFill = Color.FromRgb(0x25, 0x63, 0xEB);

        /// <summary>主按钮文字色与描边（ODCL 原版是灰底深字 + 1px 边框）。</summary>
        public Color ButtonText = Colors.White;
        public double ButtonBorderThickness = 0;

        public Color AccentHover = Color.FromRgb(0x1D, 0x4E, 0xD8);

        public double Radius = 6;

        public double ControlHeight = 28;

        /// <summary>ODCL 原版观感：MS Shell Dlg 10px、系统对话框底色、方角。</summary>
        public static FdclTheme Classic()
        {
            return new FdclTheme
            {
                Name = "Classic",
                FontFamily = "MS Shell Dlg",
                FontSize = 10,
                Background = SystemColors.ControlColor,
                Surface = SystemColors.WindowColor,
                Foreground = SystemColors.WindowTextColor,
                MutedForeground = SystemColors.GrayTextColor,
                Border = SystemColors.ControlDarkColor,
                // 原版 ODCL 的 push button 是系统灰底深色字 + 1px 边框（不是主题高亮色）
                Accent = SystemColors.ControlColor,
                AccentHover = SystemColors.ControlLightColor,
                ButtonFill = SystemColors.ControlColor,
                ButtonText = SystemColors.ControlTextColor,
                ButtonBorderThickness = 1,
                Radius = 0,
                ControlHeight = 24
            };
        }

        public static FdclTheme CreateLight()
        {
            return new FdclTheme();
        }

        /// <summary>
        /// 跟随 FreePress（FreePresstools.dll）当前主题：底色/面色/字色/描边/强调色全部取
        /// Theme\&lt;当前主题&gt;.theme，排版仍用 FDCL 自己的现代尺寸（不套 ODCL 的 10px 字形）。
        /// LISP 没写 theme=/没指定颜色时就用它，保证界面和 CAD 主程序主题一致。
        /// </summary>
        public static FdclTheme CreateShared()
        {
            FdclTheme shared = FdclSharedTheme.Get();
            if (shared == null) return CreateLight();

            bool dark = FdclSharedTheme.Luminance(shared.Background) < 0.5;
            FdclTheme theme = dark ? CreateDark() : CreateLight();
            theme.Name = shared.Name;
            theme.Background = shared.Background;
            theme.Surface = shared.Surface;
            theme.Foreground = shared.Foreground;
            theme.MutedForeground = shared.MutedForeground;
            theme.Border = shared.Border;
            theme.Accent = shared.Accent;
            theme.AccentHover = shared.AccentHover;

            // 按钮：有色主题里主按钮吃强调色，但文字用对比色，深色主题下别出现黑字压深底
            theme.ButtonFill = shared.Accent;
            theme.ButtonText = FdclSharedTheme.ContrastText(shared.Accent);
            return theme;
        }

        public static FdclTheme CreateDark()
        {
            return new FdclTheme
            {
                Name = "Dark",
                Background = Color.FromRgb(0x1B, 0x1F, 0x26),
                Surface = Color.FromRgb(0x24, 0x29, 0x33),
                Foreground = Color.FromRgb(0xE6, 0xEA, 0xF0),
                MutedForeground = Color.FromRgb(0x9A, 0xA4, 0xB2),
                Border = Color.FromRgb(0x3A, 0x42, 0x50),
                Accent = Color.FromRgb(0x3B, 0x82, 0xF6),
                AccentHover = Color.FromRgb(0x60, 0xA5, 0xFA),
                ButtonFill = Color.FromRgb(0x2F, 0x36, 0x42),
                Radius = 6,
                ControlHeight = 28
            };
        }

        private static FdclTheme _current;

        /// <summary>
        /// 当前生效主题。LISP 用 (fdcl:ui-theme "dark") 切换。
        /// 默认跟随 FreePress 主题（LISP 没指定颜色时用 FreePresstools 那套配色）。
        /// </summary>
        public static FdclTheme Current
        {
            get { return _current ?? (_current = CreateShared()); }
            set { _current = value ?? CreateShared(); }
        }

        /// <summary>
        /// 按名字取主题："classic"/"light"/"dark"，其余名字（深色/护眼黄/暗潮青…）
        /// 先查运行时共享主题目录，查不到才回落当前皮肤。
        /// </summary>
        public static FdclTheme Parse(string name)
        {
            string n = (name ?? string.Empty).Trim().ToLowerInvariant();
            switch (n)
            {
                case "classic":
                case "opendcl":
                    return Classic();
                case "":
                case "auto":
                case "shared":
                case "system":
                    return CreateShared();
                case "dark":
                case "深色":
                case "light":
                case "浅色":
                {
                    FdclTheme shared = FdclSharedTheme.TryNamed(n);
                    if (shared != null) return shared;
                    return n == "dark" || n == "深色" ? CreateDark() : CreateLight();
                }
                default:
                {
                    FdclTheme shared = FdclSharedTheme.TryNamed(n);
                    return shared ?? Current;
                }
            }
        }

        // ---------------- 应用 ----------------

        private Dictionary<string, Style> _styles;
        private readonly object _styleGate = new object();

        // 同一套配色（classic/shared/dark/light 重复开窗）不再反复 XAML 解析 17 份 ControlTemplate：
        // 主题样式表按"影响样式的全部字段"缓存，命中直接复用（Style 建好后只读，可跨窗口共享）。
        private static readonly object StyleCacheGate = new object();
        private static readonly Dictionary<string, Dictionary<string, Style>> StyleCache =
            new Dictionary<string, Dictionary<string, Style>>(StringComparer.Ordinal);

        // 冻结画刷/字体族缓存：Apply 遍历每个控件都要刷前景/字体，以前每次 new 再 Freeze，
        // 建复杂表单时一次性产生几百个一次性对象，GC 一停界面就顿一下。
        private static readonly object ResourceGate = new object();
        private static readonly Dictionary<uint, SolidColorBrush> BrushCache = new Dictionary<uint, SolidColorBrush>(512);
        private static readonly Dictionary<string, FontFamily> FontCache =
            new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);

        internal static SolidColorBrush CachedBrush(Color c)
        {
            uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            lock (ResourceGate)
            {
                SolidColorBrush cached;
                if (BrushCache.TryGetValue(key, out cached)) return cached;
                if (BrushCache.Count >= 512) BrushCache.Clear();
                cached = new SolidColorBrush(c);
                cached.Freeze();
                BrushCache[key] = cached;
                return cached;
            }
        }

        private static FontFamily CachedFamily(string name)
        {
            string key = string.IsNullOrEmpty(name) ? "Segoe UI" : name;
            lock (ResourceGate)
            {
                FontFamily cached;
                if (FontCache.TryGetValue(key, out cached)) return cached;
                if (FontCache.Count >= 64) FontCache.Clear();
                try { cached = new FontFamily(key); }
                catch { cached = new FontFamily("Segoe UI"); }
                FontCache[key] = cached;
                return cached;
            }
        }

        private Dictionary<string, Style> Styles
        {
            get
            {
                Dictionary<string, Style> ready = _styles;
                if (ready != null) return ready;
                lock (_styleGate)
                {
                    if (_styles != null) return _styles;
                    string styleKey = StyleKey();
                    Dictionary<string, Style> cached = null;
                    lock (StyleCacheGate) { StyleCache.TryGetValue(styleKey, out cached); }
                    if (cached == null)
                    {
                        cached = BuildStyles();
                        lock (StyleCacheGate)
                        {
                            if (StyleCache.Count >= 24) StyleCache.Clear();
                            StyleCache[styleKey] = cached;
                        }
                    }
                    _styles = cached;
                    return cached;
                }
            }
        }

        /// <summary>样式模板实际引用的全部主题字段（T() 的占位符）拼成缓存键。</summary>
        private string StyleKey()
        {
            return Hex(Foreground) + "|" + Hex(Background) + "|" + Hex(Surface) + "|"
                 + Hex(Border) + "|" + Hex(ButtonFill) + "|" + Hex(MutedForeground) + "|"
                 + Hex(ButtonText) + "|" + ButtonBorderThickness.ToString("0.##", CultureInfo.InvariantCulture) + "|"
                 + Hex(Accent) + "|" + Hex(AccentHover) + "|"
                 + Hex(Lighten(MutedForeground, 0.2)) + "|"
                 + Radius.ToString("0.##", CultureInfo.InvariantCulture) + "|"
                 + ControlHeight.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>把主题套到整棵视觉树上（字体、前景色、控件样式、窗体底色）。</summary>
        public void Apply(FrameworkElement root)
        {
            if (root == null) return;
            try
            {
                TextElement_SetFont(root);
                // visited 改为每次调用局部的集合：共享主题实例被两个线程同时 Apply 时
                // 不会互相清空/串写同一份 HashSet（以前 Apply 开头结尾 Clear，竞态会漏刷节点）。
                var visited = new HashSet<DependencyObject>();
                ApplyRecursive(root, visited);
                var window = root as Window;
                if (window != null)
                {
                    window.Background = Brush(Background);
                    window.Foreground = Brush(Foreground);
                    window.FontFamily = Family();
                    window.FontSize = FontSize;
                }
            }
            catch
            {
            }
        }

        private void TextElement_SetFont(FrameworkElement root)
        {
            root.SetValue(TextBlock.FontFamilyProperty, Family());
            root.SetValue(TextBlock.FontSizeProperty, FontSize);
            root.SetValue(TextBlock.ForegroundProperty, Brush(Foreground));
        }

        private void ApplyRecursive(DependencyObject node, HashSet<DependencyObject> visited)
        {
            if (node == null) return;
            if (visited.Contains(node)) return;
            visited.Add(node);
            var element = node as FrameworkElement;
            if (element != null)
            {
                Style style;
                if (Styles.TryGetValue(element.GetType().Name, out style))
                {
                    if (element is Button && string.Equals(element.Tag as string, "secondary", StringComparison.OrdinalIgnoreCase))
                    {
                        Style secondary;
                        if (Styles.TryGetValue("ButtonSecondary", out secondary)) style = secondary;
                    }
                    element.Style = style;
                    // 表格/列表的子部件（列头、单元格、行）不吃主样式，得单独挂
                    var grid = element as DataGrid;
                    if (grid != null)
                    {
                        Style sub;
                        if (Styles.TryGetValue("DataGridColumnHeader", out sub)) grid.ColumnHeaderStyle = sub;
                        if (Styles.TryGetValue("DataGridCell", out sub)) grid.CellStyle = sub;
                        if (Styles.TryGetValue("DataGridRow", out sub)) grid.RowStyle = sub;
                    }
                    var view = element as ListView;
                    if (view != null)
                    {
                        var gridView = view.View as GridView;
                        Style sub;
                        if (gridView != null && Styles.TryGetValue("GridViewColumnHeader", out sub))
                            gridView.ColumnHeaderContainerStyle = sub;
                    }
                }
                else if (element is TextBlock)
                {
                    ((TextBlock)element).Foreground = Brush(Foreground);
                }
                else if (element is Label)
                {
                    ((Label)element).Foreground = Brush(Foreground);
                }
                else if (element is GroupBox)
                {
                    ((GroupBox)element).Foreground = Brush(Foreground);
                    ((GroupBox)element).BorderBrush = Brush(Border);
                }
                else if (element is Separator)
                {
                    ((Separator)element).Background = Brush(Border);
                }
                else if (element is Panel)
                {
                    var panel = (Panel)element;
                    if (panel.Background == null) panel.Background = Brushes.Transparent;
                }
            }

            // 只有 Visual/Visual3D 才能走 VisualTreeHelper；LogicalTreeHelper 可能带回
            // Run/Inline 这类非 Visual 的 DependencyObject，以前不判类型会直接抛异常，
            // 被 Apply 的外层 catch 吞掉，后半棵树主题就漏刷了。
            int count = 0;
            if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
            {
                try { count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); }
                catch { count = 0; }
            }
            for (int i = 0; i < count; i++)
            {
                ApplyRecursive(System.Windows.Media.VisualTreeHelper.GetChild(node, i), visited);
            }

            // 视觉树在窗口 Show 之前是空的，补一遍逻辑树（Content/Items/Children）
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var dependency = child as DependencyObject;
                if (dependency != null) ApplyRecursive(dependency, visited);
            }
        }

        private FontFamily Family()
        {
            return CachedFamily(FontFamily);
        }

        private SolidColorBrush Brush(Color c)
        {
            return CachedBrush(c);
        }

        private string Hex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        /// <summary>取已编译好的样式（按类名），给宿主或外部代码复用。</summary>
        public Style StyleFor(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Style style;
            return Styles.TryGetValue(name, out style) ? style : null;
        }

        private string T(string xaml)
        {
            return xaml
                .Replace("#FG#", Hex(Foreground))
                .Replace("#BG#", Hex(Background))
                .Replace("#SF#", Hex(Surface))
                .Replace("#BD#", Hex(Border))
                .Replace("#BF#", Hex(ButtonFill))
                .Replace("#TH#", Hex(MutedForeground))
                .Replace("#THH#", Hex(Lighten(MutedForeground, 0.2)))
                .Replace("#BT#", Hex(ButtonText))
                .Replace("#BB#", ButtonBorderThickness.ToString("0.##", CultureInfo.InvariantCulture))
                .Replace("#AC#", Hex(Accent))
                .Replace("#AH#", Hex(AccentHover))
                .Replace("#MU#", Hex(MutedForeground))
                .Replace("#R#", Radius.ToString("0.##", CultureInfo.InvariantCulture))
                .Replace("#RIN#", Math.Max(0, Radius - 2).ToString("0.##", CultureInfo.InvariantCulture))
                .Replace("#H#", ControlHeight.ToString("0.##", CultureInfo.InvariantCulture));
        }

        /// <summary>运行时拼出控件样式：圆角、强调色、悬停/按下/禁用态、下拉浮层。</summary>
        private Dictionary<string, Style> BuildStyles()
        {
            var map = new Dictionary<string, Style>(StringComparer.Ordinal);
            Add(map, "Button", ButtonXaml());
            Add(map, "ButtonSecondary", ButtonSecondaryXaml());
            Add(map, "TextBox", TextBoxXaml());
            Add(map, "ComboBox", ComboXaml());
            Add(map, "CheckBox", CheckBoxXaml());
            Add(map, "RadioButton", RadioButtonXaml());
            Add(map, "ListBox", BoxXaml("ListBox"));
            Add(map, "DataGrid", GridXaml());
            Add(map, "ProgressBar", ProgressXaml());
            Add(map, "TabItem", TabItemXaml());
            Add(map, "Slider", SliderXaml());
            Add(map, "DataGridColumnHeader", HeaderXaml("DataGridColumnHeader"));
            Add(map, "GridViewColumnHeader", HeaderXaml("GridViewColumnHeader"));
            Add(map, "DataGridCell", CellXaml());
            Add(map, "DataGridRow", RowXaml());
            Add(map, "ScrollBar", ScrollBarXaml());
            return map;
        }

        /// <summary>滚动条：系统默认是灰白槽 + 灰块，深色主题下刺眼，改成主题边框色滑块。</summary>
        private string ScrollBarXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='#TH#'/>
  <Setter Property='Width' Value='11'/>
  <Setter Property='MinWidth' Value='11'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid x:Name='root' Background='Transparent'>
          <Track x:Name='PART_Track' Focusable='False' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Focusable='False' IsTabStop='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='Transparent'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb Background='#TH#'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='thumb' CornerRadius='4' Background='{TemplateBinding Background}' Margin='2'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='thumb' Property='Background' Value='#THH#'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='thumb' Property='Background' Value='#AC#'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Focusable='False' IsTabStop='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='Transparent'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='Orientation' Value='Horizontal'>
            <Setter Property='Height' Value='11'/>
            <Setter Property='MinHeight' Value='11'/>
            <Setter Property='Width' Value='Auto'/>
            <Setter Property='MinWidth' Value='0'/>
            <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        /// <summary>表头：列头默认是系统白底，深色主题下必须换掉。</summary>
        private string HeaderXaml(string type)
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='" + type + @"'>
  <Setter Property='Background' Value='#BG#'/>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='0,0,1,1'/>
  <Setter Property='Padding' Value='8,0,8,0'/>
  <Setter Property='HorizontalContentAlignment' Value='Left'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='" + type + @"'>
        <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                            VerticalAlignment='Center'/>
        </Border>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string CellXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='DataGridCell'>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='0'/>
  <Setter Property='Padding' Value='6,0,6,0'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='DataGridCell'>
        <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter VerticalAlignment='Center'/>
        </Border>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Style.Triggers>
    <Trigger Property='IsSelected' Value='True'>
      <Setter Property='Background' Value='#AC#'/>
      <Setter Property='Foreground' Value='White'/>
    </Trigger>
  </Style.Triggers>
</Style>";
        }

        private string RowXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='DataGridRow'>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='Foreground' Value='#FG#'/>
</Style>";
        }

        private void Add(Dictionary<string, Style> map, string key, string xaml)
        {
            Style style = ParseStyle(T(xaml));
            if (style != null) map[key] = style;
        }

        /// <summary>最近一次样式 XAML 解析失败信息（诊断用）。</summary>
        public string StyleError;

        /// <summary>调亮（amount&gt;0）或调暗（amount&lt;0）颜色，用于悬停态。</summary>
        public static Color Lighten(Color color, double amount)
        {
            Func<byte, byte> channel = v =>
            {
                double d = amount >= 0 ? v + (255 - v) * amount : v * (1 + amount);
                return (byte)Math.Max(0, Math.Min(255, Math.Round(d)));
            };
            return Color.FromRgb(channel(color.R), channel(color.G), channel(color.B));
        }

        /// <summary>已解析出的样式名（诊断用）。</summary>
        public string[] StyleKeys
        {
            get
            {
                var keys = new List<string>();
                foreach (var kv in Styles) keys.Add(kv.Key);
                keys.Sort(StringComparer.Ordinal);
                return keys.ToArray();
            }
        }

        private Style ParseStyle(string xaml)
        {
            try { return (Style)XamlReader.Parse(xaml); }
            catch (Exception ex)
            {
                StyleError = (StyleError ?? string.Empty) + ex.Message + " | ";
                System.Diagnostics.Debug.WriteLine("主题样式解析失败：" + ex.Message);
                return null;
            }
        }

        private string ButtonXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Setter Property='Foreground' Value='#BT#'/>
  <Setter Property='Background' Value='#BF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='#BB#'/>
  <Setter Property='Padding' Value='14,4,14,4'/>
  <Setter Property='MinHeight' Value='#H#'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='bd' CornerRadius='#R#' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='bd' Property='Background' Value='#AH#'/>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'>
            <Setter TargetName='bd' Property='Opacity' Value='0.82'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter TargetName='bd' Property='Opacity' Value='0.45'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string ButtonSecondaryXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='14,4,14,4'/>
  <Setter Property='MinHeight' Value='#H#'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='SnapsToDevicePixels' Value='True'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='bd' CornerRadius='#R#' Background='{TemplateBinding Background}'
                BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'
                Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
            <Setter TargetName='bd' Property='Background' Value='#BG#'/>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'>
            <Setter TargetName='bd' Property='Opacity' Value='0.85'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter TargetName='bd' Property='Opacity' Value='0.45'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string TextBoxXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='8,3,8,3'/>
  <Setter Property='MinHeight' Value='#H#'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='SelectionBrush' Value='#AC#'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='TextBox'>
        <Border x:Name='bd' CornerRadius='#R#' Background='{TemplateBinding Background}'
                BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
          <Grid>
            <TextBlock x:Name='ph' Text='{TemplateBinding Tag}' Foreground='#MU#' Margin='9,0,0,0'
                       VerticalAlignment='Center' HorizontalAlignment='Left' IsHitTestVisible='False'
                       Visibility='Collapsed' TextTrimming='CharacterEllipsis'/>
            <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
          </Grid>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='Text' Value=''>
            <Setter TargetName='ph' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsKeyboardFocusWithin' Value='True'>
            <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter TargetName='bd' Property='Opacity' Value='0.6'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string ComboXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='MinHeight' Value='#H#'/>
  <Setter Property='Padding' Value='8,3,26,3'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ComboBox'>
        <Grid>
          <ToggleButton x:Name='toggle' Focusable='False' ClickMode='Press'
                        IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
            <ToggleButton.Template>
              <ControlTemplate TargetType='ToggleButton'>
                <Border x:Name='bd' CornerRadius='#R#' Background='#SF#' BorderBrush='#BD#' BorderThickness='1'>
                  <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0'
                        Data='M 0 0 L 4 4 L 8 0' Stroke='#MU#' StrokeThickness='1.6'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'>
                    <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
                  </Trigger>
                  <Trigger Property='IsChecked' Value='True'>
                    <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter x:Name='cp' IsHitTestVisible='False' Margin='{TemplateBinding Padding}'
                            VerticalAlignment='Center' HorizontalAlignment='Left'
                            Content='{TemplateBinding SelectionBoxItem}'
                            ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                            ContentStringFormat='{TemplateBinding SelectionBoxItemStringFormat}'/>
          <Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Bottom'
                 IsOpen='{TemplateBinding IsDropDownOpen}' PopupAnimation='Slide' StaysOpen='False'>
            <Border x:Name='drop' CornerRadius='#RIN#' Background='#SF#' BorderBrush='#BD#' BorderThickness='1' Margin='0,3,0,0'
                    MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='240'>
              <ScrollViewer VerticalScrollBarVisibility='Auto'>
                <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
              </ScrollViewer>
            </Border>
          </Popup>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.6'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string CheckBoxXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='CheckBox'>
        <StackPanel Orientation='Horizontal' Background='Transparent'>
          <Border x:Name='box' Width='16' Height='16' CornerRadius='#RIN#' Background='#SF#'
                  BorderBrush='#BD#' BorderThickness='1' VerticalAlignment='Center'>
            <Path x:Name='tick' Data='M 3 8 L 6.5 11.5 L 12.5 4' Stroke='White' StrokeThickness='2'
                  StrokeStartLineCap='Round' StrokeEndLineCap='Round' Visibility='Collapsed' Stretch='None'/>
          </Border>
          <ContentPresenter Margin='8,0,0,0' VerticalAlignment='Center'/>
        </StackPanel>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='box' Property='Background' Value='#AC#'/>
            <Setter TargetName='box' Property='BorderBrush' Value='#AC#'/>
            <Setter TargetName='tick' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='box' Property='BorderBrush' Value='#AC#'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.5'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string RadioButtonXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='RadioButton'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='RadioButton'>
        <StackPanel Orientation='Horizontal' Background='Transparent'>
          <Grid Width='16' Height='16' VerticalAlignment='Center'>
            <Ellipse x:Name='ring' Fill='#SF#' Stroke='#BD#' StrokeThickness='1'/>
            <Ellipse x:Name='dot' Width='8' Height='8' Fill='#AC#' Visibility='Collapsed'/>
          </Grid>
          <ContentPresenter Margin='8,0,0,0' VerticalAlignment='Center'/>
        </StackPanel>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='ring' Property='Stroke' Value='#AC#'/>
            <Setter TargetName='dot' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='ring' Property='Stroke' Value='#AC#'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.5'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string BoxXaml(string type)
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='" + type + @"'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='4'/>
  <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Auto'/>
</Style>";
        }

        private string GridXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='DataGrid'>
  <Setter Property='Foreground' Value='#FG#'/>
  <Setter Property='Background' Value='#SF#'/>
  <Setter Property='BorderBrush' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='1'/>
  <Setter Property='RowBackground' Value='#SF#'/>
  <Setter Property='AlternatingRowBackground' Value='#BG#'/>
  <Setter Property='GridLinesVisibility' Value='Horizontal'/>
  <Setter Property='HorizontalGridLinesBrush' Value='#BD#'/>
  <Setter Property='HeadersVisibility' Value='Column'/>
  <Setter Property='RowHeight' Value='26'/>
  <Setter Property='ColumnHeaderHeight' Value='30'/>
  <Setter Property='SelectionMode' Value='Single'/>
</Style>";
        }

        private string ProgressXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ProgressBar'>
  <Setter Property='Foreground' Value='#AC#'/>
  <Setter Property='Background' Value='#BD#'/>
  <Setter Property='BorderThickness' Value='0'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ProgressBar'>
        <Border x:Name='track' CornerRadius='#RIN#' Background='{TemplateBinding Background}' ClipToBounds='True'>
          <Grid>
            <Rectangle x:Name='PART_Track'/>
            <Border x:Name='PART_Indicator' CornerRadius='#RIN#' Background='{TemplateBinding Foreground}'
                    HorizontalAlignment='Left'/>
          </Grid>
        </Border>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }

        private string TabItemXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TabItem'>
  <Setter Property='Foreground' Value='#MU#'/>
  <Setter Property='Padding' Value='14,7,14,7'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='TabItem'>
        <Border x:Name='bd' CornerRadius='#RIN#' Background='Transparent' Padding='{TemplateBinding Padding}'
                BorderBrush='Transparent' BorderThickness='0,0,0,2'>
          <ContentPresenter ContentSource='Header' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsSelected' Value='True'>
            <Setter TargetName='bd' Property='BorderBrush' Value='#AC#'/>
            <Setter Property='Foreground' Value='#FG#'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='bd' Property='Background' Value='#BG#'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }
        private string SliderXaml()
        {
            return @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
  <Setter Property='Foreground' Value='#AC#'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Slider'>
        <Grid Background='Transparent'>
          <Border Height='4' CornerRadius='2' Background='#BD#' VerticalAlignment='Center'/>
          <Track x:Name='PART_Track' VerticalAlignment='Center'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Height='4' CornerRadius='2' Background='#AC#'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb Width='16' Height='16'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='th' CornerRadius='8' Background='#SF#' BorderBrush='#AC#' BorderThickness='2'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='th' Property='Background' Value='#AC#'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='Transparent'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
        }
    }
}
