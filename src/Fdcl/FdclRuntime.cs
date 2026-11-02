using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 运行时桥接器：LSP 代码通过此桥接器创建和操作 .NET 界面对话框。
    ///
    /// LSP 侧 API 设计（在 LispCore 中注册为外部函数）：
    ///   (fdcl:show "fdcl文件路径" "对话框名" 回调函数) → 显示对话框
    ///   (fdcl:show-document 文档对象 "对话框名" 回调函数) → 用已加载的文档显示
    ///   (fdcl:get "key") → 获取控件值
    ///   (fdcl:set "key" value) → 设置控件值
    ///   (fdcl:enable "key" T/nil) → 启用/禁用
    ///   (fdcl:visible "key" T/nil) → 显示/隐藏
    ///   (fdcl:close "reason") → 关闭对话框
    ///   (fdcl:load "odcl/dcl文件路径") → 加载并转换文件
    ///
    /// 运行时支持编译到 C#net4.8FreePresstools 项目中，
    /// 通过 FreePress.Theme.ThemeManager 应用主题。
    /// </summary>
    public sealed class FdclRuntime : IDisposable
    {
        private Window _dialog;
        private readonly Dictionary<string, FrameworkElement> _tiles = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private Action<string, string> _onAction;
        private string _closeReason;
        private bool _disposed;

        /// <summary>当前是否正在显示对话框。</summary>
        public bool IsShowing => _dialog != null;

        /// <summary>从文件加载并转换 ODCl/DCL 文件为 Fdcl 文档。</summary>
        public FdclDocument LoadFile(string path)
        {
            return OdclConverter.ConvertFromFile(path);
        }

        /// <summary>显示 Fdcl 文档中的对话框（模态）。返回关闭原因（"accept"/"cancel"/"close"）。</summary>
        public string Show(FdclDocument doc, string dialogName, Action<string, string> onAction)
        {
            Window window = BuildDialog(doc, dialogName, onAction);
            if (window == null)
                return "error: 对话框未找到";
            window.ShowDialog();
            return _closeReason ?? "close";
        }

        /// <summary>显示 Fdcl 文档中的对话框（非模态），不阻塞调用方。</summary>
        public void ShowModeless(FdclDocument doc, string dialogName, Action<string, string> onAction)
        {
            Window window = BuildDialog(doc, dialogName, onAction);
            if (window == null) return;
            window.Show();
        }

        /// <summary>构建对话框窗口（供 Show / ShowModeless 复用）。</summary>
        private Window BuildDialog(FdclDocument doc, string dialogName, Action<string, string> onAction)
        {
            FdclControl dialog = doc?.FindDialog(dialogName);
            if (dialog == null) return null;

            _onAction = onAction;
            _closeReason = null;
            _tiles.Clear();
            _values.Clear();
            InitializeValues(dialog);

            // 创建窗口
            _dialog = new Window
            {
                Title = dialog.GetText("Title") ?? dialog.GetText("label") ?? dialog.Name ?? "Fdcl 对话框",
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                MinWidth = dialog.GetValue("MinWidth", 200.0),
                MinHeight = dialog.GetValue("MinHeight", 120.0),
                MaxWidth = System.Windows.SystemParameters.PrimaryScreenWidth * 0.9,
                MaxHeight = System.Windows.SystemParameters.PrimaryScreenHeight * 0.9,
            };

            // 设置背景色（支持 Fdcl 硬编码颜色，格式 "#RRGGBB"）
            string bgColor = dialog.GetText("Background");
            if (!string.IsNullOrEmpty(bgColor))
            {
                Brush bg = ParseBrush(bgColor);
                if (bg != null) _dialog.Background = bg;
            }

            // 渲染内容
            FdclRenderOptions opt = new FdclRenderOptions
            {
                Interactive = true,
                OnEvent = HandleTileEvent,
                Values = _values,
                UseHandyControl = true,
            };
            FrameworkElement content = FdclRenderer.Render(dialog, opt);
            RegisterTilesRecursive(content, dialog);

            // 应用主题（运行时编译到 C#net4.8FreePresstools 时使用 ThemeManager）
            ApplyThemeToDialog(_dialog);

            _dialog.Content = content;

            // 添加标准按钮（如果对话框类型是 OkCancel / OkOnly 等）
            AddStandardButtons(dialog);

            // 用户点窗口右上角关闭时，关闭原因记为 close
            _dialog.Closed += (s, e) => { if (_closeReason == null) _closeReason = "close"; };
            _dialog.PreviewKeyDown += OnDialogPreviewKeyDown;
            return _dialog;
        }

        /// <summary>对话框键盘约定：Enter = 确定，Esc = 取消（与 DCL 行为一致）。</summary>
        private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close("cancel");
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                if (Keyboard.FocusedElement is TextBox tb && tb.AcceptsReturn) return;
                Close("accept");
                e.Handled = true;
            }
        }

        /// <summary>注册控件树中的 key→FrameworkElement 映射。</summary>
        private void RegisterTilesRecursive(FrameworkElement element, FdclControl control)
        {
            if (element == null) return;
            if (!string.IsNullOrEmpty(control.Key))
            {
                _tiles[control.Key] = element;
                PopulateItems(element, control);
                // 绑定值变化 + 事件回调
                BindValueChange(element, control);
                BindActions(element, control);
            }
            // 递归子控件
            if (control.Children != null)
            {
                Panel panel = element as Panel;
                if (panel != null)
                {
                    int i = 0;
                    foreach (FdclControl child in control.Children)
                    {
                        if (i < panel.Children.Count)
                        {
                            RegisterTilesRecursive(panel.Children[i] as FrameworkElement, child);
                        }
                        i++;
                    }
                }
                ItemsControl items = element as ItemsControl;
                if (items != null && panel == null)
                {
                    int i = 0;
                    foreach (FdclControl child in control.Children)
                    {
                        if (i < items.Items.Count)
                        {
                            RegisterTilesRecursive(items.Items[i] as FrameworkElement, child);
                        }
                        i++;
                    }
                }
            }
        }

        /// <summary>绑定控件值变化事件（写回 _values）。</summary>
        private void BindValueChange(FrameworkElement element, FdclControl control)
        {
            string key = control.Key;
            if (element is TextBox tb)
            {
                tb.TextChanged += (s, e) => _values[key] = tb.Text;
            }
            else if (element is PasswordBox pb)
            {
                pb.PasswordChanged += (s, e) => _values[key] = pb.Password;
            }
            else if (element is RadioButton rb)
            {
                rb.Checked += (s, e) => _values[key] = true;
                rb.Unchecked += (s, e) => _values[key] = false;
            }
            else if (element is CheckBox cb)
            {
                cb.Checked += (s, e) => _values[key] = true;
                cb.Unchecked += (s, e) => _values[key] = false;
            }
            else if (element is ToggleButton tg)
            {
                tg.Checked += (s, e) => _values[key] = true;
                tg.Unchecked += (s, e) => _values[key] = false;
            }
            else if (element is ComboBox cbx)
            {
                cbx.SelectionChanged += (s, e) => _values[key] = cbx.SelectedItem?.ToString() ?? cbx.Text;
            }
            else if (element is ListBox lb)
            {
                lb.SelectionChanged += (s, e) => _values[key] = lb.SelectedItem?.ToString();
            }
            else if (element is Slider sd)
            {
                sd.ValueChanged += (s, e) => _values[key] = sd.Value;
            }
            else if (element is DatePicker dp)
            {
                dp.SelectedDateChanged += (s, e) => _values[key] = dp.SelectedDate?.ToString("yyyy-MM-dd") ?? string.Empty;
            }
        }

        /// <summary>绑定控件事件回调（LSP 侧收到 key + 事件名）。</summary>
        private void BindActions(FrameworkElement element, FdclControl control)
        {
            string key = control.Key;
            if (element is Button btn)
            {
                btn.Click += (s, e) => _onAction?.Invoke(key, "click");
            }
            if (element is RadioButton rb) rb.Checked += (s, e) => _onAction?.Invoke(key, "change");
            else if (element is CheckBox cb) cb.Checked += (s, e) => _onAction?.Invoke(key, "change");
            else if (element is ToggleButton tg) tg.Checked += (s, e) => _onAction?.Invoke(key, "change");

            if (element is ComboBox cbx) cbx.SelectionChanged += (s, e) => _onAction?.Invoke(key, "change");
            if (element is ListBox lb) lb.MouseDoubleClick += (s, e) => _onAction?.Invoke(key, "dblclick");
            if (element is TextBox tb) tb.LostFocus += (s, e) => _onAction?.Invoke(key, "change");
            if (element is Slider sd) sd.ValueChanged += (s, e) => _onAction?.Invoke(key, "changed");
            if (element is DatePicker dp) dp.SelectedDateChanged += (s, e) => _onAction?.Invoke(key, "change");
        }

        /// <summary>把 Items / Choices 属性填充为下拉框 / 列表框的选项。</summary>
        private static void PopulateItems(FrameworkElement element, FdclControl control)
        {
            string raw = control.GetText("Items") ?? control.GetText("items")
                       ?? control.GetText("Choices") ?? control.GetText("choices");
            if (string.IsNullOrEmpty(raw)) return;
            string[] items = raw.Split(new[] { '\r', '\n', '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
            string initial = control.GetText("Value") ?? control.GetText("value");
            if (element is ComboBox cb)
            {
                cb.Items.Clear();
                foreach (string item in items) cb.Items.Add(item.Trim());
                if (!string.IsNullOrEmpty(initial))
                {
                    int idx = cb.Items.IndexOf(initial);
                    if (idx >= 0) cb.SelectedIndex = idx;
                }
            }
            else if (element is ListBox lb)
            {
                lb.Items.Clear();
                foreach (string item in items) lb.Items.Add(item.Trim());
                if (!string.IsNullOrEmpty(initial))
                {
                    int idx = lb.Items.IndexOf(initial);
                    if (idx >= 0) lb.SelectedIndex = idx;
                }
            }
        }

        /// <summary>用控件的初始属性填充 _values，保证 GetTileValue 在显示前就有值。</summary>
        private void InitializeValues(FdclControl node)
        {
            if (node == null) return;
            if (!string.IsNullOrEmpty(node.Key))
            {
                object value = DefaultValueOf(node);
                if (value != null) _values[node.Key] = value;
            }
            foreach (FdclControl child in node.Children) InitializeValues(child);
        }

        private static object DefaultValueOf(FdclControl control)
        {
            string text = control.GetText("Value") ?? control.GetText("value")
                        ?? control.GetText("Text") ?? control.GetText("text");
            switch (control.Type)
            {
                case FdclControlType.CheckBox:
                case FdclControlType.ToggleButton:
                case FdclControlType.RadioButton:
                    return ParseBool(control.GetText("IsChecked") ?? control.GetText("Checked")
                                  ?? control.GetText("checked") ?? control.GetText("value"));
                case FdclControlType.Slider:
                case FdclControlType.NumericBox:
                case FdclControlType.ProgressBar:
                    return text != null && double.TryParse(text, out double d) ? (object)d : 0.0;
                default:
                    return text ?? string.Empty;
            }
        }

        /// <summary>添加标准按钮（OkCancel / OkOnly 等）的自动关闭逻辑。</summary>
        private void AddStandardButtons(FdclControl dialog)
        {
            foreach (var entry in _tiles)
            {
                Button btn = entry.Value as Button;
                if (btn == null) continue;
                string key = entry.Key.ToLowerInvariant();
                if (key == "accept" || key == "ok")
                {
                    btn.Click += (s, e) => Close("accept");
                }
                else if (key == "cancel")
                {
                    btn.Click += (s, e) => Close("cancel");
                }
                else if (key == "help")
                {
                    btn.Click += (s, e) => Close("help");
                }
                else if (key == "error" || key == "errtile")
                {
                    btn.Click += (s, e) => Close("error");
                }
            }
        }

        /// <summary>控件事件回调。</summary>
        private void HandleTileEvent(FdclControl tile, string eventName)
        {
            string key = tile.Key;
            if (string.IsNullOrEmpty(key)) return;
            _onAction?.Invoke(key, eventName);
        }

        /// <summary>获取控件值。</summary>
        public object GetTileValue(string key)
        {
            object value;
            return _values.TryGetValue(key, out value) ? value : null;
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
            _values[key] = value;
            FrameworkElement el;
            if (!_tiles.TryGetValue(key, out el)) return;
            ApplyValueToElement(el, value);
        }

        private static void ApplyValueToElement(FrameworkElement el, object value)
        {
            string s = value?.ToString() ?? string.Empty;
            if (el is TextBox tb) { tb.Text = s; return; }
            if (el is PasswordBox pb) { pb.Password = s; return; }
            if (el is RichTextBox rtb)
            {
                rtb.Document.Blocks.Clear();
                rtb.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(s)));
                return;
            }
            if (el is RadioButton rb) { rb.IsChecked = ParseBool(value); return; }
            if (el is CheckBox cb) { cb.IsChecked = ParseBool(value); return; }
            if (el is ToggleButton tg) { tg.IsChecked = ParseBool(value); return; }
            if (el is ComboBox cbx)
            {
                int index = cbx.Items.IndexOf(s);
                if (index >= 0) cbx.SelectedIndex = index;
                else cbx.Text = s;
                return;
            }
            if (el is ListBox lb)
            {
                object match = lb.Items.Cast<object>().FirstOrDefault(o => o?.ToString() == s);
                if (match != null) lb.SelectedItem = match;
                return;
            }
            if (el is ListView lv)
            {
                object match = lv.Items.Cast<object>().FirstOrDefault(o => o?.ToString() == s);
                if (match != null) lv.SelectedItem = match;
                return;
            }
            if (el is Slider sd && double.TryParse(s, out double sv)) { sd.Value = sv; return; }
            if (el is ProgressBar pbar && double.TryParse(s, out double pv)) { pbar.Value = pv; return; }
            if (el is DatePicker dp && DateTime.TryParse(s, out DateTime date)) { dp.SelectedDate = date; return; }
            if (el is TextBlock tbk) { tbk.Text = s; return; }
            if (el is ContentControl cc) { cc.Content = value; }
        }

        /// <summary>启用/禁用控件。</summary>
        public void SetTileEnabled(string key, bool enabled)
        {
            FrameworkElement el;
            if (_tiles.TryGetValue(key, out el)) el.IsEnabled = enabled;
        }

        /// <summary>显示/隐藏控件。</summary>
        public void SetTileVisible(string key, bool visible)
        {
            FrameworkElement el;
            if (_tiles.TryGetValue(key, out el))
                el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>关闭对话框。</summary>
        public void Close(string reason)
        {
            _closeReason = reason;
            if (_dialog != null)
            {
                try { _dialog.Close(); } catch { }
                _dialog = null;
            }
        }

        /// <summary>应用主题到对话框窗口。</summary>
        private void ApplyThemeToDialog(Window window)
        {
            // 尝试使用 C#net4.8FreePresstools 的 ThemeManager（运行时编译时可用）
            try
            {
                Type tmType = Type.GetType("FreePress.Theme.ThemeManager, FreePresstools");
                if (tmType != null)
                {
                    var method = tmType.GetMethod("ApplyTheme", new Type[] { typeof(Window) });
                    if (method != null)
                    {
                        method.Invoke(null, new object[] { window });
                    }
                }
            }
            catch
            {
                // ThemeManager 不可用时使用默认主题
            }
        }

        private static bool ParseBool(object value)
        {
            if (value is bool b) return b;
            string s = value?.ToString() ?? string.Empty;
            return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        private static Brush ParseBrush(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.StartsWith("#"))
            {
                try
                {
                    string hex = s.Substring(1);
                    byte r = Convert.ToByte(hex.Substring(0, 2), 16);
                    byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                    byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                    return new SolidColorBrush(Color.FromRgb(r, g, b));
                }
                catch { }
            }
            try
            {
                object c = ColorConverter.ConvertFromString(s);
                if (c is Color color) return new SolidColorBrush(color);
            }
            catch { }
            return null;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                if (_dialog != null)
                {
                    try { _dialog.Close(); } catch { }
                }
                _dialog = null;
                _tiles.Clear();
                _values.Clear();
                _onAction = null;
                _disposed = true;
            }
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
