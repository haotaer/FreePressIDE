using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
// AcApp（Application）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 一张正在显示的对话框（ODCL 的 Form 实例）。
    /// 负责：WPF 窗口、key→控件映射、控件值读写、事件派发回 LISP。
    /// </summary>
    internal sealed class FdclFormHost
    {
        public string ProjectKey;
        public string FormName;
        public FdclControl Dialog;
        public Window Window;
        public string CloseReason;

        /// <summary>可选的同步关闭校验；返回 false 阻止本次关闭。</summary>
        public Func<bool> CloseGuard;

        /// <summary>定时器 Tick 的进程内回调（fdcl:ui-on 的表单级 timer 用）。</summary>
        public event Action TimerTick;

        public readonly Dictionary<string, FrameworkElement> Tiles =
            new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 控件元素 → key 的反查表（焦点上报用）。
        /// 焦点每变一次都要沿祖先链找所属控件：以前每一层都把 Tiles 全表扫一遍（控件数×树深），
        /// 大表单上 ComboBox 内嵌编辑框 / DataGrid 单元格聚焦就会明显拖慢；
        /// 现在每一层只查一次字典。Tiles 只在 RegisterTile 里写，这里同步维护。
        /// </summary>
        private readonly Dictionary<FrameworkElement, string> _tileKeys =
            new Dictionary<FrameworkElement, string>();

        /// <summary>本表单的键位绑定（表单属性 + 运行期追加），命中即激活目标控件。</summary>
        internal readonly List<FdclKeyBinding.Binding> KeyBindings = new List<FdclKeyBinding.Binding>();

        /// <summary>来源格式（dcl / odcl / fdcl…），决定用哪套主题。</summary>
        public string Format;

        /// <summary>本次表单最终使用的主题，构建后由 Build 复用。</summary>
        public FdclTheme Theme;

        public readonly Dictionary<string, object> Values =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 为 true（默认）时，BuildCore 会尝试用 AutoCAD 主窗口作 owner；
        /// 纯 .NET / 非 CAD 应用应设为 false，避免加载 AutoCAD 互操作程序集。
        /// </summary>
        internal static bool UseCadOwner { get; set; } = true;

        /// <summary>"Proj/Form"</summary>
        public string FullPath
        {
            get { return ProjectKey + "/" + FormName; }
        }

        public bool IsAlive
        {
            get { return Window != null && !_closed; }
        }

        /// <summary>构建期/灌初始值期间抑制事件，避免 ui-show 前触发一堆回调。</summary>
        public bool SuppressEvents;

        private bool _closed;
        private DispatcherTimer _timer;

        /// <summary>
        /// 连续输入事件（change/select/scroll）的尾部去抖。每敲一个字符就派发一次
        /// LISP 回调，会把 CAD 命令队列和 FDCL 日志一起打满；只保留最后一次，
        /// 回调读到的也是最终值。点击/初始化/关闭等离散事件不经过这里。
        /// </summary>
        private sealed class DebouncedEvent
        {
            public string Key;
            public string Suffix;
            public string CloseReason;
            public DispatcherTimer Timer;
        }

        private readonly Dictionary<string, DebouncedEvent> _debouncedEvents =
            new Dictionary<string, DebouncedEvent>(StringComparer.OrdinalIgnoreCase);
        // 每个 (key|suffix) 复用同一个 DispatcherTimer：以前每开始一段连续输入都 new 一个，
        // 高频输入/滑动时不断产生一次性计时器对象。
        private readonly Dictionary<string, DispatcherTimer> _debounceTimers =
            new Dictionary<string, DispatcherTimer>(StringComparer.OrdinalIgnoreCase);
        private readonly object _debounceGate = new object();
        private const int ContinuousEventDelayMs = 60;

#if !FDCL_HOST
        public static FdclFormHost Show(FdclProjectInfo project, FdclControl dialog, out string error)
        {
            return ShowCore(project != null ? project.Key : null,
                            project != null ? project.Format : null,
                            dialog, IntPtr.Zero, out error);
        }
#endif

        /// <summary>
        /// 真正建窗口的入口，不依赖 CAD 的项目模型：独立 UI 宿主进程（FreeFdclHost.exe）
        /// 也用这一条路径，只是 owner 换成 CAD 主窗口句柄，保证对话框压在图面上。
        /// </summary>
        public static FdclFormHost ShowCore(string projectKey, string format, FdclControl dialog,
                                           IntPtr owner, out string error)
        {
            FdclFormHost host;
            try
            {
                host = BuildCore(projectKey, format, dialog, owner, out error);
            }
            catch (Exception ex)
            {
                // 建窗期间任何未预料异常（XAML 模板、主题、控件工厂…）都不能回到 CAD 命令栈。
                error = "构建对话框异常：" + ex.Message;
                FdclSession.Log("构建对话框异常（已拦下）：" + ex);
                return null;
            }
            if (host == null || host.Window == null) return null;
            try
            {
                host.Window.Show();
            }
            catch (Exception ex)
            {
                error = "显示对话框失败：" + ex.Message;
                return null;
            }
            return host;
        }

        /// <summary>
        /// 构建窗口与全部控件但不 Show：供 C# 门面 / 独立宿主在显示前先挂事件，
        /// 再决定用 Show() 还是 ShowDialog()。不依赖 CAD（owner 为零即无主窗口）。
        /// </summary>
        public static FdclFormHost BuildCore(string projectKey, string format, FdclControl dialog,
                                             IntPtr owner, out string error)
        {
            error = null;
            var host = new FdclFormHost
            {
                ProjectKey = projectKey,
                FormName = dialog.Name,
                Format = format,
                Dialog = dialog,
                SuppressEvents = true
            };

            // 主题先定下来，Build 内部直接复用（.dcl→Classic，.odcl→运行时共享主题）
            try
            {
                string themeName = FirstNonEmpty(dialog.GetText("Theme"), dialog.GetText("theme"));
                host.Theme = !string.IsNullOrEmpty(themeName)
                    ? FdclTheme.Parse(themeName)
                    : FdclDefaults.ThemeFor(host.Format);
            }
            catch { host.Theme = FdclTheme.Current; }

            FrameworkElement content;
            try
            {
                content = FdclUiBuilder.Build(dialog, host);
            }
            catch (Exception ex)
            {
                error = "构建对话框失败：" + ex.Message + "\r\n" + ex.ToString();
                return null;
            }

            string title = FirstNonEmpty(
                dialog.GetText("Title"), dialog.GetText("title"),
                dialog.GetText("label"), dialog.GetText("caption"), dialog.Name);

            var window = new Window
            {
                Title = title ?? host.FullPath,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = IsOn(FirstNonEmpty(dialog.GetText("Resizable"), dialog.GetText("resizable")))
                             ? ResizeMode.CanResize : ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                MinWidth = 240,
                MinHeight = 100,
                UseLayoutRounding = true
            };
            // 窗口所在线程的 WPF 调度器也挂上兜底（宿主线程/预览线程可能不是 Initialize 的线程）。
#if !FDCL_HOST
            try { FdclGuard.GuardDispatcher(window.Dispatcher); } catch { }
#endif

            // 窗体级：字体/底色/前景色，跟内容同一套主题。
            // 注意要在挂 Content 之前套：内容树在 FdclUiBuilder.Build 里已经上过主题 + 显式颜色，
            // 在这里再 Apply 一次会把整棵树重新遍历、把显式颜色再刷一遍（建窗耗时翻倍）。
            // 空 Content 时 Apply 只处理窗口自身属性，Assign Content 后直接继承。
            try { host.Theme.Apply(window); }
            catch { }
            try { window.Content = content; }
            catch (Exception ex)
            {
                error = "装载对话框内容失败：" + ex.Message;
                return null;
            }

            // 标题栏图标：odcl 属性 135（TitleBarIcon）解出的 PNG，或 fdcl 的 icon/iconfile 路径
            try { ApplyTitleBarIcon(window, dialog); }
            catch (Exception ex) { FdclSession.Log("设置标题栏图标失败：" + ex.Message); }
            // 标题栏跟主题同色（Win11 走 DWM，老系统走共享实现的自绘标题栏）
            try { FdclTitleBar.Apply(window, host.Theme); }
            catch { }
            // 滚动条：窗口级隐式样式，模板里后创建的 ScrollBar 也能吃到
            try
            {
                Style scrollBar = host.Theme.StyleFor("ScrollBar");
                if (scrollBar != null) window.Resources[typeof(ScrollBar)] = scrollBar;
            }
            catch { }

            try
            {
                // 进程内：Owner 用 CAD 主窗口；独立宿主 / NX 等纯 .NET 宿主由调用方传句柄进来。
                // AcApp 必须在单独方法里取，否则 JIT 整个 BuildCore 时就会去解析 accoremgd，
                // 没有装 AutoCAD 的进程（NX / 控制台）会直接 FileNotFound。
                if (owner == IntPtr.Zero && UseCadOwner) owner = TryGetCadOwnerHandle();
                if (owner != IntPtr.Zero)
                    new WindowInteropHelper(window).Owner = owner;
            }
            catch { }

            window.Closed += delegate
            {
                try
                {
                    if (host.CloseReason == null) host.CloseReason = "close";
                    host.OnClosed();
                }
                catch (Exception ex) { FdclSession.Log("窗口关闭处理异常（已拦下）：" + ex.Message); }
            };

            // 关闭前通知 c:<项目>/<表单>#OnCancelClose（原版可返回 nil 取消，兼容层是异步派发，只能通知）
            window.Closing += delegate(object sender, CancelEventArgs e)
            {
                if (host._closed) return;
                // 宿主可注入同步关闭校验（例如“未保存确认”）；返回 false 阻止关闭。
                // 这样 OnCancelClose 仍保持异步通知，但需要真正拦截的场景有明确挂载点。
                try
                {
                    if (host.CloseGuard != null && !host.CloseGuard())
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                catch (Exception ex) { FdclSession.Log("CloseGuard 失败：" + ex.Message); }
                try { host.RaiseCancelClose(); }
                catch (Exception ex) { FdclSession.Log("OnCancelClose 派发失败：" + ex.Message); }
            };

            host.Window = window;

            // 表单级事件：Size/Move/Mouse/RightDblClick。初始 Show 期间由 SuppressEvents 抑制，
            // 不会在 OnInitialize 之前刷一串回调。
            try { HookFormEvents(window, host, dialog); }
            catch (Exception ex) { FdclSession.Log("表单事件挂载失败（已跳过）：" + ex.Message); }

            // 应用初始值 / 选项列表
            try { host.ApplyInitialValues(dialog); }
            catch (Exception ex) { FdclSession.Log("初始值应用失败（已跳过）：" + ex.Message); }

            // FDCL 专有：表单级键位（shortcuts/keys/keymap/hotkeys，支持任意按键与鼠标键）
            try { HookShortcuts(window, dialog, host); }
            catch (Exception ex) { FdclSession.Log("键位绑定失败：" + ex.Message); }

            try { FdclKeyBinding.Attach(window, host.KeyBindings, host.ActivateTile, delegate { return host._closed; }, FdclSession.Log); }
            catch (Exception ex) { FdclSession.Log("键位挂载失败：" + ex.Message); }

            // 这里不调用 window.Show()，由调用方（ShowCore / C# 门面）决定 Show 还是 ShowDialog。
            // 初始值已灌完，构建期的事件抑制可以解除；之后的事件都来自用户操作或窗口显示。
            host.SuppressEvents = false;
            return host;
        }

        /// <summary>
        /// 取 CAD 主窗口句柄。单独成方法并禁止内联：只有真正需要 CAD Owner 时才会 JIT 到这里，
        /// 纯 .NET 宿主（NX / 控制台）永远不会解析 accoremgd。
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static IntPtr TryGetCadOwnerHandle()
        {
#if FDCL_HOST
            return IntPtr.Zero;
#else
            try { return AcApp.MainWindow != null ? AcApp.MainWindow.Handle : IntPtr.Zero; }
            catch { return IntPtr.Zero; }
#endif
        }

        private static void HookFormEvents(Window window, FdclFormHost host, FdclControl dialog)
        {
            if (FdclUiBuilder.HasEvent(dialog, "OnSize"))
                window.SizeChanged += delegate { host.RaiseEvent("*", "#OnSize", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMove"))
                window.LocationChanged += delegate { host.RaiseEvent("*", "#OnMove", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseMove"))
                window.MouseMove += delegate { host.RaiseEvent("*", "#OnMouseMove", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseEntered"))
                window.MouseEnter += delegate { host.RaiseEvent("*", "#OnMouseEntered", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseMovedOff"))
                window.MouseLeave += delegate { host.RaiseEvent("*", "#OnMouseMovedOff", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseWheel"))
                window.PreviewMouseWheel += delegate { host.RaiseEvent("*", "#OnMouseWheel", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseDown"))
                window.PreviewMouseDown += delegate { host.RaiseEvent("*", "#OnMouseDown", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseUp"))
                window.PreviewMouseUp += delegate { host.RaiseEvent("*", "#OnMouseUp", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnMouseDblClick"))
                window.MouseDoubleClick += delegate { host.RaiseEvent("*", "#OnMouseDblClick", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnRightClick") || FdclUiBuilder.HasEvent(dialog, "OnRightDblClick"))
            {
                window.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (FdclUiBuilder.HasEvent(dialog, "OnRightClick"))
                        host.RaiseEvent("*", "#OnRightClick", null);
                    if (e.ClickCount >= 2 && FdclUiBuilder.HasEvent(dialog, "OnRightDblClick"))
                        host.RaiseEvent("*", "#OnRightDblClick", null);
                };
            }
            if (FdclUiBuilder.HasEvent(dialog, "OnKeyDown"))
                window.PreviewKeyDown += delegate { host.RaiseEvent("*", "#OnKeyDown", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnKeyUp"))
                window.PreviewKeyUp += delegate { host.RaiseEvent("*", "#OnKeyUp", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnSetFocus"))
                window.Activated += delegate { host.RaiseEvent("*", "#OnSetFocus", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnKillFocus"))
                window.Deactivated += delegate { host.RaiseEvent("*", "#OnKillFocus", null); };
            if (FdclUiBuilder.HasEvent(dialog, "OnScrolled"))
            {
                window.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate
                {
                    host.RaiseEvent("*", "#OnScrolled", null);
                }));
            }
            if (FdclUiBuilder.HasEvent(dialog, "OnPaint"))
            {
                // WPF 没有可直接参与的 OnPaint 绘制回调，这里提供“首次呈现/尺寸变化后重绘”的
                // 通知语义；LISP 收到后调用 redraw 或更新控件，实际绘制仍由 WPF 完成。
                window.ContentRendered += delegate { host.RaiseEvent("*", "#OnPaint", null); };
                window.SizeChanged += delegate { host.RaiseEvent("*", "#OnPaint", null); };
            }
            // 键盘焦点跟踪：dcl-GetFocus 靠它知道此刻焦点落在哪个控件（不管该控件有没有声明事件）。
            // 用隧道/冒泡都收的 AddHandler(handledEventsToo=true)，ComboBox 内嵌编辑框也能冒到外层。
            try
            {
                window.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(delegate(object sender, KeyboardFocusChangedEventArgs e)
                {
                    try { host.ReportFocus(e.NewFocus as DependencyObject); }
                    catch (Exception ex) { FdclSession.Log("焦点上报失败（已拦下）：" + ex.Message); }
                }), true);
            }
            catch (Exception ex) { FdclSession.Log("焦点跟踪挂载失败（已跳过）：" + ex.Message); }
        }

        // ---------------- 焦点上报（dcl-GetFocus） ----------------

        private string _lastFocusKey;

        /// <summary>把焦点元素折算成控件 key 并交给会话层（独立宿主转 IPC，进程内直接记）。</summary>
        internal void ReportFocus(DependencyObject node)
        {
            if (node == null) return;
            string key = FocusKeyOf(node);
            if (string.IsNullOrEmpty(key)) return;
            if (string.Equals(key, _lastFocusKey, StringComparison.Ordinal)) return;
            _lastFocusKey = key;
            FdclSession.SetFocus(FullPath, key);
        }

        /// <summary>从焦点元素向上找它所属的控件 key（ComboBox 的编辑框、DataGrid 的单元格都算外层控件）。</summary>
        private string FocusKeyOf(DependencyObject node)
        {
            DependencyObject cur = node;
            for (int guard = 0; cur != null && guard < 64; guard++)
            {
                var element = cur as FrameworkElement;
                string key;
                if (element != null && _tileKeys.TryGetValue(element, out key)) return key;
                DependencyObject parent = null;
                try { parent = VisualTreeHelper.GetParent(cur); }
                catch { }
                if (parent == null)
                {
                    try { parent = LogicalTreeHelper.GetParent(cur); }
                    catch { }
                }
                cur = parent;
            }
            return null;
        }

        public void RegisterTile(string key, FrameworkElement element)
        {
            if (string.IsNullOrEmpty(key) || element == null) return;
            FrameworkElement old;
            if (Tiles.TryGetValue(key, out old) && old != null && !ReferenceEquals(old, element))
            {
                _tileKeys.Remove(old);
            }
            Tiles[key] = element;
            _tileKeys[element] = key;
        }

        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null && !(node is T))
            {
                try { node = VisualTreeHelper.GetParent(node); }
                catch { return null; }
            }
            return node as T;
        }

        /// <summary>
        /// 把「控件 + 事件名」接到 WPF 事件上，触发时回调 fire。
        /// 进程内（CAD）和独立宿主进程都走这里，保证两边事件语义一致。
        /// 事件名沿用 fdcl:ui-on 的短名：click / change / select / dblclick / scroll /
        /// buttonclick / mousemove / mouseentered / mousedown / mouseup / mousewheel /
        /// rightclick / rightdblclick / keydown / keyup / columnclick / nodeclicked /
        /// itemexpanded / itemcollapsed / dropdown / returnpressed。
        /// </summary>
        public bool AttachEvent(string key, string eventName, Action fire)
        {
            FrameworkElement element = Tile(key);
            if (element == null || fire == null || string.IsNullOrEmpty(eventName)) return false;

            switch (eventName.ToLowerInvariant())
            {
                case "click":
                {
                    var button = element as ButtonBase;
                    if (button == null) return false;
                    button.Click += delegate { SyncValue(key); fire(); };
                    return true;
                }
                case "change":
                {
                    var box = element as TextBoxBase;
                    if (box != null) { box.TextChanged += delegate { fire(); }; return true; }
                    var text = element as TextBox;
                    if (text != null) { text.TextChanged += delegate { fire(); }; return true; }
                    var numeric = element as System.Windows.Controls.Primitives.RangeBase;
                    if (numeric != null) { numeric.ValueChanged += delegate { fire(); }; return true; }
                    return false;
                }
                case "select":
                {
                    var selector = element as Selector;
                    if (selector == null) return false;
                    selector.SelectionChanged += delegate { SyncValue(key); fire(); };
                    return true;
                }
                case "dblclick":
                {
                    var control = element as Control;
                    if (control == null) return false;
                    control.MouseDoubleClick += delegate { fire(); };
                    return true;
                }
                case "scroll":
                {
                    // 滚动条：拖动/翻页触发 Scroll（滚动事件），值变化触发 ValueChanged（change 事件）
                    var sb = element as System.Windows.Controls.Primitives.ScrollBar;
                    if (sb != null)
                    {
                        sb.Scroll += delegate { SyncValue(key); fire(); };
                        sb.ValueChanged += delegate { SyncValue(key); };
                        return true;
                    }
                    var slider = element as System.Windows.Controls.Primitives.RangeBase;
                    if (slider == null) return false;
                    slider.PreviewMouseLeftButtonUp += delegate { SyncValue(key); fire(); };
                    return true;
                }
                case "scrolled":
                    element.AddHandler(ScrollViewer.ScrollChangedEvent,
                        new ScrollChangedEventHandler(delegate { fire(); }));
                    return true;
                case "splittermove":
                {
                    var splitter = element as Thumb;
                    if (splitter == null) return false;
                    splitter.DragCompleted += delegate { SyncValue(key); fire(); };
                    return true;
                }
                case "buttonclick":
                {
                    var split = element as FrameworkElement;
                    if (split == null) return false;
                    split.AddHandler(ButtonBase.ClickEvent,
                        new RoutedEventHandler(delegate { fire(); }));
                    return true;
                }
                case "mousemove": element.MouseMove += delegate { fire(); }; return true;
                case "mouseentered": element.MouseEnter += delegate { fire(); }; return true;
                case "mousemovedoff": element.MouseLeave += delegate { fire(); }; return true;
                case "mousedown":
                    element.PreviewMouseLeftButtonDown += delegate { fire(); };
                    return true;
                case "mouseup":
                    element.PreviewMouseLeftButtonUp += delegate { fire(); };
                    return true;
                case "mousedblclick":
                    element.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount >= 2) fire();
                    };
                    return true;
                case "rightclick":
                    element.PreviewMouseRightButtonDown += delegate { fire(); };
                    return true;
                case "rightdblclick":
                    element.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount >= 2) fire();
                    };
                    return true;
                case "mousewheel":
                    element.PreviewMouseWheel += delegate { fire(); };
                    return true;
                case "keydown": element.KeyDown += delegate { fire(); }; return true;
                case "keyup": element.KeyUp += delegate { fire(); }; return true;
                case "setfocus": element.GotKeyboardFocus += delegate { fire(); }; return true;
                case "killfocus": element.LostKeyboardFocus += delegate { fire(); }; return true;
                case "columnclick":
                    if (!(element is ListView)) return false;
                    element.AddHandler(GridViewColumnHeader.ClickEvent,
                        new RoutedEventHandler(delegate { fire(); }));
                    return true;
                case "nodeclicked":
                    if (!(element is TreeView)) return false;
                    element.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        TreeViewItem item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
                        if (item != null) fire();
                    };
                    return true;
                case "itemexpanded":
                    if (!(element is TreeView)) return false;
                    element.AddHandler(TreeViewItem.ExpandedEvent,
                        new RoutedEventHandler(delegate { fire(); }));
                    return true;
                case "itemcollapsed":
                    if (!(element is TreeView)) return false;
                    element.AddHandler(TreeViewItem.CollapsedEvent,
                        new RoutedEventHandler(delegate { fire(); }));
                    return true;
                case "dropdown":
                {
                    var combo = element as ComboBox;
                    if (combo == null) return false;
                    combo.DropDownOpened += delegate { fire(); };
                    return true;
                }
                case "returnpressed":
                {
                    var box = element as TextBox;
                    if (box == null) return false;
                    box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                    {
                        if (e.Key == Key.Enter) fire();
                    };
                    return true;
                }
            }
            return false;
        }

        // ---------------- 事件 ----------------

        /// <summary>动态 fdcl:ui-on 的表单级事件（key="*"）。</summary>
        public bool AttachFormEvent(string eventName, Action fire)
        {
            if (Window == null || fire == null || string.IsNullOrEmpty(eventName)) return false;
            switch (eventName.ToLowerInvariant())
            {
                case "size": Window.SizeChanged += delegate { fire(); }; return true;
                case "move": Window.LocationChanged += delegate { fire(); }; return true;
                case "mousemove": Window.MouseMove += delegate { fire(); }; return true;
                case "mouseentered": Window.MouseEnter += delegate { fire(); }; return true;
                case "mousemovedoff": Window.MouseLeave += delegate { fire(); }; return true;
                case "mousedown": Window.PreviewMouseDown += delegate { fire(); }; return true;
                case "mouseup": Window.PreviewMouseUp += delegate { fire(); }; return true;
                case "mousewheel": Window.PreviewMouseWheel += delegate { fire(); }; return true;
                case "mousedblclick": Window.MouseDoubleClick += delegate { fire(); }; return true;
                case "rightclick": Window.PreviewMouseRightButtonDown += delegate { fire(); }; return true;
                case "rightdblclick":
                    Window.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount >= 2) fire();
                    };
                    return true;
                case "keydown": Window.PreviewKeyDown += delegate { fire(); }; return true;
                case "keyup": Window.PreviewKeyUp += delegate { fire(); }; return true;
                case "setfocus": Window.Activated += delegate { fire(); }; return true;
                case "killfocus": Window.Deactivated += delegate { fire(); }; return true;
                case "close": Window.Closed += delegate { fire(); }; return true;
                case "scrolled":
                    Window.AddHandler(ScrollViewer.ScrollChangedEvent,
                        new ScrollChangedEventHandler(delegate { fire(); }));
                    return true;
                case "paint":
                    Window.ContentRendered += delegate { fire(); };
                    return true;
                case "timer":
                    // 定时器由 dcl-Form-StartTimer 主动启动，
                    // 这里只登记回调名，真正的 Tick 走 RaiseEvent("*", "#OnTimer")。
                    return true;
            }
            return false;
        }

        public void RaiseEvent(string key, string suffix, string closeReason)
        {
            try
            {
                if (_closed || SuppressEvents || string.IsNullOrEmpty(key)) return;
                if (IsContinuousSuffix(suffix))
                {
                    DebounceContinuousEvent(key, suffix, closeReason);
                    return;
                }
                DispatchEventNow(key, suffix, closeReason);
            }
            catch (Exception ex)
            {
                // WPF 事件处理器抛出的异常会回到 CAD 宿主，绝不能让它逃出去。
                FdclSession.Log("事件派发异常（已拦下）：" + ex.Message);
            }
        }

        private static bool IsContinuousSuffix(string suffix)
        {
            if (string.IsNullOrEmpty(suffix)) return false;
            string s = suffix;
            if (s[0] == ' ' || s[0] == '\t') s = s.Trim();
            const StringComparison Cmp = StringComparison.OrdinalIgnoreCase;
            return s.Equals("#oneditchanged", Cmp) || s.Equals("#onselchanged", Cmp)
                || s.Equals("#onscroll", Cmp) || s.Equals("#onchanged", Cmp)
                || s.Equals("change", Cmp) || s.Equals("select", Cmp) || s.Equals("scroll", Cmp) || s.Equals("changed", Cmp)
                || s.Equals("#onsize", Cmp) || s.Equals("#onmove", Cmp) || s.Equals("#onmousemove", Cmp)
                || s.Equals("size", Cmp) || s.Equals("move", Cmp) || s.Equals("mousemove", Cmp)
                || s.Equals("#onscrolled", Cmp) || s.Equals("scrolled", Cmp);
        }

        private void DebounceContinuousEvent(string key, string suffix, string closeReason)
        {
            Dispatcher dispatcher = Window != null ? Window.Dispatcher : Dispatcher.CurrentDispatcher;
            if (dispatcher == null || !dispatcher.CheckAccess())
            {
                DispatchEventNow(key, suffix, closeReason);
                return;
            }

            string eventKey = key + "|" + suffix;
            lock (_debounceGate)
            {
                DebouncedEvent pending;
                if (_debouncedEvents.TryGetValue(eventKey, out pending))
                {
                    pending.CloseReason = closeReason;
                    pending.Timer.Stop();
                    pending.Timer.Start();
                    return;
                }

                DispatcherTimer timer;
                if (!_debounceTimers.TryGetValue(eventKey, out timer))
                {
                    timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
                    {
                        Interval = TimeSpan.FromMilliseconds(ContinuousEventDelayMs)
                    };
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        DebouncedEvent due;
                        lock (_debounceGate)
                        {
                            if (!_debouncedEvents.TryGetValue(eventKey, out due)) return;
                            _debouncedEvents.Remove(eventKey);
                        }
                        if (!_closed) DispatchEventNow(due.Key, due.Suffix, due.CloseReason);
                    };
                    _debounceTimers[eventKey] = timer;
                }
                pending = new DebouncedEvent
                {
                    Key = key,
                    Suffix = suffix,
                    CloseReason = closeReason,
                    Timer = timer
                };
                _debouncedEvents[eventKey] = pending;
                timer.Start();
            }
        }

        private void DispatchEventNow(string key, string suffix, string closeReason)
        {
            if (_closed) return;
            // "*" 是表单级事件：路径里不再拼控件 key。
            string handler = key == "*"
                ? "c:" + FullPath + suffix
                : "c:" + FullPath + "/" + key + suffix;
            try { FdclSession.DispatchEvent(handler, FullPath, closeReason); }
            catch (Exception ex) { FdclSession.Log("DispatchEvent 异常（已拦下）：" + ex.Message); }
        }

        private void CancelDebouncedEvents()
        {
            lock (_debounceGate)
            {
                foreach (DebouncedEvent pending in _debouncedEvents.Values)
                {
                    try { pending.Timer.Stop(); } catch { }
                }
                _debouncedEvents.Clear();
            }
        }

        private void OnClosed()
        {
            if (_closed) return;

            // OpenDCL 语义：表单关闭后派发 #OnClose。
            // 只在本表单确实声明了 OnClose 事件时才发（HasEvent 查 odcl/dcl 的 EventOnClose）：
            // 动态 fdcl:ui 表单的关闭回调走 fdcl:ui-on 的 "close" 登记表，
            // 如果这里无条件发一条 c:Proj/Form#OnClose，LISP 侧找不到同名函数，
            // 会被垫片记成"回调失败"并计入停用阈值，白白污染错误账本。
            try
            {
                if (FdclUiBuilder.HasEvent(Dialog, "OnClose")) NotifyClose();
            }
            catch (Exception ex) { FdclSession.Log("OnClose 派发失败：" + ex.Message); }

            _closed = true;
            StopTimer();
            CancelDebouncedEvents();
            FdclSession.RemoveForm(this);
        }

        /// <summary>对话框初始化事件：c:Proj/Form#OnInitialize。</summary>
        public void RaiseInitialize()
        {
            if (_closed) return;
            FdclSession.DispatchEvent("c:" + FullPath + "#OnInitialize", FullPath, null);
        }

        /// <summary>用户直接点窗口 X 时的关闭通知。</summary>
        public void NotifyClose()
        {
            if (_closed) return;
            FdclSession.DispatchEvent("c:" + FullPath + "#OnClose", FullPath, null);
        }

        /// <summary>关闭前的 c:Proj/Form#OnCancelClose（兼容层为通知语义，不拦截关闭）。</summary>
        public void RaiseCancelClose()
        {
            if (_closed) return;
            FdclSession.DispatchEvent("c:" + FullPath + "#OnCancelClose", FullPath, null);
        }

        /// <summary>
        /// 启动表单定时器。DispatcherTimer 在 UI 线程触发，派发 #OnTimer 后自动停止；
        /// 用户可以在回调里再次 StartTimer 做周期任务，避免一个不可控的无限 Tick 拖住窗口。
        /// </summary>
        public bool StartTimer(int intervalMs)
        {
            StopTimer();
            if (intervalMs <= 0) return true;
            if (Window == null || _closed) return false;
            var timer = new DispatcherTimer(DispatcherPriority.Background, Window.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(Math.Max(10, intervalMs))
            };
            timer.Tick += delegate
            {
                try { timer.Stop(); } catch { }
                try { Action tick = TimerTick; if (tick != null) tick(); }
                catch (Exception ex) { FdclSession.Log("TimerTick 失败：" + ex.Message); }
                try { RaiseEvent("*", "#OnTimer", null); }
                catch (Exception ex) { FdclSession.Log("OnTimer 派发失败：" + ex.Message); }
            };
            _timer = timer;
            timer.Start();
            return true;
        }

        public void StopTimer()
        {
            DispatcherTimer timer = _timer;
            _timer = null;
            if (timer == null) return;
            try { timer.Stop(); } catch { }
        }

        // ---------------- 标题栏图标 ----------------

        /// <summary>
        /// 标题栏图标来源，按优先级：
        ///   1. IconFile —— ODCL 属性 135（TitleBarIcon）指向的项目图片，加载时已解成 PNG；
        ///   2. Icon / TitleBarIcon —— FDCL 扩展属性，直接给 .ico/.png/.bmp 文件路径；
        ///   3. 都没有 → 保持系统默认（不设 Icon）。
        /// 注意：ODCL 的 135 是 long 图片 ID（-1 = 无），原版也没有 dcl-Form-SetIcon，
        /// 所以 LISP 侧只能用 fdcl:form-seticon 在运行时改。
        /// </summary>
        internal static bool ApplyTitleBarIcon(Window window, FdclControl dialog)
        {
            if (window == null || dialog == null) return false;
            string path = FirstNonEmpty(dialog.GetText("IconFile"), dialog.GetText("iconfile"));
            if (string.IsNullOrEmpty(path))
            {
                string raw = FirstNonEmpty(
                    dialog.GetText("Icon"), dialog.GetText("icon"),
                    dialog.GetText("TitleBarIcon"), dialog.GetText("titlebaricon"));
                if (!string.IsNullOrEmpty(raw) && !IsAllDigits(raw)) path = raw;
            }
            if (string.IsNullOrEmpty(path)) return false;
            return SetWindowIcon(window, path);
        }

        internal static bool SetWindowIcon(Window window, string path)
        {
            if (window == null || string.IsNullOrEmpty(path)) return false;
            BitmapSource src = OdclPictures.LoadIcoBest(path);
            if (src == null) return false;
            window.Icon = src;
            return true;
        }

        private static bool IsAllDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '-' && i == 0) continue;
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        // ---------------- 快捷键 ----------------

        /// <summary>
        /// FDCL 专有：表单级键位表。属性名认 shortcuts / keys / keymap / hotkeys / accelerators，
        /// 值形如 "escape=cancel;mmb=ok;ctrl+s=save;f5=refresh;dblclick=edit"。
        /// 键名覆盖全部键盘键、修饰键组合与鼠标左/中/右键、侧键、滚轮、双击（详见 FdclKeyBinding）。
        /// 命中时等于用户点了目标控件：按钮走 ClickEvent，其它控件派发 #OnClicked。
        /// </summary>
        private static void HookShortcuts(Window window, FdclControl dialog, FdclFormHost host)
        {
            if (window == null || dialog == null || host == null) return;
            string raw = FirstNonEmpty(
                dialog.GetText("shortcuts"), dialog.GetText("Shortcuts"),
                dialog.GetText("keys"), dialog.GetText("keymap"),
                dialog.GetText("hotkeys"), dialog.GetText("accelerators"));
            if (string.IsNullOrEmpty(raw)) return;

            List<string> problems;
            List<FdclKeyBinding.Binding> bindings = FdclKeyBinding.ParsePairs(raw, out problems);
            foreach (FdclKeyBinding.Binding b in bindings) host.KeyBindings.Add(b);
            foreach (string p in problems) FdclSession.Log("键位：" + p);
            if (bindings.Count > 0)
                FdclSession.Log("键位绑定 " + bindings.Count + " 条：" +
                    string.Join(", ", bindings.ConvertAll(delegate(FdclKeyBinding.Binding b) { return b.Spec + "=" + b.TileKey; }).ToArray()));
        }

        /// <summary>运行期追加一条键位绑定（供 fdcl-Form-BindKey / UI 脚本使用）。</summary>
        public bool BindKey(string spec, string tileKey, out string error)
        {
            error = null;
            FdclKeyBinding.Binding b;
            if (!FdclKeyBinding.TryParse(spec, out b, out error))
            {
                error = "键位无效：" + (error ?? spec);
                return false;
            }
            if (string.IsNullOrEmpty(tileKey))
            {
                error = "缺少目标控件键";
                return false;
            }
            if (Tile(tileKey) == null)
            {
                error = "表单 " + FullPath + " 上没有控件 " + tileKey;
                return false;
            }
            b.TileKey = tileKey;
            KeyBindings.Add(b);
            if (Window != null)
                FdclKeyBinding.Attach(Window, KeyBindings, ActivateTile, delegate { return _closed; }, FdclSession.Log);
            FdclSession.Log("键位 " + b.Spec + " -> " + FullPath + "/" + tileKey);
            return true;
        }

        /// <summary>把一个控件当作被点击：同步值 → 按钮发 ClickEvent / 其它控件发 #OnClicked。</summary>
        public void ActivateTile(string tileKey)
        {
            if (_closed || string.IsNullOrEmpty(tileKey)) return;
            FrameworkElement element = Tile(tileKey);
            if (element == null)
            {
                FdclSession.Log("键位目标不存在：" + FullPath + "/" + tileKey);
                return;
            }
            try { SyncValue(tileKey); }
            catch { }
            var button = element as ButtonBase;
            if (button != null)
            {
                if (!button.IsEnabled) return;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return;
            }
            RaiseEvent(tileKey, "#OnClicked", CloseReason == null ? "click" : CloseReason);
        }

        /// <summary>当前表单的键位表（诊断用）。</summary>
        public string[] DescribeKeys()
        {
            var list = new List<string>();
            foreach (FdclKeyBinding.Binding b in KeyBindings)
                list.Add(b.Spec + "=" + b.TileKey);
            return list.ToArray();
        }

        // ---------------- 初始值 ----------------

        private void ApplyInitialValues(FdclControl control)
        {
            if (control == null) return;

            if (!string.IsNullOrEmpty(control.Key))
            {
                FrameworkElement element;
                if (Tiles.TryGetValue(control.Key, out element))
                {
                    string value = control.GetText("value") ?? control.GetText("Value");
                    string list = control.GetText("list") ?? control.GetText("List")
                                  ?? control.GetText("items") ?? control.GetText("Items");

                    var combo = element as ComboBox;
                    if (combo != null)
                    {
                        if (!string.IsNullOrEmpty(list)) FillItems(combo, ParseDclList(list));
                        int index = ParseIndex(value, -1);
                        if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                        else if (!string.IsNullOrEmpty(value)) combo.Text = value;
                    }

                    var listBox = element as ListBox;
                    if (listBox != null)
                    {
                        if (!string.IsNullOrEmpty(list)) FillItems(listBox, ParseDclList(list));
                        int index = ParseIndex(value, -1);
                        if (index >= 0 && index < listBox.Items.Count) listBox.SelectedIndex = index;
                    }

                    var check = element as CheckBox;
                    if (check != null && !string.IsNullOrEmpty(value))
                        check.IsChecked = IsOn(value);

                    var radio = element as RadioButton;
                    if (radio != null && !string.IsNullOrEmpty(value))
                        radio.IsChecked = IsOn(value);

                    Values[control.Key] = ReadValue(control.Key);
                }
            }

            foreach (FdclControl child in control.Children)
                ApplyInitialValues(child);
        }

        private static void FillItems(ItemsControl control, IEnumerable<string> items)
        {
            control.Items.Clear();
            foreach (string item in items)
                control.Items.Add(item);
        }

        /// <summary>DCL 的 list 属性：'"甲" "乙" "丙"'；也兼容换行/竖线分隔。</summary>
        public static string[] ParseDclList(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return new string[0];

            if (raw.IndexOf('"') < 0)
            {
                return raw.Replace("\r\n", "\n").Replace('\r', '\n')
                          .Split(new[] { '\n', '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
            }

            var items = new List<string>();
            var buffer = new StringBuilder();
            bool inside = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '"')
                {
                    if (inside) { items.Add(buffer.ToString()); buffer.Length = 0; }
                    inside = !inside;
                    continue;
                }
                if (inside) buffer.Append(c);
            }
            return items.ToArray();
        }

        // ---------------- 值读写 ----------------

        public void SyncValue(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            Values[key] = ReadValue(key);
        }

        public object ReadValue(string key)
        {
            FrameworkElement element;
            if (string.IsNullOrEmpty(key) || !Tiles.TryGetValue(key, out element))
            {
                object cached;
                return Values.TryGetValue(key, out cached) ? cached : null;
            }

            var textBox = element as TextBox;
            if (textBox != null) return textBox.Text;

            var rich = element as System.Windows.Controls.RichTextBox;
            if (rich != null)
            {
                var range = new System.Windows.Documents.TextRange(rich.Document.ContentStart, rich.Document.ContentEnd);
                return (range.Text ?? string.Empty).TrimEnd('\r', '\n');
            }

            var password = element as PasswordBox;
            if (password != null) return password.Password;

            var check = element as CheckBox;
            if (check != null) return check.IsChecked == true ? 1 : 0;

            var toggle = element as ToggleButton;
            if (toggle != null) return toggle.IsChecked == true ? 1 : 0;

            var radio = element as RadioButton;
            if (radio != null) return radio.IsChecked == true ? 1 : 0;

            var combo = element as ComboBox;
            if (combo != null) return combo.SelectedIndex;

            var list = element as ListBox;
            if (list != null) return list.SelectedIndex;

            var slider = element as Slider;
            if (slider != null) return slider.Value;

            var scrollBar = element as System.Windows.Controls.Primitives.ScrollBar;
            if (scrollBar != null) return scrollBar.Value;

            var bar = element as ProgressBar;
            if (bar != null) return bar.Value;

            var date = element as DatePicker;
            if (date != null) return date.SelectedDate.HasValue
                ? date.SelectedDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;

            var block = element as TextBlock;
            if (block != null) return block.Text;

            var content = element as ContentControl;
            if (content != null) return content.Content != null ? Convert.ToString(content.Content, CultureInfo.InvariantCulture) : string.Empty;

            return null;
        }

        public void WriteValue(string key, object value)
        {
            Values[key] = value;
            FrameworkElement element;
            if (string.IsNullOrEmpty(key) || !Tiles.TryGetValue(key, out element)) return;

            string text = value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);

            var textBox = element as TextBox;
            if (textBox != null) { textBox.Text = text; return; }

            var rich = element as System.Windows.Controls.RichTextBox;
            if (rich != null)
            {
                rich.Document.Blocks.Clear();
                if (text.Length > 0)
                    rich.Document.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(text)));
                return;
            }

            var password = element as PasswordBox;
            if (password != null) { password.Password = text; return; }

            var check = element as CheckBox;
            if (check != null) { check.IsChecked = IsOn(text); return; }

            var toggle = element as ToggleButton;
            if (toggle != null) { toggle.IsChecked = IsOn(text); return; }

            var radio = element as RadioButton;
            if (radio != null) { radio.IsChecked = IsOn(text); return; }

            int index = ParseIndex(text, int.MinValue);

            var combo = element as ComboBox;
            if (combo != null)
            {
                if (index != int.MinValue)
                {
                    if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                }
                else combo.Text = text;
                return;
            }

            var list = element as ListBox;
            if (list != null)
            {
                if (index != int.MinValue)
                {
                    if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
                }
                else
                {
                    int found = list.Items.IndexOf(text);
                    if (found >= 0) list.SelectedIndex = found;
                }
                return;
            }

            var slider = element as Slider;
            if (slider != null)
            {
                double d;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) slider.Value = d;
                return;
            }

            var scrollBar = element as System.Windows.Controls.Primitives.ScrollBar;
            if (scrollBar != null)
            {
                double d;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    scrollBar.Value = Math.Max(scrollBar.Minimum, Math.Min(scrollBar.Maximum, d));
                return;
            }

            var bar = element as ProgressBar;
            if (bar != null)
            {
                double d;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) bar.Value = d;
                return;
            }

            var block = element as TextBlock;
            if (block != null) { block.Text = text; return; }

            var date = element as DatePicker;
            if (date != null)
            {
                DateTime parsed;
                if (DateTime.TryParse(text, out parsed)) date.SelectedDate = parsed;
            }
        }

        public void SetEnabled(string key, bool enabled)
        {
            FrameworkElement element;
            if (!string.IsNullOrEmpty(key) && Tiles.TryGetValue(key, out element)) element.IsEnabled = enabled;
        }

        /// <summary>
        /// 灌下拉框/列表项并选中第 index 项（-1 表示不改选中）。
        /// 独立进程模式下 CAD 侧没有本地控件，只能靠宿主执行这一步。
        /// </summary>
        public bool SetItems(string key, IList<string> items, int index)
        {
            FrameworkElement element = Tile(key);
            if (element == null) return false;

            var combo = element as ComboBox;
            if (combo != null)
            {
                FillItemsBulk(combo, items, true);
                if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                else if (combo.Items.Count > 0 && combo.SelectedIndex < 0) combo.SelectedIndex = 0;
                object value = combo.SelectedIndex;
                Values[key] = value;
                return true;
            }

            var list = element as ListBox;
            if (list != null)
            {
                FillItemsBulk(list, items, true);
                if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
                else if (list.Items.Count > 0 && list.SelectedIndex < 0) list.SelectedIndex = 0;
                Values[key] = list.SelectedIndex;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 批量灌下拉框/列表框项。
        /// 逐项 Items.Add 每加一项都会让 WPF 走一遍 ItemsChanged（300 项约 1ms）；
        /// 用 BeginInit/EndInit 包住后 WPF 会把这段推迟到 EndInit 一次处理（300 项约 0.13ms），
        /// 之后 Items 仍是普通集合（Add/Insert/RemoveAt/IndexOf 照常可用，不锁定 ItemsSource）。
        /// </summary>
        public static void FillItemsBulk(ItemsControl target, IEnumerable<string> items, bool clear)
        {
            if (target == null) return;
            bool inited = false;
            try
            {
                target.BeginInit();
                inited = true;
                if (clear) target.Items.Clear();
                if (items != null)
                {
                    foreach (string item in items) target.Items.Add(item ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                FdclSession.Log("批量灌入列表项失败（已拦下）：" + ex.Message);
            }
            finally
            {
                if (inited)
                {
                    try { target.EndInit(); }
                    catch (Exception ex) { FdclSession.Log("列表项 EndInit 失败（已拦下）：" + ex.Message); }
                }
            }
        }

        public FrameworkElement Tile(string key)
        {
            FrameworkElement element;
            if (string.IsNullOrEmpty(key) || !Tiles.TryGetValue(key, out element)) return null;
            return element;
        }

        public bool IsTileEnabled(string key)
        {
            FrameworkElement element = Tile(key);
            return element != null && element.IsEnabled;
        }

        public bool IsTileVisible(string key)
        {
            FrameworkElement element = Tile(key);
            return element != null && element.Visibility == Visibility.Visible;
        }

        // ---------------- 网格（DataGrid + DataTable） ----------------

        private static DataTable TableOf(string key, DataGrid grid, int ensureColumns)
        {
            var table = grid.Tag as DataTable;
            if (table == null)
            {
                table = new DataTable("Grid_" + key);
                for (int i = 0; i < Math.Max(1, ensureColumns); i++)
                    table.Columns.Add("C" + i, typeof(object));
                grid.Tag = table;
                grid.AutoGenerateColumns = true;
                grid.CanUserAddRows = false;
                grid.ItemsSource = table.DefaultView;
            }
            else
            {
                EnsureColumns(table, ensureColumns);
            }
            return table;
        }

        private static void EnsureColumns(DataTable table, int count)
        {
            while (table.Columns.Count < count)
                table.Columns.Add("C" + table.Columns.Count, typeof(object));
        }

        public int GridAddRow(string key, DataGrid grid)
        {
            DataTable table = TableOf(key, grid, 4);
            DataRow row = table.NewRow();
            for (int i = 0; i < table.Columns.Count; i++) row[i] = string.Empty;
            table.Rows.Add(row);
            return table.Rows.Count - 1;
        }

        public void GridClear(string key, DataGrid grid)
        {
            DataTable table = TableOf(key, grid, 4);
            table.Rows.Clear();
        }

        public int GridRowCount(string key, DataGrid grid)
        {
            DataTable table = TableOf(key, grid, 4);
            return table.Rows.Count;
        }

        public string GridGetCell(string key, DataGrid grid, int row, int column)
        {
            DataTable table = TableOf(key, grid, column + 1);
            if (row < 0 || row >= table.Rows.Count || column < 0 || column >= table.Columns.Count)
                return string.Empty;
            object value = table.Rows[row][column];
            return value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public void GridSetCell(string key, DataGrid grid, int row, int column, string text)
        {
            DataTable table = TableOf(key, grid, column + 1);
            if (row < 0 || row >= table.Rows.Count || column < 0 || column >= table.Columns.Count) return;
            table.Rows[row][column] = text ?? string.Empty;
        }

        public bool GridGetCheck(string key, DataGrid grid, int row, int column)
        {
            string text = GridGetCell(key, grid, row, column);
            return IsOn(text);
        }

        public void GridSetCheck(string key, DataGrid grid, int row, int column, bool state)
        {
            DataTable table = TableOf(key, grid, column + 1);
            if (row < 0 || row >= table.Rows.Count || column < 0 || column >= table.Columns.Count) return;
            table.Rows[row][column] = state ? "1" : "0";
        }

        public void SetVisible(string key, bool visible)
        {
            FrameworkElement element;
            if (!string.IsNullOrEmpty(key) && Tiles.TryGetValue(key, out element))
                element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetFocus(string key)
        {
            FrameworkElement element;
            if (!string.IsNullOrEmpty(key) && Tiles.TryGetValue(key, out element))
            {
                try
                {
                    if (element is Control) ((Control)element).Focus();
                    else element.Focus();
                }
                catch { }
            }
        }

        public void SetBackColor(string key, string color)
        {
            FrameworkElement element;
            if (string.IsNullOrEmpty(key) || !Tiles.TryGetValue(key, out element)) return;
            Brush brush = FdclUiBuilder.ParseBrush(color);
            if (brush == null) return;

            var controlElement = element as Control;
            if (controlElement != null) { controlElement.Background = brush; return; }
            var panel = element as Panel;
            if (panel != null) { panel.Background = brush; return; }
            var border = element as Border;
            if (border != null) { border.Background = brush; return; }
            var block = element as TextBlock;
            if (block != null) { block.Background = brush; }
        }

        public void SetForeColor(string key, string color)
        {
            FrameworkElement element;
            if (string.IsNullOrEmpty(key) || !Tiles.TryGetValue(key, out element)) return;
            Brush brush = FdclUiBuilder.ParseBrush(color);
            if (brush == null) return;

            var controlElement = element as Control;
            if (controlElement != null) { controlElement.Foreground = brush; return; }
            var block = element as TextBlock;
            if (block != null) { block.Foreground = brush; }
        }

        /// <summary>
        /// 通用属性设置（独立宿主模式的 fdcl:ui-set 走这里；以前宿主端只认 5 个属性，
        /// 其余一律回 "暂不支持属性 xxx"）。返回 false 表示宿主端确实做不到，调用方回 nil。
        /// 支持：value/text、enabled、visible、focus、background、foreground/color、
        ///       fontsize/font_size、tooltip、title（表单级，key 忽略）。
        /// </summary>
        public bool SetProperty(string key, string name, string value)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string prop = name.Trim().ToLowerInvariant();
            if (prop == "title")
            {
                if (Window == null) return false;
                Window.Title = value ?? string.Empty;
                return true;
            }
            if (string.IsNullOrEmpty(key)) return false;
            FrameworkElement element = Tile(key);
            if (element == null) return false;
            switch (prop)
            {
                case "value":
                case "text":
                    WriteValue(key, value ?? string.Empty);
                    return true;
                case "enabled":
                    SetEnabled(key, IsOn(value));
                    return true;
                case "visible":
                    SetVisible(key, IsOn(value));
                    return true;
                case "focus":
                    SetFocus(key);
                    return true;
                case "background":
                    SetBackColor(key, value);
                    return true;
                case "foreground":
                case "color":
                    SetForeColor(key, value);
                    return true;
                case "fontsize":
                case "font_size":
                {
                    double size;
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out size) || size <= 0) return false;
                    var controlElement = element as Control;
                    if (controlElement != null) { controlElement.FontSize = size; return true; }
                    var block = element as TextBlock;
                    if (block != null) { block.FontSize = size; return true; }
                    return false;
                }
                case "tooltip":
                    ToolTipService.SetToolTip(element, value ?? string.Empty);
                    return true;
            }
            return false;
        }

        public void Close(string reason)
        {
            CloseReason = reason ?? "close";
            if (Window == null) return;
            try { Window.Close(); }
            catch { }
            // Closing 可能被外部取消（例如宿主 Close 保护或用户自己的关闭校验），
            // 只有窗口真的不可见时才标记已关闭，避免“取消关闭后表单状态已死”。
            if (Window == null || !Window.IsVisible) _closed = true;
        }

        public void Hide()
        {
            if (Window == null) return;
            try { Window.Visibility = Visibility.Hidden; }
            catch { }
        }

        // ---------------- 小工具 ----------------

        public static string FirstNonEmpty(params string[] values)
        {
            foreach (string v in values)
                if (!string.IsNullOrEmpty(v)) return v;
            return null;
        }

        public static bool IsOn(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string v = value.Trim().ToUpperInvariant();
            return v == "1" || v == "T" || v == "TRUE" || v == "YES";
        }

        public static int ParseIndex(string value, int fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            int parsed;
            if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return parsed;
            return fallback;
        }

        /// <summary>
        /// 是否属于「带值控件」——快照 / 保存 / 回填只处理这些类型，
        /// 按钮、标签、图片之类不参与值序列化。宿主进程与 CAD 侧共用这一份判定。
        /// </summary>
        public static bool IsValueControlType(FdclControlType type)
        {
            switch (type)
            {
                case FdclControlType.TextBox:
                case FdclControlType.NumericBox:
                case FdclControlType.PasswordBox:
                case FdclControlType.RichTextBox:
                case FdclControlType.ComboBox:
                case FdclControlType.AutoCompleteBox:
                case FdclControlType.CheckBox:
                case FdclControlType.RadioButton:
                case FdclControlType.ToggleButton:
                case FdclControlType.ListBox:
                case FdclControlType.CheckedListBox:
                case FdclControlType.Slider:
                case FdclControlType.ScrollBar:
                case FdclControlType.ProgressBar:
                case FdclControlType.DatePicker:
                case FdclControlType.TimePicker:
                    return true;
                default:
                    return false;
            }
        }
    }
}

