using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using FreePressIde.Fdcl.AutoCAD;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 运行时桥接器：给非 CAD 宿主 / 预览用的 Fdcl 对话框入口。
    ///
    /// 显示层与 CAD 运行时的 dcl-* 兼容层、fdcl:* 扩展层**同一份实现**：
    /// 统一由 FdclFormHost.BuildCore + FdclUiBuilder 构建窗口与视觉树，
    /// 事件走 FdclSession.DispatchHook（进程内回调），不再自己画控件、绑事件。
    /// </summary>
    public sealed class FdclRuntime : IDisposable
    {
        private FdclFormHost _host;
        private Action<string, string> _onAction;
        private bool _hooked;
        private bool _disposed;

        /// <summary>当前是否正在显示对话框。</summary>
        public bool IsShowing => _host != null && _host.Window != null && _host.Window.IsVisible;

        /// <summary>从文件加载并转换 ODCl/DCL 文件为 Fdcl 文档。</summary>
        public FdclDocument LoadFile(string path)
        {
            return OdclConverter.ConvertFromFile(path);
        }

        /// <summary>显示 Fdcl 文档中的对话框（模态）。返回关闭原因（"accept"/"cancel"/"close"）。</summary>
        public string Show(FdclDocument doc, string dialogName, Action<string, string> onAction)
        {
            FdclFormHost host = BuildHost(doc, dialogName, onAction, out string error);
            if (host == null) return "error: " + (error ?? "对话框未找到");
            try
            {
                host.Window.ShowDialog();
            }
            finally
            {
                Unhook();
                if (ReferenceEquals(_host, host)) _host = null;
            }
            return host.CloseReason ?? "close";
        }

        /// <summary>显示 Fdcl 文档中的对话框（非模态），不阻塞调用方。</summary>
        public void ShowModeless(FdclDocument doc, string dialogName, Action<string, string> onAction)
        {
            FdclFormHost host = BuildHost(doc, dialogName, onAction, out string error);
            if (host == null) return;
            host.Window.Show();
        }

        private FdclFormHost BuildHost(FdclDocument doc, string dialogName, Action<string, string> onAction, out string error)
        {
            error = null;
            FdclControl dialog = ResolveDialog(doc, dialogName);
            if (dialog == null)
            {
                error = "对话框未找到";
                return null;
            }

            _onAction = onAction;
            // 纯 WPF 宿主（IDE 预览运行 / 非 CAD 进程）：绝不去碰 CAD 主窗口
            bool prevUseCadOwner = FdclFormHost.UseCadOwner;
            FdclFormHost.UseCadOwner = false;
            FdclFormHost host;
            try
            {
                host = FdclFormHost.BuildCore("FdclRuntime", "fdcl", dialog, IntPtr.Zero, out error);
            }
            finally
            {
                FdclFormHost.UseCadOwner = prevUseCadOwner;
            }
            if (host == null) return null;

            _host = host;
            Hook();
            if (host.Window != null)
            {
                host.Window.Closed += delegate
                {
                    Unhook();
                    if (ReferenceEquals(_host, host)) _host = null;
                };
            }
            return host;
        }

        private static FdclControl ResolveDialog(FdclDocument doc, string dialogName)
        {
            if (doc == null) return null;
            if (!string.IsNullOrEmpty(dialogName))
            {
                FdclControl found = doc.FindDialog(dialogName);
                if (found != null) return found;
                foreach (FdclControl d in doc.Dialogs)
                {
                    if (string.Equals(d.Name, dialogName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(d.Key, dialogName, StringComparison.OrdinalIgnoreCase))
                        return d;
                }
                return null;
            }
            return doc.Dialogs.Count > 0 ? doc.Dialogs[0] : null;
        }

        // ---------------- 事件桥接：FdclSession.DispatchHook ----------------

        private void Hook()
        {
            if (_hooked) return;
            FdclSession.DispatchHook += OnSessionEvent;
            _hooked = true;
        }

        private void Unhook()
        {
            if (!_hooked) return;
            FdclSession.DispatchHook -= OnSessionEvent;
            _hooked = false;
        }

        private void OnSessionEvent(string handler, string formPath, string closeReason)
        {
            FdclFormHost host = _host;
            if (host == null || string.IsNullOrEmpty(handler)) return;
            string prefix = "c:" + host.FullPath;
            if (!handler.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;

            string rest = handler.Substring(prefix.Length);
            if (rest.StartsWith("/", StringComparison.Ordinal)) rest = rest.Substring(1);
            else if (!rest.StartsWith("#", StringComparison.Ordinal)) return;

            string key = rest;
            string suffix = string.Empty;
            int hash = rest.IndexOf('#');
            if (hash >= 0)
            {
                key = rest.Substring(0, hash);
                suffix = rest.Substring(hash);
            }
            if (string.IsNullOrEmpty(key)) return;
            _onAction?.Invoke(key, FriendlyEvent(suffix, closeReason));
        }

        private static string FriendlyEvent(string suffix, string closeReason)
        {
            string raw = (suffix ?? string.Empty).TrimStart('#');
            switch (raw.ToLowerInvariant())
            {
                case "onclicked": return "click";
                case "onchanged":
                case "onselchanged": return "change";
                case "ondblclicked": return "dblclick";
                case "onscroll": return "changed";
                default:
                    string s = raw.StartsWith("On", StringComparison.OrdinalIgnoreCase) ? raw.Substring(2) : raw;
                    return string.IsNullOrEmpty(s) ? (closeReason ?? string.Empty) : s;
            }
        }

        // ---------------- 控件值 / 状态（直连当前显示的 FdclFormHost） ----------------

        /// <summary>获取控件值。</summary>
        public object GetTileValue(string key)
        {
            FdclFormHost host = _host;
            return host == null || string.IsNullOrEmpty(key) ? null : host.ReadValue(key);
        }

        /// <summary>以字符串读取控件值。</summary>
        public string GetTileString(string key)
        {
            object value = GetTileValue(key);
            return value?.ToString() ?? string.Empty;
        }

        /// <summary>以布尔读取控件值（支持 true/1/yes）。</summary>
        public bool GetTileBool(string key)
        {
            return ParseBool(GetTileValue(key));
        }

        /// <summary>以数字读取控件值。</summary>
        public double GetTileDouble(string key)
        {
            object value = GetTileValue(key);
            if (value is double d) return d;
            if (value is int i) return i;
            return double.TryParse(value?.ToString(), out double parsed) ? parsed : 0.0;
        }

        /// <summary>设置控件值。</summary>
        public void SetTileValue(string key, object value)
        {
            FdclFormHost host = _host;
            if (host != null && !string.IsNullOrEmpty(key)) host.WriteValue(key, value);
        }

        /// <summary>启用/禁用控件。</summary>
        public void SetTileEnabled(string key, bool enabled)
        {
            FdclFormHost host = _host;
            if (host != null && !string.IsNullOrEmpty(key)) host.SetEnabled(key, enabled);
        }

        /// <summary>显示/隐藏控件。</summary>
        public void SetTileVisible(string key, bool visible)
        {
            FdclFormHost host = _host;
            if (host != null && !string.IsNullOrEmpty(key)) host.SetVisible(key, visible);
        }

        /// <summary>关闭对话框。</summary>
        public void Close(string reason)
        {
            FdclFormHost host = _host;
            if (host != null) host.Close(reason ?? "close");
        }

        private static bool ParseBool(object value)
        {
            if (value is bool b) return b;
            string s = value?.ToString() ?? string.Empty;
            return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
                || s == "1"
                || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            if (_disposed) return;
            Unhook();
            FdclFormHost host = _host;
            _host = null;
            if (host != null)
            {
                try { host.Close("close"); } catch { }
            }
            _onAction = null;
            _disposed = true;
        }
    }

    /// <summary>
    /// Fdcl 控件类型目录（工具箱用）。
    /// 包含所有标准 DCL 控件 + OpenDCL 扩展控件 + .NET 增强控件。
    /// </summary>
    public static class FdclControlCatalog
    {
        public sealed class CatalogEntry
        {
            public FdclControlType Type;
            public string DisplayName;
            public string Category;
            public string Description;
            public bool IsContainer;
            public string HandyControlName; // 对应的 HandyControl 控件名

            public override string ToString() => DisplayName + "  :" + Type;
        }

        public static readonly string[] Categories =
        {
            "容器", "输入", "选择", "按钮", "数值", "日期时间",
            "文本装饰", "图像", "交互", "布局", "状态", "复合", "高级", "全部"
        };

        public static readonly List<CatalogEntry> All = BuildCatalog();

        private static List<CatalogEntry> BuildCatalog()
        {
            var list = new List<CatalogEntry>
            {
                // 容器
                Entry(FdclControlType.Dialog, "对话框", "容器", "顶层窗口", true, null),
                Entry(FdclControlType.Grid, "网格布局", "容器", "Grid 行列布局", true, null),
                Entry(FdclControlType.StackPanel, "栈面板", "容器", "水平/垂直排列", true, null),
                Entry(FdclControlType.TabControl, "选项卡", "容器", "hc:TabControl", true, "TabControl"),
                Entry(FdclControlType.TabItem, "选项页", "容器", "hc:TabItem", false, "TabItem"),
                Entry(FdclControlType.GroupBox, "分组框", "容器", "hc:GroupBox", true, "GroupBox"),
                Entry(FdclControlType.Expander, "折叠组", "容器", "hc:Expander", true, "Expander"),
                Entry(FdclControlType.ScrollViewer, "滚动视图", "容器", "ScrollViewer", true, "ScrollViewer"),
                Entry(FdclControlType.Card, "卡片", "容器", "hc:Card", true, "Card"),
                // 输入
                Entry(FdclControlType.TextBox, "文本框", "输入", "hc:TextBox", false, "TextBox"),
                Entry(FdclControlType.NumericBox, "数字输入", "输入", "hc:NumericUpDown", false, "NumericUpDown"),
                Entry(FdclControlType.PasswordBox, "密码框", "输入", "PasswordBox", false, null),
                Entry(FdclControlType.RichTextBox, "富文本框", "输入", "RichTextBox", false, null),
                Entry(FdclControlType.ComboBox, "下拉框", "输入", "hc:ComboBox", false, "ComboBox"),
                Entry(FdclControlType.AutoCompleteBox, "自动补全", "输入", "AutoCompleteBox", false, null),
                // 选择
                Entry(FdclControlType.CheckBox, "复选框", "选择", "hc:CheckBox", false, "CheckBox"),
                Entry(FdclControlType.RadioButton, "单选钮", "选择", "hc:RadioButton", false, "RadioButton"),
                Entry(FdclControlType.ToggleButton, "开关", "选择", "hc:ToggleButton", false, "ToggleButton"),
                Entry(FdclControlType.ListBox, "列表框", "选择", "hc:ListBox", false, "ListBox"),
                Entry(FdclControlType.ListView, "列表视图", "选择", "ListView", false, null),
                Entry(FdclControlType.TreeView, "树形控件", "选择", "TreeView", false, null),
                Entry(FdclControlType.DataGrid, "数据网格", "选择", "hc:DataGrid", false, "DataGrid"),
                Entry(FdclControlType.CheckedListBox, "勾选列表", "选择", "CheckedListBox", false, null),
                // 按钮
                Entry(FdclControlType.Button, "按钮", "按钮", "hc:Button", false, "Button"),
                Entry(FdclControlType.ImageButton, "图像按钮", "按钮", "带图形按钮", false, null),
                Entry(FdclControlType.LinkButton, "链接按钮", "按钮", "超链接样式", false, null),
                // 数值
                Entry(FdclControlType.Slider, "滑块", "数值", "hc:Slider", false, "Slider"),
                Entry(FdclControlType.ScrollBar, "滚动条", "数值", "横向/纵向滚动条（ScrollBar）", false, "ScrollBar"),
                Entry(FdclControlType.ProgressBar, "进度条", "数值", "hc:ProgressBar", false, "ProgressBar"),
                Entry(FdclControlType.Rating, "评分", "数值", "hc:Rate", false, "Rate"),
                // 日期时间
                Entry(FdclControlType.DatePicker, "日期选择", "日期时间", "hc:DatePicker", false, "DatePicker"),
                Entry(FdclControlType.TimePicker, "时间选择", "日期时间", "hc:TimePicker", false, "TimePicker"),
                Entry(FdclControlType.Calendar, "日历", "日期时间", "Calendar", false, null),
                // 文本装饰
                Entry(FdclControlType.Label, "标签", "文本装饰", "Label", false, null),
                Entry(FdclControlType.TextBlock, "文本块", "文本装饰", "TextBlock", false, null),
                Entry(FdclControlType.Hyperlink, "超链接", "文本装饰", "Hyperlink", false, null),
                Entry(FdclControlType.Badge, "徽章", "文本装饰", "hc:Badge", false, "Badge"),
                // 图像
                Entry(FdclControlType.Image, "图像", "图像", "Image", false, "Image"),
                // 交互
                Entry(FdclControlType.ColorPicker, "颜色选择", "交互", "hc:ColorPicker", false, "ColorPicker"),
                Entry(FdclControlType.FilePicker, "文件选择", "交互", "浏览文件", false, null),
                Entry(FdclControlType.FolderPicker, "文件夹选择", "交互", "浏览文件夹", false, null),
                Entry(FdclControlType.FontPicker, "字体选择", "交互", "选择字体", false, null),
                // 布局
                Entry(FdclControlType.Separator, "分隔线", "布局", "Separator", false, null),
                Entry(FdclControlType.Spacer, "占位空白", "布局", "Spacer", false, null),
                // 状态
                Entry(FdclControlType.StatusBar, "状态栏", "状态", "StatusBar", false, null),
                Entry(FdclControlType.ToolBar, "工具条", "状态", "ToolBar", true, "ToolBar"),
                // 复合
                Entry(FdclControlType.OkOnly, "仅确定", "复合", "确定按钮", false, null),
                Entry(FdclControlType.OkCancel, "确定/取消", "复合", "标准按钮组", false, null),
                Entry(FdclControlType.OkCancelHelp, "确定/取消/帮助", "复合", "带帮助按钮", false, null),
                Entry(FdclControlType.OkCancelError, "确定/取消/错误行", "复合", "带错误行", false, null),
                // 高级
                Entry(FdclControlType.PropertyGrid, "属性网格", "高级", "hc:PropertyGrid", false, "PropertyGrid"),
                Entry(FdclControlType.Transfer, "穿梭框", "高级", "hc:Transfer", false, "Transfer"),
                Entry(FdclControlType.StepBar, "步骤条", "高级", "hc:StepBar", false, "StepBar"),
                Entry(FdclControlType.TimeLine, "时间线", "高级", "hc:Timeline", false, "Timeline"),
                // .NET 扩展
                Entry(FdclControlType.WebBrowser, "Web浏览器", "高级", "WebBrowser", false, null),
                Entry(FdclControlType.Canvas, "画布", "容器", "Canvas", true, null),
                Entry(FdclControlType.Menu, "菜单", "高级", "Menu", true, null),
                Entry(FdclControlType.ContextMenu, "右键菜单", "高级", "ContextMenu", true, null),
            };
            return list;
        }

        private static CatalogEntry Entry(FdclControlType type, string display, string category,
            string desc, bool isContainer, string hcName)
        {
            return new CatalogEntry
            {
                Type = type,
                DisplayName = display,
                Category = category,
                Description = desc,
                IsContainer = isContainer,
                HandyControlName = hcName
            };
        }

        public static List<CatalogEntry> ByCategory(string category)
        {
            if (string.IsNullOrEmpty(category) || category == "全部")
                return All;
            return All.Where(e => e.Category == category).ToList();
        }
    }
}

