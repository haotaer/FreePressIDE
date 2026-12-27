using System;
using System.Collections.Generic;

namespace FreePressIde.Fdcl
{
    /// <summary>属性编辑器类型：决定属性面板用哪种输入控件。</summary>
    public enum FdclPropKind
    {
        Text,
        Number,
        Bool,
        Enum,
        Color,
        File,
        Folder
    }

    /// <summary>一个属性的定义：名字、编辑器类型、默认值、分类、枚举可选项。</summary>
    public sealed class FdclPropDef
    {
        public string Name;
        public FdclPropKind Kind;
        public object Default;
        public string Category;
        public string[] Options;
        public string Hint;

        public FdclPropDef(string name, FdclPropKind kind, object value, string category,
                           string[] options = null, string hint = null)
        {
            Name = name;
            Kind = kind;
            Default = value;
            Category = category ?? "常用";
            Options = options;
            Hint = hint;
        }
    }

    /// <summary>
    /// 控件属性模板：每种控件类型出厂自带的属性集。
    /// 设计器新增控件时按这里灌默认值，属性面板按这里决定编辑器类型。
    /// 与 OpenDCL 的控件属性一一对应，另加 FDCL 自己的扩展属性（placeholder / accent / variant 等）。
    /// </summary>
    public static class FdclControlSchema
    {
        private static readonly Dictionary<FdclControlType, List<FdclPropDef>> Map =
            new Dictionary<FdclControlType, List<FdclPropDef>>();

        private static readonly string[] AlignOptions = { "Left", "Center", "Right", "Stretch" };
        private static readonly string[] VAlignOptions = { "Top", "Center", "Bottom", "Stretch" };
        private static readonly string[] OrientationOptions = { "Horizontal", "Vertical" };
        private static readonly string[] VariantOptions = { "primary", "secondary" };
        private static readonly string[] ThemeOptions = { "classic", "light", "dark" };
        private static readonly string[] StretchOptions = { "Uniform", "Fill", "None", "UniformToFill" };

        static FdclControlSchema()
        {
            // ---------- 容器 ----------
            Add(FdclControlType.Dialog,
                P("Width", FdclPropKind.Number, 480.0, "布局"),
                P("Height", FdclPropKind.Number, 320.0, "布局"),
                P("Header", FdclPropKind.Text, "对话框", "常用"),
                P("Padding", FdclPropKind.Text, "8", "布局"),
                P("Theme", FdclPropKind.Enum, "", "外观", ThemeOptions, "空=跟随运行时主题"),
                P("Resizable", FdclPropKind.Bool, false, "外观"),
                P("Topmost", FdclPropKind.Bool, false, "外观"),
                P("Shortcuts", FdclPropKind.Text, "escape=cancel;enter=ok", "交互"));

            Add(FdclControlType.GroupBox,
                P("Header", FdclPropKind.Text, "分组", "常用"),
                P("Padding", FdclPropKind.Text, "6", "布局"));
            Add(FdclControlType.Expander,
                P("Header", FdclPropKind.Text, "展开项", "常用"),
                P("IsExpanded", FdclPropKind.Bool, true, "常用"));
            Add(FdclControlType.TabControl);
            Add(FdclControlType.TabItem,
                P("Header", FdclPropKind.Text, "选项页", "常用"),
                P("IsSelected", FdclPropKind.Bool, false, "行为"),
                P("ToolTip", FdclPropKind.Text, "", "常用"));
            Add(FdclControlType.StackPanel,
                P("Orientation", FdclPropKind.Enum, "Vertical", "布局", OrientationOptions),
                P("Gap", FdclPropKind.Number, 6.0, "布局"));
            Add(FdclControlType.Card,
                P("Header", FdclPropKind.Text, "卡片", "常用"),
                P("CornerRadius", FdclPropKind.Number, 6.0, "外观"),
                P("Padding", FdclPropKind.Text, "10", "布局"));
            Add(FdclControlType.ScrollViewer,
                P("VerticalScrollBarVisibility", FdclPropKind.Enum, "Auto", "布局", new[] { "Auto", "Visible", "Hidden", "Disabled" }),
                P("HorizontalScrollBarVisibility", FdclPropKind.Enum, "Auto", "布局", new[] { "Auto", "Visible", "Hidden", "Disabled" }));

            // ---------- 输入 ----------
            Add(FdclControlType.TextBox,
                P("Text", FdclPropKind.Text, "", "常用"),
                P("Placeholder", FdclPropKind.Text, "请输入", "常用"),
                P("MaxLength", FdclPropKind.Number, 0.0, "行为", null, "0=不限"),
                P("ReadOnly", FdclPropKind.Bool, false, "行为"),
                P("Multiline", FdclPropKind.Bool, false, "行为"),
                P("TextAlignment", FdclPropKind.Enum, "Left", "外观", AlignOptions));
            Add(FdclControlType.NumericBox,
                P("Value", FdclPropKind.Number, 0.0, "常用"),
                P("Minimum", FdclPropKind.Number, 0.0, "范围"),
                P("Maximum", FdclPropKind.Number, 100.0, "范围"),
                P("Step", FdclPropKind.Number, 1.0, "范围"),
                P("Decimals", FdclPropKind.Number, 0.0, "范围"),
                P("Placeholder", FdclPropKind.Text, "0", "常用"));
            Add(FdclControlType.PasswordBox,
                P("PasswordChar", FdclPropKind.Text, "●", "常用"),
                P("MaxLength", FdclPropKind.Number, 0.0, "行为"),
                P("Placeholder", FdclPropKind.Text, "密码", "常用"));
            Add(FdclControlType.RichTextBox,
                P("Text", FdclPropKind.Text, "", "常用"),
                P("IsReadOnly", FdclPropKind.Bool, false, "行为"),
                P("FontSize", FdclPropKind.Number, 12.0, "外观"),
                P("AcceptsTab", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.ComboBox,
                P("Items", FdclPropKind.Text, "选项A|选项B|选项C", "数据", null, "用 | 或换行分隔"),
                P("SelectedIndex", FdclPropKind.Number, 0.0, "数据"),
                P("Editable", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.AutoCompleteBox,
                P("Items", FdclPropKind.Text, "选项A|选项B", "数据"),
                P("Text", FdclPropKind.Text, "", "常用"),
                P("Placeholder", FdclPropKind.Text, "输入以筛选", "常用"));

            // ---------- 选择 ----------
            Add(FdclControlType.CheckBox,
                P("Content", FdclPropKind.Text, "勾选项", "常用"),
                P("IsChecked", FdclPropKind.Bool, false, "常用"),
                P("IsThreeState", FdclPropKind.Bool, false, "行为"),
                P("Foreground", FdclPropKind.Color, "", "外观"));
            Add(FdclControlType.RadioButton,
                P("Content", FdclPropKind.Text, "选项", "常用"),
                P("IsChecked", FdclPropKind.Bool, false, "常用"),
                P("GroupName", FdclPropKind.Text, "", "行为", null, "同组互斥"));
            Add(FdclControlType.ToggleButton,
                P("Content", FdclPropKind.Text, "开关", "常用"),
                P("IsChecked", FdclPropKind.Bool, false, "常用"),
                P("Variant", FdclPropKind.Enum, "primary", "外观", VariantOptions),
                P("Accent", FdclPropKind.Color, "", "外观"));
            Add(FdclControlType.ListBox,
                P("Items", FdclPropKind.Text, "行1|行2|行3", "数据"),
                P("SelectedIndex", FdclPropKind.Number, 0.0, "数据"),
                P("MultiSelect", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.CheckedListBox,
                P("Items", FdclPropKind.Text, "行1|行2|行3", "数据"),
                P("CheckedIndices", FdclPropKind.Text, "0", "数据", null, "逗号分隔，从 0 开始"),
                P("MultiSelect", FdclPropKind.Bool, true, "行为"));
            Add(FdclControlType.ListView,
                P("Columns", FdclPropKind.Text, "列A|列B", "数据"),
                P("Items", FdclPropKind.Text, "", "数据"),
                P("View", FdclPropKind.Enum, "Details", "外观", new[] { "Details", "List", "SmallIcon", "LargeIcon" }));
            Add(FdclControlType.TreeView,
                P("Items", FdclPropKind.Text, "根节点", "数据"),
                P("ShowLines", FdclPropKind.Bool, true, "外观"),
                P("AllowMultiSelect", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.DataGrid,
                P("Columns", FdclPropKind.Text, "列A|列B|列C", "数据"),
                P("RowHeight", FdclPropKind.Number, 22.0, "外观"),
                P("CanUserAddRows", FdclPropKind.Bool, false, "行为"),
                P("ReadOnly", FdclPropKind.Bool, false, "行为"));

            // ---------- 按钮 ----------
            Add(FdclControlType.Button,
                P("Content", FdclPropKind.Text, "按钮", "常用"),
                P("Variant", FdclPropKind.Enum, "primary", "外观", VariantOptions),
                P("Accent", FdclPropKind.Color, "", "外观"),
                P("IsDefault", FdclPropKind.Bool, false, "行为"),
                P("Closes", FdclPropKind.Bool, false, "行为", null, "点击后关闭表单"));
            Add(FdclControlType.ImageButton,
                P("Content", FdclPropKind.Text, "按钮", "常用"),
                P("Image", FdclPropKind.File, "", "图像"),
                P("ImageSize", FdclPropKind.Number, 16.0, "图像"));
            Add(FdclControlType.LinkButton,
                P("Content", FdclPropKind.Text, "链接", "常用"),
                P("Variant", FdclPropKind.Enum, "link", "外观", new[] { "link", "primary" }),
                P("NavigateUrl", FdclPropKind.Text, "", "行为"));
            Add(FdclControlType.SplitButton,
                P("Content", FdclPropKind.Text, "操作", "常用"),
                P("Items", FdclPropKind.Text, "子项1|子项2", "数据"));

            // ---------- 数值 ----------
            Add(FdclControlType.Slider,
                P("Minimum", FdclPropKind.Number, 0.0, "范围"),
                P("Maximum", FdclPropKind.Number, 100.0, "范围"),
                P("Value", FdclPropKind.Number, 0.0, "常用"),
                P("TickFrequency", FdclPropKind.Number, 1.0, "范围"),
                P("IsSnapToTick", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.ScrollBar,
                P("Orientation", FdclPropKind.Enum, "Vertical", "常用", new[] { "Vertical", "Horizontal" }),
                P("Minimum", FdclPropKind.Number, 0.0, "范围"),
                P("Maximum", FdclPropKind.Number, 100.0, "范围"),
                P("Value", FdclPropKind.Number, 0.0, "常用"),
                P("SmallChange", FdclPropKind.Number, 1.0, "行为"),
                P("LargeChange", FdclPropKind.Number, 10.0, "行为"),
                P("ViewportSize", FdclPropKind.Number, 20.0, "行为"));
            Add(FdclControlType.ProgressBar,
                P("Minimum", FdclPropKind.Number, 0.0, "范围"),
                P("Maximum", FdclPropKind.Number, 100.0, "范围"),
                P("Value", FdclPropKind.Number, 30.0, "常用"),
                P("ShowText", FdclPropKind.Bool, true, "外观"));
            Add(FdclControlType.Rating,
                P("Value", FdclPropKind.Number, 3.0, "常用"),
                P("Maximum", FdclPropKind.Number, 5.0, "范围"),
                P("IsReadOnly", FdclPropKind.Bool, false, "行为"));

            // ---------- 日期时间 ----------
            Add(FdclControlType.DatePicker,
                P("SelectedDate", FdclPropKind.Text, "", "常用", null, "yyyy-MM-dd，空=今天"),
                P("Format", FdclPropKind.Text, "yyyy-MM-dd", "外观"),
                P("IsTodayHighlighted", FdclPropKind.Bool, true, "外观"));
            Add(FdclControlType.TimePicker,
                P("Value", FdclPropKind.Text, "00:00", "常用"),
                P("Format", FdclPropKind.Text, "HH:mm", "外观"),
                P("MinuteIncrement", FdclPropKind.Number, 30.0, "行为"));
            Add(FdclControlType.Calendar,
                P("SelectedDate", FdclPropKind.Text, "", "常用"),
                P("DisplayMode", FdclPropKind.Enum, "Month", "外观", new[] { "Month", "Year", "Decade" }),
                P("ShowToday", FdclPropKind.Bool, true, "外观"));

            // ---------- 文本装饰 ----------
            Add(FdclControlType.Label,
                P("Text", FdclPropKind.Text, "标签", "常用"),
                P("FontSize", FdclPropKind.Number, 12.0, "外观"),
                P("Foreground", FdclPropKind.Color, "", "外观"),
                P("Bold", FdclPropKind.Bool, false, "外观"));
            Add(FdclControlType.TextBlock,
                P("Text", FdclPropKind.Text, "文本", "常用"),
                P("TextWrapping", FdclPropKind.Enum, "NoWrap", "布局", new[] { "NoWrap", "Wrap", "WrapWithOverflow" }),
                P("FontSize", FdclPropKind.Number, 12.0, "外观"));
            Add(FdclControlType.Hyperlink,
                P("Text", FdclPropKind.Text, "链接", "常用"),
                P("NavigateUrl", FdclPropKind.Text, "", "行为"),
                P("Foreground", FdclPropKind.Color, "#2563EB", "外观"));
            Add(FdclControlType.Badge,
                P("Text", FdclPropKind.Text, "99+", "常用"),
                P("Background", FdclPropKind.Color, "#E5484D", "外观"),
                P("Foreground", FdclPropKind.Color, "#FFFFFF", "外观"));

            // ---------- 图像 ----------
            Add(FdclControlType.Image,
                P("Source", FdclPropKind.File, "", "图像"),
                P("Stretch", FdclPropKind.Enum, "Uniform", "外观", StretchOptions),
                P("CornerRadius", FdclPropKind.Number, 0.0, "外观"));
            Add(FdclControlType.ImageIcon,
                P("Source", FdclPropKind.File, "", "图像"),
                P("IconSize", FdclPropKind.Number, 16.0, "图像"));

            // ---------- 交互 ----------
            Add(FdclControlType.ColorPicker,
                P("Color", FdclPropKind.Color, "#2563EB", "常用"),
                P("ShowText", FdclPropKind.Bool, true, "外观"),
                P("IsAlphaEnabled", FdclPropKind.Bool, false, "行为"));
            Add(FdclControlType.FilePicker,
                P("Filter", FdclPropKind.Text, "所有文件|*.*", "行为"),
                P("Path", FdclPropKind.Text, "", "常用"),
                P("Title", FdclPropKind.Text, "选择文件", "常用"));
            Add(FdclControlType.FolderPicker,
                P("Path", FdclPropKind.Text, "", "常用"),
                P("Title", FdclPropKind.Text, "选择文件夹", "常用"),
                P("MustExist", FdclPropKind.Bool, true, "行为"));
            Add(FdclControlType.FontPicker,
                P("FontName", FdclPropKind.Text, "宋体", "常用"),
                P("FontSize", FdclPropKind.Number, 12.0, "常用"),
                P("Bold", FdclPropKind.Bool, false, "常用"));

            // ---------- 布局 ----------
            Add(FdclControlType.Separator,
                P("Orientation", FdclPropKind.Enum, "Horizontal", "布局", OrientationOptions),
                P("Thickness", FdclPropKind.Number, 1.0, "外观"),
                P("Color", FdclPropKind.Color, "#D0D5DD", "外观"));
            Add(FdclControlType.Spacer,
                P("Width", FdclPropKind.Number, 8.0, "布局"),
                P("Height", FdclPropKind.Number, 8.0, "布局"),
                P("Grow", FdclPropKind.Bool, false, "布局", null, "占满剩余空间"));

            // ---------- 状态 ----------
            Add(FdclControlType.StatusBar,
                P("Text", FdclPropKind.Text, "就绪", "常用"),
                P("FontSize", FdclPropKind.Number, 12.0, "外观"),
                P("Background", FdclPropKind.Color, "", "外观"));
            Add(FdclControlType.ToolBar,
                P("Items", FdclPropKind.Text, "新建|打开|保存", "数据"),
                P("IconSize", FdclPropKind.Number, 16.0, "外观"),
                P("ShowText", FdclPropKind.Bool, true, "外观"));

            // ---------- 复合按钮行 ----------
            Add(FdclControlType.OkOnly,
                P("AcceptText", FdclPropKind.Text, "确定", "常用"),
                P("Variant", FdclPropKind.Enum, "primary", "外观", VariantOptions),
                P("ShowIcon", FdclPropKind.Bool, false, "外观"));
            Add(FdclControlType.OkCancel,
                P("AcceptText", FdclPropKind.Text, "确定", "常用"),
                P("CancelText", FdclPropKind.Text, "取消", "常用"),
                P("DefaultButton", FdclPropKind.Enum, "accept", "行为", new[] { "accept", "cancel" }));
            Add(FdclControlType.OkCancelHelp,
                P("AcceptText", FdclPropKind.Text, "确定", "常用"),
                P("CancelText", FdclPropKind.Text, "取消", "常用"),
                P("HelpText", FdclPropKind.Text, "帮助", "常用"));
            Add(FdclControlType.OkCancelError,
                P("AcceptText", FdclPropKind.Text, "确定", "常用"),
                P("CancelText", FdclPropKind.Text, "取消", "常用"),
                P("ErrorText", FdclPropKind.Text, "", "常用"));

            // ---------- 高级 ----------
            Add(FdclControlType.PropertyGrid,
                P("SelectedObject", FdclPropKind.Text, "", "常用"),
                P("ShowDescription", FdclPropKind.Bool, true, "外观"),
                P("SortBy", FdclPropKind.Enum, "Category", "外观", new[] { "Category", "Name", "None" }));
            Add(FdclControlType.Transfer,
                P("Items", FdclPropKind.Text, "条目1|条目2|条目3", "数据"),
                P("RightItems", FdclPropKind.Text, "", "数据"),
                P("LeftTitle", FdclPropKind.Text, "可选", "常用"));
            Add(FdclControlType.StepBar,
                P("Steps", FdclPropKind.Text, "步骤1|步骤2|步骤3", "数据"),
                P("Current", FdclPropKind.Number, 0.0, "数据"),
                P("Orientation", FdclPropKind.Enum, "Horizontal", "布局", OrientationOptions));
            Add(FdclControlType.TimeLine,
                P("Items", FdclPropKind.Text, "节点1|节点2", "数据"),
                P("Title", FdclPropKind.Text, "时间线", "常用"),
                P("Orientation", FdclPropKind.Enum, "Vertical", "布局", OrientationOptions));
            Add(FdclControlType.WebBrowser,
                P("Url", FdclPropKind.Text, "about:blank", "行为"),
                P("ScriptErrorsSuppressed", FdclPropKind.Bool, true, "行为"),
                P("ScrollBars", FdclPropKind.Bool, true, "外观"));
            Add(FdclControlType.Canvas);
            Add(FdclControlType.Menu,
                P("Items", FdclPropKind.Text, "菜单项1|菜单项2", "数据"));
            Add(FdclControlType.ContextMenu,
                P("Items", FdclPropKind.Text, "菜单项1|菜单项2", "数据"));
        }

        private static FdclPropDef P(string name, FdclPropKind kind, object value, string category,
                                     string[] options = null, string hint = null)
        {
            return new FdclPropDef(name, kind, value, category, options, hint);
        }

        private static void Add(FdclControlType type, params FdclPropDef[] props)
        {
            Map[type] = new List<FdclPropDef>(props ?? new FdclPropDef[0]);
        }

        /// <summary>取某类型的属性模板；没有登记的类型返回空表（容器默认只有布局属性）。</summary>
        public static IList<FdclPropDef> For(FdclControlType type)
        {
            List<FdclPropDef> list;
            return Map.TryGetValue(type, out list) ? (IList<FdclPropDef>)list : new List<FdclPropDef>();
        }

        /// <summary>按模板灌默认值：已存在的属性不覆盖（保留用户改过的值）。</summary>
        public static void Seed(FdclControl ctrl)
        {
            if (ctrl == null) return;
            foreach (FdclPropDef def in For(ctrl.Type))
            {
                if (ctrl.Get(def.Name) != null) continue;
                ctrl.Set(def.Name, def.Default, def.Category);
            }
        }

        /// <summary>属性面板用：取枚举可选项；非枚举返回 null。</summary>
        public static string[] OptionsFor(FdclControlType type, string propertyName)
        {
            foreach (FdclPropDef def in For(type))
            {
                if (string.Equals(def.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                    return def.Options;
            }
            // 通用属性也允许在任意控件上出现
            switch ((propertyName ?? string.Empty).ToLowerInvariant())
            {
                case "horizontalalignment": return AlignOptions;
                case "verticalalignment": return VAlignOptions;
                case "orientation": return OrientationOptions;
                case "variant": return VariantOptions;
                case "theme": return ThemeOptions;
                case "stretch": return StretchOptions;
                default: return null;
            }
        }

        public static FdclPropKind KindOf(FdclControlType type, string propertyName)
        {
            foreach (FdclPropDef def in For(type))
            {
                if (string.Equals(def.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                    return def.Kind;
            }
            string lower = (propertyName ?? string.Empty).ToLowerInvariant();
            if (lower.EndsWith("color") || lower == "background" || lower == "foreground" || lower == "accent")
                return FdclPropKind.Color;
            if (lower == "image" || lower == "source" || lower == "icon") return FdclPropKind.File;
            if (lower == "path" || lower == "folder") return FdclPropKind.Folder;
            return FdclPropKind.Text;
        }
    }
}
