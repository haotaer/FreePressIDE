using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Debug;
using FreePressIde.Diagnostics;
using FreePressIde.Editing;
using FreePressIde.Lisp;
using FreePressIde.Project;
using FreePressIde.UI.Wpf;
using FreePressIde.Views;
using FreePressIde.Xaml;

namespace FreePressIde
{
    /// <summary>
    /// 主窗口：AutoLISP 工程与 C#/.NET 工程共用同一套"管理 / 编辑 / 构建 / 调试"入口。
    /// 工程类型由 <see cref="IdeProjectInfo"/> 判定，具体动作按 Kind 分发。
    /// </summary>
    public partial class MainWindow : Window
    {
        private string _activeProjectPath;              // 当前工程路径（sln / csproj / fplisp / prj / 目录）
        private IdeProjectInfo _project;                // 统一工程模型
        /// <summary>
        /// 同时打开的工程。IDE 的按钮（构建/运行/调试/查找/AI 工作区）都读 _project，
        /// 所以"切换工程"就是换 _project 指向并重建树 —— 不需要每处再判断。
        /// </summary>
        private readonly List<IdeProjectInfo> _openProjects = new List<IdeProjectInfo>();

        /// <summary>
        /// 每个已打开工程解析出来的树根（key = 工程路径）。
        /// 树要同时显示多个工程，就不能每次只 PopulateTree 最后一个 —— 那会把前面几个顶掉
        /// （用户看到的就是"打开第二个，第一个从列表消失了"）。这里缓存根节点，重建树时全部挂上。
        /// </summary>
        private readonly Dictionary<string, ProjectNode> _projectRoots =
            new Dictionary<string, ProjectNode>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<CodeEditor, TabItem> _editors = new Dictionary<CodeEditor, TabItem>();
        private Process _buildProcess;
        private Process _runProcess;
        private CSharpDebugger _csDebugger;
        private CSharpDebugWindow _csDebugWindow;

        // LISP 调试（IDE 内解释器，不需要 AutoCAD）
        private readonly LispDebugSession _lispDebug = new LispDebugSession();
        private List<string> _lispSymbols = new List<string>();
        private string _lastOpenDirectory;            // 最近打开的目录（新建文件的默认落点）

        /// <summary>CAD 侧运行期错误中心：轮询文件桥，收集错误与断点记录。</summary>
        private readonly CadErrorCenter _cadErrors = new CadErrorCenter();

        /// <summary>本会话收到的运行期错误（最多保留 <see cref="MaxRuntimeIssues"/> 条）。</summary>
        private readonly List<CadRuntimeIssue> _runtimeIssues = new List<CadRuntimeIssue>();

        private const int MaxRuntimeIssues = 300;

        /// <summary>底部"错误"页最近一次刷新对应的 DiagnosticCollection 版本号。</summary>
        private int _problemsVersion = -1;
        private FreePressIde.Views.ProblemsViewPanel _problemsPanel;

        /// <summary>最近一次从 IDE 发起"在 CAD 中运行/调试"的时间，用于判断是否自动切到错误页。</summary>
        private DateTime _lastCadRunUtc = DateTime.MinValue;

        /// <summary>CAD 侧是否还有一个由本 IDE 打开的调试会话（停止调试时要一起关掉）。</summary>
        private bool _cadDebugStarted;

        public MainWindow()
        {
            InitializeComponent();
            EnableFileDrop();
            WireEvents();
            WireFeatureEvents();
            RegisterCommands();
            HookLispDebug();
            InitializeFeatures();
            // 活动栏：旧的先建（逐步迁移到新的 Views 架构），
            // 然后 InitializeWorkbench 会启动新的 ActivityBarControl + SidebarPart 覆盖旧的。
            BuildActivityBar();
            InitializeWorkbench();
            CodeEditor.LispProjectSymbols = () => _lispSymbols;
            Closing += (s, e) => SavePreferencesNow();
            InitializeCadErrorCenter();
            Themes.IdeIcons.ApplyTo(this);
            UpdateTargetStatus();
            // 调试页空态提示：内容一来就藏，清空就回来（三栏都靠这条链路刷新）
            if (debugLocals != null)
            {
                debugLocals.TextChanged += (s, e) => UpdateDebugEmptyHints();
            }
            if (debugStack != null)
            {
                debugStack.TextChanged += (s, e) => UpdateDebugEmptyHints();
            }
            UpdateDebugEmptyHints();
            // 首帧渲染完成后再撤掉加载遮罩：这样"刚进入时"看到的是主题底色 + 一句加载提示，
            // 而不是 WPF 默认的白板（工程/扩展恢复往往要几百毫秒到几秒）。
            ContentRendered += (s, e) => HideLoadingVeil();
            Log("FreePress IDE 就绪。可打开 .sln/.csproj（C#）或 .fplisp/.prj/文件夹（AutoLISP）。");
        }

        /// <summary>撤掉启动遮罩（淡出，避免"啪"地一下跳变）。</summary>
        private void HideLoadingVeil()
        {
            if (loadingVeil == null)
            {
                return;
            }
            // --veilhold：视觉回归用，故意不撤遮罩，方便截图核对"刚进入时"那一屏
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "--veilhold", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            try
            {
                var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
                fade.Completed += (s, e) => loadingVeil.Visibility = Visibility.Collapsed;
                loadingVeil.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            catch
            {
                loadingVeil.Visibility = Visibility.Collapsed;
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  Workbench Views 架构初始化
        //  参考 VS Code 的 WorkbenchLayout：把 ActivityBar + SidebarPart
        //  集成到 MainWindow，替换旧的 StackPanel 活动栏。
        // ════════════════════════════════════════════════════════════════

        private WorkbenchLayout _workbench;

        /// <summary>
        /// 初始化新的 Views 架构：创建 ActivityBarControl + SidebarPart，
        /// 注册内置容器（工程/大纲/调试/Git/AI），并挂到 XAML 的 ContentControl 宿主上。
        /// 旧的 activityBar + pageProject/pageOutline/pageExtension 继续保留，
        /// 新的 Views 面板以覆盖层方式显示在它们之上（初始即激活，覆盖旧的）。
        /// </summary>
        private void InitializeWorkbench()
        {
            try
            {
                // 初始化所有 VS Code 架构映射的服务
                WorkbenchServices.Initialize();

                _workbench = new WorkbenchLayout();

                // 构建调试面板内容（复用现有的 debugLocals/debugStack/watchList）
                Func<FrameworkElement> getDebugContent = () =>
                {
                    var panel = new StackPanel();
                    var hint = new TextBlock
                    {
                        Text = "调试面板：开始调试后这里显示局部变量、调用栈和监视。",
                        FontSize = 11.5,
                        Opacity = 0.7,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(4),
                    };
                    Themes.IdeTheme.ForeDim(hint);
                    panel.Children.Add(hint);
                    // 如果调试器有活跃数据，显示出来
                    if (debugLocals != null && debugLocals.Text.Length > 0)
                    {
                        var localsTitle = new TextBlock
                        {
                            Text = "局部变量",
                            FontWeight = FontWeights.SemiBold,
                            Margin = new Thickness(4, 4, 4, 2)
                        };
                        Themes.IdeTheme.Fore(localsTitle);
                        panel.Children.Add(localsTitle);

                        var localsText = new TextBlock
                        {
                            Text = debugLocals.Text,
                            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                            FontSize = 11,
                            TextWrapping = TextWrapping.NoWrap,
                            Margin = new Thickness(4),
                        };
                        Themes.IdeTheme.ForeDim(localsText);
                        panel.Children.Add(localsText);
                    }
                    return panel;
                };

                // 构建 AI 面板内容（简化的提示，完整的 AI 对话走 AI 菜单 → AI 助手面板）
                Func<FrameworkElement> getAiContent = () =>
                {
                    var panel = new StackPanel { Margin = new Thickness(8) };
                    var hint = new TextBlock
                    {
                        Text = "AI 助手面板。\n点击「AI → AI 助手面板」打开完整对话界面。\n或按 Ctrl+Alt+A 快速打开。",
                        FontSize = 11.5,
                        Opacity = 0.7,
                        TextWrapping = TextWrapping.Wrap,
                    };
                    Themes.IdeTheme.ForeDim(hint);
                    panel.Children.Add(hint);

                    var btn = new Button
                    {
                        Content = "打开 AI 助手",
                        Padding = new Thickness(12, 4, 12, 4),
                        Margin = new Thickness(0, 8, 0, 0),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Left
                    };
                    Themes.IdeTheme.Outline(btn);
                    btn.Click += (s, e) => OpenAiAssistant();
                    panel.Children.Add(btn);
                    return panel;
                };

                // 初始化 WorkbenchLayout
                _workbench.Initialize(
                    projectTree,
                    outlineList,
                    getDebugContent,
                    getAiContent,
                    OpenGitPanel,
                    RefreshProjectTree,
                    RefreshOutline,
                    null);

                // 挂到 XAML 宿主
                if (workbenchActivityBarHost != null)
                {
                    workbenchActivityBarHost.Content = _workbench.ActivityBar;
                    workbenchActivityBarHost.Visibility = Visibility.Visible;
                    // 隐藏旧活动栏
                    activityBar.Visibility = Visibility.Collapsed;
                }
                if (workbenchSidebarHost != null)
                {
                    workbenchSidebarHost.Content = _workbench.Sidebar;
                    workbenchSidebarHost.Visibility = Visibility.Visible;
                    // 隐藏旧的面板页面
                    pageProject.Visibility = Visibility.Collapsed;
                    pageOutline.Visibility = Visibility.Collapsed;
                    pageExtension.Visibility = Visibility.Collapsed;
                }

                Log("Workbench Views 架构已初始化（参考 VS Code 架构）。");

                // 初始化注册制底部面板（PanelPartControl）
                InitializePanelPart();
            }
            catch (Exception ex)
            {
                Log("Workbench 初始化失败，回退到旧面板: " + ex.Message);
                // 失败时保持旧面板可见
                if (workbenchActivityBarHost != null)
                    workbenchActivityBarHost.Visibility = Visibility.Collapsed;
                if (workbenchSidebarHost != null)
                    workbenchSidebarHost.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>刷新 Workbench 的扩展容器（ReloadExtensions 时调用）。</summary>
        private void RefreshWorkbenchExtensions()
        {
            if (_workbench == null) return;
            var containers = new List<Plugins.VsCodeViewContainer>();
            if (_extensions != null)
            {
                // 注册扩展贡献到 VS Code 架构服务
                WorkbenchServices.RegisterExtensions(_extensions);

                foreach (var ext in _extensions.Extensions)
                {
                    foreach (var c in ext.Containers)
                        containers.Add(c);
                }
            }
            _workbench.RefreshExtensions(containers);
        }

        /// <summary>
        /// 初始化注册制底部面板（PanelPartControl）。
        /// 将旧的 bottomTabs 中的各页面注册到 PanelRegistry，
        /// 然后用 PanelPartControl 替代旧的 TabControl。
        /// </summary>
        private PanelPartControl _panelPart;

        // ---- 高级编辑器功能（VS Code 同源） ----
        private SmartSelectController _smartSelect;
        private BreadcrumbBar _breadcrumbBar;
        private StickyScrollController _stickyScroll;
        private ParameterHintsController _paramHints;
        private CodeActionController _codeAction;
        private GhostTextController _ghostText;
        private LocalHistoryService _localHistory;
        private bool _ctrlKPressed; // Ctrl+K 序列状态（Ctrl+K Ctrl+S = 快捷键设置）
        // AdvancedFeatures6 控制器
        private Editing.FormatController _formatCtrl;
        private Editing.ErrorNavigator _errorNav;
        private Editing.LineOperationsController _lineOps;
        private Editing.CommentToggleController _commentToggle;
        private Editing.FontZoomController _fontZoom;
        private Editing.HoverController _hoverCtrl;
        private Editing.EditorContextMenu _editorContextMenu;
        // AdvancedFeatures9-10 控制器
        private Editing.CursorUndoController _cursorUndo;
        private Editing.GoToBracketController _gotoBracket;
        private Editing.InPlaceReplaceController _inPlaceReplace;

        // 工程目录结构变化的监听（新增/删除/重命名），节流后刷新工程树
        private ProjectWatcher _projectWatcher;
        private PreflightWindow _preflightWindow;
        private bool _multiBuildBusy;

        private void InitializePanelPart()
        {
            try
            {
                // 注册内置面板到 PanelRegistry（供扩展查询与与内置面板统一管理）
                if (buildOutput != null)
                {
                    PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                    {
                        Id = BuiltinPanelIds.BuildOutput,
                        Title = "构建输出",
                        Icon = "📋",
                        Order = 10,
                        ExistingContent = buildOutput,
                        Source = "builtin"
                    });
                }

                if (runOutput != null)
                {
                    PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                    {
                        Id = BuiltinPanelIds.RunOutput,
                        Title = "运行输出",
                        Icon = "▶",
                        Order = 20,
                        ExistingContent = runOutput,
                        Source = "builtin"
                    });
                }

                if (refResults != null)
                {
                    PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                    {
                        Id = BuiltinPanelIds.FindReferences,
                        Title = "查找引用",
                        Icon = "🔍",
                        Order = 30,
                        ExistingContent = refResults,
                        Source = "builtin"
                    });
                }

                if (debugPanelGrid != null)
                {
                    PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                    {
                        Id = BuiltinPanelIds.Debug,
                        Title = "调试",
                        Icon = "🐛",
                        Order = 40,
                        ExistingContent = debugPanelGrid,
                        Source = "builtin"
                    });
                }

                if (logOutput != null)
                {
                    PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                    {
                        Id = BuiltinPanelIds.Log,
                        Title = "状态/日志",
                        Icon = "📝",
                        Order = 50,
                        ExistingContent = logOutput,
                        Source = "builtin"
                    });
                }

                // 监听 PanelRegistry 变化：扩展注册新面板时，
                // 将其作为新 TabItem 附加到 bottomTabs
                PanelRegistry.Instance.OnDidChange += () =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        SyncExtensionPanels();
                    }));
                };

                // 注册 Problems 面板（VS Code 风格问题汇总）
                var problemsPanel = new FreePressIde.Views.ProblemsViewPanel();
                _problemsPanel = problemsPanel;
                PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                {
                    Id = BuiltinPanelIds.Problems,
                    Title = "问题",
                    Icon = "⚠",
                    Order = 5,
                    ExistingContent = problemsPanel,
                    Source = "builtin"
                });

                // 注册 Terminal 面板（VS Code 风格内嵌终端）
                var terminalPanel = new TerminalPanel();
                PanelRegistry.Instance.RegisterPanel(new FreePressIde.Views.PanelPartDescriptor
                {
                    Id = BuiltinPanelIds.Terminal,
                    Title = "终端",
                    Icon = "▶",
                    Order = 55,
                    ExistingContent = terminalPanel,
                    Source = "builtin"
                });

                Log("注册制底部面板基础设施已初始化。");
            }
            catch (Exception ex)
            {
                Log("PanelPartControl 初始化失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 将扩展注册的面板同步到 bottomTabs。
        /// 内置面板已经在 XAML 中定义，只添加非内置的面板。
        /// </summary>
        private void SyncExtensionPanels()
        {
            if (bottomTabs == null) return;

            var allPanels = PanelRegistry.Instance.GetAll(WorkbenchContext.Instance);
            var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                BuiltinPanelIds.BuildOutput,
                BuiltinPanelIds.RunOutput,
                BuiltinPanelIds.FindReferences,
                BuiltinPanelIds.Debug,
                BuiltinPanelIds.Log
            };

            foreach (var panel in allPanels)
            {
                if (existingIds.Contains(panel.Id)) continue;

                // 检查是否已经在 bottomTabs 中
                bool found = false;
                foreach (TabItem existing in bottomTabs.Items)
                {
                    if (string.Equals(existing.Tag as string, panel.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    var tab = new TabItem
                    {
                        Header = panel.Title ?? panel.Id,
                        Tag = panel.Id
                    };

                    FrameworkElement content = panel.ExistingContent;
                    if (content == null && panel.ContentFactory != null)
                    {
                        try { content = panel.ContentFactory(); }
                        catch { content = new TextBlock { Text = "面板内容创建失败", Opacity = 0.7 }; }
                    }
                    tab.Content = content;
                    bottomTabs.Items.Add(tab);
                }
            }
        }

        private void WireEvents()
        {            miNewFile.Click += (s, e) => NewFile();
            miOpenFile.Click += (s, e) => OpenFileDialog();
            miSave.Click += (s, e) => SaveCurrent();
            miSaveAll.Click += (s, e) => SaveAll();
            miExit.Click += (s, e) => Close();
            miOpenProject.Click += (s, e) => OpenProjectDialog();
            miOpenFolder.Click += (s, e) => OpenFolderDialog();
            miNewProject.Click += (s, e) => NewProjectDialog();
            miNewLispProject.Click += (s, e) => NewLispProjectDialog();
            miSaveLispProject.Click += (s, e) => SaveAsLispProject();
            miProjectProps.Click += (s, e) => ShowProjectProperties();
            miRefreshProject.Click += (s, e) => RefreshProjectTree();
            miBuild.Click += (s, e) => Build();
            miRun.Click += (s, e) => Run();
            miStartDebug.Click += (s, e) => StartOrContinueDebug();
            miStepDebug.Click += (s, e) => StepDebug();
            miStepIn.Click += (s, e) => StepInDebug();
            miStepOut.Click += (s, e) => StepOutDebug();
            miStopDebug.Click += (s, e) => StopDebug();
            miDebugInCad.Click += (s, e) => DebugLispInCad();
            miRuntimeErrors.Click += (s, e) => ShowRuntimeIssues();
            miDiagnosticCenter.Click += (s, e) => ShowDiagnosticCenter();
            miClearRuntimeErrors.Click += (s, e) => ClearRuntimeIssues();
            miToggleBreakpoint.Click += (s, e) => ToggleBreakpoint();
            miEditBreakpoint.Click += (s, e) => EditBreakpoint();
            miXamlPreview.Click += (s, e) => OpenXamlPreviewForCurrent();
            miDesigner.Click += (s, e) => OpenXamlDesignerForCurrent();
            miAbout.Click += (s, e) => About();

            btnNewFile.Click += (s, e) => NewFile();
            btnOpenFile.Click += (s, e) => OpenFileDialog();
            btnSave.Click += (s, e) => SaveCurrent();
            btnOpenProject.Click += (s, e) => OpenProjectDialog();
            btnOpenFolder.Click += (s, e) => OpenFolderDialog();
            btnRefresh.Click += (s, e) => RefreshProjectTree();
            btnBuild.Click += (s, e) => Build();
            btnRun.Click += (s, e) => Run();
            btnDebug.Click += (s, e) => StartOrContinueDebug();
            btnStep.Click += (s, e) => StepDebug();
            btnStop.Click += (s, e) => StopDebug();
            btnXamlPreview.Click += (s, e) => OpenXamlPreviewForCurrent();

            projectTree.MouseDoubleClick += ProjectTree_MouseDoubleClick;
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            Closing += (s, e) => OnClosing(e);
        }

        /// <summary>
        /// 全局快捷键。原则：**菜单/提示里写出来的组合键，这里必须都有实现**。
        /// 之前只有 F5/F10/Ctrl+B/Ctrl+O/Ctrl+S，但菜单上还挂着 Ctrl+Shift+P（命令面板）、
        /// Ctrl+P（快速打开）、Ctrl+Shift+O（大纲）、F12/F2/Ctrl+G 等等 —— 点了菜单能用、
        /// 按提示的键没反应，就是"孤立快捷键"。现在统一在这里兜住。
        /// </summary>
        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

            // Zen 模式里 Esc 直接退出（没有菜单可点，必须留这个逃生键）
            if (_zenMode && e.Key == Key.Escape && !ctrl && !alt && !shift)
            {
                ToggleZenMode();
                e.Handled = true;
                return;
            }

            // ---------- 功能键 ----------
            if (e.Key == Key.F5)
            {
                if (ctrl && alt)
                {
                    // Ctrl+Alt+F5：选 CAD 版本 / 新开或附加，自动 NETLOAD 后加载工程
                    LoadToCad();
                }
                else if (ctrl && shift)
                {
                    // Ctrl+Shift+F5：在 CAD 里调试（断点生效，暂停窗口出现在 AutoCAD）
                    DebugLispInCad();
                }
                else if (shift)
                {
                    StopDebug();
                }
                else if (ctrl)
                {
                    Run();
                }
                else
                {
                    StartOrContinueDebug();
                }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F7)
            {
                // Ctrl+F7：编译当前 C++ 工程（与菜单「C++ → 编译当前 C++ 工程」一致）
                // F7：编译当前工程（LISP / C# / .NET）
                if (ctrl && !alt)
                {
                    BuildCpp();
                }
                else if (!ctrl && !alt && !shift)
                {
                    Build();
                }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F10)
            {
                StepDebug();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F11 && !shift)
            {
                // F11 步入：C# 调试用 StepIn；LISP 调试退回 Step（等同于单步进入）
                StepInDebug();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F11 && shift)
            {
                // Shift+F11 步出
                StepOutDebug();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F9)
            {
                ToggleBreakpoint();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F12)
            {
                if (shift) { FindReferences(); } else { GoToDefinition(); }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F1 && !ctrl && !alt && !shift)
            {
                ShowUserGuide();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F2 && !ctrl && !alt && !shift)
            {
                RenameSymbol();
                e.Handled = true;
                return;
            }
            // Shift+F2 / Ctrl+F2：书签跳转与切换（和 F2 重命名分开，免得互相抢键）
            if (e.Key == Key.F2 && shift && !ctrl && !alt)
            {
                GotoBookmark(true);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F2 && ctrl && !alt && !shift)
            {
                ToggleBookmark();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+Alt：设计器 / 面板 ----------
            if (ctrl && alt)
            {
                if (e.Key == Key.D) { OpenDclDesignerForCurrent(); e.Handled = true; return; }
                if (e.Key == Key.P) { OpenDclPreviewForCurrent(); e.Handled = true; return; }
                if (e.Key == Key.A) { OpenAiAssistant(); e.Handled = true; return; }
                if (e.Key == Key.G) { OpenGitManager(); e.Handled = true; return; }
                if (e.Key == Key.E) { AskAiInline("explain"); e.Handled = true; return; }
                if (e.Key == Key.F) { ShowFunctionLibrary(); e.Handled = true; return; }
                if (e.Key == Key.H) { OpenCallHierarchy(); e.Handled = true; return; }
                if (e.Key == Key.L) { OpenLocalHistory(); e.Handled = true; return; }
                if (e.Key == Key.T) { OpenTimeline(); e.Handled = true; return; }
                if (e.Key == Key.S) { OpenSnippetManager(); e.Handled = true; return; }
                if (e.Key == Key.Y) { OpenGitAdvanced(); e.Handled = true; return; }
                if (e.Key == Key.R) { OpenGitHistory(); e.Handled = true; return; }
                if (e.Key == Key.M) { OpenExtensionsMarketplace(); e.Handled = true; return; }
                if (e.Key == Key.Q) { OpenTestingPanel(); e.Handled = true; return; }
                if (e.Key == Key.X) { OpenXamlDesignerForCurrent(); e.Handled = true; return; }
                if (e.Key == Key.W) { OpenFdclDesignerForCurrent(); e.Handled = true; return; }
                if (e.Key == Key.OemOpenBrackets) { FoldAll(); e.Handled = true; return; }
                if (e.Key == Key.OemCloseBrackets) { UnfoldAll(); e.Handled = true; return; }
                // Ctrl+Alt+I：表达式交互窗口（NX 表达式求值器）；Ctrl+Alt+Enter：展开 Emmet 缩写
                if (e.Key == Key.I) { ShowInteractiveWindow(); e.Handled = true; return; }
                if (e.Key == Key.Enter) { ExpandEmmetAbbreviation(); e.Handled = true; return; }
            }

            // ---------- Ctrl+L：选中当前行（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.L)
            {
                CodeEditor lineEditor = CurrentEditor();
                if (lineEditor != null)
                {
                    lineEditor.SelectCurrentLine();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Enter：求值选中 / 当前行（菜单上标了就得能用） ----------
            if (e.Key == Key.Enter && ctrl && !shift && !alt)
            {
                EvalSelection();
                e.Handled = true;
                return;
            }

            // ---------- Alt+Z：切换自动换行（VS Code 同键） ----------
            if (e.Key == Key.Z && alt && !ctrl && !shift)
            {
                ToggleWordWrap();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+= / Ctrl+- / Ctrl+0：编辑器字号（VS Code 同键） ----------
            if (ctrl && !alt && (e.Key == Key.OemPlus || e.Key == Key.Add || e.Key == Key.OemMinus
                || e.Key == Key.Subtract || e.Key == Key.D0 || e.Key == Key.NumPad0))
            {
                int delta = 0;
                if (e.Key == Key.OemPlus || e.Key == Key.Add) { delta = 1; }
                else if (e.Key == Key.OemMinus || e.Key == Key.Subtract) { delta = -1; }
                ZoomEditor(delta);
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+Shift ----------
            if (ctrl && shift)
            {
                if (e.Key == Key.P) { ShowQuickAccess(">"); e.Handled = true; return; }
                if (e.Key == Key.O) { ShowOutlinePicker(); e.Handled = true; return; }
                if (e.Key == Key.F) { FindInProject(); e.Handled = true; return; }
                if (e.Key == Key.H) { ReplaceInProject(); e.Handled = true; return; }
                if (e.Key == Key.S) { SaveAll(); e.Handled = true; return; }
                if (e.Key == Key.B) { BuildVlx(); e.Handled = true; return; }

                // Ctrl+Shift+Space：参数提示（VS Code 同键）
                if (e.Key == Key.Space)
                {
                    CodeEditor active = CurrentEditor();
                    if (active != null)
                    {
                        if (_paramHints == null)
                            _paramHints = new ParameterHintsController(active);
                        _paramHints.Trigger();
                        e.Handled = true;
                        return;
                    }
                }

                // Ctrl+Shift+F2：上一个书签；Ctrl+Shift+Enter：在下方插入一行
                if (e.Key == Key.F2) { GotoBookmark(false); e.Handled = true; return; }
                if (e.Key == Key.Enter) { InsertLineBelow(); e.Handled = true; return; }

                // Ctrl+Shift+\ 或 Ctrl+Shift+]：跳到配对括号（VS Code 同键）
                if (e.Key == Key.OemBackslash || e.Key == Key.OemCloseBrackets || e.Key == Key.OemOpenBrackets)
                {
                    JumpToMatchingBracket();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Alt+↑ / Alt+↓ / Shift+Alt+↓：移行与复制行（VS Code 同键） ----------
            if (alt && !ctrl)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (e.Key == Key.Up && !shift) { active.MoveLinesUp(); e.Handled = true; return; }
                    if (e.Key == Key.Down && !shift) { active.MoveLinesDown(); e.Handled = true; return; }
                    if (e.Key == Key.Down && shift) { active.DuplicateLines(); e.Handled = true; return; }
                }
            }

            // ---------- Ctrl+Shift+K：删除整行 ----------
            if (ctrl && shift && e.Key == Key.K)
            {
                CodeEditor active = CurrentEditor();
                if (active != null) { active.DeleteLines(); e.Handled = true; return; }
            }

            // ---------- Shift+Alt+→ / Shift+Alt+←：智能选区扩展/收缩（VS Code 同键） ----------
            if (shift && alt && !ctrl && (e.Key == Key.Right || e.Key == Key.Left))
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_smartSelect == null)
                        _smartSelect = new SmartSelectController(active);
                    if (e.Key == Key.Right) _smartSelect.Expand();
                    else _smartSelect.Shrink();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- F2：重命名符号（VS Code 同键） ----------
            if (!ctrl && !alt && !shift && e.Key == Key.F2)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    new Editing.RenameController(active).Trigger();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Shift+Alt+F：格式化文档（VS Code 同键） ----------
            if (shift && alt && !ctrl && e.Key == Key.F)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_formatCtrl == null) _formatCtrl = new Editing.FormatController(active);
                    _formatCtrl.FormatDocument();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Shift+O：跳转到符号（VS Code 同键） ----------
            if (ctrl && shift && !alt && e.Key == Key.O)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    new Editing.SymbolNavigator(active).ShowSymbolPicker();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- F8 / Shift+F8：跳转错误（VS Code 同键） ----------
            if (!ctrl && !alt && e.Key == Key.F8)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_errorNav == null) _errorNav = new Editing.ErrorNavigator(active);
                    if (shift) _errorNav.GotoPrevious();
                    else _errorNav.GotoNext();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Alt+Up / Alt+Down：移动行（VS Code 同键） ----------
            if (alt && !ctrl && !shift && (e.Key == Key.Up || e.Key == Key.Down))
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_lineOps == null) _lineOps = new Editing.LineOperationsController(active);
                    if (e.Key == Key.Up) _lineOps.MoveLineUp();
                    else _lineOps.MoveLineDown();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Shift+Alt+Down：复制行（VS Code 同键） ----------
            if (shift && alt && !ctrl && e.Key == Key.Down)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_lineOps == null) _lineOps = new Editing.LineOperationsController(active);
                    _lineOps.CopyLineDown();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Shift+K：删除行（VS Code 同键） ----------
            if (ctrl && shift && !alt && e.Key == Key.K)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_lineOps == null) _lineOps = new Editing.LineOperationsController(active);
                    _lineOps.DeleteLine();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+/：注释切换（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.Oem2)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_commentToggle == null) _commentToggle = new Editing.CommentToggleController(active);
                    _commentToggle.ToggleLineComment();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Shift+/：块注释（VS Code 同键） ----------
            if (ctrl && shift && !alt && e.Key == Key.Oem2)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_commentToggle == null) _commentToggle = new Editing.CommentToggleController(active);
                    _commentToggle.ToggleBlockComment();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+= / Ctrl+- / Ctrl+0：编辑器缩放（VS Code 同键） ----------
            if (ctrl && !alt && !shift && (e.Key == Key.OemPlus || e.Key == Key.OemMinus || e.Key == Key.D0))
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_fontZoom == null) _fontZoom = new Editing.FontZoomController(active);
                    if (e.Key == Key.OemPlus) _fontZoom.ZoomIn();
                    else if (e.Key == Key.OemMinus) _fontZoom.ZoomOut();
                    else _fontZoom.Reset();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+T：工作区符号搜索（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.T)
            {
                string root = _project?.RootDirectory ?? _project?.Path ?? ".";
                var win = new Editing.WorkspaceSymbolWindow(root) { Owner = this };
                win.OnNavigate = (file, line) => OpenFileAtLine(file, line);
                win.Show();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+U：光标回退（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.U)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_cursorUndo == null) _cursorUndo = new Editing.CursorUndoController(active);
                    _cursorUndo.Undo();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Shift+M：Markdown 预览当前文件 ----------
            if (ctrl && shift && !alt && e.Key == Key.M)
            {
                ShowMarkdownPreview();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+M：Tab 焦点模式切换（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.M)
            {
                Editing.TabFocusModeController.Instance.Toggle();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+J：显示 / 隐藏底部面板（VS Code 同键） ----------
            if (ctrl && !alt && !shift && e.Key == Key.J)
            {
                ToggleBottomPanel();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+Shift+\：跳转到匹配括号（VS Code 同键） ----------
            if (ctrl && shift && !alt && e.Key == Key.Oem5)
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_gotoBracket == null) _gotoBracket = new Editing.GoToBracketController(active);
                    _gotoBracket.GoToMatchingBracket();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+Shift+, / Ctrl+Shift+.：原地替换（VS Code 同键） ----------
            if (ctrl && shift && !alt && (e.Key == Key.OemComma || e.Key == Key.OemPeriod))
            {
                CodeEditor active = CurrentEditor();
                if (active != null)
                {
                    if (_inPlaceReplace == null) _inPlaceReplace = new Editing.InPlaceReplaceController(active);
                    if (e.Key == Key.OemPeriod) _inPlaceReplace.ReplaceNext();
                    else _inPlaceReplace.ReplacePrevious();
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+PageUp / Ctrl+PageDown：切换标签（Ctrl+Tab 的等价键） ----------
            if (ctrl && !alt && (e.Key == Key.PageUp || e.Key == Key.PageDown))
            {
                CycleEditorTab(e.Key == Key.PageDown ? 1 : -1);
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+F4：关闭当前标签（和 Ctrl+W 等价，MDI 用户的老习惯） ----------
            if (ctrl && !alt && !shift && e.Key == Key.F4)
            {
                CloseCurrentTab();
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+Tab / Ctrl+Shift+Tab：切换已有标签页 ----------
            if (ctrl && e.Key == Key.Tab)
            {
                CycleEditorTab(shift ? -1 : 1);
                e.Handled = true;
                return;
            }

            // ---------- Ctrl+1..9：跳到第 N 个标签页（VS Code 同键） ----------
            if (ctrl && !shift && !alt && e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                int index = e.Key - Key.D1;
                if (index < editorTabs.Items.Count)
                {
                    editorTabs.SelectedIndex = index;
                }
                e.Handled = true;
                return;
            }

            // ---------- Ctrl ----------
            if (ctrl && !shift && !alt)
            {
                if (e.Key == Key.B) { Build(); e.Handled = true; return; }
                if (e.Key == Key.O) { OpenFileDialog(); e.Handled = true; return; }
                if (e.Key == Key.S) { SaveCurrent(); e.Handled = true; return; }
                if (e.Key == Key.N) { NewFile(); e.Handled = true; return; }
                if (e.Key == Key.W) { CloseCurrentTab(); e.Handled = true; return; }
                if (e.Key == Key.P) { ShowQuickAccess(""); e.Handled = true; return; }
                if (e.Key == Key.G) { GoToLineDialog(); e.Handled = true; return; }
                if (e.Key == Key.F) { OpenEditorSearch(); e.Handled = true; return; }
                if (e.Key == Key.OemQuestion || e.Key == Key.Oem2)
                {
                    ToggleComment();
                    e.Handled = true;
                    return;
                }
                // Ctrl+,：打开设置（VS Code 同键）
                if (e.Key == Key.OemComma)
                {
                    OpenSettingsEditor();
                    e.Handled = true;
                    return;
                }
                // Ctrl+.：Code Action 快速修复菜单（VS Code 同键）
                if (e.Key == Key.OemPeriod)
                {
                    CodeEditor active = CurrentEditor();
                    if (active != null)
                    {
                        if (_codeAction == null)
                            _codeAction = new CodeActionController(active);
                        _codeAction.Trigger();
                        e.Handled = true;
                        return;
                    }
                }
                // Ctrl+K：快捷键编辑器的第一段（等待后续 Ctrl+S）
                if (e.Key == Key.K)
                {
                    // 标记 Ctrl+K 序列开始
                    _ctrlKPressed = true;
                    e.Handled = true;
                    return;
                }
            }

            // ---------- Ctrl+K 序列：Ctrl+K Ctrl+S = 快捷键设置 ----------
            if (_ctrlKPressed && ctrl && !alt)
            {
                _ctrlKPressed = false;
                if (e.Key == Key.S)
                {
                    OpenKeybindingsEditor();
                    e.Handled = true;
                    return;
                }
                // Ctrl+K Z：Zen 模式（VS Code 同键）
                if (e.Key == Key.Z)
                {
                    ToggleZenMode();
                    e.Handled = true;
                    return;
                }
            }
            else if (_ctrlKPressed)
            {
                _ctrlKPressed = false;
            }
        }

        /// <summary>Ctrl+F：没有打开的编辑器时退化成"在工程中查找"，不要静默无响应。</summary>
        private void OpenEditorSearch()
        {
            CodeEditor editor = CurrentEditor();
            if (editor != null)
            {
                editor.OpenSearch();
                return;
            }
            FindInProject();
        }

        /// <summary>
        /// Ctrl+,：打开设置编辑器（VS Code 同键）。
        /// 对应 VS Code 的 SettingsEditor2。
        /// </summary>
        private void OpenSettingsEditor()
        {
            var win = new SettingsEditorWindow { Owner = this };
            win.Show();
            SetStatus("设置已打开");
        }

        /// <summary>在工作区符号搜索中导航到指定文件和行。</summary>
        private void OpenFileAtLine(string file, int line)
        {
            if (string.IsNullOrEmpty(file) || !System.IO.File.Exists(file)) { SetStatus("文件不存在: " + file); return; }
            OpenEditor(file);
            CodeEditor ed = CurrentEditor();
            if (ed != null && line > 0)
            {
                ed.TextArea.Caret.Line = line;
                ed.TextArea.Caret.BringCaretToView();
            }
        }

        /// <summary>
        /// Ctrl+K Ctrl+S：打开快捷键编辑器（VS Code 同键序列）。
        /// 对应 VS Code 的 KeybindingsEditor。
        /// </summary>
        private void OpenKeybindingsEditor()
        {
            var win = new KeybindingsEditorWindow { Owner = this };
            win.Show();
            SetStatus("快捷键设置已打开");
        }

        /// <summary>
        /// Ctrl+Alt+G：打开 Git 管理窗口（增强版源代码管理）。
        /// 对应 VS Code 的 SourceControlView。
        /// </summary>
        private void OpenGitManager()
        {
            CodeEditor editor = CurrentEditor();
            string start = editor?.FilePath;
            if (start == null && _project != null)
                start = _project.RootDirectory ?? _project.Path;
            string repo = Features.GitService.FindRepository(start ?? ".");
            if (repo == null)
            {
                NotificationService.Instance.Warn("当前目录不在 Git 仓库中");
                return;
            }
            var win = new GitManagerWindow(repo) { Owner = this };
            win.Show();
            SetStatus("源代码管理已打开: " + repo);
        }

        /// <summary>
        /// Ctrl+Alt+H：打开调用层次窗口。
        /// 对应 VS Code 的 CallHierarchyPeekWidget。
        /// </summary>
        private void OpenCallHierarchy()
        {
            CodeEditor active = CurrentEditor();
            if (active == null)
            {
                NotificationService.Instance.Warn("请先打开一个编辑器");
                return;
            }
            var rootItem = new CallHierarchyItem { Name = "root", FilePath = active.FilePath ?? "" };
            var win = new CallHierarchyWindow("root", rootItem) { Owner = this };
            win.Show();
            SetStatus("调用层次已打开");
        }

        /// <summary>
        /// Ctrl+Alt+L：打开本地历史窗口。
        /// 对应 VS Code 的 LocalHistoryTimeline。
        /// </summary>
        private void OpenLocalHistory()
        {
            CodeEditor active = CurrentEditor();
            if (active == null || string.IsNullOrEmpty(active.FilePath))
            {
                NotificationService.Instance.Warn("请先打开一个已保存的文件");
                return;
            }
            var win = new LocalHistoryWindow(active.FilePath) { Owner = this };
            win.OnRestore += (content) =>
            {
                active.Text = content;
                NotificationService.Instance.Info("已恢复到历史版本");
            };
            win.Show();
            SetStatus("本地历史已打开");
        }

        /// <summary>
        /// Ctrl+Alt+T：打开时间线窗口。
        /// 对应 VS Code 的 TimelinePane。
        /// </summary>
        private void OpenTimeline()
        {
            CodeEditor active = CurrentEditor();
            if (active == null || string.IsNullOrEmpty(active.FilePath))
            {
                NotificationService.Instance.Warn("请先打开一个已保存的文件");
                return;
            }
            var win = new TimelineWindow(active.FilePath) { Owner = this };
            win.OnRestore += (content) =>
            {
                active.Text = content;
                NotificationService.Instance.Info("已恢复到历史版本");
            };
            win.Show();
            SetStatus("时间线已打开");
        }

        /// <summary>
        /// Ctrl+Alt+S：打开代码片段管理窗口。
        /// 对应 VS Code 的 SnippetsView。
        /// </summary>
        private void OpenSnippetManager()
        {
            var win = new SnippetManagerWindow { Owner = this };
            win.Show();
            SetStatus("代码片段管理已打开");
        }

        /// <summary>
        /// Ctrl+Alt+Y：打开 Git 高级操作窗口。
        /// </summary>
        private void OpenGitAdvanced()
        {
            CodeEditor editor = CurrentEditor();
            string start = editor?.FilePath;
            if (start == null && _project != null)
                start = _project.RootDirectory ?? _project.Path;
            string repo = Features.GitService.FindRepository(start ?? ".");
            if (repo == null) { NotificationService.Instance.Warn("当前目录不在 Git 仓库中"); return; }
            var win = new GitAdvancedWindow(repo) { Owner = this };
            win.Show();
            SetStatus("Git 高级操作已打开");
        }

        /// <summary>
        /// Ctrl+Alt+R：打开 Git 历史窗口。
        /// </summary>
        private void OpenGitHistory()
        {
            CodeEditor editor = CurrentEditor();
            string start = editor?.FilePath;
            if (start == null && _project != null)
                start = _project.RootDirectory ?? _project.Path;
            string repo = Features.GitService.FindRepository(start ?? ".");
            if (repo == null) { NotificationService.Instance.Warn("当前目录不在 Git 仓库中"); return; }
            var win = new GitHistoryWindow(repo, editor?.FilePath) { Owner = this };
            win.Show();
            SetStatus("Git 历史已打开");
        }

        /// <summary>
        /// Ctrl+Alt+M：打开扩展市场。
        /// </summary>
        private void OpenExtensionsMarketplace()
        {
            var win = new ExtensionsMarketplaceWindow { Owner = this };
            win.Show();
            SetStatus("扩展市场已打开");
        }

        /// <summary>
        /// Ctrl+Alt+Q：打开测试面板。
        /// </summary>
        private void OpenTestingPanel()
        {
            string root = _project?.RootDirectory ?? _project?.Path ?? ".";
            var win = new TestingWindow(root) { Owner = this };
            win.Show();
            SetStatus("测试面板已打开");
        }

        /// <summary>
        /// Alt+Z：切换自动换行。对所有已打开的编辑器一起生效并记进偏好，
        /// 与 VS Code 一致（VS Code 里 Alt+Z 也是全局 toggle 而不是只管当前文件）。
        /// </summary>
        private void ToggleWordWrap()
        {
            bool next = !_settings.WordWrap;
            _settings.WordWrap = next;
            _settings.Save();
            foreach (CodeEditor editor in _editors.Keys)
            {
                editor.WordWrap = next;
            }
            if (miWordWrap != null)
            {
                miWordWrap.IsChecked = next;
            }
            SetStatus(next ? "自动换行：开" : "自动换行：关");
        }

        /// <summary>Ctrl+Tab / Ctrl+Shift+Tab：在已打开的编辑器标签之间循环。</summary>
        private void CycleEditorTab(int delta)
        {
            int count = editorTabs.Items.Count;
            if (count <= 1)
            {
                return;
            }
            int index = editorTabs.SelectedIndex + delta;
            if (index < 0) { index = count - 1; }
            if (index >= count) { index = 0; }
            editorTabs.SelectedIndex = index;
        }

        /// <summary>
        /// Ctrl+= / Ctrl+- / Ctrl+0：调编辑器字号。delta 为 0 表示恢复默认 13 号。
        /// 范围限制在 8–40，跟 VS Code 的 editor.fontSize 合理区间一致。
        /// </summary>
        private void ZoomEditor(int delta)
        {
            CodeEditor editor = CurrentEditor();
            // 100% 缩放对应的字号由编辑器自己给出，避免这里写死 13 和 CodeEditor 的基准 14 打架
            double baseline = editor != null ? editor.BaseFontSize : 14.0;
            double current = _settings.FontSize > 0
                ? _settings.FontSize
                : baseline;
            // delta == 0 是“重置字号”，回到基准字号（即 100%）
            double next = delta == 0 ? baseline : current + delta;
            if (next < 8) { next = 8; }
            if (next > 40) { next = 40; }
            if (Math.Abs(next - current) < 0.01 && _settings.FontSize > 0)
            {
                return;
            }
            _settings.FontSize = next;
            _settings.Save();
            foreach (CodeEditor item in _editors.Keys)
            {
                item.FontSize = next;
            }
            SetStatus("编辑器字号：" + next.ToString("0"));
        }

        private void HookLispDebug()
        {            _lispDebug.Output += message => SafeUi(() => { runOutput.AppendText(message + Environment.NewLine); });
            _lispDebug.Paused += OnLispPaused;
            // 带位置的错误：跳文件:行、整行染红、写进"运行期错误"页（底部页签立即出现条目）。
            // 老的 ErrorReported 只给（文件, 文本），已经被 IssueRaised 覆盖，不再重复订阅。
            _lispDebug.IssueRaised += issue => AddLocalRuntimeIssue(issue);
            _lispDebug.Finished += reason => SafeUi(() =>
            {
                ClearAllCurrentLines();
                SetStatus("调试结束：" + reason);
                Log("LISP 调试结束：" + reason);
                debugLocals.Text = string.Empty;
                debugStack.Text = string.Empty;
            });
        }

        private void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _cadErrors.Stop();
            if (_lispDebug.IsRunning)
            {
                _lispDebug.Stop();
            }
            // 兜底：清掉"标签已被移除、字典里还留着"的幽灵条目
            foreach (CodeEditor ghost in _editors.Where(kv => !editorTabs.Items.Contains(kv.Value))
                                                 .Select(kv => kv.Key).ToList())
            {
                _editors.Remove(ghost);
            }
            // 只认标签栏里真实存在的编辑器：界面上一片空白时绝不能弹"有未保存的文件"
            var dirty = editorTabs.Items.OfType<TabItem>()
                .Select(EditorOf)
                .Where(ed => ed != null && ed.IsDirty)
                .Distinct()
                .ToList();
            if (dirty.Count == 0)
            {
                return;
            }
            var result = MessageBox.Show(
                "有 " + dirty.Count + " 个未保存的文件。\n\n“是”=全部保存，\n“否”=放弃更改，\n“取消”=返回编辑。",
                "未保存的文件", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
            {
                foreach (var item in dirty)
                {
                    SaveEditor(item);
                }
            }
            else if (result == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
            }
        }

        // ------------------------------------------------------------------
        // 日志 / 状态
        // ------------------------------------------------------------------

        private void Log(string message)
        {
            SafeUi(() => { logOutput.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine); });
        }

        private void SetStatus(string text)
        {
            SafeUi(() => sbStatus.Content = text);
        }

        private void SafeUi(Action action)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        /// <summary>状态栏右侧显示当前工程类型与名称。</summary>
        private void UpdateProjectStatus()
        {
            UpdateTargetStatus();
            if (_project == null)
            {
                SafeUi(() => sbProject.Content = _openProjects.Count > 0
                    ? "未选中工程（还有 " + _openProjects.Count + " 个已打开）"
                    : "未打开工程");
                return;
            }
            string text = _project.KindText + " · " + _project.Name;
            if (_openProjects.Count > 1)
            {
                text += "（共 " + _openProjects.Count + " 个工程）";
            }
            SafeUi(() => sbProject.Content = text);
        }

        // ------------------------------------------------------------------
        // 多工程
        //
        // 一个 IDE 里同时开 LISP 工程 + .NET 解决方案是常态。以前 _project 是单值，
        // 打开第二个就把第一个顶掉了，用户没有任何办法切回去。
        // 现在保留一份列表，"切换工程"只是把 _project 指过去并重建树 ——
        // 所有按钮（构建/运行/调试/查找/AI 工作区）读的都是 _project，自然跟着变。
        // ------------------------------------------------------------------

        private void RegisterOpenProject(IdeProjectInfo info)
        {
            if (info == null)
            {
                return;
            }
            int index = _openProjects.FindIndex(p => string.Equals(p.Path, info.Path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _openProjects[index] = info;
            }
            else
            {
                _openProjects.Add(info);
            }
        }

        /// <summary>切换到已经打开过的工程（不重新弹对话框）。</summary>
        public void SwitchProject(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            IdeProjectInfo info = _openProjects.FirstOrDefault(p =>
                string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            if (info == null)
            {
                // 不在列表里（比如最近打开里的新路径）就走完整的打开流程
                OpenProject(path);
                return;
            }
            if (string.Equals(_activeProjectPath, info.Path, StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("已经在该工程上：" + info.Name);
                return;
            }

            string error;
            ProjectNode root = ProjectLoader.Open(info.Path, out error);
            if (root == null)
            {
                MessageBox.Show(error ?? ("无法重新解析工程：" + info.Path), "切换工程",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _activeProjectPath = info.Path;
            _project = info;
            if (!string.IsNullOrEmpty(info.RootDirectory))
            {
                _lastOpenDirectory = info.RootDirectory;
                Ai.IdeToolRegistry.WorkspaceRoot = info.RootDirectory;
            }
            PopulateTree(root);
            UpdateProjectStatus();
            RefreshOpenProjectMenu();
            WatchProjectDirectory(info.RootDirectory);
            PersistWorkspace();
            SetStatus("已切换到: " + info.Name + "（" + info.KindText + "）");
            Log("已切换到工程: " + info.Path + "  [" + info.Describe() + "]，构建/运行/调试目标已随之切换。");
        }

        /// <summary>刷新「工程 &gt; 已打开的工程」子菜单（当前项打点）。</summary>
        private void RefreshOpenProjectMenu()
        {
            if (miOpenProjects == null)
            {
                return;
            }
            // 菜单展开期间改 Items 会抛 InvalidOperationException，统一延后一拍
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(RefreshOpenProjectMenu));
                return;
            }
            miOpenProjects.Items.Clear();
            if (_openProjects.Count == 0)
            {
                miOpenProjects.Items.Add(new MenuItem { Header = "（没有打开的工程）", IsEnabled = false });
                return;
            }
            foreach (IdeProjectInfo project in _openProjects)
            {
                bool active = string.Equals(project.Path, _activeProjectPath, StringComparison.OrdinalIgnoreCase);
                var item = new MenuItem
                {
                    Header = (active ? "● " : "○ ") + project.Name + "    " + project.KindText,
                    ToolTip = project.Path,
                    Tag = project.Path
                };
                item.Click += (s, e) =>
                {
                    var menu = s as MenuItem;
                    if (menu != null)
                    {
                        SwitchProject(menu.Tag as string);
                    }
                };
                miOpenProjects.Items.Add(item);
            }
            miOpenProjects.Items.Add(new Separator());
            var closeItem = new MenuItem { Header = "关闭当前工程", Tag = _activeProjectPath };
            closeItem.Click += (s, e) => CloseProject();
            miOpenProjects.Items.Add(closeItem);
            var closeAll = new MenuItem { Header = "关闭全部工程" };
            closeAll.Click += (s, e) => CloseAllProjects();
            miOpenProjects.Items.Add(closeAll);
        }

        /// <summary>关掉所有工程（只清工程上下文，不动已打开的代码标签页）。</summary>
        private void CloseAllProjects()
        {
            _openProjects.Clear();
            _projectRoots.Clear();
            _activeProjectPath = null;
            _project = null;
            RenderProjectTree();
            UpdateProjectStatus();
            RefreshOpenProjectMenu();
            SetStatus("已关闭全部工程。");
            Log("已关闭全部工程（已打开的标签页保持不变）。");
        }

        // ------------------------------------------------------------------
        // 工程管理
        // ------------------------------------------------------------------

        /// <summary>供命令行/文件关联调用：启动即打开指定工程。</summary>
        public void OpenProjectCommand(string path)
        {
            OpenProject(path);
        }

        /// <summary>供命令行调用：启动后直接打开某个文件。</summary>
        public void OpenFileCommand(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                OpenEditor(path);
            }
        }

        /// <summary>
        /// 供命令行调用：把光标放到指定行列（1 基）。
        /// 视觉回归用 —— 验证"光标停在括号中间时，包住它的那对括号要一起高亮"。
        /// </summary>
        public void SetCaretPosition(int line, int column)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            editor.Focus();
            editor.GoToLine(line);
            if (editor.TextArea != null)
            {
                editor.TextArea.Caret.Column = Math.Max(1, column);
                editor.TextArea.Caret.BringCaretToView();
            }
        }

        /// <summary>把一段现成的文本作为未保存文档打开（设计器"在 IDE 中编辑"、片段/示例、插件生成内容都用它）。</summary>
        public void OpenDocumentText(string title, string text, string language)
        {
            CodeEditor editor = new CodeEditor();
            editor.Text = text ?? string.Empty;
            editor.ApplyLanguage(language ?? "Text");
            editor.MarkSaved();
            AddEditorTab(editor, string.IsNullOrEmpty(title) ? "未命名" : title);
            editorTabs.SelectedIndex = editorTabs.Items.Count - 1;
            editor.Focus();
        }

        /// <summary>
        /// --uitest：把"打开 .lsp → F9 设断点 → F5 调试 → 命中暂停"整条 GUI 链路跑一遍，
        /// 5 秒后把状态（是否暂停/当前行/局部变量/调用栈/输出）和窗口截图落盘，随后退出。
        /// 只用于回归，正常使用不会触发。
        /// </summary>
        public void RunUiDebugSelfTest(string file, int line, string pngPath, string logPath)
        {
            OpenEditor(file);
            CodeEditor editor = FindEditor(file);
            if (editor != null && line <= 0)
            {
                // 找第一个顶层 (defun 行 —— 解释器只在顶层 form 处暂停
                for (int i = 1; i <= editor.Document.LineCount; i++)
                {
                    string text = editor.Document.GetText(editor.Document.GetLineByNumber(i)).TrimStart();
                    if (text.StartsWith("(defun", StringComparison.OrdinalIgnoreCase))
                    {
                        line = i;
                        break;
                    }
                }
            }
            if (editor != null && line > 0)
            {
                editor.SetBreakpoint(line);
            }
            StartLispDebug();
            int tabAfterStart = bottomTabs.SelectedIndex;

            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var sb = new System.Text.StringBuilder();
                try
                {
                    sb.AppendLine("file=" + file);
                    sb.AppendLine("breakpointLine=" + line);
                    sb.AppendLine("lispRunning=" + _lispDebug.IsRunning);
                    sb.AppendLine("lispPaused=" + _lispDebug.IsPaused);
                    sb.AppendLine("editorCurrentLine=" + (editor != null ? editor.CurrentExecLine : -1));
                    sb.AppendLine("locals=" + debugLocals.Text.Replace("\r\n", "; ").Replace("\n", "; "));
                    sb.AppendLine("stack=" + debugStack.Text.Replace("\r\n", "; ").Replace("\n", "; "));
                    sb.AppendLine("runOutput=" + runOutput.Text.Replace("\r\n", " / "));
                    sb.AppendLine("tabAfterStart=" + tabAfterStart);
                    sb.AppendLine("bottomTab=" + bottomTabs.SelectedIndex + " title="
                        + ((bottomTabs.SelectedItem as TabItem)?.Header as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text
                        + " raw=" + (bottomTabs.SelectedItem as TabItem)?.Header);
                    sb.AppendLine("status=" + sbStatus.Content + " | " + sbProject.Content);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("采集状态异常: " + ex);
                }
                try
                {
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(this);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(pngPath)) { enc.Save(fs); }
                    sb.AppendLine("screenshot=" + pngPath);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("截图失败: " + ex.Message);
                }
                File.WriteAllText(logPath, sb.ToString(), new System.Text.UTF8Encoding(false));
                StopDebug();
                Application.Current.Shutdown();
            };
            timer.Start();
        }

        private void OpenProjectDialog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "所有工程|*.sln;*.csproj;*.vbproj;*.fsproj;*.fplisp;*.prj"
                         + "|C# 解决方案 (*.sln)|*.sln|C# 工程 (*.csproj)|*.csproj"
                         + "|LISP 工程 (*.fplisp;*.prj)|*.fplisp;*.prj"
            };
            if (dlg.ShowDialog(this) == true)
            {
                OpenProject(dlg.FileName);
            }
        }

        /// <summary>打开文件夹（LISP / 混合工程），与 C# 工程共用同一套界面与编辑器。</summary>
        private void OpenFolderDialog()
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择工程目录（AutoLISP / C# / 混合，将扫描 .lsp/.cs 等文件）"
            };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                OpenProject(dlg.SelectedPath);
            }
        }

        private void OpenProject(string path)
        {
            // 统一归一化：命令行/拖放/浏览对话框给的路径可能是 "D:/x"、"D:\x\"、"\"D:\x\"" 三种写法
            string normalized = PathUtil.Normalize(path);
            if (normalized.Length == 0)
            {
                MessageBox.Show("路径为空。", "打开工程", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (PathUtil.IsDriveRoot(normalized))
            {
                MessageBox.Show(PathUtil.DescribeMissing(normalized), "打开工程", MessageBoxButton.OK, MessageBoxImage.Warning);
                Log("打开工程失败：路径只是盘符根目录 —— " + normalized);
                return;
            }
            if (!Directory.Exists(normalized) && !File.Exists(normalized))
            {
                MessageBox.Show(PathUtil.DescribeMissing(normalized), "打开工程", MessageBoxButton.OK, MessageBoxImage.Warning);
                Log("打开工程失败：" + PathUtil.DescribeMissing(normalized));
                return;
            }

            // 直接给了源码文件（文件关联/拖放）：打开它所在的目录作工程，并把该文件打开
            if (File.Exists(normalized) && IdeProjectInfo.IsLispSource(normalized))
            {
                string folder = Path.GetDirectoryName(normalized);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    OpenProject(folder);
                    OpenEditor(normalized);
                    return;
                }
            }

            string detectError;
            IdeProjectInfo info = IdeProjectInfo.Detect(normalized, out detectError);

            string error;
            ProjectNode root = ProjectLoader.Open(normalized, out error);
            if (root == null)
            {
                string message = error ?? detectError ?? "无法解析工程：" + normalized;
                MessageBox.Show(message, "打开工程", MessageBoxButton.OK, MessageBoxImage.Error);
                Log(message);
                return;
            }
            // 工程类型识别失败（比如纯目录、或只有 .lsp 的散装目录）时给一个最小描述，
            // 否则切不到这个工程，多工程列表里也会缺一项
            if (info == null)
            {
                info = new IdeProjectInfo
                {
                    Path = normalized,
                    Name = Path.GetFileName(normalized.TrimEnd('\\', '/')),
                    RootDirectory = Directory.Exists(normalized) ? normalized : Path.GetDirectoryName(normalized)
                };
            }
            _activeProjectPath = normalized;
            _project = info;
            RememberProject(normalized);
            if (info != null && !string.IsNullOrEmpty(info.RootDirectory))
            {
                _lastOpenDirectory = info.RootDirectory;
                // AI 工具（面板 / MCP / CLI）的相对路径都相对当前工程根
                Ai.IdeToolRegistry.WorkspaceRoot = info.RootDirectory;
            }
            RegisterOpenProject(info);
            PopulateTree(root);
            UpdateProjectStatus();
            RefreshOpenProjectMenu();
            WatchProjectDirectory(info != null ? info.RootDirectory : null);
            PersistWorkspace();
            SetStatus("已打开: " + PathUtil.ShortName(normalized) + "（" + (info != null ? info.KindText : "未知类型") + "）");
            Log("已打开工程: " + normalized + (info != null ? "  [" + info.Describe() + "]" : ""));

            if (info != null && info.HasLisp)
            {
                try
                {
                    RebuildLispSymbols(info);
                    RebuildIndexFromProject();
                }
                catch (Exception ex)
                {
                    Log("符号索引失败（不影响编辑）: " + ex.Message);
                }
            }
        }

        private void RefreshProjectTree()
        {
            if (_openProjects.Count == 0 && string.IsNullOrEmpty(_activeProjectPath))
            {
                Log("当前没有打开的工程。");
                return;
            }
            // 所有已打开的工程一起重新解析：只刷当前那个的话，
            // 别家新增/删除的文件在树上会一直是旧的。
            int refreshed = 0;
            foreach (IdeProjectInfo project in _openProjects.ToList())
            {
                string error;
                ProjectNode root = ProjectLoader.Open(project.Path, out error);
                if (root != null)
                {
                    _projectRoots[project.Path] = root;
                    refreshed++;
                }
                else if (!string.IsNullOrEmpty(error))
                {
                    Log("刷新工程失败: " + project.Path + " —— " + error);
                }
            }
            RenderProjectTree();
            SetStatus("已刷新 " + refreshed + " 个工程的树。");
        }

        private void PopulateTree(ProjectNode root)
        {
            if (root != null && !string.IsNullOrEmpty(root.Path))
            {
                _projectRoots[root.Path] = root;
            }
            RenderProjectTree();
        }

        /// <summary>
        /// 重建左侧工程树：**所有已打开的工程都列出来**（以前只挂最后一个，
        /// 打开第二个工程时第一个就从树上消失了）。
        /// 单个工程时直接以工程根作唯一根节点；多个工程时套一层"解决方案"根，
        /// 当前工程用半粗体标记。
        /// </summary>
        private void RenderProjectTree()
        {
            if (projectTree == null)
            {
                return;
            }
            projectTree.Items.Clear();

            // 只渲染确实解析成功的工程（解析失败的已经弹过框，不该在树上留个空壳）
            var entries = _openProjects
                .Where(p => p != null && !string.IsNullOrEmpty(p.Path) && _projectRoots.ContainsKey(p.Path))
                .ToList();

            if (entries.Count == 0)
            {
                if (treeHeader != null)
                {
                    treeHeader.Text = "解决方案/工程";
                }
                RefreshLeftPanelHints();
                return;
            }

            if (entries.Count == 1)
            {
                TreeViewItem only = BuildTreeItem(_projectRoots[entries[0].Path]);
                only.IsExpanded = true;
                projectTree.Items.Add(only);
                if (treeHeader != null)
                {
                    treeHeader.Text = "解决方案/工程 — " + entries[0].Name;
                }
            }
            else
            {
                var solution = new TreeViewItem
                {
                    Header = "🧱 解决方案（" + entries.Count + " 个工程）",
                    IsExpanded = true
                };
                foreach (IdeProjectInfo project in entries)
                {
                    TreeViewItem item = BuildTreeItem(_projectRoots[project.Path]);
                    item.IsExpanded = true;
                    bool active = string.Equals(project.Path, _activeProjectPath, StringComparison.OrdinalIgnoreCase);
                    if (active)
                    {
                        // 当前工程加粗 + 打点：切工程后一眼能看出"按钮作用在谁身上"
                        item.Header = "● " + NodeHeaderText(_projectRoots[project.Path]);
                        item.FontWeight = FontWeights.SemiBold;
                    }
                    item.ToolTip = project.Path + (active ? "（当前工程）" : string.Empty);
                    solution.Items.Add(item);
                }
                projectTree.Items.Add(solution);
                if (treeHeader != null)
                {
                    treeHeader.Text = "解决方案/工程 — " + entries.Count + " 个工程";
                }
            }
            RefreshLeftPanelHints();
        }

        /// <summary>
        /// 左侧两个面板的空态提示：树/大纲没有内容时显示一行"怎么把它填满"的说明。
        /// 每次 Clear/填充之后都要调一次，否则关掉工程后提示不会回来。
        /// </summary>
        internal void RefreshLeftPanelHints()
        {
            if (treeEmptyHint != null)
            {
                treeEmptyHint.Visibility = projectTree != null && projectTree.Items.Count > 0
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
            if (outlineEmptyHint != null)
            {
                outlineEmptyHint.Visibility = outlineList != null && outlineList.Items.Count > 0
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
        }

        private TreeViewItem BuildTreeItem(ProjectNode node)
        {
            TreeViewItem item = new TreeViewItem
            {
                Header = NodeHeaderText(node),
                Tag = node,
                IsExpanded = node.IsFolder,
                ContextMenu = BuildNodeContextMenu(node)
            };
            // 右键先选中该节点，否则"右键 A、操作 B"会作用在上一次选中项上
            item.PreviewMouseRightButtonDown += (s, e) =>
            {
                item.IsSelected = true;
                e.Handled = false;
            };
            if (!node.IsFolder)
            {
                item.ToolTip = node.Path;
            }
            foreach (ProjectNode child in node.Children)
            {
                item.Items.Add(BuildTreeItem(child));
            }
            return item;
        }

        /// <summary>树上用不同图标区分 C# / LISP，★ 标记 LISP 工程的启动文件。</summary>
        private static string NodeHeaderText(ProjectNode node)
        {
            if (node.IsProject)
            {
                return (node.Kind == ProjectKind.Lisp ? "🧩 " : "📦 ") + node.Name;
            }
            if (node.IsFolder)
            {
                bool isSolution = !string.IsNullOrEmpty(node.Path)
                    && Path.GetExtension(node.Path).ToLowerInvariant() == ".sln";
                return (isSolution ? "🧱 " : "📁 ") + node.Name;
            }
            string icon = IdeProjectInfo.IsLispSource(node.Path) ? "λ " : "📄 ";
            return (node.IsStartup ? "★ " : icon) + node.Name;
        }

        private void ProjectTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }
            TreeViewItem item = FindParentTreeItem((DependencyObject)e.OriginalSource);
            if (item == null)
            {
                return;
            }
            ProjectNode node = item.Tag as ProjectNode;
            if (node == null)
            {
                return;
            }
            if (node.IsProject)
            {
                // 双击工程节点 = 把该工程设为当前工程（混合解决方案里切换目标）
                if (File.Exists(node.Path))
                {
                    OpenProject(node.Path);
                }
                return;
            }
            if (node.IsFolder)
            {
                item.IsExpanded = !item.IsExpanded;
                return;
            }
            if (File.Exists(node.Path))
            {
                string ext = Path.GetExtension(node.Path).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp" || ext == ".ico")
                {
                    new ImageViewerWindow(node.Path).Show();
                    return;
                }
                // 双击 .xaml 直接进可视化设计器（文本编辑走右键菜单"用文本编辑器打开"）
                if (ext == ".xaml")
                {
                    OpenXamlDesigner(node.Path);
                    return;
                }
                OpenEditor(node.Path);
            }
        }

        private static TreeViewItem FindParentTreeItem(DependencyObject source)
        {
            DependencyObject current = source;
            while (current != null && !(current is TreeViewItem))
            {
                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }
            return current as TreeViewItem;
        }

        private void NewProjectDialog()
        {
            string name = Prompt("新建 C# 工程", "工程名称 (如 MyConsoleApp):", "MyConsoleApp");
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            string baseDir = Prompt("新建 C# 工程", "工程保存目录 (不存在会自动创建):", "D:\\FreePress\\IDEProjects");
            if (string.IsNullOrEmpty(baseDir))
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(baseDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show("目录无效: " + ex.Message, "新建工程", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string dir = Path.Combine(baseDir, name);
            Directory.CreateDirectory(dir);
            Log("正在创建工程: " + dir);
            if (!RunDotnet("new console -n \"" + name + "\" -o \"" + dir + "\""))
            {
                Log("工程创建可能失败，请检查目录: " + dir);
            }
            string csproj = Path.Combine(dir, name + ".csproj");
            if (File.Exists(csproj))
            {
                OpenProject(csproj);
            }
        }

        /// <summary>新建 AutoLISP 工程：建目录 + 入口 lsp + .fplisp 工程文件，随后直接打开。</summary>
        private void NewLispProjectDialog()
        {
            string name = Prompt("新建 LISP 工程", "工程名称 (如 MyLispTool):", "MyLispTool");
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            string baseDir = Prompt("新建 LISP 工程", "工程保存目录 (不存在会自动创建):", "D:\\FreePress\\IDEProjects");
            if (string.IsNullOrEmpty(baseDir))
            {
                return;
            }
            try
            {
                string dir = Path.Combine(baseDir, name);
                Directory.CreateDirectory(dir);

                IdeProjectInfo info = new IdeProjectInfo
                {
                    Name = name,
                    Kind = ProjectKind.Lisp,
                    RootDirectory = dir,
                    Path = Path.Combine(dir, name + IdeProjectInfo.LispProjectExtension),
                    StartupCommand = "c:" + name.ToLowerInvariant()
                };
                List<string> existing = IdeProjectInfo.ScanLispFiles(dir);
                if (existing.Count == 0)
                {
                    string main = Path.Combine(dir, "main.lsp");
                    File.WriteAllText(main,
                        ";;; " + name + ".lsp — 由 FreePress IDE 生成的工程入口\n" +
                        "(defun c:" + name.ToLowerInvariant() + " ( / )\n" +
                        "  (princ \"\\n" + name + " 已加载\")\n" +
                        "  (princ)\n" +
                        ")\n",
                        new System.Text.UTF8Encoding(false));
                    existing.Add(main);
                }
                foreach (string f in existing)
                {
                    info.LispFiles.Add(f);
                }
                info.SaveLispProject(info.Path);
                Log("已创建 LISP 工程: " + info.Path);
                OpenProject(info.Path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("创建失败: " + ex.Message, "新建 LISP 工程", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>把当前打开的 LISP 文件集合另存为一个 .fplisp 工程文件。</summary>
        private void SaveAsLispProject()
        {
            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                MessageBox.Show("当前没有 LISP 文件可打包。请先打开 .lsp 文件或 LISP 工程。", "保存为 LISP 工程",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "LISP 工程 (*.fplisp)|*.fplisp",
                FileName = (_project != null ? _project.Name : "NewLispProject") + IdeProjectInfo.LispProjectExtension
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }
            IdeProjectInfo info = new IdeProjectInfo
            {
                Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                Kind = ProjectKind.Lisp,
                RootDirectory = Path.GetDirectoryName(dlg.FileName),
                StartupCommand = _project != null ? _project.StartupCommand : null
            };
            foreach (string f in files)
            {
                info.LispFiles.Add(f);
            }
            info.SaveLispProject(dlg.FileName);
            Log("已保存 LISP 工程: " + dlg.FileName);
            OpenProject(dlg.FileName);
        }

        private void ShowProjectProperties()
        {
            if (_project == null)
            {
                MessageBox.Show("当前没有打开的工程。", "工程属性", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new ProjectPropertiesWindow(_project) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                // 属性已保存，同步入口命令到项目信息
                var props = dlg.Properties;
                if (_project.HasLisp)
                {
                    _project.StartupCommand = props.StartupCommand;
                    // 按自定义加载顺序重排文件列表
                    var ordered = props.ResolveLispOrder(_project);
                    if (ordered.Count > 0)
                    {
                        _project.LispFiles.Clear();
                        _project.LispFiles.AddRange(ordered);
                    }
                    if (IdeProjectInfo.IsLispProjectFile(_project.Path))
                    {
                        try
                        {
                            _project.SaveLispProject(_project.Path);
                            Log("已保存工程属性并更新 LISP 加载顺序。");
                        }
                        catch (Exception ex)
                        {
                            Log("保存工程属性失败: " + ex.Message);
                        }
                    }
                }
                SetStatus("工程属性已保存（" + (props.Configuration == BuildConfiguration.Release ? "Release" : "Debug") + "）。");
                Log("工程属性已更新: " + props.Configuration
                    + (props.EnableObfuscation ? " +混淆(等级" + props.ObfuscationLevel + ")" : string.Empty)
                    + (_project.HasLisp ? " +LISP保护(等级" + props.LispProtectionLevel + ")" : string.Empty));
            }
        }

        private string Prompt(string title, string message, string defaultValue)
        {
            var dlg = new PromptDialog(title, message, defaultValue) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.Value.Trim() : null;
        }

        private bool RunDotnet(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(180000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                Log("dotnet " + arguments + " 失败: " + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------
        // 文件 / 编辑器
        // ------------------------------------------------------------------

        /// <summary>
        /// 新建文件：走模板对话框（AutoLISP / C# / XAML / 其他），不再固定只建 .cs。
        /// 勾选"立即创建"时直接写到当前工程目录并打开，否则作为未命名文档打开。
        /// </summary>
        private void NewFile()
        {
            string folder = DefaultNewFileFolder();
            var dlg = new NewFileDialog(folder, _project != null ? _project.Name : "FreePress") { Owner = this };
            if (dlg.ShowDialog() != true)
            {
                return;
            }

            CodeEditor editor = new CodeEditor();
            editor.Text = dlg.FileContent ?? string.Empty;
            editor.ApplyLanguage(dlg.SelectedTemplate != null ? dlg.SelectedTemplate.CodeLanguage : "Text");
            editor.Document.UndoStack.ClearAll();
            editor.MarkSaved();

            if (dlg.CreateOnDisk)
            {
                string target = Path.Combine(dlg.Folder, dlg.FileName);
                try
                {
                    if (!File.Exists(target))
                    {
                        File.WriteAllText(target, editor.Text, new System.Text.UTF8Encoding(false));
                    }
                    editor.FilePath = target;
                    AddEditorTab(editor, Path.GetFileName(target));
                    editor.MarkSaved();
                    // 新文件在工程目录里就同步进工程文件（.prj / 老式 csproj / vcxproj）
                    string projectFile = EffectiveProjectFile();
                    if (!string.IsNullOrEmpty(projectFile) && ProjectFileEditor.IsSupported(projectFile))
                    {
                        ProjectEditResult added = ProjectFileEditor.AddFiles(projectFile, new[] { target });
                        if (added.Changed)
                        {
                            Log("新文件已加入工程：" + Path.GetFileName(target));
                        }
                    }
                    Log("已新建文件: " + target);
                    SetStatus("已新建 " + Path.GetFileName(target));
                    if (!string.IsNullOrEmpty(_activeProjectPath))
                    {
                        RefreshProjectTree();
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("创建文件失败: " + ex.Message, "新建文件", MessageBoxButton.OK, MessageBoxImage.Error);
                    AddEditorTab(editor, dlg.FileName);
                }
            }
            else
            {
                AddEditorTab(editor, dlg.FileName);
                Log("已新建未保存文档: " + dlg.FileName + "（" + (dlg.SelectedTemplate != null ? dlg.SelectedTemplate.Name : "空") + "）");
                SetStatus("新建文档 " + dlg.FileName + " —— Ctrl+S 保存");
            }
            editorTabs.SelectedIndex = editorTabs.Items.Count - 1;
            editor.Focus();
        }

        /// <summary>新建文件默认落到当前工程根目录；没工程就落到最近一次打开文件所在目录。</summary>
        private string DefaultNewFileFolder()
        {
            if (_project != null && !string.IsNullOrEmpty(_project.RootDirectory))
            {
                return _project.RootDirectory;
            }
            if (!string.IsNullOrEmpty(_lastOpenDirectory) && Directory.Exists(_lastOpenDirectory))
            {
                return _lastOpenDirectory;
            }
            return string.Empty;
        }

        private void OpenFileDialog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "源代码文件|*.cs;*.xaml;*.lsp;*.lisp;*.mnl;*.xml;*.json;*.md;*.csproj;*.sln;*.fplisp;*.prj"
                         + "|C# 文件 (*.cs)|*.cs|XAML (*.xaml)|*.xaml"
                         + "|AutoLISP (*.lsp)|*.lsp;*.lisp;*.mnl|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _lastOpenDirectory = Path.GetDirectoryName(dlg.FileName);
                OpenEditor(dlg.FileName);
            }
        }

        private void OpenEditor(string path)
        {
            CodeEditor existing = FindEditor(path);
            if (existing != null)
            {
                editorTabs.SelectedItem = _editors[existing];
                existing.Focus();
                return;
            }
            try
            {
                CodeEditor editor = new CodeEditor();
                editor.LoadFile(path);
                // 新建的编辑器要立刻吃上用户偏好（换行 / 字号），不能等下次开关
                editor.WordWrap = _settings.WordWrap;
                if (_settings.FontSize > 0)
                {
                    editor.FontSize = _settings.FontSize;
                }
                AddEditorTab(editor, Path.GetFileName(path));
                editorTabs.SelectedIndex = editorTabs.Items.Count - 1;
                RememberFile(path);
                SetStatus("已打开：" + Path.GetFileName(path));
                // 编辑器可能被"关闭底部面板/隐藏编辑器区"之类的布局留在折叠状态，这里确保它可见
                if (editorTabs.Parent is UIElement host)
                {
                    host.Visibility = Visibility.Visible;
                }
                editor.Focus();
            }
            catch (Exception ex)
            {
                try
                {
                    System.IO.File.AppendAllText(IdePaths.Log("ide_open.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " 打开失败 " + path + " : " + ex + Environment.NewLine);
                }
                catch
                {
                }
                MessageBox.Show("打开失败: " + ex.Message, "打开文件", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 允许从资源管理器把文件拖进主窗口直接打开。
        /// 之前只有编辑器控件自己有 Drop，窗口背景是"🚫 不可拖"，关掉所有标签后就再也拖不进来。
        /// </summary>
        private void EnableFileDrop()
        {
            AllowDrop = true;
            PreviewDragOver += (s, e) =>
            {
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
            };
            PreviewDrop += OnFilesDropped;
        }

        private void OnFilesDropped(object sender, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }
            e.Handled = true;
            foreach (string file in files)
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file))
                {
                    continue;
                }
                string ext = Path.GetExtension(file).ToLowerInvariant();
                try
                {
                    switch (ext)
                    {
                        case ".dlx":
                            OpenDlxDesignerForPath(file);
                            break;
                        case ".dcl":
                        case ".odcl":
                        case ".fdcl":
                            OpenFdclDesignerForPath(file);
                            break;
                        case ".fdb":
                            new FdclPackWindow(file) { Owner = this }.ShowDialog();
                            break;
                        case ".sln":
                        case ".csproj":
                        case ".fplisp":
                        case ".prj":
                            OpenProject(file);
                            break;
                        default:
                            OpenEditor(file);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    SetStatus("拖入文件打开失败：" + Path.GetFileName(file) + " — " + ex.Message);
                }
            }
        }

        /// <summary>
        /// 拖入路径的分流：文件夹/工程文件 → 打开工程，.dcl/.odcl/.fdcl → 设计器，其余 → 打开文件。
        /// 抽成方法是为了能被自动化入口复用（拖放本身没法在无鼠标环境里模拟）。
        /// </summary>
        internal string OpenDroppedPaths(string[] paths)
        {
            int files = 0;
            int projects = 0;
            int failed = 0;
            if (paths != null)
            {
                foreach (string raw in paths)
                {
                    string path = raw;
                    try
                    {
                        if (Directory.Exists(path))
                        {
                            OpenProject(path);
                            projects++;
                            continue;
                        }
                        if (!File.Exists(path))
                        {
                            failed++;
                            continue;
                        }
                        string ext = Path.GetExtension(path).ToLowerInvariant();
                        switch (ext)
                        {
                            case ".dlx":
                                OpenDlxDesignerForPath(path);
                                files++;
                                break;
                            case ".dcl":
                            case ".odcl":
                            case ".fdcl":
                                OpenFdclDesignerForPath(path);
                                files++;
                                break;
                            case ".fdb":
                                new FdclPackWindow(path) { Owner = this }.ShowDialog();
                                files++;
                                break;
                            case ".sln":
                            case ".slnx":
                            case ".csproj":
                            case ".fplisp":
                            case ".prj":
                            case ".proj":
                                OpenProject(path);
                                projects++;
                                break;
                            default:
                                OpenEditor(path);
                                files++;
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Log("拖放打开失败: " + path + " · " + ex.Message);
                    }
                }
            }
            return "已打开 " + files + " 个文件"
                + (projects > 0 ? "、" + projects + " 个工程" : string.Empty)
                + (failed > 0 ? "，" + failed + " 项失败（见状态日志）" : string.Empty);
        }

        private CodeEditor FindEditor(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            // 工程里的路径是 \，AvalonEdit/对话框给的是 /，必须归一化后再比，否则会重复打开同一个文件
            string target = LispDebugSession.NormalizePath(path);
            return _editors.Keys.FirstOrDefault(k =>
                !string.IsNullOrEmpty(k.FilePath)
                // 标签已从标签栏移除的幽灵条目不能复用，否则 SelectedItem 指向一个不在 Items 里的
                // 标签页，界面什么都不显示（用户看到的就是"文件点了但编辑器没打开"）
                && editorTabs.Items.Contains(_editors[k])
                && string.Equals(LispDebugSession.NormalizePath(k.FilePath), target, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 磁盘上的文件被外部改过（例如 DCL 设计器写回了内嵌段）之后，
        /// 把已经打开的那个编辑器内容同步成磁盘版本，避免下次保存拿旧内容覆盖回去。
        /// </summary>
        public bool ReloadFileFromDisk(string path)
        {
            CodeEditor editor = FindEditor(path);
            if (editor == null)
            {
                return false;
            }
            try
            {
                string text = File.ReadAllText(path);
                if (string.Equals(editor.Text, text, StringComparison.Ordinal))
                {
                    editor.MarkSaved();
                }
                else
                {
                    editor.LoadFile(path);
                }
                UpdateTabHeader(editor, _editors[editor]);
                SetStatus("已从磁盘重新载入 " + Path.GetFileName(path));
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("重新载入失败: " + ex.Message);
                return false;
            }
        }

        private void AddEditorTab(CodeEditor editor, string title)
        {
            TabItem tab = new TabItem { Tag = title };
            tab.Header = BuildTabHeader(tab, editor, title);
            AttachTabContextMenu(tab);
            // 中键关闭：浏览器 / VS Code / Sublime 都是这个习惯
            tab.PreviewMouseDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    e.Handled = true;
                    CloseTab(tab);
                }
            };

            // VS Code 风格缩略图：右侧渲染代码缩略，支持点击跳转
            var minimap = new Editing.MinimapControl();
            minimap.Attach(editor);
            editorTabs.Items.Add(tab);
            _editors[editor] = tab;
            if (welcomeHint != null) { welcomeHint.Visibility = Visibility.Collapsed; }

            // VS Code 风格面包屑导航（编辑器顶部）+ 粘性滚动
            var breadcrumbHost = new Border
            {
                Height = 22,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            Themes.IdeTheme.Bind(breadcrumbHost, Border.BackgroundProperty, Themes.IdeTheme.SectionKey);
            Themes.IdeTheme.Bind(breadcrumbHost, Border.BorderBrushProperty, Themes.IdeTheme.BorderKey);
            var breadcrumb = new BreadcrumbBar(editor);
            breadcrumbHost.Child = breadcrumb;

            // 布局必须是 Grid：DockPanel 会给非最后一个未设 Dock 的子元素默认 Left、
            // 最后一个才 Fill，于是「面包屑在上、编辑器在下」画出来却是左右分栏，
            // 编辑器只剩窄窄一条。这里用两行 Grid 明确表达：行 0 面包屑、行 1 编辑器。
            Grid editorArea = new Grid();
            editorArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            editorArea.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            editorArea.Children.Add(editor);
            Grid.SetColumn(minimap, 1);
            editorArea.Children.Add(minimap);

            // 粘性滚动覆盖层：盖在编辑器区上（行 1），不参与列布局
            var stickyOverlay = new Grid
            {
                IsHitTestVisible = false,
                ClipToBounds = true
            };
            Grid.SetZIndex(stickyOverlay, 5);
            var stickyScroll = new StickyScrollController(editor);
            stickyOverlay.Children.Add(stickyScroll.GetUIElement());

            var stacked = new Grid();
            stacked.Children.Add(editorArea);
            stacked.Children.Add(stickyOverlay);

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.Children.Add(breadcrumbHost);
            Grid.SetRow(breadcrumbHost, 0);
            rootGrid.Children.Add(stacked);
            Grid.SetRow(stacked, 1);

            tab.Content = rootGrid;

            // 主题与状态栏跟着编辑器走
            if (_themeManager != null)
            {
                _themeManager.TrackEditor(editor);
            }
            editor.CaretMoved += () => UpdateCaretStatus(editor);
            editor.Document.TextChanged += (s3, e3) =>
            {
                if (ReferenceEquals(editor, CurrentEditor()))
                {
                    RefreshOutline();
                }
            };

            editor.Document.TextChanged += (s, e) => UpdateTabHeader(editor, tab);
            UpdateTargetStatus();
        }

        /// <summary>标签页头：标题 + "×" 关闭按钮。标题必须是 TextBlock（不能直接给字符串），
        /// 否则未保存的 "●" 前缀没法更新 —— 以前那句 tab.Header = "● xxx" 会把整个头替换成字符串，
        /// 按钮自然就没了。</summary>
        private FrameworkElement BuildTabHeader(TabItem tab, CodeEditor editor, string title)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.Children.Add(new TextBlock
            {
                Text = title,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var close = new Button
            {
                Style = TryFindResource("IdeTabCloseButton") as Style,
                ToolTip = "关闭（Ctrl+W / 鼠标中键）"
            };
            close.Click += (s, e) =>
            {
                e.Handled = true;
                CloseTab(tab);
            };
            panel.Children.Add(close);
            return panel;
        }

        /// <summary>刷新标签标题（带未保存圆点），不动关闭按钮。</summary>
        private void UpdateTabHeader(CodeEditor editor, TabItem tab)
        {
            if (tab == null)
            {
                return;
            }
            string title = TabTitle(tab);
            string shown = (editor != null && editor.IsDirty ? "● " : "") + title;
            var panel = tab.Header as Panel;
            TextBlock text = panel != null ? panel.Children.OfType<TextBlock>().FirstOrDefault() : null;
            if (text != null)
            {
                text.Text = shown;
            }
            else
            {
                tab.Header = shown;
            }
        }

        /// <summary>取标签的"干净标题"（不带 ● 前缀、不带控件）。</summary>
        private static string TabTitle(TabItem tab)
        {
            if (tab == null)
            {
                return string.Empty;
            }
            string tag = tab.Tag as string;
            if (!string.IsNullOrEmpty(tag))
            {
                return tag;
            }
            return tab.Header as string ?? string.Empty;
        }

        private CodeEditor EditorOf(TabItem tab)
        {
            if (tab == null)
            {
                return null;
            }
            // 与 CurrentEditor 同一套查找：标签内容是 Grid 多层嵌套，早先直接对 tab.Content
            // 做 Children.OfType<CodeEditor>() 永远返回 null，于是关闭标签时不会把编辑器从
            // _editors 里摘掉，留下幽灵条目——关窗口误报"已修改，保存吗"，再打开同一文件
            // 又因为 FindEditor 命中幽灵而选中一个已被移除的标签页，界面看起来什么都没打开。
            foreach (KeyValuePair<CodeEditor, TabItem> pair in _editors)
            {
                if (ReferenceEquals(pair.Value, tab))
                {
                    return pair.Key;
                }
            }
            return FindCodeEditor(tab.Content as DependencyObject);
        }

        /// <summary>标签右键菜单：关闭 / 关闭其他 / 关闭右侧 / 关闭全部 / 复制路径 / 资源管理器。</summary>
        private void AttachTabContextMenu(TabItem tab)
        {
            var menu = new ContextMenu();
            menu.Items.Add(MakeTabMenuItem("关闭", "Ctrl+W", () => CloseTab(tab)));
            menu.Items.Add(MakeTabMenuItem("关闭其他", null, () => CloseTabsCore(AllTabs().Where(t => !ReferenceEquals(t, tab)))));
            menu.Items.Add(MakeTabMenuItem("关闭右侧标签", null, () => CloseTabsCore(AllTabs().Skip(editorTabs.Items.IndexOf(tab) + 1))));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeTabMenuItem("关闭全部", null, () => CloseTabsCore(AllTabs())));
            menu.Items.Add(new Separator());
            menu.Items.Add(MakeTabMenuItem("复制完整路径", null, () => CopyTabPath(tab)));
            menu.Items.Add(MakeTabMenuItem("在资源管理器中显示", null, () => RevealTabInExplorer(tab)));
            tab.ContextMenu = menu;
        }

        private static MenuItem MakeTabMenuItem(string header, string gesture, Action action)
        {
            var item = new MenuItem { Header = header };
            if (!string.IsNullOrEmpty(gesture))
            {
                item.InputGestureText = gesture;
            }
            item.Click += (s, e) => action();
            return item;
        }

        private IEnumerable<TabItem> AllTabs()
        {
            return editorTabs.Items.OfType<TabItem>().ToList();
        }

        /// <summary>批量关闭：先统一问一次"要不要保存"，再逐个移除，避免每个文件弹一次框。</summary>
        private void CloseTabsCore(IEnumerable<TabItem> targets)
        {
            List<TabItem> list = targets.ToList();
            if (list.Count == 0)
            {
                return;
            }
            List<TabItem> dirty = list
                .Where(t => { CodeEditor ed = EditorOf(t); return ed != null && ed.IsDirty; })
                .ToList();
            if (dirty.Count > 0)
            {
                string what = list.Count == 1 ? "“" + TabTitle(list[0]) + "”" : dirty.Count + " 个文件";
                MessageBoxResult result = MessageBox.Show(what + " 有未保存的修改，保存吗？", "关闭",
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (result == MessageBoxResult.Cancel)
                {
                    return;
                }
                if (result == MessageBoxResult.Yes)
                {
                    foreach (TabItem t in dirty)
                    {
                        SaveEditor(EditorOf(t));
                    }
                }
            }
            foreach (TabItem t in list)
            {
                RemoveTab(t);
            }
        }

        private void RemoveTab(TabItem tab)
        {
            if (tab == null)
            {
                return;
            }
            CodeEditor editor = EditorOf(tab);
            if (editor != null)
            {
                if (_themeManager != null)
                {
                    _themeManager.UntrackEditor(editor);
                }
                _editors.Remove(editor);
            }
            editorTabs.Items.Remove(tab);
            if (editorTabs.Items.Count == 0 && welcomeHint != null)
            {
                welcomeHint.Visibility = Visibility.Visible;
            }
            RefreshOutline();
            UpdateTargetStatus();
        }

        private void CloseTab(TabItem tab)
        {
            CloseTabsCore(new[] { tab });
        }

        private void CopyTabPath(TabItem tab)
        {
            CodeEditor editor = EditorOf(tab);
            string path = editor != null ? editor.FilePath : null;
            if (string.IsNullOrEmpty(path))
            {
                SetStatus("这个标签还没有保存到磁盘，没有路径可复制。");
                return;
            }
            try
            {
                Clipboard.SetText(path);
                SetStatus("已复制路径: " + path);
            }
            catch (Exception ex)
            {
                SetStatus("复制路径失败: " + ex.Message);
            }
        }

        private void RevealTabInExplorer(TabItem tab)
        {
            CodeEditor editor = EditorOf(tab);
            string path = editor != null ? editor.FilePath : null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                SetStatus("这个标签还没有对应的磁盘文件。");
                return;
            }
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex)
            {
                SetStatus("打开资源管理器失败: " + ex.Message);
            }
        }

        private CodeEditor CurrentEditor()
        {
            TabItem tab = editorTabs.SelectedItem as TabItem;
            if (tab == null)
            {
                return null;
            }
            // 标签内容是 rootGrid → stacked → editorArea → CodeEditor 的嵌套结构，
            // 早先直接对 tab.Content 做 OfType<CodeEditor>() 只能看到第一层，
            // 对真实布局永远返回 null —— 撤销/重做/格式化/移行等所有依赖
            // 「当前编辑器」的菜单和快捷键因此全部静默失效。
            foreach (KeyValuePair<CodeEditor, TabItem> pair in _editors)
            {
                if (ReferenceEquals(pair.Value, tab))
                {
                    return pair.Key;
                }
            }
            return FindCodeEditor(tab.Content as DependencyObject);
        }

        /// <summary>在任意层级的控件树里找第一个 CodeEditor。</summary>
        private static CodeEditor FindCodeEditor(DependencyObject root)
        {
            if (root == null)
            {
                return null;
            }
            CodeEditor editor = root as CodeEditor;
            if (editor != null)
            {
                return editor;
            }
            if (root is Visual)
            {
                int count = VisualTreeHelper.GetChildrenCount(root);
                for (int i = 0; i < count; i++)
                {
                    CodeEditor found = FindCodeEditor(VisualTreeHelper.GetChild(root, i));
                    if (found != null)
                    {
                        return found;
                    }
                }
            }
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                CodeEditor found = FindCodeEditor(child as DependencyObject);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private void SaveCurrent()
        {
            CodeEditor editor = CurrentEditor();
            if (editor != null)
            {
                SaveEditor(editor);
            }
        }

        private void SaveAll()
        {
            foreach (CodeEditor editor in _editors.Keys.ToList())
            {
                SaveEditor(editor);
            }
        }

        private void SaveEditor(CodeEditor editor)
        {
            if (editor == null)
            {
                return;
            }
            if (string.IsNullOrEmpty(editor.FilePath))
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "C# 文件 (*.cs)|*.cs|XAML (*.xaml)|*.xaml|AutoLISP (*.lsp)|*.lsp;*.lisp;*.mnl|所有文件|*.*",
                    FileName = "Class1.cs"
                };
                if (dlg.ShowDialog(this) != true)
                {
                    return;
                }
                editor.FilePath = dlg.FileName;
                editor.ApplyHighlight(dlg.FileName);
            }
            try
            {
                editor.Save();
                Log("已保存: " + editor.FilePath);
                SetStatus("已保存: " + Path.GetFileName(editor.FilePath));

                // VS Code 风格本地历史：保存时创建快照
                if (_localHistory != null && !string.IsNullOrEmpty(editor.FilePath))
                {
                    _localHistory.SaveSnapshotNow(editor.FilePath, editor.Text);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存失败: " + ex.Message, "保存", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 取文件"当前内容"：已打开则用编辑器里的（含未保存改动），否则读磁盘。
        /// 调试线程也会调用它，所以非 UI 线程必须切回 Dispatcher（AvalonEdit 有线程亲和性）。
        /// </summary>
        private string ReadLatestText(string path)
        {
            if (!Dispatcher.CheckAccess())
            {
                try
                {
                    return (string)Dispatcher.Invoke(new Func<string>(() => ReadLatestText(path)));
                }
                catch (Exception ex)
                {
                    Log("读取编辑器内容失败: " + ex.Message);
                    return null;
                }
            }
            CodeEditor editor = FindEditor(path);
            if (editor != null)
            {
                return editor.Text;
            }
            try
            {
                return File.ReadAllText(path);
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------
        // 工程符号索引（LISP 补全 / 交叉引用）
        // ------------------------------------------------------------------

        private void RebuildLispSymbols(IdeProjectInfo info)
        {
            if (info == null || info.LispFiles.Count == 0)
            {
                _lispSymbols = new List<string>();
                return;
            }
            List<string> files = new List<string>(info.LispFiles);
            Task.Run(() =>
            {
                List<string> names = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    try
                    {
                        if (!File.Exists(file))
                        {
                            continue;
                        }
                        string text = ReadLatestTextOnUi(file);
                        if (text == null || text.Length > 400000)
                        {
                            continue;
                        }
                        var result = FreePress.Debugger.Core.LispSyntaxChecker.Check(text);
                        if (result.Functions == null)
                        {
                            continue;
                        }
                        foreach (var fn in result.Functions)
                        {
                            if (!string.IsNullOrEmpty(fn.Name) && seen.Add(fn.Name))
                            {
                                names.Add(fn.Name);
                            }
                        }
                    }
                    catch { }
                }
                SafeUi(() =>
                {
                    _lispSymbols = names;
                    Log("LISP 工程符号索引完成：" + names.Count + " 个函数（补全可用）。");
                });
            });
        }

        /// <summary>后台线程里不要直接碰 UI 控件：编辑器内容取快照由 UI 线程提供。</summary>
        private string ReadLatestTextOnUi(string path)
        {
            if (Dispatcher == null || Dispatcher.CheckAccess())
            {
                return ReadLatestText(path);
            }
            string result = null;
            // 后台线程不能直接读 TextEditor（DependencyObject 有线程亲和），必须回 UI 线程取快照
            Dispatcher.Invoke(new Action(() => { result = ReadLatestText(path); }));
            return result;
        }

        // ------------------------------------------------------------------
        // 构建 / 运行（按工程类型分发）
        // ------------------------------------------------------------------

        /// <summary>
        /// "构建/运行/调试"到底针对谁？规则只有一条：**当前打开的文件说话**。
        ///
        ///   · 打开的是 .lsp/.lisp/.mnl/.dcl  → LISP 目标（属于 LISP 工程就是工程，否则单文件）
        ///   · 打开的是 .cs/.xaml             → C# 目标（找得到 csproj 就是工程，否则临时工程）
        ///   · 没打开文件                     → 退回当前工程类型
        ///
        /// 旧实现先看工程类型：开着一个 LISP 工程、编辑器里却在改 C# 文件时，
        /// 点"构建"跑的是 LISP 检查 —— 用户完全无法预期点下去会发生什么。
        /// </summary>
        private bool IsLispTarget()
        {
            CodeEditor editor = CurrentEditor();
            string file = editor != null ? editor.FilePath : null;
            if (!string.IsNullOrEmpty(file))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (IsLispExtension(ext))
                {
                    return true;
                }
                if (ext == ".cs" || ext == ".xaml")
                {
                    return false;
                }
            }
            if (_project != null)
            {
                return _project.Kind == ProjectKind.Lisp || _project.Kind == ProjectKind.Mixed;
            }
            return editor != null && editor.CodeLanguage == "Lisp" && !string.IsNullOrEmpty(editor.FilePath);
        }

        private static bool IsLispExtension(string ext)
        {
            return ext == ".lsp" || ext == ".lisp" || ext == ".mnl" || ext == ".dcl";
        }

        /// <summary>当前文件是否属于当前打开的 LISP 工程（决定状态栏显示"工程"还是"单文件"）。</summary>
        private bool IsFileInLispProject(string file)
        {
            if (_project == null || (_project.Kind != ProjectKind.Lisp && _project.Kind != ProjectKind.Mixed) || string.IsNullOrEmpty(file))
            {
                return false;
            }
            foreach (string candidate in _project.LispFiles)
            {
                if (string.Equals(candidate, file, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            // 工程没列全时（比如只给了根目录），按目录归属判断
            string root = _project.RootDirectory;
            if (!string.IsNullOrEmpty(root))
            {
                try
                {
                    string full = Path.GetFullPath(file);
                    string baseDir = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    return full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                }
            }
            return false;
        }

        /// <summary>从某个文件往上找最近的 csproj（找不到返回 null，代表"不在任何工程里"）。</summary>
        private static string FindCsprojFor(string file)
        {
            if (string.IsNullOrEmpty(file))
            {
                return null;
            }
            string dir = Path.GetDirectoryName(file);
            while (!string.IsNullOrEmpty(dir))
            {
                try
                {
                    string csproj = Directory.GetFiles(dir, "*.csproj").FirstOrDefault();
                    if (csproj != null)
                    {
                        return csproj;
                    }
                }
                catch
                {
                }
                dir = Directory.GetParent(dir)?.FullName;
            }
            return null;
        }

        /// <summary>
        /// 状态栏「目标：…」的内容。纯字符串拼接、不生成临时工程，可以随便调用。
        /// </summary>
        private string DescribeTarget()
        {
            CodeEditor editor = CurrentEditor();
            string file = editor != null && !string.IsNullOrEmpty(editor.FilePath) ? editor.FilePath : null;
            string name;
            if (!string.IsNullOrEmpty(file))
            {
                name = Path.GetFileName(file);
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (IsLispExtension(ext))
                {
                    return (IsFileInLispProject(file) ? "工程内 LISP · " : "单文件 LISP · ") + name;
                }
                if (ext == ".cs" || ext == ".xaml")
                {
                    string csproj = FindCsprojFor(file);
                    return csproj != null
                        ? "工程 C# · " + Path.GetFileNameWithoutExtension(csproj) + " → " + name
                        : "单文件 C# · " + name + "（自动建临时工程）";
                }
                return "不可构建 · " + name + "（纯文本）";
            }
            if (_project != null)
            {
                return _project.KindText + " · " + _project.Name + "（未打开文件，按工程）";
            }
            if (_openProjects.Count > 0)
            {
                return "未选中工程（共 " + _openProjects.Count + " 个）";
            }
            return "—（未打开文件或工程）";
        }

        /// <summary>当前目标对应的工程类型信息（用于状态栏提示"能不能运行"）。没目标返回 null。</summary>
        private ProjectTargetInfo ReadActiveProjectInfo()
        {
            try
            {
                CodeEditor editor = CurrentEditor();
                string file = editor != null && !string.IsNullOrEmpty(editor.FilePath) ? editor.FilePath : null;
                if (!string.IsNullOrEmpty(file))
                {
                    string csproj = IdeProjectInfo.IsCSharpProjectFile(file) ? file : FindCsprojFor(file);
                    if (!string.IsNullOrEmpty(csproj))
                    {
                        return ProjectTargetInfo.Read(csproj);
                    }
                }
                if (!string.IsNullOrEmpty(_activeProjectPath)
                    && (IdeProjectInfo.IsCSharpProjectFile(_activeProjectPath)
                        || string.Equals(Path.GetExtension(_activeProjectPath), ".sln", StringComparison.OrdinalIgnoreCase)))
                {
                    if (string.Equals(Path.GetExtension(_activeProjectPath), ".sln", StringComparison.OrdinalIgnoreCase))
                    {
                        // 解决方案本身不能运行，状态栏要显示"运行时真正会用的那个 csproj"
                        string startup = _project != null ? _project.CsprojPath : null;
                        return string.IsNullOrEmpty(startup) ? null : ProjectTargetInfo.Read(startup);
                    }
                    return ProjectTargetInfo.Read(_activeProjectPath);
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>刷新状态栏的目标指示 + 三个按钮的提示语，让"点下去会发生什么"可预期。</summary>
        private void UpdateTargetStatus()
        {
            if (sbTarget == null)
            {
                return;
            }
            string target = DescribeTarget();
            string text = "目标：" + target;
            sbTarget.Text = text;
            sbTarget.ToolTip = text + "\n\n构建 / 运行 / 调试都作用在这个目标上。\n"
                + "单个文件（不属于工程）会自动生成临时工程，不会改动你的工程文件。";
            // 注意判断的是 DescribeTarget() 的返回值，不是带"目标："前缀的显示文本，
            // 否则 StartsWith 永远 false，单文件永远不会被标成强调色。
            bool single = target.StartsWith("单文件", StringComparison.Ordinal);
            try
            {
                // 单文件时用强调色标出来，避免"以为是工程但其实只跑了一个文件"
                if (single)
                {
                    sbTarget.SetResourceReference(TextBlock.ForegroundProperty, "IdeAccentBrush");
                }
                else
                {
                    sbTarget.SetResourceReference(TextBlock.ForegroundProperty, "IdeForegroundBrush");
                }
            }
            catch
            {
            }

            string tip = text.Replace("目标：", "");
            if (btnBuild != null) { btnBuild.ToolTip = "构建：" + tip; }
            if (btnRun != null) { btnRun.ToolTip = "运行：" + tip; }
            if (btnDebug != null) { btnDebug.ToolTip = "调试（F5）：" + tip; }

            // 类库（以及 .NET Framework / 解决方案）点「运行」必然失败。
            // 与其让 SDK 甩一段"可运行的项目应面向可运行的 TFM…"，不如在状态栏先说清楚。
            ProjectTargetInfo info = ReadActiveProjectInfo();
            if (info != null && !info.CanRun)
            {
                sbTarget.Text = text + " · " + info.DisplayKind + "，不能运行";
                sbTarget.ToolTip = "目标：" + target + "\n\n" + info.ShortDesc() + "\n" + info.WhyNotRunnable()
                    + "\n\n" + info.Advice();
                if (btnRun != null)
                {
                    btnRun.ToolTip = "运行 → " + info.WhyNotRunnable() + "\n" + info.Advice();
                }
                if (btnDebug != null)
                {
                    btnDebug.ToolTip = "调试 → " + info.WhyNotRunnable();
                }
            }

            if (btnStep != null) { btnStep.ToolTip = "单步（F10）"; }
            if (btnStop != null) { btnStop.ToolTip = "停止调试（Shift+F5）"; }
        }

        private string ResolveBuildTarget()
        {
            if (IsLispTarget())
            {
                return null;
            }
            CodeEditor editor = CurrentEditor();
            string path = editor != null && !string.IsNullOrEmpty(editor.FilePath) ? editor.FilePath : null;

            // 1) 当前文件在磁盘上能找到 csproj → 就用它（只构建这一个工程，比整个 sln 快得多）
            if (path != null)
            {
                string csproj = FindCsprojFor(path);
                if (csproj != null)
                {
                    return csproj;
                }
            }
            // 2) 没有打开文件 / 文件不在工程里 → 退回当前工程的构建入口
            if (!string.IsNullOrEmpty(_activeProjectPath) && Path.GetExtension(_activeProjectPath).ToLowerInvariant() == ".sln")
            {
                return _activeProjectPath;
            }
            if (!string.IsNullOrEmpty(_activeProjectPath) && IdeProjectInfo.IsCSharpProjectFile(_activeProjectPath))
            {
                return _activeProjectPath;
            }

            // 兜底：单独打开一个 .cs（不在任何工程里）时，临时生成一个 csproj 再构建/运行。
            // 返回 null 的话按钮就是"点了没反应"，用户完全不知道该怎么办。
            if (path != null && string.Equals(Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase))
            {
                string error;
                string generated = SingleFileRunner.EnsureProject(path, out error);
                if (generated != null)
                {
                    Log("单文件模式：已生成临时工程 " + generated);
                    return generated;
                }
                if (error != null)
                {
                    Log("单文件模式不可用：" + error);
                }
            }
            return null;
        }

        /// <summary>
        /// LISP 侧的目标文件集合。
        /// 优先级：**当前打开的文件**（只要它不在工程目录里，就按"单文件"跑）
        ///        → 工程声明的文件列表 → 同目录兜底。
        /// 以前先看工程：开着一个大工程、只想跑手边这个 .lsp 时，会把整包文件全灌进 CAD。
        /// </summary>
        private List<string> ResolveLispFiles()
        {
            CodeEditor editor = CurrentEditor();
            string current = editor != null ? editor.FilePath : null;
            if (!string.IsNullOrEmpty(current) && File.Exists(current) && IsLispExtension(Path.GetExtension(current).ToLowerInvariant())
                && !IsFileInLispProject(current))
            {
                return new List<string> { current };
            }
            if (_project != null && _project.LispFiles.Count > 0)
            {
                // 优先使用项目属性中自定义的加载顺序
                ProjectProperties props = ProjectProperties.Load(_activeProjectPath);
                if (props.LispLoadOrder != null && props.LispLoadOrder.Count > 0)
                {
                    return props.ResolveLispOrder(_project).Where(File.Exists).ToList();
                }
                return _project.LispFiles.Where(File.Exists).ToList();
            }
            if (!string.IsNullOrEmpty(current) && File.Exists(current)
                && (editor.CodeLanguage == "Lisp" || IsLispExtension(Path.GetExtension(current).ToLowerInvariant())))
            {
                return new List<string> { current };
            }
            // 兜底：同目录下的 lsp
            if (!string.IsNullOrEmpty(current))
            {
                string dir = Path.GetDirectoryName(current);
                if (dir != null && Directory.Exists(dir))
                {
                    return IdeProjectInfo.ScanLispFiles(dir).Take(50).ToList();
                }
            }
            return new List<string>();
        }

        private void Build()
        {
            if (_multiBuildBusy)
            {
                Log("多版本构建正在进行中，请等待完成。");
                return;
            }
            if (IsLispTarget())
            {
                BuildLisp();
                return;
            }
            // C++（ObjectARX / NX Open）：走 MSBuild + VS C++ 工具链
            if (IsCppTarget())
            {
                BuildCpp();
                return;
            }
            // 对话框 / GRIP 工程：没有 csproj，构建 = 跑工程目录里的 build*.ps1
            if (_project != null && _project.Kind == ProjectKind.Other)
            {
                BuildOtherProject();
                return;
            }
            string target = ResolveBuildTarget();
            if (target == null)
            {
                Log("当前没有可构建的目标（" + DescribeTarget() + "）。请打开 .sln/.csproj（C#）、"
                    + ".fplisp/.prj（AutoLISP）或 .lsp（单文件）；单独打开一个 .cs 也会自动生成临时工程。");
                UpdateTargetStatus();
                return;
            }
            if (_buildProcess != null && !_buildProcess.HasExited)
            {
                Log("构建正在进行中。");
                return;
            }
            // 读取项目属性：Debug/Release 配置 + 额外参数
            ProjectProperties props = ProjectProperties.Load(_activeProjectPath);
            string cfgDesc = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";

            // CAD 工程：按属性里的版本目标逐版本构建（1 个版本也走这里，保证版本/SDK 显式传入）。
            if (CadBuildPlanner.IsCadCsproj(target))
            {
                List<CadBuildStep> steps = CadBuildPlanner.Plan(target, props);
                if (steps.Count > 0)
                {
                    BuildCadVersions(target, props, steps, cfgDesc);
                    return;
                }
            }

            buildOutput.Items.Clear();
            DiagnosticHub.RemoveWhere(d => d.Phase == "构建" && string.Equals(d.ProjectPath, target, StringComparison.OrdinalIgnoreCase));
            bottomTabs.SelectedIndex = 0;
            SetStatus("正在构建（" + cfgDesc + "）…");
            UpdateTargetStatus();
            Log("开始构建（" + DescribeTarget() + " · " + cfgDesc + "）→ " + target);
            _buildProcess = BuildService.StartBuild(target, line =>
            {
                string language = DiagnosticLanguages.Detect(target);
                DiagnosticHub.ImportBuildLine(line, language, DiagnosticLanguages.DetectHost(target), "构建", target);
                BuildIssue issue = BuildService.ParseLine(line);
                SafeUi(() =>
                {
                    buildOutput.Items.Add(issue != null
                        ? issue.IsError ? "❌ " + line : "⚠ " + line
                        : line);
                    if (issue != null && issue.IsError)
                    {
                        Log("构建错误: " + issue.Message);
                        string advice = BuildDiagnostics.Format(issue);
                        if (!string.IsNullOrEmpty(advice))
                        {
                            buildOutput.Items.Add("   " + advice);
                            Log("诊断: " + advice);
                        }
                    }
                });
            }, props.Configuration, props.ExtraBuildArgs);
            _buildProcess.Exited += (s, e) =>
            {
                SafeUi(() =>
                {
                    int exitCode = 0;
                    try { exitCode = _buildProcess.ExitCode; } catch { }
                    SetStatus("构建完成 (退出码 " + exitCode + ")。");
                    Log("构建结束，退出码 " + exitCode + "。");
                    // 构建失败时自动跳转到第一个错误位置
                    if (exitCode != 0)
                    {
                        foreach (object item in buildOutput.Items)
                        {
                            string line = item as string;
                            if (line == null) continue;
                            BuildIssue first = BuildService.ParseLine(line);
                            if (first != null && first.IsError && File.Exists(first.File) && first.Line > 0)
                            {
                                Log("第一个错误: " + first.File + "(" + first.Line + ") → 正在跳转…");
                                JumpToLocation(first.File, first.Line, first.Column);
                                break;
                            }
                        }
                    }
                    // Release + 混淆 → 构建成功后自动混淆
                    if (exitCode == 0 && props.Configuration == BuildConfiguration.Release && props.EnableObfuscation)
                    {
                        Log("启用混淆加密（ConfuserEx，等级 " + props.ObfuscationLevel + "）…");
                        SafeUi(() => RunObfuscationAfterBuild(target, props));
                    }
                    // 自动复制
                    if (exitCode == 0 && props.AutoCopyOutput && !string.IsNullOrEmpty(props.CopyTargetDir))
                    {
                        SafeUi(() => CopyBuildOutput(target, props));
                    }
                    _buildProcess = null;
                });
            };
            _buildProcess.EnableRaisingEvents = true;
        }

        /// <summary>
        /// CAD 多版本构建：逐个版本执行 dotnet build，日志按版本分组。
        /// 版本与 SDK 都通过 -p: 显式传入，不再依赖 csproj 里写死的默认值。
        /// </summary>
        private async void BuildCadVersions(string target, ProjectProperties props, List<CadBuildStep> steps, string cfgDesc)
        {
            _multiBuildBusy = true;
            try
            {
                buildOutput.Items.Clear();
                bottomTabs.SelectedIndex = 0;
                UpdateTargetStatus();
                Log("开始 CAD 构建（" + steps.Count + " 个版本 · " + cfgDesc + "）→ " + target);
                SetStatus("正在构建 " + steps.Count + " 个 CAD 版本…");

                string config = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";
                int success = 0;
                int failed = 0;
                HashSet<string> advised = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (CadBuildStep step in steps)
                {
                    string header = "=== " + step + " · SDK " + (step.SdkAvailable ? step.SdkRoot : "缺失") + " ===";
                    buildOutput.Items.Add(header);
                    Log(header);
                    if (!step.SdkAvailable)
                    {
                        Log("  警告：没有找到该版本 SDK，构建大概率失败（可先跑「工程 → 工程体检」）。");
                    }
                    string args = "build \"" + target + "\" -c " + config + " "
                        + CadBuildPlanner.MergeArguments(step, props.ExtraBuildArgs);
                    int exit = await BuildService.RunAsync("dotnet", args,
                        Path.GetDirectoryName(target), line =>
                        {
                            SafeUi(() =>
                            {
                                BuildIssue issue = BuildService.ParseLine(line);
                                buildOutput.Items.Add(issue != null
                                    ? issue.IsError ? "❌ " + line : "⚠ " + line
                                    : line);
                                if (issue != null && issue.IsError && advised.Add(issue.Code ?? line))
                                {
                                    string advice = BuildDiagnostics.Format(issue);
                                    if (!string.IsNullOrEmpty(advice))
                                    {
                                        buildOutput.Items.Add("   " + advice);
                                        Log("  诊断: " + advice);
                                    }
                                }
                            });
                        });
                    if (exit == 0)
                    {
                        success++;
                        buildOutput.Items.Add("✔ AutoCAD " + step.Version + " 构建成功");
                        Log("✔ AutoCAD " + step.Version + " 构建成功");
                    }
                    else
                    {
                        failed++;
                        buildOutput.Items.Add("✘ AutoCAD " + step.Version + " 构建失败（退出码 " + exit + "）");
                        Log("✘ AutoCAD " + step.Version + " 构建失败（退出码 " + exit + "）");
                    }
                }

                SetStatus("CAD 构建完成：" + success + " 成功 / " + failed + " 失败");
                Log("CAD 多版本构建结束：" + success + " 成功 / " + failed + " 失败。");
                if (failed == 0 && props.AutoCopyOutput && !string.IsNullOrEmpty(props.CopyTargetDir))
                {
                    CopyBuildOutput(target, props);
                }
            }
            catch (Exception ex)
            {
                Log("CAD 多版本构建异常: " + ex.Message);
                SetStatus("CAD 构建失败：" + ex.Message);
            }
            finally
            {
                _multiBuildBusy = false;
            }
        }

        /// <summary>构建成功后自动执行 ConfuserEx 混淆。</summary>
        /// <summary>
        /// GRIP 等没有 csproj / vcxproj 的工程：构建 = 执行工程目录下的 build*.ps1。
        /// 以前按 C# 路径找 .csproj，找不到就报"没有可构建目标"，用户只能去资源管理器手跑脚本。
        /// </summary>
        private void BuildOtherProject()
        {
            string dir = _project.RootDirectory;
            if (string.IsNullOrEmpty(dir))
            {
                dir = Path.GetDirectoryName(_project.Path);
            }
            string script = null;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                script = Directory.GetFiles(dir, "build*.ps1", SearchOption.TopDirectoryOnly).FirstOrDefault();
            }
            if (script == null)
            {
                Log("「" + _project.KindText + "」没有 build*.ps1：DCL/OpenDCL/FDCL 由 CAD 运行时加载，不需要编译；"
                    + "GRIP 请用 gripnc 手动编译或把 build-grip.ps1 放进工程目录。");
                SetStatus("该工程类型没有可执行的构建脚本");
                UpdateTargetStatus();
                return;
            }
            if (_buildProcess != null && !_buildProcess.HasExited)
            {
                Log("构建正在进行中。");
                return;
            }
            buildOutput.Items.Clear();
            bottomTabs.SelectedIndex = 0;
            SetStatus("正在构建（" + Path.GetFileName(script) + "）…");
            Log("开始构建（" + _project.KindText + "）→ " + script);

            var psi = new ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -NoPause",
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null) SafeUi(() => buildOutput.Items.Add(e.Data));
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null) SafeUi(() => buildOutput.Items.Add("❌ " + e.Data));
            };
            process.Exited += (s, e) => SafeUi(() =>
            {
                int code = 0;
                try { code = process.ExitCode; } catch { }
                SetStatus("构建完成 (退出码 " + code + ")。");
                Log("构建结束，退出码 " + code + "。");
            });
            _buildProcess = process;
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            UpdateTargetStatus();
        }

        private void RunObfuscationAfterBuild(string projectPath, ProjectProperties props)
        {
            Task.Run(() =>
            {
                try
                {
                    ProjectTargetInfo info = ProjectTargetInfo.Read(projectPath);
                    if (info == null) return;
                    string cfg = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";
                    string binDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(projectPath), "bin", cfg,
                        info.TargetFramework ?? "net9.0-windows");
                    string dll = System.IO.Path.Combine(binDir, (info.AssemblyName ?? "output") + ".dll");
                    if (!System.IO.File.Exists(dll))
                    {
                        dll = System.IO.Path.Combine(binDir, (info.AssemblyName ?? "output") + ".exe");
                    }
                    if (!System.IO.File.Exists(dll))
                    {
                        SafeUi(() => Log("混淆跳过：未找到构建产物 " + dll));
                        return;
                    }
                    string outputDir = System.IO.Path.Combine(binDir, "protected");
                    var level = (Security.DotNetProtectionLevel)props.ObfuscationLevel;
                    SafeUi(() => Log("混淆目标: " + dll + " → " + outputDir));
                    var result = Security.DotNetObfuscator.Run(dll, outputDir, level, null,
                        msg => SafeUi(() => Log("  " + msg)));
                    SafeUi(() => Log(result.Message));
                }
                catch (Exception ex)
                {
                    SafeUi(() => Log("混淆失败: " + ex.Message));
                }
            });
        }

        /// <summary>构建成功后自动复制产物到目标目录。</summary>
        private void CopyBuildOutput(string projectPath, ProjectProperties props)
        {
            try
            {
                ProjectTargetInfo info = ProjectTargetInfo.Read(projectPath);
                if (info == null) return;
                string cfg = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";
                string binDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(projectPath), "bin", cfg,
                    info.TargetFramework ?? "net9.0-windows");
                if (!System.IO.Directory.Exists(binDir))
                {
                    Log("自动复制跳过：构建目录不存在 " + binDir);
                    return;
                }
                string targetDir = props.CopyTargetDir;
                System.IO.Directory.CreateDirectory(targetDir);
                int count = 0;
                foreach (string f in System.IO.Directory.GetFiles(binDir, "*.*", System.IO.SearchOption.TopDirectoryOnly))
                {
                    string name = System.IO.Path.GetFileName(f);
                    if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && props.Configuration == BuildConfiguration.Release)
                        continue;
                    System.IO.File.Copy(f, System.IO.Path.Combine(targetDir, name), true);
                    count++;
                }
                Log("已复制 " + count + " 个文件到 " + targetDir);
            }
            catch (Exception ex)
            {
                Log("自动复制失败: " + ex.Message);
            }
        }

        /// <summary>LISP 工程的"构建" = 全工程语法/结构检查（AutoLISP 无编译产物）。</summary>
        private void BuildLisp()
        {
            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                Log("未找到 LISP 文件。请打开 LISP 工程或 .lsp 文件。");
                return;
            }
            buildOutput.Items.Clear();
            DiagnosticHub.RemoveWhere(d => d.Phase == "构建" && d.Language == DiagnosticLanguages.Lisp);
            bottomTabs.SelectedIndex = 0;
            SetStatus("正在检查 LISP 工程…");
            UpdateTargetStatus();
            Log("开始检查 LISP（" + DescribeTarget() + "）：" + files.Count + " 个文件。");
            Task.Run(() =>
            {
                var summary = LispBuildService.CheckProject(files, ReadLatestText, line =>
                {
                    DiagnosticHub.ImportBuildLine(line, DiagnosticLanguages.Lisp, "AutoCAD", "构建", _activeProjectPath);
                    BuildIssue issue = BuildService.ParseLine(line);
                    SafeUi(() => buildOutput.Items.Add(issue != null
                        ? issue.IsError ? "❌ " + line : "⚠ " + line
                        : line));
                });
                SafeUi(() =>
                {
                    buildOutput.Items.Add(summary.ToText());
                    SetStatus(summary.Success ? "LISP 检查通过。" : "LISP 检查发现 " + summary.ErrorCount + " 个错误。");
                    Log(summary.ToText());
                    bottomTabs.SelectedIndex = 0;
                });
            });
        }

        private void Run()
        {
            if (IsLispTarget())
            {
                RunLisp();
                return;
            }
            if (IsCppTarget())
            {
                Log("C++ 工程（ObjectARX / NX Open）是插件 DLL，不能单独运行。请用："
                    + "「C++ → 部署产物到 CAD」再在 CAD 里执行加载命令，或「C++ → 用 VS 启动调试」。");
                SetStatus("C++ 工程请用部署/调试");
                return;
            }
            if (_runProcess != null && !_runProcess.HasExited)
            {
                Log("程序正在运行中。");
                return;
            }
            string target = ResolveBuildTarget();
            if (target == null || (Path.GetExtension(target).ToLowerInvariant() != ".csproj" && Path.GetExtension(target).ToLowerInvariant() != ".sln"))
            {
                Log("当前没有可运行的目标（" + DescribeTarget() + "）。请打开 C# 工程，"
                    + "或单独打开一个 .cs（IDE 会自动建临时工程）；LISP 文件请用「运行」直接进 CAD。");
                UpdateTargetStatus();
                return;
            }

            // 以前这里直接把 target 丢给 dotnet run。类库（OutputType=Library）、
            // .NET Framework 工程、解决方案都会失败，而且报错是 SDK 原文，
            // 用户看到的就是"无法继续进行项目…当前 OutputType 为 'Library'"。
            // 现在先读 csproj 判断，能跑才跑，跑不了就说清楚为什么 + 下一步做什么。
            ProjectTargetInfo info = ProjectTargetInfo.Read(target);
            if (info != null && info.IsSolution)
            {
                string startup = _project != null ? _project.CsprojPath : null;
                if (string.IsNullOrEmpty(startup) || !System.IO.File.Exists(startup))
                {
                    ExplainNoStartupProject(target);
                    return;
                }
                Log("解决方案不能直接运行，改用其中的启动工程: " + Path.GetFileName(startup));
                target = startup;
                info = ProjectTargetInfo.Read(target);
            }
            if (info != null && !info.CanRun)
            {
                // .NET Framework 的 exe：dotnet run 不支持，但产物本身能双击运行。
                // 已经构建过就直接启动它，比只甩一句"请先构建"有用。
                if (info.IsNetFramework && info.IsExecutable && TryLaunchFrameworkExe(info))
                {
                    return;
                }
                ExplainNotRunnable(info, "运行");
                return;
            }

            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            SetStatus("正在构建并运行…");
            UpdateTargetStatus();
            Log("开始运行（" + DescribeTarget() + "）→ " + target);

            // .NET 项目的"运行" = 先构建，再启动 —— dotnet run 虽然自带构建，
            // 但构建错误只输出到 stderr、退出码不明确，用户体验是"按了运行没反应"。
            // 这里先同步构建（把构建输出也打到运行面板），构建失败就不启动了。
            SetStatus("正在构建…");
            Log("构建: " + target);
            bool buildOk = SyncBuild(target);
            if (!buildOk)
            {
                runOutput.AppendText("构建失败，无法运行。" + Environment.NewLine);
                SetStatus("构建失败。");
                Log("构建失败，无法运行。");
                return;
            }
            runOutput.AppendText("✓ 构建成功，开始运行…" + Environment.NewLine);
            SetStatus("正在运行…");

            // 构建成功后，.NET Framework 项目直接启动产物 exe；
            // .NET Core/5+ 用 dotnet run。
            if (info != null && info.IsNetFramework && info.IsExecutable && TryLaunchFrameworkExe(info))
            {
                return;
            }

            _runProcess = RunService.StartRun(target, line =>
            {
                SafeUi(() =>
                {
                    runOutput.AppendText(line + Environment.NewLine);
                    Tuple<string, int> loc = RunService.ExtractLocation(line);
                    if (loc != null)
                    {
                        Log("运行异常定位: " + loc.Item1 + ":" + loc.Item2);
                    }
                });
            });
            _runProcess.Exited += (s, e) =>
            {
                SafeUi(() =>
                {
                    SetStatus("运行结束 (退出码 " + _runProcess.ExitCode + ")。");
                    Log("运行结束，退出码 " + _runProcess.ExitCode + "。");
                    _runProcess = null;
                });
            };
            _runProcess.EnableRaisingEvents = true;
        }

        /// <summary>自动化入口（--runcheck）：走一遍真实的「运行」判断，不弹窗，结论写日志。</summary>
        internal void AutomationRun()
        {
            Run();
            try
            {
                File.AppendAllText(IdePaths.Log("ide_runcheck.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  target=" + DescribeTarget() + Environment.NewLine
                    + (runOutput != null ? runOutput.Text : string.Empty)
                    + new string('-', 60) + Environment.NewLine);
            }
            catch
            {
            }
        }

        /// <summary>
        /// 往「运行输出」写一段说明。该控件是 NoWrap 的（编译/运行日志不折行才好看），
        /// 但中文说明整段甩进去会横向超长、要拖滚动条才看得全，所以这里按显示宽度手动折行。
        /// </summary>
        private void AppendRunNote(string text)
        {
            if (text == null)
            {
                runOutput.AppendText(Environment.NewLine);
                return;
            }
            const int maxWidth = 96;   // 半角字符为单位
            foreach (string raw in text.Replace("\r", string.Empty).Split('\n'))
            {
                string line = raw;
                while (true)
                {
                    int width = 0;
                    int cut = line.Length;
                    for (int i = 0; i < line.Length; i++)
                    {
                        width += line[i] > 0x2E80 ? 2 : 1;
                        if (width > maxWidth)
                        {
                            cut = i;
                            break;
                        }
                    }
                    if (cut >= line.Length)
                    {
                        runOutput.AppendText(line + Environment.NewLine);
                        break;
                    }
                    // 尽量在标点或空格处断开，不要把一个词从中间切开
                    int stop = line.LastIndexOfAny(new[] { '，', '。', '、', '；', '：', '）', ')', ' ' }, cut);
                    if (stop > cut / 2)
                    {
                        cut = stop + 1;
                    }
                    runOutput.AppendText(line.Substring(0, cut) + Environment.NewLine);
                    line = line.Substring(cut);
                }
            }
        }

        /// <summary>
        /// 启动 .NET Framework 工程的产物 exe。找不到产物返回 false，由调用方提示"先构建"。
        /// 只对 OutputType=Exe/WinExe 有意义；类库不走这里。
        /// </summary>
        private bool TryLaunchFrameworkExe(ProjectTargetInfo info)
        {
            try
            {
                string projectDir = Path.GetDirectoryName(info.Path);
                string name = string.IsNullOrEmpty(info.AssemblyName)
                    ? Path.GetFileNameWithoutExtension(info.Path)
                    : info.AssemblyName;
                string exe = null;

                string[] guess =
                {
                    Path.Combine(projectDir, "bin", "Debug", name + ".exe"),
                    Path.Combine(projectDir, "bin", "Release", name + ".exe"),
                    Path.Combine(projectDir, "bin", "x64", "Debug", name + ".exe"),
                    Path.Combine(projectDir, "bin", "x64", "Release", name + ".exe")
                };
                // 多个配置都有产物时用最新的那个（用户刚构建的就是最新的）
                exe = guess.Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTime)
                    .FirstOrDefault();
                if (exe == null)
                {
                    // 兜底：bin 下任意深度的同名 exe，取最新的
                    string bin = Path.Combine(projectDir, "bin");
                    if (Directory.Exists(bin))
                    {
                        exe = Directory.GetFiles(bin, name + ".exe", SearchOption.AllDirectories)
                            .OrderByDescending(File.GetLastWriteTime)
                            .FirstOrDefault();
                    }
                }
                if (string.IsNullOrEmpty(exe))
                {
                    return false;
                }

                runOutput.Clear();
                bottomTabs.SelectedIndex = 1;
                AppendRunNote("运行（.NET Framework 程序，直接启动产物）：" + exe);
                SetStatus("已启动：" + Path.GetFileName(exe));
                Log("运行 .NET Framework 程序: " + exe);
                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? projectDir,
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                Log("启动产物失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 目标跑不起来时，把"为什么"和"接下来做什么"写进运行输出面板并弹一次说明。
        /// 关键是别再让 SDK 的原文报错当结论 —— 类库不能运行不是错误，是它本来的样子。
        /// </summary>
        private void ExplainNotRunnable(ProjectTargetInfo info, string action)
        {
            string name = Path.GetFileName(info.Path);
            string why = info.WhyNotRunnable();
            string advice = info.Advice();

            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            AppendRunNote("无法" + action + "：" + name);
            AppendRunNote("类型：" + info.ShortDesc());
            AppendRunNote(string.Empty);
            AppendRunNote(why);
            AppendRunNote(string.Empty);
            AppendRunNote("下一步：" + advice);
            SetStatus("无法" + action + "：" + info.ShortDesc());
            Log("无法" + action + " " + info.Path + " —— " + why);
            Log("建议：" + advice);
            UpdateTargetStatus();

            MessageBoxResult choice = MessageBoxResult.No;
            if (!App.IsAutomationRun)
            {
                choice = MessageBox.Show(
                    name + "\n\n" + why + "\n\n" + advice + "\n\n是否改为「构建」？",
                    "无法" + action, MessageBoxButton.YesNo, MessageBoxImage.Information);
            }
            if (choice == MessageBoxResult.Yes)
            {
                Build();
            }
        }

        /// <summary>目标是 .sln 但里面找不到可启动工程时的说明（以前会 dotnet run 一个 sln，必然失败）。</summary>
        private void ExplainNoStartupProject(string solutionPath)
        {
            string name = Path.GetFileName(solutionPath);
            const string message = "解决方案本身不能被运行或调试，需要指定其中一个可启动项目（OutputType=Exe 的 .csproj）。\n\n"
                + "做法：在左侧工程树里双击打开那个 .csproj 的项目节点，或者直接 文件 → 打开 那个 .csproj。";
            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            AppendRunNote("无法运行：" + name);
            AppendRunNote(string.Empty);
            AppendRunNote(message);
            SetStatus("无法运行解决方案：" + name);
            Log("无法运行解决方案 " + solutionPath + "：没有解析到可启动的 csproj。");
            if (!App.IsAutomationRun)
            {
                MessageBox.Show(message, "运行", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>运行 LISP 工程：无断点，按顺序加载并执行入口命令，输出到"运行输出"。</summary>
        private void RunLisp()
        {
            if (_lispDebug.IsRunning)
            {
                Log("LISP 调试/运行正在进行中，先停止再运行。");
                return;
            }
            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                MessageBox.Show("请先打开 LISP 工程或 .lsp 文件。", "运行", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 先看能不能真的送进 CAD。以前这里直接开进程内解释器，
            // 文件确实被"执行"了，但那只在 IDE 自己的沙箱里，CAD 一点变化都没有 ——
            // 用户看到的"提示加载成功、实际没生效"就是这个原因。
            CadProbe probe = CadConnection.Probe();
            if (!probe.CanRunNow)
            {
                MessageBoxResult choice = MessageBox.Show(
                    probe.Detail + "\n\n"
                    + "是：打开「加载到 CAD」——选 CAD 版本、新开或附加到已打开的实例，"
                    + "插件会从 IDE 目录自动 NETLOAD（推荐）\n"
                    + "否：仅在 IDE 本地解释器里预览（不进入 CAD，适合先看有没有语法/逻辑错误）\n"
                    + "取消：什么都不做",
                    "运行 LISP", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel)
                {
                    Log("已取消运行。");
                    return;
                }
                if (choice == MessageBoxResult.Yes)
                {
                    LoadToCad();
                    return;
                }
                RunLispLocally(files, "本地预览");
                return;
            }

            RunLispInCad(files);
        }

        /// <summary>
        /// "加载到 CAD"：选产品 / 新开或附加 → 自动 NETLOAD → 加载源码或工程编译产物。
        ///
        /// 这里回答一个容易误解的问题：.NET 插件是**进程级**的，一个 CAD 进程里
        /// NETLOAD 一次，所有已打开图纸都能用；但 AutoLISP 的 *error* 是按文档隔离的，
        /// 所以插件加载后会逐文档补装监视（CAD 侧自动做，见 LispBridgeHost）。
        /// </summary>
        private void LoadToCad()
        {
            List<string> files = ResolveLispFiles();
            if (files.Count == 0 && _project == null)
            {
                MessageBox.Show("请先打开 LISP 工程或 .lsp 文件，再加载到 CAD。", "加载到 CAD",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var window = new CadLaunchWindow(CadHosts.DiscoverInstalled(), CadHosts.DiscoverRunning(), true)
            {
                Owner = this
            };
            if (window.ShowDialog() != true || window.Product == null)
            {
                Log("已取消加载到 CAD。");
                return;
            }

            CadProduct product = window.Product;
            CadHostInfo reuse = window.ReuseHost;
            bool preferCompiled = window.PreferCompiled;
            var snapshot = new List<string>(files);

            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            _lastCadRunUtc = DateTime.UtcNow;
            _cadDebugStarted = false;
            SetStatus("正在准备 " + product.DisplayName + "…");
            Log("加载到 CAD：" + product.DisplayName
                + (reuse == null ? "（新开实例）" : "（复用 pid " + reuse.ProcessId + "）")
                + "，文件 " + snapshot.Count + " 个。");

            Task.Run(() =>
            {
                CadBootstrapResult boot = CadBootstrap.EnsurePlugin(product, reuse, 180, Log);
                if (boot.Host == null)
                {
                    string message = boot.Message;
                    SafeUi(() =>
                    {
                        SetStatus("加载到 CAD 失败。");
                        runOutput.AppendText("❌ " + message + Environment.NewLine);
                        Log("加载到 CAD 失败：" + message);
                        MessageBox.Show(message, "加载到 CAD", MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                    return;
                }

                CadHostInfo host = boot.Host;

                SafeUi(() =>
                {
                    SetStatus("插件已就绪（pid " + host.ProcessId + "），开始加载工程…");
                    runOutput.AppendText("✅ 插件就绪：" + host.DisplayName + Environment.NewLine);
                });

                List<string> targets = preferCompiled ? ResolveCompiledOutputs(snapshot) : null;
                if (preferCompiled)
                {
                    if (targets.Count == 0)
                    {
                        SafeUi(() => runOutput.AppendText(
                            "⚠ 没找到编译产物（.vlx/.fas），改用源码加载。" + Environment.NewLine));
                    }
                    else
                    {
                        SafeUi(() => runOutput.AppendText(
                            "▶ 加载编译产物：" + string.Join(", ", targets.ConvertAll(Path.GetFileName))
                            + Environment.NewLine));
                    }
                }

                LoadFilesIntoRunningCad(targets != null && targets.Count > 0 ? targets : snapshot);
            });
        }

        /// <summary>
        /// 找工程的编译产物：工程目录及其 bin/dist/build/output 下的 .vlx 优先，其次 .fas。
        /// 只认"比源码新"的产物，避免加载上一次构建的旧文件还以为改了什么。
        /// </summary>
        private List<string> ResolveCompiledOutputs(List<string> sources)
        {
            var result = new List<string>();
            string root = _project != null && !string.IsNullOrEmpty(_project.RootDirectory)
                ? _project.RootDirectory
                : (sources.Count > 0 ? Path.GetDirectoryName(sources[0]) : null);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return result;
            }

            var dirs = new List<string> { root };
            foreach (string name in new[] { "bin", "dist", "build", "output" })
            {
                string dir = Path.Combine(root, name);
                if (Directory.Exists(dir))
                {
                    dirs.Add(dir);
                }
            }

            DateTime newestSource = DateTime.MinValue;
            foreach (string source in sources)
            {
                try
                {
                    DateTime time = File.GetLastWriteTimeUtc(source);
                    if (time > newestSource)
                    {
                        newestSource = time;
                    }
                }
                catch (Exception)
                {
                }
            }

            foreach (string dir in dirs)
            {
                foreach (string pattern in new[] { "*.vlx", "*.fas" })
                {
                    string[] found;
                    try
                    {
                        found = Directory.GetFiles(dir, pattern);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    foreach (string file in found)
                    {
                        try
                        {
                            if (newestSource != DateTime.MinValue && File.GetLastWriteTimeUtc(file) < newestSource)
                            {
                                continue;
                            }
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        if (!result.Contains(file))
                        {
                            result.Add(file);
                        }
                    }
                }
            }

            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }


        /// <summary>桥已连接时：逐个文件交给 CAD 真实加载，并可选执行入口命令。</summary>
        private void RunLispInCad(List<string> files)
        {
            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            _lastCadRunUtc = DateTime.UtcNow;
            // 普通加载会让宿主结束上一次调试会话，这里的标记跟着失效。
            _cadDebugStarted = false;
            SetStatus("正在把 LISP 加载到 AutoCAD…");
            WarnStaleBridgeOnce();
            Log("在 AutoCAD 中运行 LISP：" + files.Count + " 个文件。");
            var list = new List<string>(files);
            System.Threading.Tasks.Task.Run(() => LoadFilesIntoRunningCad(list));
        }

        private bool _staleBridgeWarned;

        /// <summary>
        /// 每个会话只提醒一次：CAD 里那把桥插件是旧版。
        /// 只有重启 AutoCAD 才能换掉（.NET 程序集在进程内不可替换），
        /// 不说清楚的话，用户会把"旧行为"当成"改了没生效"。
        /// </summary>
        private void WarnStaleBridgeOnce()
        {
            if (_staleBridgeWarned)
            {
                return;
            }
            CadProbe probe = CadConnection.Probe();
            if (!probe.StalePlugin)
            {
                return;
            }
            _staleBridgeWarned = true;
            string message = "AutoCAD 里加载的还是旧版桥插件（版本 "
                + (string.IsNullOrEmpty(probe.Version) ? "?" : probe.Version)
                + "，本 IDE 需要 " + FreePress.Debugger.Core.LispBridge.ProtocolVersion + "）。"
                + Environment.NewLine + Environment.NewLine
                + "本次运行照常可用，但旧版才有的行为（例如临时脚本名是不可读的长串）不会变。"
                + Environment.NewLine
                + "要更新：关掉 AutoCAD → 重新打开 → 重新 NETLOAD 新版 FreeDebugger.dll"
                + "（「工具 → AutoCAD 连接 → 复制 NETLOAD 命令」可一键复制）。";
            SafeUi(() =>
            {
                runOutput.AppendText("⚠ " + message.Replace(Environment.NewLine, " ") + Environment.NewLine);
                Log("桥插件版本过旧：" + probe.Version + " → " + FreePress.Debugger.Core.LispBridge.ProtocolVersion);
            });
            MessageBox.Show(message, "CAD 桥插件版本过旧", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>真正干活的那一段（必须在后台线程跑，CAD 可能几秒才响应）。</summary>
        private void LoadFilesIntoRunningCad(List<string> files)
        {
            int okCount = 0;
            string lastError = null;
            foreach (string file in files)
            {
                if (!File.Exists(file))
                {
                    SafeUi(() => runOutput.AppendText("⚠ 跳过不存在的文件：" + file + Environment.NewLine));
                    continue;
                }
                string body = ReadLatestText(file);
                string message;
                bool ok = CadConnection.TryLoad(file, body, 90, Log, out message);
                string line = (ok ? "✅ " : "❌ ") + Path.GetFileName(file)
                    + (string.IsNullOrEmpty(message) ? string.Empty : " — " + message);
                SafeUi(() =>
                {
                    runOutput.AppendText(line + Environment.NewLine);
                    Log(line);
                });
                if (!ok)
                {
                    lastError = message;
                    break;
                }
                okCount++;
            }

            // 全部加载成功后，顺手执行入口命令（(defun c:XXX ...) 里的那个），
            // 这样"运行"才等价于用户在 CAD 里敲命令，而不是只有函数定义。
            if (lastError == null && okCount > 0)
            {
                string startup = _project != null && !string.IsNullOrEmpty(_project.StartupCommand)
                    ? _project.StartupCommand
                    : CadConnection.GuessStartupCommand(files);
                if (!string.IsNullOrEmpty(startup))
                {
                    string message;
                    bool ok = CadConnection.TryEval(startup, 90, Log, out message);
                    string line = (ok ? "▶ 已执行入口：" : "▶ 入口执行失败：") + startup
                        + (string.IsNullOrEmpty(message) ? string.Empty : " — " + message);
                    SafeUi(() =>
                    {
                        runOutput.AppendText(line + Environment.NewLine);
                        Log(line);
                    });
                    if (!ok)
                    {
                        lastError = message;
                    }
                }
            }

            string finalError = lastError;
            int finalCount = okCount;
            SafeUi(() =>
            {
                if (finalError == null)
                {
                    SetStatus("已在 AutoCAD 中加载 " + finalCount + " 个文件。");
                    Log("AutoCAD 运行完成：" + finalCount + " 个文件。");
                }
                else
                {
                    SetStatus("AutoLISP 运行失败。");
                    Log("AutoLISP 运行失败：" + finalError);
                }
            });
        }

        /// <summary>
        /// 进程内解释器预览：不碰 CAD，只在 IDE 里按顺序求值，用于快速确认语法与逻辑。
        /// 明确区别于"在 CAD 中运行"，避免再次出现"提示成功但 CAD 没反应"。
        /// </summary>
        private void RunLispLocally(List<string> files, string tag)
        {
            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            SetStatus(tag + "（本地解释器，不进入 AutoCAD）…");
            debugLocals.Text = string.Empty;
            debugStack.Text = string.Empty;
            string startup = _project != null ? _project.StartupCommand : null;
            Log("[" + tag + "] 本地解释器加载 " + files.Count + " 个文件"
                + (string.IsNullOrEmpty(startup) ? "" : "，入口 " + startup)
                + "。注意：本地预览不会改变 AutoCAD 里的任何东西。");
            if (!_lispDebug.Start(files, startup, new Dictionary<string, List<LispBreak>>(StringComparer.OrdinalIgnoreCase), ReadLatestText))
            {
                Log("无法启动 LISP 运行会话。");
            }
        }

        // ------------------------------------------------------------------
        // 调试（LISP 解释器 / C# netcoredbg，共用同一套按钮与快捷键）
        // ------------------------------------------------------------------

        private void StartOrContinueDebug()
        {
            if (_lispDebug.IsRunning)
            {
                _lispDebug.Continue();
                SetStatus("继续执行…");
                Log("继续执行。");
                return;
            }
            if (_csDebugger != null && _csDebugger.IsRunning)
            {
                _csDebugger.Continue();
                return;
            }
            bool lisp = IsLispTarget() || (CurrentEditor() != null && CurrentEditor().CodeLanguage == "Lisp");
            if (lisp)
            {
                StartLispDebug();
            }
            else
            {
                StartCSharpDebug();
            }
        }

        private void StartLispDebug()
        {
            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                MessageBox.Show("请先打开 LISP 工程或 .lsp 文件。", "LISP 调试", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Dictionary<string, List<LispBreak>> breakpoints = CollectLispBreakpoints();
            int total = breakpoints.Sum(kv => kv.Value.Count);
            runOutput.Clear();
            debugLocals.Text = string.Empty;
            debugStack.Text = string.Empty;
            // 3 = 调试页。以前跳的是 1（运行输出），断点停下来时用户看到的是"没有输出"，
            // 自然会觉得"调试界面是空的"。
            bottomTabs.SelectedIndex = 3;
            SetStatus("LISP 调试中…");
            Log("开始 LISP 调试：" + files.Count + " 个文件，" + total + " 个断点。");
            Log("本地解释器调试：不进入 AutoCAD，不会改动图纸；要验证 CAD 里的真实行为请用「运行」。");
            if (!_lispDebug.Start(files, _project != null ? _project.StartupCommand : null, breakpoints, ReadLatestText))
            {
                Log("无法启动 LISP 调试会话。");
            }
            UpdateDebugEmptyHints();
        }

        // ════════════════════════════════════════════════════════════════
        //  CAD 真机调试 + 运行期错误中心
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// 在 CAD 中调试运行：把断点插成运行时调用，连同"每行轨迹 + 函数入口栈帧"一起送进 CAD。
        /// 断点命中时暂停窗口出现在 AutoCAD 进程里（那是用户真正操作的窗口），
        /// 编辑器这边同步收到命中记录、变量值与调用栈。
        /// </summary>
        private void DebugLispInCad()
        {
            if (_lispDebug.IsRunning)
            {
                Log("本地解释器正在调试，先停止再切到 CAD 调试。");
                return;
            }

            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                MessageBox.Show("请先打开 LISP 工程或 .lsp 文件。", "在 CAD 中调试", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            CadProbe probe = CadConnection.Probe();
            if (!probe.CanRunNow)
            {
                MessageBox.Show(
                    probe.Detail + Environment.NewLine + Environment.NewLine
                    + "在 CAD 中调试需要 AutoCAD 已启动、并已 NETLOAD 本插件（桥已连接）。",
                    "在 CAD 中调试", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Dictionary<string, List<LispBreak>> breakpoints = CollectLispBreakpoints();
            int total = breakpoints.Sum(kv => kv.Value.Count);
            runOutput.Clear();
            bottomTabs.SelectedIndex = 3;
            _lastCadRunUtc = DateTime.UtcNow;
            SetStatus("正在把调试版本送进 AutoCAD…");
            Log("在 CAD 中调试运行：" + files.Count + " 个文件，" + total + " 个断点。");
            if (total == 0)
            {
                Log("没有设断点：仍然会记录每一行轨迹与函数调用栈，出错时照样能定位。");
            }
            Log("暂停窗口出现在 AutoCAD 里；本页会同步显示命中记录（文件:行、变量、最近执行）。");

            var snapshot = new List<string>(files);
            var breakSnapshot = new Dictionary<string, List<LispBreak>>(breakpoints, StringComparer.OrdinalIgnoreCase);
            Task.Run(() => LoadFilesForCadDebug(snapshot, breakSnapshot));
        }

        /// <summary>后台线程：逐个文件插桩并送进 CAD，最后按需执行入口命令。</summary>
        private void LoadFilesForCadDebug(List<string> files, Dictionary<string, List<LispBreak>> breakpoints)
        {
            int loaded = 0;
            string lastError = null;
            foreach (string file in files)
            {
                if (!File.Exists(file))
                {
                    SafeUi(() => runOutput.AppendText("⚠ 跳过不存在的文件：" + file + Environment.NewLine));
                    continue;
                }

                List<LispBreak> specs;
                if (!breakpoints.TryGetValue(LispDebugSession.NormalizePath(file), out specs) || specs == null)
                {
                    specs = new List<LispBreak>();
                }
                var lines = new List<int>();
                var conditions = new Dictionary<int, string>();
                foreach (LispBreak item in specs)
                {
                    if (item != null && item.Line > 0)
                    {
                        lines.Add(item.Line);
                        if (!string.IsNullOrEmpty(item.Condition))
                        {
                            conditions[item.Line] = item.Condition;
                        }
                    }
                }

                string message;
                List<int> unresolved;
                bool ok = CadConnection.TryDebugLoad(file, ReadLatestText(file), lines, conditions, 900, Log,
                    out message, out unresolved);
                if (ok)
                {
                    _cadDebugStarted = true;
                }
                string line = (ok ? "✅ 已就绪：" : "❌ 调试失败：") + Path.GetFileName(file)
                    + (string.IsNullOrEmpty(message) ? string.Empty : " — " + message);
                if (unresolved != null && unresolved.Count > 0)
                {
                    line += "（这些行没有可插入位置，断点未生效：" + string.Join(", ", unresolved) + "）";
                }

                SafeUi(() =>
                {
                    runOutput.AppendText(line + Environment.NewLine);
                    Log(line);
                });

                if (!ok)
                {
                    lastError = message;
                    break;
                }
                loaded++;
            }

            if (lastError == null && loaded > 0)
            {
                string startup = _project != null && !string.IsNullOrEmpty(_project.StartupCommand)
                    ? _project.StartupCommand
                    : CadConnection.GuessStartupCommand(files);
                if (!string.IsNullOrEmpty(startup))
                {
                    string message;
                    bool ok = CadConnection.TryEval(startup, 900, Log, out message);
                    string line = (ok ? "▶ 已执行入口：" : "▶ 入口执行失败：") + startup
                        + (string.IsNullOrEmpty(message) ? string.Empty : " — " + message);
                    SafeUi(() =>
                    {
                        runOutput.AppendText(line + Environment.NewLine);
                        Log(line);
                        SetStatus(ok ? "调试运行结束。" : "入口执行失败，见运行输出。");
                    });
                    if (ok)
                    {
                        return;
                    }
                }
                else
                {
                    SafeUi(() => SetStatus("调试版本已加载：在 CAD 里执行命令即可命中断点。"));
                }
            }
            else
            {
                SafeUi(() => SetStatus(lastError == null ? "没有可调试的文件。" : "调试运行失败，见运行输出。"));
            }
        }

        private void InitializeCadErrorCenter()
        {
            _cadErrors.IssueArrived += OnCadRuntimeIssue;
            _cadErrors.DebugRecordArrived += OnCadDebugRecord;
            if (btnRuntimeErrorClear != null)
            {
                btnRuntimeErrorClear.Click += (s, e) => ClearRuntimeIssues();
            }
            if (btnRuntimeErrorCopy != null)
            {
                btnRuntimeErrorCopy.Click += (s, e) => CopySelectedRuntimeIssue();
            }
            if (btnRuntimeErrorJump != null)
            {
                btnRuntimeErrorJump.Click += (s, e) => JumpToSelectedRuntimeIssue();
            }
            RebuildRuntimeIssueList();
            _cadErrors.Start();

            // 底部"错误"页：每 700ms 看一次诊断版本号，有变化就重建（语法错误即时可见）
            var problemsTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(700)
            };
            problemsTimer.Tick += (s, e) => RefreshProblemsPanel(false);
            problemsTimer.Start();
            RefreshProblemsPanel(true);
        }

        /// <summary>
        /// 底部"问题"页的即时同步：语法/语义诊断一变化就重建列表，并在页签上带计数。
        /// 以前诊断只画波浪线，ProblemsPanel 虽然存在但没人触发刷新，页签看起来永远是空的。
        /// </summary>
        private void RefreshProblemsPanel(bool force)
        {
            var collection = FreePressIde.Editing.DiagnosticCollection.Instance;
            if (!force && collection.Version == _problemsVersion)
            {
                return;
            }
            _problemsVersion = collection.Version;

            var all = collection.GetAll();
            int errors = all.Count(d => d.Severity == FreePressIde.Editing.MarkerSeverity.Error);
            int warnings = all.Count(d => d.Severity == FreePressIde.Editing.MarkerSeverity.Warning);

            if (_problemsPanel != null)
            {
                try { _problemsPanel.Refresh(); } catch { }
            }

            TabItem problemsTab = FindBottomTab("问题");
            if (problemsTab != null)
            {
                problemsTab.Header = all.Count == 0 ? "问题" : "问题 (" + errors + "/" + warnings + ")";
            }
            if (errors > 0 && problemsTab != null && bottomTabs != null)
            {
                // 有语法错误就把页切过去，错误信息"当场就在底部看得见"
                bottomTabs.SelectedItem = problemsTab;
            }
        }

        /// <summary>按标题前缀找底部页签（动态注册的面板没有 x:Name）。</summary>
        private TabItem FindBottomTab(string headerPrefix)
        {
            if (bottomTabs == null || string.IsNullOrEmpty(headerPrefix))
            {
                return null;
            }
            foreach (object item in bottomTabs.Items)
            {
                var tab = item as TabItem;
                if (tab == null)
                {
                    continue;
                }
                string header = (tab.Header as string) ?? string.Empty;
                if (header.StartsWith(headerPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return tab;
                }
            }
            return null;
        }

        /// <summary>运行期错误到达（后台线程）→ 切回 UI 线程入列表、写日志、必要时切页。</summary>
        private void OnCadRuntimeIssue(CadRuntimeIssue issue)
        {
            if (issue == null)
            {
                return;
            }

            ReportRuntimeIssueToHub(issue, issue.Source != null && issue.Source.IndexOf(".NET", StringComparison.OrdinalIgnoreCase) >= 0
                ? DiagnosticLanguages.CSharp
                : DiagnosticLanguages.Lisp);
            SafeUi(() =>
            {
                _runtimeIssues.Add(issue);
                if (_runtimeIssues.Count > MaxRuntimeIssues)
                {
                    _runtimeIssues.RemoveRange(0, _runtimeIssues.Count - MaxRuntimeIssues);
                }
                RebuildRuntimeIssueList();

                Log("✖ " + issue.ToDisplayLine());
                SetStatus("运行期错误：" + issue.Message);

                // 刚从 IDE 发起的运行/调试：把用户送到错误现场；平时不抢焦点。
                bool recentRun = DateTime.UtcNow - _lastCadRunUtc < TimeSpan.FromSeconds(120);
                if (recentRun && !_lispDebug.IsRunning && tabRuntimeErrors != null)
                {
                    bottomTabs.SelectedItem = tabRuntimeErrors;
                }

                // CAD 回传的错误同样定位：优先用调用栈最内层（错误本身常常只有命令名没有行号）。
                string file;
                int line;
                if (recentRun && issue.TryGetInnermostLocation(out file, out line)
                    && !string.IsNullOrEmpty(file) && line > 0 && File.Exists(file))
                {
                    JumpToLocation(file, line, 1);
                    CodeEditor editor = FindEditor(file);
                    if (editor != null)
                    {
                        editor.MarkRuntimeErrorLine(line, issue.Message);
                    }
                }
            });
        }

        /// <summary>CAD 回传 / 本地解释器的运行期错误统一进全语言诊断总线。</summary>
        private void ReportRuntimeIssueToHub(CadRuntimeIssue issue, string language)
        {
            if (issue == null) return;
            DiagnosticHub.Report(new Diagnostic
            {
                Severity = MarkerSeverity.Error,
                Language = language ?? DiagnosticLanguages.Lisp,
                Host = DiagnosticLanguages.DetectHost(_activeProjectPath),
                Phase = "运行",
                FilePath = issue.FilePath ?? string.Empty,
                Source = string.IsNullOrEmpty(issue.FilePath) ? "运行期错误" : issue.FilePath,
                Line = issue.Line,
                Code = string.Empty,
                Message = issue.Message ?? string.Empty,
                StackTrace = issue.Stack ?? string.Empty,
                Details = issue.ToDetailText(),
                Advice = issue.Suggestion ?? string.Empty,
                ProjectPath = _activeProjectPath ?? string.Empty,
                Origin = issue.Source ?? "运行期"
            });
        }

        /// <summary>本地解释器的错误也进同一个列表：调试时"错误只有一个入口"。</summary>
        private void AddLocalRuntimeIssue(string file, string message)
        {
            AddLocalRuntimeIssue(new FreePress.Debugger.Core.LispRuntimeIssue
            {
                FilePath = file ?? string.Empty,
                Message = message ?? string.Empty
            });
        }

        /// <summary>
        /// 带位置的本地错误：入列表 → 跳到文件:行 → 整行红底 → 底部切到"运行期错误"页。
        /// 这是"调试器捕获异常 → 编辑器定位"的主通道。
        /// </summary>
        private void AddLocalRuntimeIssue(FreePress.Debugger.Core.LispRuntimeIssue error)
        {
            if (error == null || string.IsNullOrEmpty(error.Message))
            {
                return;
            }

            var issue = new CadRuntimeIssue
            {
                TimeUtc = DateTime.UtcNow,
                Source = "本地调试",
                Message = error.Message,
                FilePath = error.FilePath ?? string.Empty,
                Line = error.Line,
                Command = error.Function ?? string.Empty,
                Stack = error.Stack ?? string.Empty
            };
            try
            {
                var explanation = FreePress.Debugger.Core.LispErrorExplainer.Explain(issue.Message);
                issue.Suggestion = explanation != null ? explanation.Suggestion : string.Empty;
            }
            catch (Exception)
            {
            }

            ReportRuntimeIssueToHub(issue, DiagnosticLanguages.Lisp);

            SafeUi(() =>
            {
                _runtimeIssues.Add(issue);
                if (_runtimeIssues.Count > MaxRuntimeIssues)
                {
                    _runtimeIssues.RemoveRange(0, _runtimeIssues.Count - MaxRuntimeIssues);
                }
                RebuildRuntimeIssueList();
                Log("✖ " + issue.ToDisplayLine());
                if (!string.IsNullOrEmpty(issue.Suggestion))
                {
                    Log("  建议：" + issue.Suggestion);
                }
                SetStatus("运行期错误：" + issue.Message);

                // 直接把用户送到出错现场：打开文件、定位光标、整行红底
                if (!string.IsNullOrEmpty(issue.FilePath) && issue.Line > 0 && File.Exists(issue.FilePath))
                {
                    JumpToLocation(issue.FilePath, issue.Line, 1);
                    CodeEditor editor = FindEditor(issue.FilePath);
                    if (editor != null)
                    {
                        editor.MarkRuntimeErrorLine(issue.Line, issue.Message);
                    }
                }
                if (tabRuntimeErrors != null)
                {
                    bottomTabs.SelectedItem = tabRuntimeErrors;
                }
            });
        }

        /// <summary>CAD 侧调试记录：断点命中、单步、日志断点、轨迹摘要。</summary>
        private void OnCadDebugRecord(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            SafeUi(() =>
            {
                string oneLine = text.Replace("\r", string.Empty).Replace("\n", "  |  ");
                Log("[CAD 调试] " + oneLine);
                if (text.StartsWith("[断点]", StringComparison.Ordinal)
                    || text.StartsWith("[单步]", StringComparison.Ordinal))
                {
                    SetStatus(oneLine);
                    // 调用栈栏直接给出"命中的位置 + 变量 + 最近执行"，不用切回 CAD 才看得到。
                    if (debugStack != null)
                    {
                        debugStack.Text = text;
                    }
                    UpdateDebugEmptyHints();
                }
            });
        }

        private void RebuildRuntimeIssueList()
        {
            if (runtimeErrorList == null)
            {
                return;
            }

            runtimeErrorList.Items.Clear();
            foreach (CadRuntimeIssue issue in _runtimeIssues)
            {
                runtimeErrorList.Items.Add(new ListBoxItem
                {
                    Content = issue.ToDisplayLine(),
                    Tag = issue,
                    ToolTip = issue.ToDetailText()
                });
            }

            if (runtimeErrorSummary != null)
            {
                runtimeErrorSummary.Text = _runtimeIssues.Count == 0
                    ? "还没有运行期错误。"
                    : "共 " + _runtimeIssues.Count + " 条（双击任意一条跳到出错行）";
            }
            if (runtimeErrorHint != null)
            {
                runtimeErrorHint.Visibility = _runtimeIssues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            if (tabRuntimeErrors != null)
            {
                tabRuntimeErrors.Header = _runtimeIssues.Count == 0
                    ? "运行期错误"
                    : "运行期错误 (" + _runtimeIssues.Count + ")";
            }
        }

        private void RuntimeErrorList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            JumpToSelectedRuntimeIssue();
        }

        private void JumpToSelectedRuntimeIssue()
        {
            CadRuntimeIssue issue = SelectedRuntimeIssue();
            if (issue == null)
            {
                return;
            }

            string file;
            int line;
            if (issue.TryGetInnermostLocation(out file, out line) && File.Exists(file))
            {
                JumpToLocation(file, line);
                SetStatus("已跳到出错位置：" + Path.GetFileName(file) + ":" + line);
                return;
            }

            MessageBox.Show(issue.ToDetailText(), "运行期错误", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private CadRuntimeIssue SelectedRuntimeIssue()
        {
            if (runtimeErrorList == null)
            {
                return null;
            }
            var item = runtimeErrorList.SelectedItem as ListBoxItem;
            return item != null ? item.Tag as CadRuntimeIssue : null;
        }

        private void CopySelectedRuntimeIssue()
        {
            CadRuntimeIssue issue = SelectedRuntimeIssue();
            if (issue == null)
            {
                Log("先选中一条运行期错误再复制。");
                return;
            }
            try
            {
                Clipboard.SetText(issue.ToDetailText());
                Log("已复制运行期错误详情。");
            }
            catch (Exception ex)
            {
                Log("复制失败：" + ex.Message);
            }
        }

        private void ClearRuntimeIssues()
        {
            _runtimeIssues.Clear();
            RebuildRuntimeIssueList();
            SetStatus("运行期错误已清空。");
        }

        private void ShowRuntimeIssues()
        {
            if (tabRuntimeErrors != null)
            {
                bottomTabs.SelectedItem = tabRuntimeErrors;
            }
            RebuildRuntimeIssueList();
        }

        /// <summary>全语言诊断中心：构建 / 加载 / 运行 / 调试的错误统一看、统一跳转。</summary>
        private void ShowDiagnosticCenter()
        {
            var window = new DiagnosticCenterWindow((file, line, column) => JumpToLocation(file, line, column))
            {
                Owner = this
            };
            window.Show();
        }

        /// <summary>从所有已打开的 LISP 编辑器收集断点（含条件）。</summary>
        private Dictionary<string, List<LispBreak>> CollectLispBreakpoints()
        {
            var map = new Dictionary<string, List<LispBreak>>(StringComparer.OrdinalIgnoreCase);
            foreach (CodeEditor ed in _editors.Keys)
            {
                if (string.IsNullOrEmpty(ed.FilePath) || ed.CodeLanguage != "Lisp" || ed.Breakpoints.Count == 0)
                {
                    continue;
                }
                var list = new List<LispBreak>();
                foreach (int line in ed.Breakpoints)
                {
                    ed.BreakpointProps.TryGetValue(line, out var info);
                    list.Add(new LispBreak { Line = line, Condition = info?.Condition });
                }
                map[LispDebugSession.NormalizePath(ed.FilePath)] = list;
            }
            return map;
        }

        private void OnLispPaused(LispDebugPause pause)
        {
            SafeUi(() =>
            {
                if (!string.IsNullOrEmpty(pause.File) && File.Exists(pause.File))
                {
                    OpenEditor(pause.File);
                    CodeEditor ed = FindEditor(pause.File);
                    ed?.SetCurrentLine(pause.Line);
                }
                debugLocals.Text = pause.Locals;
                debugStack.Text = pause.Stack;
                // 3 = 调试页。这里以前是 2（查找引用）—— 断点一命中就跳到"查找引用"，
                // 用户看到的是空白列表，自然会问"调试界面怎么是空的"。
                bottomTabs.SelectedIndex = 3;
                string where = (pause.File == null ? "" : Path.GetFileName(pause.File)) + ":" + pause.Line;
                SetStatus((pause.IsStep ? "单步暂停 " : "断点命中 ") + where);
                Log((pause.IsStep ? "单步暂停 " : "断点命中 ") + where + (pause.HitCount > 0 ? "（第 " + pause.HitCount + " 次）" : ""));
            });
        }

        private void StepDebug()
        {
            if (_lispDebug.IsRunning)
            {
                _lispDebug.StepOver();
                SetStatus(_lispDebug.IsPaused ? "单步（步过）…" : "LISP 只在暂停时能单步，先等断点命中");
                return;
            }
            if (_csDebugger != null && _csDebugger.IsRunning)
            {
                // F10 = 步过（StepOver）
                _csDebugger.Next();
                return;
            }
            Log("当前没有调试会话，无法单步。");
        }

        /// <summary>F11 步入：C# 用 StepIn，LISP 用解释器的"In"（进入被调函数体后再停）。</summary>
        private void StepInDebug()
        {
            if (_lispDebug.IsRunning)
            {
                _lispDebug.StepIn();
                SetStatus(_lispDebug.IsPaused ? "步入（进入被调函数）…" : "LISP 只在暂停时能步入，先等断点命中");
                return;
            }
            if (_csDebugger != null && _csDebugger.IsRunning)
            {
                _csDebugger.StepIn();
                SetStatus("步入…");
                return;
            }
            Log("当前没有调试会话，无法步入。");
        }

        /// <summary>Shift+F11 步出：C# 用 StepOut，LISP 用解释器的"Out"（跑回调用者再停）。</summary>
        private void StepOutDebug()
        {
            if (_lispDebug.IsRunning)
            {
                _lispDebug.StepOut();
                SetStatus(_lispDebug.IsPaused ? "步出（跑回调用者）…" : "LISP 只在暂停时能步出，先等断点命中");
                return;
            }
            if (_csDebugger != null && _csDebugger.IsRunning)
            {
                _csDebugger.StepOut();
                SetStatus("步出…");
                return;
            }
            Log("当前没有调试会话，无法步出。");
        }

        private void StopDebug()
        {
            if (_lispDebug.IsRunning)
            {
                _lispDebug.Stop();
                Log("已请求停止 LISP 调试。");
                UpdateDebugEmptyHints();
                return;
            }
            if (_csDebugger != null)
            {
                StopCSharpDebug();
                UpdateDebugEmptyHints();
                return;
            }
            if (_cadDebugStarted)
            {
                _cadDebugStarted = false;
                Log("正在结束 CAD 调试会话…");
                Task.Run(() =>
                {
                    string message;
                    bool ok = CadConnection.TryStopDebug(15, Log, out message);
                    SafeUi(() =>
                    {
                        Log((ok ? "已结束 CAD 调试会话。" : "结束 CAD 调试失败：") + message);
                        SetStatus(ok ? "CAD 调试会话已结束。" : "CAD 调试会话未结束，见日志。");
                    });
                });
                return;
            }
            Log("当前没有调试会话。");
        }

        private void ToggleBreakpoint()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                Log("请先将光标置于一个源文件（.cs 或 .lsp）。");
                return;
            }
            editor.ToggleBreakpoint();
            int line = editor.TextArea.Caret.Line;
            bool added = editor.Breakpoints.Contains(line);
            Log((added ? "已设置断点: 第 " : "已移除断点: 第 ") + line + " 行  [" + Path.GetFileName(editor.FilePath ?? "未命名") + "]");

            if (editor.CodeLanguage == "Lisp")
            {
                if (_lispDebug.IsRunning)
                {
                    Log("提示：LISP 断点在加载该文件时生效，修改后需重新开始调试。");
                }
                return;
            }
            if (_csDebugger != null && _csDebugger.IsRunning && editor.Breakpoints.Count > 0)
            {
                // 增量同步到运行中的调试器（含属性）
                _csDebugger.SetBreakpoints(editor.FilePath, BuildBreakpointArgs(editor));
            }
        }

        /// <summary>把编辑器的断点行 + 属性转为 BreakpointArg 列表。</summary>
        private List<BreakpointArg> BuildBreakpointArgs(CodeEditor editor)
        {
            return editor.Breakpoints.Select(l =>
            {
                editor.BreakpointProps.TryGetValue(l, out var info);
                return new BreakpointArg
                {
                    Line = l,
                    Condition = info?.Condition,
                    HitCount = info?.HitCount,
                    LogMessage = info?.LogMessage
                };
            }).ToList();
        }

        /// <summary>编辑当前光标所在断点的条件/命中计数/日志消息。</summary>
        private void EditBreakpoint()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                Log("请先将光标置于断点行。");
                return;
            }
            int line = editor.TextArea.Caret.Line;
            if (!editor.Breakpoints.Contains(line))
            {
                MessageBox.Show("当前行 " + line + " 没有断点。请先在目标行按 F9 设置断点。", "编辑断点", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            editor.BreakpointProps.TryGetValue(line, out var info);
            if (info == null) { info = new CodeEditor.BreakpointInfo(); editor.BreakpointProps[line] = info; }
            if (editor.CodeLanguage == "Lisp")
            {
                Log("提示：LISP 条件断点的条件请用 AutoLISP 写法（如 (> n 5)）；命中计数/日志断点仅 C# 调试生效。");
            }
            var dlg = new BreakpointEditDialog(info.Condition, info.HitCount, info.LogMessage) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                info.Condition = dlg.Condition;
                info.HitCount = dlg.HitCount;
                info.LogMessage = dlg.LogMessage;
                Log("已更新断点 第 " + line + " 行" +
                    (string.IsNullOrEmpty(info.Condition) ? "" : "  [条件 " + info.Condition + "]") +
                    (string.IsNullOrEmpty(info.HitCount) ? "" : "  [命中 " + info.HitCount + "]") +
                    (string.IsNullOrEmpty(info.LogMessage) ? "" : "  [日志 " + info.LogMessage + "]"));
                if (editor.CodeLanguage != "Lisp" && _csDebugger != null && _csDebugger.IsRunning)
                {
                    _csDebugger.SetBreakpoints(editor.FilePath, BuildBreakpointArgs(editor));
                }
            }
        }

        /// <summary>收集所有已打开编辑器的断点：文件 -> 带属性的断点列表。</summary>
        private Dictionary<string, List<BreakpointArg>> CollectBreakpoints()
        {
            var map = new Dictionary<string, List<BreakpointArg>>();
            foreach (CodeEditor ed in _editors.Keys)
            {
                if (!string.IsNullOrEmpty(ed.FilePath) && ed.Breakpoints.Count > 0 && ed.CodeLanguage != "Lisp")
                {
                    map[ed.FilePath] = BuildBreakpointArgs(ed);
                }
            }
            return map;
        }

        // ------------------------------------------------------------------
        // 错误跳转 / XAML / 关于
        // ------------------------------------------------------------------

        private void BuildOutput_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }
            var item = buildOutput.SelectedItem as string;
            if (item == null)
            {
                return;
            }
            BuildIssue issue = BuildService.ParseLine(item);
            if (issue != null)
            {
                JumpToLocation(issue.File, issue.Line, issue.Column);
            }
        }

        private void RunOutput_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }
            Tuple<string, int> loc = RunService.ExtractLocation(runOutput.SelectedText ?? runOutput.Text);
            if (loc != null)
            {
                JumpToLocation(loc.Item1, loc.Item2);
            }
        }

        private void JumpToLocation(string file, int line)
        {
            JumpToLocation(file, line, 0);
        }

        /// <summary>跳转到文件:行:列，打开编辑器并定位光标（构建错误/运行异常双击跳转）。</summary>
        private void JumpToLocation(string file, int line, int column)
        {
            if (string.IsNullOrEmpty(file) || line <= 0 || !File.Exists(file))
            {
                return;
            }
            OpenEditor(file);
            CodeEditor editor = FindEditor(file);
            if (editor != null && editor.TextArea != null && editor.Document != null && line <= editor.Document.LineCount)
            {
                editor.ScrollToLine(line);
                editor.TextArea.Caret.Line = line;
                editor.TextArea.Caret.Column = column > 0 ? column : 1;
                editor.TextArea.Caret.BringCaretToView();
                editor.Focus();
            }
        }

        private void OpenXamlPreviewForCurrent()
        {
            CodeEditor editor = CurrentEditor();
            string xamlPath = editor != null && !string.IsNullOrEmpty(editor.FilePath) && Path.GetExtension(editor.FilePath).ToLowerInvariant() == ".xaml"
                ? editor.FilePath : null;
            var win = new XamlPreviewWindow(xamlPath) { Owner = this };
            win.Show();
        }

        private void About()
        {
            MessageBox.Show(
                "FreePress IDE v2 — AutoLISP / C#.NET 双工程 IDE\n\n" +
                "工程管理：sln/csproj 与 .fplisp/.prj/目录 统一进同一棵工程树，可用同一个 sln 或目录同时容纳两类工程。\n" +
                "编辑：C#（Roslyn 诊断 + 补全）、XAML、AutoLISP（语法检查波浪线 + 内置函数/工程符号补全）。\n" +
                "构建：C# 调 dotnet build；LISP 做全工程语法检查（file(line,col): error 格式一致，双击跳转）。\n" +
                "调试：C# 走 netcoredbg（DAP），F10 步过/F11 步入/Shift+F11 步出/异常断点/即时求值；LISP 走内置解释器，按工程顺序加载、F9 断点、F10 单步、变量/调用栈面板。\n\n" +
                "快捷键：F5 调试/继续，F10 步过，F11 步入，Shift+F11 步出，Shift+F5 停止，Ctrl+F5 运行，Ctrl+B 构建。",
                "关于", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // C# 断点调试（netcoredbg + DAP，IDE 与编辑器联动）
        // ------------------------------------------------------------------

        /// <summary>从 csproj 定位编译产物 dll（bin 下最新）。</summary>
        private string ResolveOutputDll(string csproj)
        {
            string dir = Path.GetDirectoryName(csproj);
            string name = Path.GetFileNameWithoutExtension(csproj);
            string best = null;
            DateTime bestT = DateTime.MinValue;
            if (Directory.Exists(dir))
            {
                foreach (string binDir in Directory.GetDirectories(dir, "bin", SearchOption.AllDirectories))
                {
                    try
                    {
                        foreach (string dll in Directory.GetFiles(binDir, "*.dll", SearchOption.AllDirectories))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(dll);
                            if (baseName == name || File.GetLastWriteTime(dll) > bestT)
                            {
                                // 优先同名程序集；否则兜底取最新 dll
                                if (baseName == name) return dll;
                                if (File.GetLastWriteTime(dll) > bestT) { bestT = File.GetLastWriteTime(dll); best = dll; }
                            }
                        }
                    }
                    catch { }
                }
            }
            return best;
        }

        /// <summary>同步构建，确保 dll 最新（避免依赖 UI 异步 Build）。</summary>
        private bool SyncBuild(string csproj)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = "build \"" + csproj + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(120000);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log("构建失败: " + ex.Message);
                return false;
            }
        }

        private void StartCSharpDebug()
        {
            if (_csDebugger != null && _csDebugger.IsRunning)
            {
                Log("调试已在进行中。");
                return;
            }
            string target = ResolveBuildTarget();
            if (target == null)
            {
                MessageBox.Show("请先打开一个 C# 工程（.sln / .csproj），或打开 LISP 工程后使用 LISP 调试。",
                    "开始调试", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Path.GetExtension(target).ToLowerInvariant() == ".sln")
            {
                // sln 不能直接调试：取第一个 csproj
                string csproj = _project != null ? _project.CsprojPath : null;
                if (csproj == null)
                {
                    Log("解决方案中未找到 csproj，无法调试。");
                    return;
                }
                target = csproj;
            }

            // 类库 / .NET Framework 工程没有可启动的入口点，调试器起不来。
            // 以前会先构建成功、再"未找到编译产物 dll"，或者干脆弹 .NET 的原始错误。
            ProjectTargetInfo targetInfo = ProjectTargetInfo.Read(target);
            if (targetInfo != null && !targetInfo.CanRun)
            {
                // 类库里的 CAD/NX 插件：有宿主可调，别急着说"不能调试"。
                // net48 插件唯一可行的调法是让 CAD/NX 当宿主进程，DLL 加载进去才命中断点。
                if (CSharpPluginDebugger.IsHostedPlugin(targetInfo))
                {
                    StartPluginDebug(target, targetInfo);
                    return;
                }
                ExplainNotRunnable(targetInfo, "调试");
                return;
            }

            SetStatus("正在构建并准备调试…");
            Log("构建: " + target);
            if (!SyncBuild(target))
            {
                Log("构建失败，无法开始调试。");
                return;
            }
            string dll = ResolveOutputDll(target);
            if (dll == null)
            {
                Log("未找到编译产物 dll，无法调试。");
                return;
            }
            try
            {
                _csDebugger = new CSharpDebugger();
                _csDebugger.Stopped += OnDebugStopped;
                _csDebugger.Exited += OnDebugExited;
                _csDebugger.Start(dll, Path.GetDirectoryName(target), CollectBreakpoints());
                _csDebugWindow = new CSharpDebugWindow(_csDebugger);
                _csDebugWindow.Show();
                SetStatus("调试中: " + Path.GetFileName(dll));
                Log("开始 C# 调试: " + dll);
            }
            catch (Exception ex)
            {
                Log("启动调试失败: " + ex.Message);
                try { _csDebugger?.Stop(); } catch { }
                _csDebugger = null;
            }
        }

        /// <summary>
        /// 插件工程（net48 类库）的调试：宿主 = acad.exe / ugraf.exe。
        /// 先构建，再写 .csproj.user 并让 VS 以宿主进程启动调试。
        /// </summary>
        private void StartPluginDebug(string target, ProjectTargetInfo info)
        {
            if (info == null)
            {
                info = ProjectTargetInfo.Read(target);
            }
            SetStatus("准备以宿主进程调试插件…");
            Log("插件调试：" + Path.GetFileName(target) + "（" + info.ShortDesc() + "）");
            if (!SyncBuild(target))
            {
                Log("构建失败，无法开始插件调试。");
                SetStatus("插件调试：构建失败");
                return;
            }
            ProjectProperties debugProps = ProjectProperties.Load(
                _project != null && !string.IsNullOrEmpty(_project.RootDirectory)
                    ? _project.RootDirectory
                    : Path.GetDirectoryName(target));
            PluginDebugResult result = CSharpPluginDebugger.Start(info, true, Log,
                debugProps.DebugHostPath, debugProps.DebugEnvironment, debugProps.DebugWorkingDir);
            DebugProjectPlan debugPlan = ProjectDebugPlanner.Plan(target, debugProps);
            foreach (string loadCommand in debugPlan.LoadCommands)
            {
                Log("加载：" + loadCommand);
                AppendRunNote("加载：" + loadCommand);
            }
            if (!string.IsNullOrEmpty(result.Command))
            {
                Log("命令：" + result.Command);
            }
            runOutput.Clear();
            bottomTabs.SelectedIndex = 1;
            AppendRunNote(result.Success ? "插件调试已启动" : "插件调试未能启动");
            AppendRunNote(result.Message);
            if (!string.IsNullOrEmpty(result.UserFile))
            {
                AppendRunNote("调试配置：" + result.UserFile);
            }
            SetStatus(result.Success ? "插件调试：宿主已启动" : "插件调试未启动");
        }

        /// <summary>菜单入口：对当前 C# 工程直接走宿主进程调试。</summary>
        private void StartPluginDebugFromMenu()
        {
            string target = ResolveBuildTarget();
            if (target == null)
            {
                MessageBox.Show("请先打开一个 C# 工程（.csproj）。", "插件调试",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.Equals(Path.GetExtension(target), ".sln", StringComparison.OrdinalIgnoreCase))
            {
                string csproj = _project != null ? _project.CsprojPath : null;
                if (string.IsNullOrEmpty(csproj))
                {
                    Log("解决方案里没有 csproj，无法以宿主进程调试。");
                    return;
                }
                target = csproj;
            }
            ProjectTargetInfo info = ProjectTargetInfo.Read(target);
            if (!CSharpPluginDebugger.IsHostedPlugin(info))
            {
                Log("当前工程不是 CAD/NX 插件（引用里没有 AcMgd/AcDbMgd/NXOpen 等），请用普通调试。");
                SetStatus("插件调试：不是插件工程");
                return;
            }
            StartPluginDebug(target, info);
        }

        /// <summary>
        /// C# 调试器捕获到异常：把异常类型/消息 + 出错的源码位置写进"运行期错误"页，
        /// 编辑器跳到那一行并整行染红。这是"所有异常都要报给编辑器"的另一半。
        /// </summary>
        private void ReportCSharpException(DebugStopEventArgs e, string file, int line)
        {
            string stackText = debugStack != null ? debugStack.Text : string.Empty;
            if (!string.IsNullOrEmpty(e.ExceptionStack))
            {
                stackText = string.IsNullOrEmpty(stackText)
                    ? e.ExceptionStack
                    : stackText.TrimEnd() + Environment.NewLine + e.ExceptionStack.TrimEnd();
            }
            if (!string.IsNullOrEmpty(e.ExceptionInner))
            {
                stackText = stackText.TrimEnd() + Environment.NewLine + "内部异常：" + Environment.NewLine + e.ExceptionInner;
            }
            var issue = new CadRuntimeIssue
            {
                TimeUtc = DateTime.UtcNow,
                Source = "C# 调试",
                Message = string.IsNullOrEmpty(e.ExceptionText) ? "未处理异常" : e.ExceptionText,
                FilePath = file ?? string.Empty,
                Line = line,
                Stack = stackText
            };
            DiagnosticHub.Report(new Diagnostic
            {
                Severity = MarkerSeverity.Error,
                Language = DiagnosticLanguages.CSharp,
                Host = DiagnosticLanguages.DetectHost(_activeProjectPath),
                Phase = "调试",
                FilePath = issue.FilePath,
                Source = string.IsNullOrEmpty(issue.FilePath) ? "C# 调试" : issue.FilePath,
                Line = issue.Line,
                Code = "Exception",
                Message = issue.Message,
                InnerException = e.ExceptionInner ?? string.Empty,
                StackTrace = e.ExceptionStack ?? stackText,
                Details = stackText,
                ProjectPath = _activeProjectPath ?? string.Empty,
                Origin = "C# 调试器"
            });

            // 用 StackTraceParser 把异常文本里的帧拆出来：能拿到"源码文件:行"就以它为跳转目标，
            // 调试器只给了方法名时也算有栈可看（原来这里只有 VSDebug 面板里的原始文本）。
            try
            {
                string rawStack = !string.IsNullOrEmpty(issue.Stack) ? issue.Stack : issue.Message;
                var frames = FreePressIde.Editing.StackTraceParser.Parse(rawStack);
                if (frames.Count > 0)
                {
                    var parsedStack = new System.Text.StringBuilder();
                    foreach (var frame in frames)
                    {
                        parsedStack.AppendLine("   at " + frame.Function
                            + (string.IsNullOrEmpty(frame.FilePath)
                                ? string.Empty
                                : " in " + frame.FilePath + ":" + frame.Line));
                    }
                    issue.Stack = parsedStack.ToString();
                    var located = frames.FirstOrDefault(f =>
                        !string.IsNullOrEmpty(f.FilePath) && f.Line > 0
                        && f.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(f.FilePath));
                    if (located != null)
                    {
                        file = located.FilePath;
                        line = located.Line;
                        issue.FilePath = file;
                        issue.Line = line;
                    }
                }
            }
            catch
            {
                // 解析失败就退回调试器给的位置
            }

            _runtimeIssues.Add(issue);
            if (_runtimeIssues.Count > MaxRuntimeIssues)
            {
                _runtimeIssues.RemoveRange(0, _runtimeIssues.Count - MaxRuntimeIssues);
            }
            RebuildRuntimeIssueList();
            Log("✖ [C# 异常] " + issue.ToDisplayLine());

            if (!string.IsNullOrEmpty(file) && line > 0 && File.Exists(file))
            {
                JumpToLocation(file, line, 1);
                CodeEditor editor = FindEditor(file);
                if (editor != null)
                {
                    editor.MarkRuntimeErrorLine(line, issue.Message);
                }
            }
            if (tabRuntimeErrors != null)
            {
                bottomTabs.SelectedItem = tabRuntimeErrors;
            }
            SetStatus("C# 异常：" + issue.Message);
        }

        private void StopCSharpDebug()
        {
            if (_csDebugger == null)
            {
                Log("当前没有调试会话。");
                return;
            }
            Log("停止调试。");
            _csDebugger.Stop();
            _csDebugger = null;
            ClearAllCurrentLines();
        }

        private void OnDebugStopped(object sender, DebugStopEventArgs e)
        {
            // 后台取栈定位，避免阻塞 UI；断点/单步命中后跳转到源文件并高亮当前行
            Task.Run(() =>
            {
                string file = null;
                int line = 0;
                try
                {
                    if (e.IsException) _csDebugger?.EnrichException(e);
                    var stack = _csDebugger?.GetStack();
                    if (stack != null && stack.Count > 0)
                    {
                        file = stack[0].File;
                        line = stack[0].Line;
                    }
                }
                catch { }
                SafeUi(() =>
                {
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        OpenEditor(file);
                        CodeEditor ed = FindEditor(file);
                        ed?.SetCurrentLine(line);
                    }
                    SetStatus("调试暂停 (" + e.Reason + ") " + (file ?? "") + ":" + line);
                    FillCSharpDebugPanels();
                    _csDebugWindow?.RefreshState();
                    if (e.IsException)
                    {
                        ReportCSharpException(e, file, line);
                    }
                });
            });
        }

        /// <summary>
        /// C# 停在断点后，把主窗口底部"调试"页的局部变量 / 调用栈填上。
        ///
        /// 之前只有独立的 C# 调试窗口里有这两块内容，主窗口那两栏永远是空的 ——
        /// 用户按 F5 停在断点，看到的是"局部变量空白"，自然觉得"调试没实现"。
        /// LISP 侧早就在 Paused 事件里填了，这里是补平。
        /// </summary>
        private void FillCSharpDebugPanels()
        {
            if (_csDebugger == null)
            {
                return;
            }
            try
            {
                List<FreePressIde.Debug.StackFrameInfo> stack = _csDebugger.GetStack();
                var locals = new System.Text.StringBuilder();
                var frames = new System.Text.StringBuilder();
                for (int i = 0; i < stack.Count; i++)
                {
                    FreePressIde.Debug.StackFrameInfo frame = stack[i];
                    frames.Append(i == 0 ? "▶ " : "  ")
                        .Append(frame.Name)
                        .Append("   ")
                        .AppendLine(Path.GetFileName(frame.File ?? "") + ":" + frame.Line);

                    if (i != 0)
                    {
                        continue;
                    }
                    List<VariableInfo> variables = _csDebugger.GetVariables(frame.Id);
                    if (variables.Count == 0)
                    {
                        locals.AppendLine("（这一帧没有可显示的局部变量）");
                        continue;
                    }
                    foreach (VariableInfo variable in variables)
                    {
                        locals.Append(variable.Type)
                            .Append(' ')
                            .Append(variable.Name)
                            .Append(" = ")
                            .AppendLine(variable.Value);
                    }
                }
                debugLocals.Text = locals.ToString();
                debugStack.Text = frames.ToString();
            }
            catch (Exception ex)
            {
                debugLocals.Text = "读取局部变量失败: " + ex.Message;
                debugStack.Text = "读取调用栈失败: " + ex.Message;
            }
        }

        /// <summary>
        /// 视觉回归用：往底部"调试"页塞几条示例数据，然后切到该页。
        /// 目的是不用真起调试器就能核对深色主题下三块面板（局部变量/调用栈/监视）
        /// 的背景与文字对比度 —— 之前那"一行白"就是这三块漏出来的默认白底。
        /// </summary>
        public void FillDebugDemoPanels()
        {
            SafeUi(() =>
            {
                if (debugLocals != null)
                {
                    debugLocals.Text =
                        "int    count   = 42" + Environment.NewLine
                        + "string name    = \"FreePress\"" + Environment.NewLine
                        + "bool   dirty   = true" + Environment.NewLine
                        + "Point  pt      = {X=120, Y=35}";
                }
                if (debugStack != null)
                {
                    debugStack.Text =
                        "▶ RunLisp          MainWindow.xaml.cs:1932" + Environment.NewLine
                        + "  OnRunClick       MainWindow.xaml.cs:1421" + Environment.NewLine
                        + "  Application.Start App.xaml.cs:311";
                }
                if (watchList != null)
                {
                    watchList.Items.Clear();
                    watchList.Items.Add("count   = 42");
                    watchList.Items.Add("name    = \"FreePress\"");
                    watchList.Items.Add("dirty   = true");
                    watchList.Items.Add("pt.X    = 120");
                }
                if (bottomTabs != null)
                {
                    bottomTabs.SelectedIndex = 3;   // 0 构建输出 / 1 运行输出 / 2 查找引用 / 3 调试 / 4 状态日志
                }
                // 塞完数据要重算空态，否则"监视"顶部那条"监视是空的…"提示会留在列表上面
                UpdateDebugEmptyHints();
            });
        }

        /// <summary>视觉回归用：只切到"调试"页，不塞数据（核对空态提示）。</summary>
        public void ShowDebugTab()
        {
            SafeUi(() =>
            {
                if (bottomTabs != null)
                {
                    bottomTabs.SelectedIndex = 3;
                }
                UpdateDebugEmptyHints();
            });
        }

        /// <summary>
        /// 调试页的空态：三栏没内容时显示"这是干什么/怎么开始"，有内容就藏起来。
        ///
        /// 这一页以前永远是纯空白的三个框，第一次点开的人只会得出"调试没做"的结论。
        /// </summary>
        private void UpdateDebugEmptyHints()
        {
            bool running = (_csDebugger != null) || (_lispDebug != null && (_lispDebug.IsRunning || _lispDebug.IsPaused));
            if (debugLocalsHint != null)
            {
                debugLocalsHint.Visibility = string.IsNullOrWhiteSpace(debugLocals != null ? debugLocals.Text : null)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (debugStackHint != null)
            {
                debugStackHint.Visibility = string.IsNullOrWhiteSpace(debugStack != null ? debugStack.Text : null)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (watchEmptyHint != null)
            {
                watchEmptyHint.Visibility = (watchList == null || watchList.Items.Count == 0)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            if (debugHowToText != null)
            {
                debugHowToText.Text = running
                    ? "调试进行中：F10 单步，Shift+F5 停止，Ctrl+Enter 求值选中表达式。局部变量/调用栈在暂停时刷新。"
                    : "调试怎么用：1) 打开 .lsp 或 .cs　2) 在行号左侧点一下设断点（或按 F9）　3) 按 F5 开始，F10 单步，Shift+F5 停止。没设断点也能调试，会从头跑到结束。";
            }
        }

        /// <summary>
        /// 视觉回归用：打开第 index 个标签的右键菜单（Popup 需要屏幕截图才拍得到）。
        /// </summary>
        public bool OpenTabContextMenuForShot(int index)
        {
            List<TabItem> tabs = editorTabs.Items.OfType<TabItem>().ToList();
            if (index < 0 || index >= tabs.Count)
            {
                return false;
            }
            editorTabs.SelectedIndex = index;
            ContextMenu menu = tabs[index].ContextMenu;
            if (menu == null)
            {
                return false;
            }
            menu.PlacementTarget = tabs[index];
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
            return true;
        }

        /// <summary>
        /// 视觉回归用：展开主菜单里某一项（默认"文件"），返回是否找到。
        /// Popup 是独立 HWND，RenderTargetBitmap 截不到，所以调用方要用屏幕截图。
        /// </summary>
        public bool OpenMenuForShot(string header)
        {
            if (mainMenu == null)
            {
                return false;
            }
            foreach (object item in mainMenu.Items)
            {
                var mi = item as MenuItem;
                if (mi == null)
                {
                    continue;
                }
                string text = mi.Header as string ?? "";
                if (!string.IsNullOrEmpty(header) && text.IndexOf(header, StringComparison.Ordinal) < 0)
                {
                    continue;
                }
                mi.IsSubmenuOpen = true;
                return true;
            }
            return false;
        }

        private void OnDebugExited(object sender, EventArgs e)
        {
            SafeUi(() =>
            {
                SetStatus("调试结束。");
                Log("调试会话已结束。");
                ClearAllCurrentLines();
                _csDebugger = null;
                UpdateDebugEmptyHints();
            });
        }

        private void ClearAllCurrentLines()
        {
            foreach (CodeEditor ed in _editors.Keys)
            {
                ed.ClearCurrentLine();
            }
        }
    }
}
