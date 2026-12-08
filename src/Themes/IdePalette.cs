using System;
using System.Windows;
using System.Windows.Media;

namespace FreePressIde.Themes
{
    /// <summary>
    /// 全局调色板：整套界面只认这里的一份"语义色"。
    ///
    /// 为什么要有它（这是"控件颜色乱变"的总根源）：
    ///  以前切主题是"临时造一批 SolidColorBrush 塞进资源字典"。只要某段代码在切换之前
    ///  抓过旧画刷（TabItem 的 SelectionChanged 回调、列表的 ItemContainerStyle、
    ///  运行时 new 出来的控件……），那份引用就永远停在旧颜色上 ——
    ///  于是深色界面里会莫名其妙冒出一条白标签栏、某个列表选中后变白底，
    ///  而且"时有时无"，因为它取决于你何时点了哪个标签页。
    ///
    /// 现在的约定：
    ///  1. 画刷集中在这里创建/更新，**颜色变了就换成新实例**，并重新登记到资源字典；
    ///  2. 界面上一律用 DynamicResource 引用（或 SetResourceReference），
    ///     这样资源一换，控件立刻跟着换 —— 不存在"漏掉哪个控件"；
    ///  3. 代码里不要 `control.Background = IdePalette.Xxx`（那是把某一刻的颜色钉死），
    ///     要用 <c>SetResourceReference</c>。
    ///
    /// 同时登记三类键：
    ///  · Ide*Brush —— 自己 XAML 用的语义色；
    ///  · HandyControl 的 RegionBrush/PrimaryTextBrush/… —— 它的模板引用这些；
    ///  · SystemColors.*BrushKey —— WPF 原生模板（TreeViewItem 未激活选中态、Menu、
    ///    ToolBar、ScrollBar、默认 Window 背景）全都读系统键，不覆盖就会出现
    ///    "失去焦点后选中态变白"（系统给的就是 InactiveSelectionHighlightBrush 浅灰白）。
    /// </summary>
    internal static class IdePalette
    {
        private static bool _stylesInstalled;

        // ---- 语义色 ----
        public static SolidColorBrush Background { get; private set; }
        public static SolidColorBrush Panel { get; private set; }
        public static SolidColorBrush PanelText { get; private set; }
        public static SolidColorBrush Section { get; private set; }
        public static SolidColorBrush Foreground { get; private set; }
        public static SolidColorBrush DimForeground { get; private set; }
        public static SolidColorBrush Border { get; private set; }
        public static SolidColorBrush Accent { get; private set; }
        public static SolidColorBrush OnAccent { get; private set; }
        public static SolidColorBrush AccentMuted { get; private set; }
        public static SolidColorBrush Input { get; private set; }
        public static SolidColorBrush Button { get; private set; }
        public static SolidColorBrush Thumb { get; private set; }
        public static SolidColorBrush Success { get; private set; }
        public static SolidColorBrush Error { get; private set; }
        public static SolidColorBrush Warning { get; private set; }

        static IdePalette()
        {
            // 默认给一套深色，保证"还没读过设置"时也不会闪白
            Set(new ThemeColors
            {
                Background = Color.FromRgb(0x1E, 0x1E, 0x1E),
                Panel = Color.FromRgb(0x25, 0x25, 0x26),
                Section = Color.FromRgb(0x2D, 0x2D, 0x2D),
                Foreground = Color.FromRgb(0xD4, 0xD4, 0xD4),
                DimForeground = Color.FromRgb(0x9A, 0x9A, 0x9A),
                Border = Color.FromRgb(0x3C, 0x3C, 0x3C),
                Accent = Color.FromRgb(0x0A, 0x84, 0xFF),
                InputBackground = Color.FromRgb(0x3C, 0x3C, 0x3C),
                ButtonBackground = Color.FromRgb(0x2D, 0x2D, 0x2D),
                Thumb = Color.FromRgb(0x79, 0x79, 0x79),
                Success = Color.FromRgb(0x6A, 0x99, 0x55),
                Error = Color.FromRgb(0xF4, 0x47, 0x47),
                Warning = Color.FromRgb(0xD7, 0xBA, 0x7D)
            });
        }

        /// <summary>切主题：更新语义色并重新登记到 Application.Resources。</summary>
        public static void Set(ThemeColors c)
        {
            if (c == null)
            {
                return;
            }
            Background = Make(c.Background);
            Panel = Make(c.Panel);
            Section = Make(c.Section);
            Foreground = Make(c.Foreground);
            PanelText = Make(c.DimForeground);
            DimForeground = Make(c.DimForeground);
            Border = Make(c.Border);
            Accent = Make(c.Accent);
            Input = Make(c.InputBackground);
            Button = Make(c.ButtonBackground);
            Thumb = Make(c.Thumb);
            Success = Make(c.Success);
            Error = Make(c.Error);
            Warning = Make(c.Warning);

            // 强调色上的文字：强调色太亮时退回背景色，保证可读（导入主题可能出现亮黄强调色）
            double luminance = (0.299 * c.Accent.R + 0.587 * c.Accent.G + 0.114 * c.Accent.B) / 255.0;
            OnAccent = Make(luminance > 0.62 ? c.Background : Colors.White);
            // 未激活选中态：强调色向背景压暗，仍是蓝（而不是系统的浅灰白）
            AccentMuted = Make(Blend(c.Accent, c.Background, 0.78));

            Apply();
        }

        /// <summary>把当前调色板写进 Application.Resources（可重复调用）。</summary>
        public static void Apply()
        {
            Application app = Application.Current;
            if (app == null)
            {
                return;
            }
            Register(app.Resources);
            RegisterSystemBrushes(app.Resources);
            if (!_stylesInstalled)
            {
                _stylesInstalled = true;
                // 隐式样式只装一次；里面全部是 DynamicResource，颜色自然跟着变
                IdeThemeStyles.InstallApplicationStyles();
            }
        }

        /// <summary>把画刷挂到指定资源字典（Application 或某个窗口都行）。</summary>
        public static void Register(ResourceDictionary target)
        {
            if (target == null)
            {
                return;
            }
            target["IdeBackgroundBrush"] = Background;
            target["IdePanelBrush"] = Panel;
            target["IdePanelTextBrush"] = PanelText;
            target["IdeSectionBrush"] = Section;
            target["IdeForegroundBrush"] = Foreground;
            target["IdeDimForegroundBrush"] = DimForeground;
            target["IdeBorderBrush"] = Border;
            target["IdeAccentBrush"] = Accent;
            target["IdeAccentMutedBrush"] = AccentMuted;
            target["IdeOnAccentBrush"] = OnAccent;
            target["IdeInputBrush"] = Input;
            target["IdeButtonBrush"] = Button;
            target["IdeThumbBrush"] = Thumb;
            target["IdeSuccessBrush"] = Success;
            target["IdeErrorBrush"] = Error;
            target["IdeWarningBrush"] = Warning;

            // HandyControl 的模板只引用这些键，不覆盖就等于"主题只换了一半"
            target["RegionBrush"] = Panel;
            target["SecondaryRegionBrush"] = Section;
            target["ThirdlyRegionBrush"] = Border;
            target["BackgroundBrush"] = Background;
            target["BorderBrush"] = Border;
            target["SecondaryBorderBrush"] = Border;
            target["PrimaryTextBrush"] = Foreground;
            target["SecondaryTextBrush"] = DimForeground;
            target["ThirdlyTextBrush"] = DimForeground;
            target["ReverseTextBrush"] = Background;
            target["SelectedBrush"] = Accent;
            target["SelectionBrush"] = Accent;
            target["HighlightBrush"] = Section;
        }

        /// <summary>
        /// 覆盖 WPF 的系统画刷键。这几个键不跟着主题走的话：
        ///  · InactiveSelectionHighlightBrush → 列表/树一失去焦点，选中行就变浅灰白底；
        ///  · ControlBrush / WindowBrush        → 没显式设 Background 的窗口是白底；
        ///  · Menu*/ScrollBar*                  → 右键菜单、滚动条白底。
        /// </summary>
        private static void RegisterSystemBrushes(ResourceDictionary res)
        {
            res[SystemColors.HighlightBrushKey] = Accent;
            res[SystemColors.HighlightTextBrushKey] = OnAccent;
            res[SystemColors.InactiveSelectionHighlightBrushKey] = AccentMuted;
            res[SystemColors.InactiveSelectionHighlightTextBrushKey] = OnAccent;
            res[SystemColors.ControlBrushKey] = Panel;
            res[SystemColors.ControlTextBrushKey] = Foreground;
            res[SystemColors.WindowBrushKey] = Background;
            res[SystemColors.WindowTextBrushKey] = Foreground;
            res[SystemColors.GrayTextBrushKey] = DimForeground;
            res[SystemColors.MenuBrushKey] = Section;
            res[SystemColors.MenuBarBrushKey] = Section;
            res[SystemColors.MenuTextBrushKey] = Foreground;
            res[SystemColors.MenuHighlightBrushKey] = Accent;
            res[SystemColors.ScrollBarBrushKey] = Panel;
            res[SystemColors.AppWorkspaceBrushKey] = Background;
        }

        /// <summary>新建一把画刷。不冻结（冻结后就不能改色了）。</summary>
        private static SolidColorBrush Make(Color color)
        {
            return new SolidColorBrush(color);
        }

        private static Color Blend(Color top, Color bottom, double keep)
        {
            Func<byte, byte, byte> mix = (t, b) => (byte)Math.Max(0, Math.Min(255, t * keep + b * (1 - keep)));
            return Color.FromRgb(mix(top.R, bottom.R), mix(top.G, bottom.G), mix(top.B, bottom.B));
        }
    }
}
