using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreePressIde.Themes
{
    /// <summary>
    /// 二级窗口（Git / AI / DCL 设计器 / XAML 设计器 / QuickPick / 各种对话框）用的主题工具。
    ///
    /// 这些窗口的控件是 C# 里 new 出来的，XAML 里那些 {DynamicResource IdeXxxBrush} 用不上；
    /// 之前它们的颜色全是写死的 Brushes.White / Color.FromRgb(0xF5,0xF5,0xF5)，
    /// 于是深色主题下点开任何一个二级窗口都是刺眼的白底 —— 这就是"二级界面不跟主题"的根因。
    ///
    /// 用法：窗口构造函数里 <c>IdeTheme.Apply(this);</c>，然后把写死的颜色换成
    /// <c>IdeTheme.FillPanel(border)</c> 这类调用（SetResourceReference 是动态的，切换主题会自动变）。
    /// </summary>
    public static class IdeTheme
    {
        public const string BackgroundKey = "IdeBackgroundBrush";   // 编辑区/内容底
        public const string PanelKey = "IdePanelBrush";             // 侧栏/面板底
        public const string PanelTextKey = "IdePanelTextBrush";     // 侧栏文字
        public const string SectionKey = "IdeSectionBrush";         // 分组标题/标题条
        public const string ForegroundKey = "IdeForegroundBrush";   // 主文字
        public const string BorderKey = "IdeBorderBrush";
        public const string AccentKey = "IdeAccentBrush";
        public const string SuccessKey = "IdeSuccessBrush";
        public const string ErrorKey = "IdeErrorBrush";
        public const string WarningKey = "IdeWarningBrush";

        /// <summary>当前是不是深色主题（决定某些"半透明叠加色"该往哪边压）。</summary>
        public static bool IsDark
        {
            get
            {
                ThemeManager manager = ThemeManager.Instance;
                return manager != null && manager.Current != null && manager.Current.IsDark;
            }
        }

        /// <summary>把当前主题铺到这个窗口（设置窗口资源 + 刷菜单/工具栏/状态栏/Tab）。</summary>
        public static void Apply(Window window)
        {
            ThemeManager.ApplyCurrent(window);
            // 图标顺手带上：之前所有二级窗口都是默认的空白图标
            IdeIcons.ApplyTo(window);
        }

        // ---- 绑定（用动态资源，切换主题自动跟随） ----

        public static void Bind(FrameworkElement element, DependencyProperty property, string key)
        {
            if (element == null || property == null)
            {
                return;
            }
            element.SetResourceReference(property, key);
        }

        /// <summary>设为"内容底色"（编辑器/画布一类）。</summary>
        public static void Back(Control control)
        {
            Bind(control, Control.BackgroundProperty, BackgroundKey);
            Bind(control, Control.ForegroundProperty, ForegroundKey);
        }

        /// <summary>设为"面板底色"（侧栏、列表、工具窗口）。</summary>
        public static void FillPanel(Control control)
        {
            Bind(control, Control.BackgroundProperty, PanelKey);
            Bind(control, Control.ForegroundProperty, PanelTextKey);
        }

        public static void FillPanel(Panel panel)
        {
            Bind(panel, Panel.BackgroundProperty, PanelKey);
        }

        public static void FillPanel(Border border)
        {
            Bind(border, Border.BackgroundProperty, PanelKey);
        }

        /// <summary>分组标题条 / 表头。</summary>
        public static void Section(Control control)
        {
            Bind(control, Control.BackgroundProperty, SectionKey);
            Bind(control, Control.ForegroundProperty, ForegroundKey);
        }

        public static void Section(TextBlock block)
        {
            Bind(block, TextBlock.BackgroundProperty, SectionKey);
            Bind(block, TextBlock.ForegroundProperty, ForegroundKey);
        }

        public static void Section(Border border)
        {
            Bind(border, Border.BackgroundProperty, SectionKey);
            Bind(border, Border.BorderBrushProperty, BorderKey);
        }

        /// <summary>主文字色。</summary>
        public static void Fore(Control control)
        {
            Bind(control, Control.ForegroundProperty, ForegroundKey);
        }

        public static void Fore(TextBlock block)
        {
            Bind(block, TextBlock.ForegroundProperty, ForegroundKey);
        }

        /// <summary>次要文字色（说明、行号、占位提示）。</summary>
        public static void ForeDim(Control control)
        {
            Bind(control, Control.ForegroundProperty, "ThirdlyTextBrush");
        }

        public static void ForeDim(TextBlock block)
        {
            Bind(block, TextBlock.ForegroundProperty, "ThirdlyTextBrush");
        }

        /// <summary>边框色。</summary>
        public static void Outline(Control control)
        {
            Bind(control, Control.BorderBrushProperty, BorderKey);
        }

        /// <summary>输入框：面板底 + 主文字 + 边框。</summary>
        public static void Input(Control control)
        {
            Bind(control, Control.BackgroundProperty, BackgroundKey);
            Bind(control, Control.ForegroundProperty, ForegroundKey);
            Bind(control, Control.BorderBrushProperty, BorderKey);
        }

        /// <summary>列表/表格一类：面板底 + 文字 + 边框。</summary>
        public static void List(Control control)
        {
            Bind(control, Control.BackgroundProperty, PanelKey);
            Bind(control, Control.ForegroundProperty, PanelTextKey);
            Bind(control, Control.BorderBrushProperty, BorderKey);
        }

        /// <summary>整窗默认：窗口底 + 主文字。</summary>
        public static void Whole(Window window)
        {
            Bind(window, Window.BackgroundProperty, BackgroundKey);
            Bind(window, Window.ForegroundProperty, ForegroundKey);
        }
    }
}
