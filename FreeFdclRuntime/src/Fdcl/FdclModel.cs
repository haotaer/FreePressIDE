using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 控件类型枚举：包含标准 DCL 控件 + ODCL 扩展控件 + .NET 增强控件。
    /// 优先使用 HandyControl.dll 提供的控件实现。
    /// </summary>
    public enum FdclControlType
    {
        // 容器
        Dialog,         // 对话框窗口
        Grid,            // 网格布局容器
        StackPanel,      // 栈面板
        TabControl,      // 选项卡
        TabItem,         // 选项页
        GroupBox,        // 分组框
        Expander,        // 折叠组
        ScrollViewer,    // 滚动视图
        // 输入
        TextBox,         // 文本框（hc:TextBox）
        NumericBox,      // 数字输入框（hc:NumericUpDown）
        PasswordBox,     // 密码框
        RichTextBox,     // 富文本框
        ComboBox,        // 下拉框（hc:ComboBox）
        AutoCompleteBox, // 自动补全输入框
        // 选择
        CheckBox,        // 复选框（hc:CheckBox）
        RadioButton,     // 单选钮（hc:RadioButton）
        ToggleButton,    // 开关钮（hc:ToggleButton）
        ListBox,         // 列表框（hc:ListBox）
        ListView,        // 列表视图
        TreeView,        // 树形控件
        DataGrid,        // 数据网格（hc:DataGrid）
        CheckedListBox,  // 勾选列表
        // 按钮
        Button,          // 按钮（hc:Button）
        ImageButton,     // 图像按钮
        LinkButton,      // 链接按钮
        SplitButton,     // 分割按钮
        // 数值
        Slider,          // 滑块（hc:Slider）
        ScrollBar,       // 滚动条（横向/纵向，真实 ScrollBar 语义）
        ProgressBar,     // 进度条（hc:ProgressBar）
        Rating,          // 评分控件（hc:Rate）
        // 日期时间
        DatePicker,      // 日期选择器（hc:DatePicker）
        TimePicker,      // 时间选择器（hc:TimePicker）
        Calendar,        // 日历
        // 文本装饰
        Label,           // 标签
        TextBlock,       // 文本块
        Hyperlink,       // 超链接
        Badge,           // 徽章（hc:Badge）
        // 图像
        Image,           // 图像
        ImageIcon,       // 图标
        // 交互
        ColorPicker,     // 颜色选择器（hc:ColorPicker）
        FilePicker,      // 文件选择器
        FolderPicker,    // 文件夹选择器
        FontPicker,      // 字体选择器
        // 布局
        Separator,       // 分隔线
        Spacer,          // 占位空白
        // 状态
        StatusBar,       // 状态栏
        ToolBar,         // 工具条
        // 复合
        OkOnly,          // 仅确定
        OkCancel,        // 确定/取消
        OkCancelHelp,    // 确定/取消/帮助
        OkCancelError,   // 确定/取消/错误行
        // 高级
        PropertyGrid,    // 属性网格（hc:PropertyGrid）
        Transfer,        // 穿梭框（hc:Transfer）
        StepBar,         // 步骤条（hc:StepBar）
        TimeLine,        // 时间线（hc:Timeline）
        Card,            // 卡片（hc:Card）
        Badge2,          // 角标
        Shield,          // 盾牌标识
        // .NET 扩展
        WebBrowser,      // Web 浏览器
        Canvas,          // 画布
        Menu,            // 菜单
        ContextMenu,     // 右键菜单
        NotifyIcon,      // 托盘图标
    }

    /// <summary>
    /// Fdcl 控件属性：key-value 模型，值类型自动推断。
    /// 与 DCL 的 DclAttribute 不同，Fdcl 属性是强类型的 JSON 对象。
    /// </summary>
    public sealed class FdclProperty
    {
        public string Name;
        public object Value;
        public string Category = "常用";

        public FdclProperty() { Name = string.Empty; }
        public FdclProperty(string name, object value, string category = "常用")
        {
            Name = name;
            Value = value;
            Category = category ?? "常用";
        }

        public string StringValue => Value?.ToString() ?? string.Empty;

        public int IntValue => Value is int i ? i : int.TryParse(StringValue, out int v) ? v : 0;

        public double DoubleValue => Value is double d ? d : double.TryParse(StringValue, out double v) ? v : 0;

        public bool BoolValue => Value is bool b ? b : bool.TryParse(StringValue, out bool v) && v;

        public Color? ColorValue
        {
            get
            {
                if (Value is Color c) return c;
                string s = StringValue;
                if (string.IsNullOrEmpty(s)) return null;
                try
                {
                    if (s.StartsWith("#"))
                    {
                        string hex = s.Substring(1);
                        byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                        byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                        byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                        return Color.FromRgb(r, g, b);
                    }
                }
                catch { }
                return null;
            }
        }

        public override string ToString() => Name + " = " + (Value ?? "null");
    }

    /// <summary>
    /// Fdcl 控件节点：一个控件 = 类型 + 属性集合 + 子控件列表。
    /// 与 DCL 的 DclTile 对应，但属性是强类型对象而非纯字符串。
    /// </summary>
    public sealed class FdclControl
    {
        public FdclControlType Type;
        public string Key = string.Empty;
        public string Name = string.Empty;
        public int Line;
        public readonly List<FdclProperty> Properties = new List<FdclProperty>();
        public readonly List<FdclControl> Children = new List<FdclControl>();

        public FdclControl() { }
        public FdclControl(FdclControlType type) { Type = type; }

        public bool IsContainer => IsContainerType(Type);

        public static bool IsContainerType(FdclControlType t)
        {
            switch (t)
            {
                case FdclControlType.Dialog:
                case FdclControlType.Grid:
                case FdclControlType.StackPanel:
                case FdclControlType.TabControl:
                case FdclControlType.GroupBox:
                case FdclControlType.Expander:
                case FdclControlType.ScrollViewer:
                case FdclControlType.ToolBar:
                case FdclControlType.StatusBar:
                case FdclControlType.Canvas:
                case FdclControlType.Menu:
                case FdclControlType.Card:
                    return true;
                default:
                    return false;
            }
        }

        private Dictionary<string, FdclProperty> _index;
        private int _indexedCount = -1;

        /// <summary>
        /// 属性名索引：建表单时每个控件要连查几十次属性（Text/Real/Bool/HasEvent），
        /// 线性扫 Properties 在大控件/多属性下是 O(n²)。按 Count 变化自动重建，
        /// 直接往 Properties 里 Add/Remove 的旧调用方（解析器、设计器）无需改动。
        /// </summary>
        private void EnsureIndex()
        {
            if (_index != null && _indexedCount == Properties.Count) return;
            var map = new Dictionary<string, FdclProperty>(Properties.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Properties.Count; i++)
            {
                FdclProperty item = Properties[i];
                if (item == null || string.IsNullOrEmpty(item.Name)) continue;
                if (!map.ContainsKey(item.Name)) map[item.Name] = item;
            }
            _index = map;
            _indexedCount = Properties.Count;
        }

        public FdclProperty Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            EnsureIndex();
            FdclProperty found;
            return _index.TryGetValue(name, out found) ? found : null;
        }

        public T GetValue<T>(string name, T fallback)
        {
            FdclProperty p = Get(name);
            if (p?.Value == null) return fallback;
            try { return (T)Convert.ChangeType(p.Value, typeof(T)); }
            catch { return fallback; }
        }

        public string GetText(string name, string fallback = null)
        {
            FdclProperty p = Get(name);
            return p?.StringValue ?? fallback;
        }

        public void Set(string name, object value, string category = "常用")
        {
            if (string.IsNullOrEmpty(name)) return;
            FdclProperty p = Get(name);
            if (p != null) { p.Value = value; p.Category = category; return; }
            var added = new FdclProperty(name, value, category);
            int before = Properties.Count;
            Properties.Add(added);
            if (_index != null && _indexedCount == before)
            {
                _index[name] = added;
                _indexedCount = Properties.Count;
            }
        }

        public FdclControl AddChild(FdclControl child)
        {
            if (child != null) Children.Add(child);
            return child;
        }

        public string DisplayName
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(Type);
                if (!string.IsNullOrEmpty(Key))
                    sb.Append(" [").Append(Key).Append(']');
                else if (!string.IsNullOrEmpty(Name))
                    sb.Append("  ").Append(Name);
                return sb.ToString();
            }
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// Fdcl 文档：一个 .fdcl 文件包含一个或多个对话框定义。
    /// </summary>
    public sealed class FdclDocument
    {
        public readonly List<FdclControl> Dialogs = new List<FdclControl>();
        public string SourcePath;

        public FdclControl FindDialog(string name)
        {
            if (string.IsNullOrEmpty(name))
                return Dialogs.Count > 0 ? Dialogs[0] : null;
            foreach (FdclControl d in Dialogs)
                if (string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))
                    return d;
            return Dialogs.Count > 0 ? Dialogs[0] : null;
        }

        public List<FdclControl> AllKeyControls()
        {
            var list = new List<FdclControl>();
            foreach (FdclControl d in Dialogs) CollectKeys(d, list);
            return list;
        }

        private static void CollectKeys(FdclControl ctrl, List<FdclControl> list)
        {
            if (!string.IsNullOrEmpty(ctrl.Key)) list.Add(ctrl);
            foreach (FdclControl c in ctrl.Children) CollectKeys(c, list);
        }
    }
}
