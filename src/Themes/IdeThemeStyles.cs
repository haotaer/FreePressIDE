using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FreePressIde.Themes
{
    /// <summary>
    /// 主题的"兜底样式"：按控件类型装隐式样式（Style 的 key 就是 typeof(T)）。
    ///
    /// 为什么需要它：IdeTheme 那套是"每个控件手工刷一遍"，靠人记得调用。
    /// 只要漏一个 —— 或者干脆是运行时 new 出来的（QuickPick 的输入框、混淆窗口的日志框、
    /// ComboBox 的下拉列表、右键菜单、调试面板的局部变量/调用栈……）—— 深色主题下就会冒出白块。
    ///
    /// 两个关键设计：
    ///  1. 装在 <b>Application.Resources</b> 而不是窗口资源。控件是在 InitializeComponent 时
    ///     解析 Style 的，窗口构造函数后写入资源已经太晚（这就是"底部三个调试面板一直是白底"的原因）。
    ///  2. 所有颜色都是 <b>DynamicResource</b>，所以样式只装一次，切换主题时颜色自动跟随。
    ///
    /// 已有的隐式样式（HandyControl 的那套）会作为 BasedOn 保留，只覆盖颜色，
    /// 不破坏原有模板与圆角/悬停动画。
    /// </summary>
    internal static class IdeThemeStyles
    {
        private static bool _installed;

        public const string InputBrushKey = "IdeInputBrush";
        public const string ButtonBrushKey = "IdeButtonBrush";
        public const string DimForegroundKey = "IdeDimForegroundBrush";
        public const string ThumbBrushKey = "IdeThumbBrush";

        /// <summary>装一次即可；重复调用会直接返回（否则 Style 会自己 BasedOn 自己，无限套娃）。</summary>
        public static void InstallApplicationStyles()
        {
            if (_installed)
            {
                return;
            }
            Application app = Application.Current;
            if (app == null)
            {
                return;
            }
            _installed = true;
            ResourceDictionary res = app.Resources;

            // ---- 输入类：白底主凶（调试面板的局部变量/调用栈就是 TextBox） ----
            StyleFor(res, typeof(TextBox), InputBrushKey, "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(PasswordBox), InputBrushKey, "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(RichTextBox), InputBrushKey, "IdeForegroundBrush", "IdeBorderBrush");

            // ---- 下拉框：默认模板里 ToggleButton + Popup 都是白底 ----
            StyleFor(res, typeof(ComboBox), InputBrushKey, "IdeForegroundBrush", "IdeBorderBrush");
            ItemStyleFor(res, typeof(ComboBoxItem), "IdePanelBrush", "IdeForegroundBrush");
            // 注意：ListBoxItem / ListViewItem / TreeViewItem 不在这里装隐式样式。
            // 这些容器在窗口里通常已经用 x:Key 的样式（IdeFlatListItem 之类）显式指定了，
            // 再叠一层隐式样式会在部分控件上把模板里的 ContentPresenter 顶掉，表现为"列表一片空白"。
            ItemStyleFor(res, typeof(DataGridRow), "IdePanelBrush", "IdePanelTextBrush");
            ItemStyleFor(res, typeof(DataGridCell), "IdePanelBrush", "IdePanelTextBrush");
            ItemStyleFor(res, typeof(MenuItem), "IdeSectionBrush", "IdeForegroundBrush");

            // ---- 列表/树/表格宿主 ----
            // 只刷底色和边框，不动 ItemsPanel/ItemContainerStyle，避免把已有模板顶掉。
            StyleFor(res, typeof(ListBox), "IdePanelBrush", null, "IdeBorderBrush");
            StyleFor(res, typeof(ListView), "IdePanelBrush", null, "IdeBorderBrush");
            StyleFor(res, typeof(TreeView), "IdePanelBrush", null, "IdeBorderBrush");
            StyleFor(res, typeof(DataGrid), "IdePanelBrush", null, "IdeBorderBrush");
            StyleFor(res, typeof(DataGridColumnHeader), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");

            // ---- 按钮：默认是浅灰渐变 ----
            StyleFor(res, typeof(Button), ButtonBrushKey, "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(RepeatButton), ButtonBrushKey, "IdeForegroundBrush", "IdeBorderBrush");

            // ---- 勾选类 ----
            StyleFor(res, typeof(CheckBox), null, "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(RadioButton), null, "IdeForegroundBrush", "IdeBorderBrush");

            // ---- 弹出层：菜单/右键菜单/提示 ----
            StyleFor(res, typeof(Menu), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(ContextMenu), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(ToolTip), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(Separator), "IdeBorderBrush", null, null);

            // ---- 容器类 ----
            StyleFor(res, typeof(GroupBox), "IdePanelBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(Expander), "IdePanelBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(TabControl), "IdePanelBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(TabItem), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(StatusBar), "IdeSectionBrush", "IdeForegroundBrush", "IdeBorderBrush");
            StyleFor(res, typeof(ProgressBar), InputBrushKey, "IdeAccentBrush", "IdeBorderBrush");
            StyleFor(res, typeof(Slider), "IdeBorderBrush", "IdeAccentBrush", null);
            StyleFor(res, typeof(Label), null, "IdeForegroundBrush", null);

            // ---- 滚动条：默认浅灰，深色下整条像一根白条 ----
            StyleFor(res, typeof(ScrollBar), "IdeBackgroundBrush", null, null);
            StyleFor(res, typeof(Thumb), ThumbBrushKey, null, null);
        }

        /// <summary>
        /// 给某个控件类型加（或包装已有的）隐式样式。
        /// backgroundKey 为 null 表示不动背景（比如 CheckBox 要透明才好看）。
        /// </summary>
        private static void StyleFor(ResourceDictionary res, Type type,
            string backgroundKey, string foregroundKey, string borderKey)
        {
            Style baseStyle = res[type] as Style;
            var style = baseStyle != null ? new Style(type, baseStyle) : new Style(type);

            AddDynamic(style, type, Control.BackgroundProperty, backgroundKey);
            AddDynamic(style, type, Control.ForegroundProperty, foregroundKey);
            AddDynamic(style, type, Control.BorderBrushProperty, borderKey);

            // TextBox 的光标/选区不跟着走的话，深色下是一根黑线
            if (type == typeof(TextBox) || type == typeof(RichTextBox))
            {
                AddDynamic(style, type, TextBoxBase.CaretBrushProperty, "IdeForegroundBrush");
                AddDynamic(style, type, TextBoxBase.SelectionBrushProperty, "IdeAccentBrush");
            }

            res[type] = style;
        }

        /// <summary>列表项/菜单项：底色 + 文字，并覆盖悬停/选中的白块。</summary>
        private static void ItemStyleFor(ResourceDictionary res, Type type, string backgroundKey, string foregroundKey)
        {
            Style baseStyle = res[type] as Style;
            var style = baseStyle != null ? new Style(type, baseStyle) : new Style(type);

            AddDynamic(style, type, Control.BackgroundProperty, backgroundKey);
            AddDynamic(style, type, Control.ForegroundProperty, foregroundKey);
            AddDynamic(style, type, Control.BorderBrushProperty, null);

            // 悬停：强调色压暗一半，避免"鼠标一划过就一条白"
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("IdePanelBrush")));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("IdeAccentBrush")));
            style.Triggers.Add(hover);

            res[type] = style;
        }

        private static void AddDynamic(Style style, Type target, DependencyProperty property, string key)
        {
            if (string.IsNullOrEmpty(key) || property == null)
            {
                return;
            }
            if (!property.OwnerType.IsAssignableFrom(target) && !target.IsSubclassOf(property.OwnerType))
            {
                return;
            }
            style.Setters.Add(new Setter(property, new DynamicResourceExtension(key)));
        }
    }

    /// <summary>
    /// 主题解析出来的颜色，供主题管理器写入窗口资源。
    /// 兜底样式只引用这些资源的名字，不直接持有颜色，所以切换主题不需要重建样式。
    /// </summary>
    internal sealed class ThemeColors
    {
        public Color Background;
        public Color Panel;
        public Color Section;
        public Color Foreground;
        public Color DimForeground;
        public Color Border;
        public Color Accent;
        public Color InputBackground;
        public Color ButtonBackground;
        public Color Thumb;
        public Color Success;
        public Color Error;
        public Color Warning;
    }
}
