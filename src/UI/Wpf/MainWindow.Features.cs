using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FreePress.Debugger.Core;
using FreePressIde.Editing;
using FreePressIde.Fdcl;
using FreePressIde.Features;
using FreePressIde.Lisp;
using FreePressIde.Plugins;
using FreePressIde.Project;
using FreePressIde.Themes;
using FreePressIde.UI.Wpf;
using FreePressIde.Views;

namespace FreePressIde
{
    /// <summary>查找引用结果行（双击跳转）。</summary>
    public sealed class ReferenceRow
    {
        public string File;
        public int Line;
        public int Column;
        public string Text;

        public override string ToString()
        {
            return Path.GetFileName(File) + "(" + Line + "," + Column + "):  " + (Text ?? string.Empty).Trim();
        }
    }

    /// <summary>监视项（表达式 + 上次求值结果）。</summary>
    public sealed class WatchEntry
    {
        public string Expression;
        public string Value = "（未求值）";

        public override string ToString()
        {
            return Expression + " = " + Value;
        }
    }

    /// <summary>
    /// 主窗口的功能扩展部分：命令面板、快速打开、大纲、导航（定义/引用/重命名）、
    /// 格式化、注释、片段、函数库、监视与求值、主题、VS Code 扩展。
    /// 与 MainWindow.xaml.cs（工程/构建/调试主链路）拆开，避免单文件继续膨胀。
    /// </summary>
    public partial class MainWindow
    {
        private LispWorkspaceIndex _lispIndex = new LispWorkspaceIndex();
        private LispInterpreter _evalInterpreter;
        private ThemeManager _themeManager;
        private Xaml.WpfDesignerWindow _xamlDesigner;
        private VsCodeExtensionHost _extensions;
        private readonly List<WatchEntry> _watch = new List<WatchEntry>();
        private readonly List<ReferenceRow> _refRows = new List<ReferenceRow>();
        private readonly List<string> _recentProjects = new List<string>();
        private readonly List<string> _recentFiles = new List<string>();

        /// <summary>界面偏好（主题 / 面板分页 / 最近文件）。启动时加载，改动后立刻写盘。</summary>
        private UI.Wpf.IdeSettings _settings = new UI.Wpf.IdeSettings();

        // ==================================================================
        // 初始化
        // ==================================================================

        private void WireFeatureEvents()
        {
            miSaveAs.Click += (s, e) => SaveCurrentAs();
            // 标签页关闭/切换的入口已从「文件」菜单移除（选项卡自己有 ✕/中键/右键，
            // 快捷键在 PreviewKeyDown 里），这里不再接线。
            miUndo.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.Undo(); } };
            miRedo.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.Redo(); } };
            miFind.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.OpenSearch(); } };
            miGoToDef.Click += (s, e) => GoToDefinition();
            miFindRefs.Click += (s, e) => FindReferences();
            miRename.Click += (s, e) => RenameSymbol();
            miGoToLine.Click += (s, e) => GoToLineDialog();
            miFormat.Click += (s, e) => FormatDocument(false);
            miFormatWide.Click += (s, e) => FormatDocument(true);
            // 编辑菜单展开时再决定"格式化"是否可用：不放在 UpdateTargetStatus 里，
            // 那里会在窗口还没布局时同步改菜单模板，自动化（无消息泵）会卡在 Measure。
            if (miFormat.Parent is MenuItem editMenu)
            {
                editMenu.SubmenuOpened += (s, e) =>
                {
                    CodeEditor fmt = CurrentEditor();
                    bool ok = fmt != null && fmt.CodeLanguage == "Lisp";
                    miFormat.IsEnabled = ok;
                    miFormatWide.IsEnabled = ok;
                };
            }
            miInsertRegion.Click += (s, e) => InsertRegion();
            miGenDoc.Click += (s, e) => GenerateDocumentation();
            miOnlineHelp.Click += (s, e) => OpenOnlineHelp();
            miAddFileToProject.Click += (s, e) => AddFileToProject();
            miRemoveFileFromProject.Click += (s, e) => RemoveFileFromProject();
            miFindInProject.Click += (s, e) => FindInProject();
            miReplaceInProject.Click += (s, e) => ReplaceInProject();
            miToggleComment.Click += (s, e) => ToggleComment();
            // 不读 miWordWrap.IsChecked：它依赖 WPF 点击时的自动翻转，程序化触发（快捷键/工具条）会读到旧值
            miWordWrap.Click += (s, e) => ToggleWordWrap();
            miZoomIn.Click += (s, e) => ZoomEditor(1);
            miZoomOut.Click += (s, e) => ZoomEditor(-1);
            miZoomReset.Click += (s, e) => ZoomEditor(0);
            miMoveLineUp.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.MoveLinesUp(); } };
            miMoveLineDown.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.MoveLinesDown(); } };
            miDuplicateLine.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.DuplicateLines(); } };
            miDeleteLine.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.DeleteLines(); } };
            miSelectLine.Click += (s, e) => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.SelectCurrentLine(); } };
            miBuildVlx.Click += (s, e) => BuildVlx();
            WireCppMenu();
            RegisterCppCommands();
            miFoldAll.Click += (s, e) => FoldAll();
            miUnfoldAll.Click += (s, e) => UnfoldAll();
            miToggleBookmark.Click += (s, e) => ToggleBookmark();
            miNextBookmark.Click += (s, e) => GotoBookmark(true);
            miPrevBookmark.Click += (s, e) => GotoBookmark(false);
            miInsertLineBelow.Click += (s, e) => InsertLineBelow();
            // 注意：这里绝对不能给 miRecent 挂 Click → ShowRecent()。
            // miRecent 是有子项的菜单，点它本来就会展开列表；再挂 Click 的后果是
            // "点开最近文件，先弹一个选择器对话框"，子菜单等于被埋掉了。
            // 需要搜索式入口时走子菜单末尾的「更多（可搜索）...」。
            // 每次展开子菜单都重建：打开文件后不必重启就能在菜单里看到最新记录
            miRecent.SubmenuOpened += (s, e) => RefreshRecentMenu();
            miReindex.Click += (s, e) => RebuildIndexFromProject();

            miOpenInCad.Click += (s, e) => OpenInCad();
            miEval.Click += (s, e) => EvalSelection();
            miAddWatch.Click += (s, e) => AddWatch();
            miClearWatch.Click += (s, e) => { _watch.Clear(); RefreshWatchList(); };

            miCommandPalette.Click += (s, e) => ShowQuickAccess(">");
            miQuickOpen.Click += (s, e) => QuickOpen();
            miOutline.Click += (s, e) => ShowOutlinePicker();
            miFunctionLibrary.Click += (s, e) => ShowFunctionLibrary();
            miSnippets.Click += (s, e) => ShowSnippetPicker();

            miThemeDark.Click += (s, e) => ApplyThemeByName("Dark+ (内置)");
            miThemeLight.Click += (s, e) => ApplyThemeByName("Light+ (内置)");
            miThemeImport.Click += (s, e) => ImportTheme();
            miThemeFolder.Click += (s, e) => OpenThemeFolder();

            miExtensions.Click += (s, e) => ShowExtensions();
            miReloadExtensions.Click += (s, e) => ReloadExtensions(true);
            miExtensionCommands.Click += (s, e) => ShowExtensionCommands();
            miExtensionFolder.Click += (s, e) => OpenExtensionFolder();

            // ---- 工具菜单 ----
            miObfuscation.Click += (s, e) => ShowObfuscation();
            if (miNxApi != null) miNxApi.Click += (s, e) => QueryNxOpenApi();
            if (miGeometry != null) miGeometry.Click += (s, e) => ShowGeometryCalculator();
            if (miOpenDclCheck != null) miOpenDclCheck.Click += (s, e) => CheckOpenDclTiles();
            if (miFdclPack != null) miFdclPack.Click += (s, e) => ShowFdclPack();
            if (miProjectDebugPlan != null) miProjectDebugPlan.Click += (s, e) => ShowProjectDebugPlan();
            if (miWiringAudit != null) miWiringAudit.Click += (s, e) => RunWiringAuditFromMenu();
            if (miComponentHub != null) miComponentHub.Click += (s, e) => ShowComponentTools();
            if (miInteractive != null) miInteractive.Click += (s, e) => ShowInteractiveWindow();

            // ---- 帮助菜单 ----
            if (miPerfReport != null) miPerfReport.Click += (s, e) => ShowPerformanceReport();
            if (miIssueReporter != null) miIssueReporter.Click += (s, e) => ShowIssueReporter();

            // ---- 构建菜单：编译型 LISP 扫描 / 加载顺序 ----
            if (miScanCompiledLisp != null) miScanCompiledLisp.Click += (s, e) => ScanCompiledLisp();
            if (miLispLoadOrder != null) miLispLoadOrder.Click += (s, e) => ShowLispLoadOrder();
            miAiDiscovery.Click += (s, e) => ShowAiDiscovery();
            miExtensionManager.Click += (s, e) => ShowExtensionManager();
            miExtensionManager2.Click += (s, e) => ShowExtensionManager();
            miOpenSettingsFolder.Click += (s, e) => OpenSettingsFolder();
            miOpenLogFolder.Click += (s, e) => OpenFolderInExplorer(IdePaths.LogDir, "日志目录");

            // ---- AutoCAD 连接 ----
            miCadLoad.Click += (s, e) => LoadToCad();
            miCadCheck.Click += (s, e) => CheckCadConnection();
            miCadLaunch.Click += (s, e) => LaunchCadAndConnect();
            miCadAutoLoad.Click += (s, e) => RegisterCadAutoLoad();
            miCadNetload.Click += (s, e) => CopyNetloadCommand();

            miLispGrammarBuiltin.Click += (s, e) => SetLispGrammarSource(false);
            miLispGrammarExtension.Click += (s, e) => SetLispGrammarSource(true);

            miCloseProject.Click += (s, e) => CloseProject();
            // 菜单展开时再刷新，避免"打开工程后菜单里还是旧的"
            miOpenProjects.SubmenuOpened += (s, e) => RefreshOpenProjectMenu();
            miBreakOnError.Click += (s, e) =>
            {
                _lispDebug.BreakOnError = miBreakOnError.IsChecked;
                _settings.BreakOnError = miBreakOnError.IsChecked;
                _settings.Save();
                SetStatus("出错时中断：" + (miBreakOnError.IsChecked ? "开" : "关"));
            };
            miAttach.Click += (s, e) => ShowAttachHelp();

            miUserGuide.Click += (s, e) => ShowUserGuide();
            miShortcuts.Click += (s, e) => ShowShortcuts();
            btnPalette.Click += (s, e) => ShowQuickAccess(">");
            miZenMode.Click += (s, e) => ToggleZenMode();
            miToggleBottomPanel.Click += (s, e) => ToggleBottomPanel();

            miDclDesigner.Click += (s, e) => OpenDclDesignerForCurrent();
            miDclPreview.Click += (s, e) => OpenDclPreviewForCurrent();
            miDclExtract.Click += (s, e) => ExtractEmbeddedDcl();
            miFdclDesigner.Click += (s, e) => OpenFdclDesignerForCurrent();
            miDlxDesigner.Click += (s, e) => OpenDlxDesignerForCurrent();
            miNewFromTemplate.Click += (s, e) => OpenDevTemplatePicker();
            btnDclPreview.Click += (s, e) => OpenDclPreviewForCurrent();
            btnDclDesigner.Click += (s, e) => OpenDclDesignerForCurrent();
            btnFdclDesigner.Click += (s, e) => OpenFdclDesignerForCurrent();

            miAiChat.Click += (s, e) => OpenAiAssistant();
            miAiAsk.Click += (s, e) => AskAiWithSelection();
            miAiExplain.Click += (s, e) => AskAiInline("explain");
            miAiRewrite.Click += (s, e) => AskAiInline("rewrite");
            miAiComment.Click += (s, e) => AskAiInline("comment");
            miAiSettings.Click += (s, e) => ShowAiSettings();
            miMcpHelp.Click += (s, e) => ShowMcpHelp();
            miLspHelp.Click += (s, e) => ShowLspHelp();
            miApiHelp.Click += (s, e) => ShowApiHelp();
            miAiDocs.Click += (s, e) => OpenAiDocs();
            btnAi.Click += (s, e) => OpenAiAssistant();

            miGitPanel.Click += (s, e) => OpenGitPanel();
            miGitStageFile.Click += (s, e) => StageCurrentFile();
            miGitFileHistory.Click += (s, e) => ShowCurrentFileHistory();
            miGitBlame.Click += (s, e) => ShowCurrentFileBlame();
            miGitRefresh.Click += (s, e) => RefreshGitStatus();
            miSkills.Click += (s, e) => ShowSkillsPicker();

            editorTabs.SelectionChanged += (s, e) => { RefreshOutline(); UpdateEditorStatus(); UpdateTargetStatus(); };

            // 面板分页记住用户停在哪一页（下次启动还原，VS Code 也是如此）
            if (bottomTabs != null) { bottomTabs.SelectionChanged += (s, e) => OnPanelTabChanged(); }

            AttachOutlineContextMenu();
            AttachPanelContextMenus();
            RefreshWatchList();
        }

        /// <summary>启动时初始化主题与扩展（由构造函数调用，此时窗口已构造完）。</summary>
        private void InitializeFeatures()
        {
            // 先读用户偏好：主题、面板分页、最近文件都从这里恢复，
            // 否则每次启动都会被硬编码的浅色覆盖，用户切深色等于白切。
            _settings = UI.Wpf.IdeSettings.Load();

            _themeManager = ThemeManager.Instance ?? new ThemeManager();
            _themeManager.Applied += theme =>
            {
                foreach (CodeEditor editor in _editors.Keys.ToList())
                {
                    editor.RefreshHighlighting();
                }
                SetStatus("主题: " + theme.Name);
            };
            _extensions = new VsCodeExtensionHost();
            ReloadExtensions(false);
            // 用户导入的主题（<程序目录>\themes、%USERPROFILE%\.freepress\themes）
            // 必须在 ApplyThemeByName 之前注册，否则重启后"上次用的自定义主题"找不到，
            // 会被静默退回内置浅色 —— 这正是"主题设置没保存"的主因。
            LoadUserThemes();
            RestoreRecentLists();
            ApplyThemeByName(_settings.Theme);
            ApplyPersistedEditorOptions();
            RestorePanelTabs();
            RefreshRecentMenu();
            WireAiBridge();

            // 编辑器只负责"写回格式化结果"，具体缩进规则在 LispEditorServices 里。
            // 从这里注入，编辑器就不用反向引用 UI 层（避免循环依赖）。
            CodeEditor.LispFormatter = text =>
            {
                string error;
                string formatted = LispEditorServices.FormatStyled(text, false, out error);
                return error != null ? null : formatted;
            };

            // CAD 连接状态：启动即探测一次，之后每 3 秒刷（只读一个心跳文件，开销可忽略）。
            // 状态栏必须能反映真实情况，否则用户又会被"提示成功但没生效"骗一次。
            RefreshCadStatus();
            var cadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            cadTimer.Tick += (s, e) => RefreshCadStatus();
            cadTimer.Start();

            // VS Code 风格 QuickAccess：注册命令面板和文件快速打开 Provider
            InitializeQuickAccess();

            // VS Code 风格通知服务：Toast 容器挂在主窗口右下角
            NotificationService.Instance.OnNotify = (level, message) =>
            {
                // 简化：将通知转发到状态栏
                try { System.Diagnostics.Debug.WriteLine($"[{level}] {message}"); } catch { }
            };

            // VS Code 风格本地历史：启动自动快照定时器
            _localHistory = LocalHistoryService.Instance;

            // 工程目录结构监听：外部新建/删除/改名后树不再一直是旧的。
            // 回调用 Dispatcher 切回 UI 线程（定时器在工作线程上触发）。
            _projectWatcher = new ProjectWatcher();
            _projectWatcher.Changed += path =>
            {
                Dispatcher.BeginInvoke(new Action(() => OnProjectDirectoryChanged(path)),
                    System.Windows.Threading.DispatcherPriority.Background);
            };

            // 恢复上次的工作区（已打开的工程集合）。命令行直接给了工程时不覆盖。
            if (!HasStartupProjectArgument())
            {
                Dispatcher.BeginInvoke(new Action(RestoreWorkspace),
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
        }

        /// <summary>命令行是否已经指定了要打开的工程（--selftest 等自测模式也不恢复）。</summary>
        private static bool HasStartupProjectArgument()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                foreach (string arg in args)
                {
                    if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (File.Exists(arg) || Directory.Exists(arg))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>恢复上次关闭时的工程集合；失效路径自动跳过。</summary>
        private void RestoreWorkspace()
        {
            try
            {
                if (_activeProjectPath != null || _openProjects.Count > 0)
                {
                    return;
                }
                List<string> saved = _settings.OpenProjects ?? new List<string>();
                string active = _settings.ActiveProject;
                int restored = 0;
                foreach (string path in saved)
                {
                    if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
                    {
                        continue;
                    }
                    OpenProject(path);
                    restored++;
                }
                if (restored > 0)
                {
                    Log("已恢复上次工作区：" + restored + " 个工程。");
                    if (!string.IsNullOrEmpty(active) && File.Exists(active) || (!string.IsNullOrEmpty(active) && Directory.Exists(active)))
                    {
                        IdeProjectInfo info = _openProjects.FirstOrDefault(p =>
                            string.Equals(p.Path, active, StringComparison.OrdinalIgnoreCase));
                        if (info != null)
                        {
                            SwitchProject(info);
                        }
                    }
                    SetStatus("已恢复工作区（" + restored + " 个工程）");
                }
            }
            catch (Exception ex)
            {
                Log("恢复工作区失败（不影响使用）：" + ex.Message);
            }
        }

        /// <summary>工程调试方案：按工程类型给出宿主、构建、加载命令和 FDCL 联动步骤。</summary>
        private void ShowProjectDebugPlan()
        {
            string target = EffectiveProjectFile();
            if (string.IsNullOrEmpty(target))
            {
                target = _activeProjectPath;
            }
            if (string.IsNullOrEmpty(target))
            {
                MessageBox.Show("先打开一个工程（.prj / .csproj / .vcxproj），再生成调试方案。",
                    "工程调试", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string root = _project != null && !string.IsNullOrEmpty(_project.RootDirectory)
                ? _project.RootDirectory
                : (Directory.Exists(target) ? target : Path.GetDirectoryName(target));
            ProjectProperties props = ProjectProperties.Load(root);
            DebugProjectPlan plan = ProjectDebugPlanner.Plan(target, props);
            Log("调试方案：" + plan.Kind + " / 宿主 " + (string.IsNullOrEmpty(plan.HostName) ? "未找到" : plan.HostName)
                + " / 命令 " + plan.LoadCommands.Count + " 条");
            var window = new ProjectDebugWindow(plan, Build, Log) { Owner = this };
            window.ShowDialog();
        }

        /// <summary>FDCL 打包：当前 .fdcl/.fdb → 二进制（可加密）或内嵌 LSP。</summary>
        private void ShowFdclPack()
        {
            string path = null;
            CodeEditor editor = CurrentEditor();
            if (editor != null && !string.IsNullOrEmpty(editor.FilePath))
            {
                string ext = Path.GetExtension(editor.FilePath).ToLowerInvariant();
                if (ext == ".fdcl" || ext == ".fdb") path = editor.FilePath;
            }
            if (string.IsNullOrEmpty(path) && _project != null)
            {
                ProjectProperties props = ProjectProperties.Load(_project.RootDirectory);
                if (!string.IsNullOrEmpty(props.DebugFdclPath))
                {
                    path = Path.IsPathRooted(props.DebugFdclPath)
                        ? props.DebugFdclPath
                        : Path.Combine(_project.RootDirectory ?? string.Empty, props.DebugFdclPath);
                }
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择 FDCL 文件",
                    Filter = "FDCL (*.fdcl;*.fdb)|*.fdcl;*.fdb|所有文件 (*.*)|*.*"
                };
                if (dlg.ShowDialog(this) != true) return;
                path = dlg.FileName;
            }
            new FdclPackWindow(path) { Owner = this }.ShowDialog();
        }

        /// <summary>工程体检：SDK、工具链、工程引用一次性查完，可一键修。</summary>
        private void ShowProjectPreflight()
        {
            if (string.IsNullOrEmpty(_activeProjectPath))
            {
                MessageBox.Show("先打开一个工程，再做体检。", "工程体检", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                if (_preflightWindow != null)
                {
                    _preflightWindow.Close();
                }
            }
            catch
            {
            }
            _preflightWindow = new PreflightWindow(_activeProjectPath) { Owner = this };
            _preflightWindow.Closed += (s, e) => _preflightWindow = null;
            _preflightWindow.Show();
        }

        /// <summary>把工程文件里的路径统一改成相对路径，工程可整体搬走。</summary>
        private void NormalizeProjectPaths()
        {
            string projectFile = EffectiveProjectFile();
            if (string.IsNullOrEmpty(projectFile))
            {
                MessageBox.Show("当前没有打开的工程。", "规范工程路径", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ProjectEditResult result = ProjectFileEditor.NormalizePaths(projectFile);
            Log("规范工程路径: " + result.Message);
            SetStatus(result.Message);
            if (result.Changed)
            {
                RefreshProjectTree();
            }
            if (!result.Changed)
            {
                MessageBox.Show(result.Message, "规范工程路径", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>逐个项目构建（.NET / CAD C#），输出按工程分组；C++/LISP 工程跳过并说明原因。</summary>
        private async void BuildAllOpenProjects()
        {
            if (_multiBuildBusy)
            {
                Log("已有构建在进行中。");
                return;
            }
            List<IdeProjectInfo> targets = _openProjects
                .Where(p => !string.IsNullOrEmpty(p.CsprojPath) && File.Exists(p.CsprojPath))
                .ToList();
            if (targets.Count == 0)
            {
                MessageBox.Show("没有可构建的 .NET / CAD 工程。\n\n（C++ 工程请用「构建」按钮；GRIP/DCL 工程走目录脚本。）",
                    "构建全部", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _multiBuildBusy = true;
            buildOutput.Items.Clear();
            bottomTabs.SelectedIndex = 0;
            int success = 0;
            int failed = 0;
            try
            {
                Log("构建全部：共 " + targets.Count + " 个工程。");
                foreach (IdeProjectInfo info in targets)
                {
                    string csproj = info.CsprojPath;
                    ProjectProperties props = ProjectProperties.Load(info.Path);
                    string config = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";
                    List<CadBuildStep> steps = CadBuildPlanner.IsCadCsproj(csproj)
                        ? CadBuildPlanner.Plan(csproj, props)
                        : new List<CadBuildStep>();
                    if (steps.Count == 0)
                    {
                        steps.Add(new CadBuildStep { Version = string.Empty, Arguments = string.Empty });
                    }

                    buildOutput.Items.Add("=== " + info.Name + "（" + info.KindText + "） ===");
                    Log("=== " + info.Name + " ===");
                    bool projectFailed = false;
                    foreach (CadBuildStep step in steps)
                    {
                        string args = "build \"" + csproj + "\" -c " + config + " "
                            + CadBuildPlanner.MergeArguments(step, props.ExtraBuildArgs);
                        if (!string.IsNullOrEmpty(step.Version))
                        {
                            buildOutput.Items.Add("--- AutoCAD " + step.Version + " ---");
                        }
                        int exit = await BuildService.RunAsync("dotnet", args,
                            Path.GetDirectoryName(csproj), line =>
                            {
                                FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(line,
                                    FreePressIde.Diagnostics.DiagnosticLanguages.CSharp,
                                    FreePressIde.Diagnostics.DiagnosticLanguages.DetectHost(csproj),
                                    "构建", csproj);
                                SafeUi(() =>
                                {
                                    BuildIssue issue = BuildService.ParseLine(line);
                                    buildOutput.Items.Add(issue != null
                                        ? issue.IsError ? "❌ " + line : "⚠ " + line
                                        : line);
                                });
                            });
                        if (exit != 0)
                        {
                            projectFailed = true;
                            buildOutput.Items.Add("✘ 构建失败（退出码 " + exit + "）");
                        }
                    }
                    if (projectFailed)
                    {
                        failed++;
                    }
                    else
                    {
                        success++;
                        buildOutput.Items.Add("✔ 构建成功");
                    }
                }
                SetStatus("构建全部完成：" + success + " 成功 / " + failed + " 失败");
                Log("构建全部结束：" + success + " 成功 / " + failed + " 失败。");
            }
            catch (Exception ex)
            {
                Log("构建全部异常: " + ex.Message);
                SetStatus("构建全部失败：" + ex.Message);
            }
            finally
            {
                _multiBuildBusy = false;
            }
        }

        /// <summary>把当前已打开工程与活动工程写回设置，供下次启动恢复。</summary>
        private void PersistWorkspace()
        {
            try
            {
                if (_settings == null)
                {
                    return;
                }
                _settings.OpenProjects = _openProjects
                    .Select(p => p.Path)
                    .Where(p => !string.IsNullOrEmpty(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                _settings.ActiveProject = _activeProjectPath;
                _settings.Save();
            }
            catch
            {
            }
        }

        /// <summary>工程目录出现新增/删除/改名：刷新树，但不打断正在进行的构建。</summary>
        private void OnProjectDirectoryChanged(string path)
        {
            try
            {
                if (_multiBuildBusy || (_buildProcess != null && !_buildProcess.HasExited))
                {
                    return;
                }
                string name = Path.GetFileName(path);
                Log("检测到工程目录变化：" + name + "，正在刷新工程树…");
                RefreshProjectTree();
                SetStatus("工程目录已变化：" + name);
            }
            catch
            {
            }
        }

        /// <summary>切换到某个已打开的工程（供工作区恢复用，不弹任何对话框）。</summary>
        private void SwitchProject(IdeProjectInfo info)
        {
            if (info == null)
            {
                return;
            }
            string error;
            ProjectNode root = ProjectLoader.Open(info.Path, out error);
            if (root == null)
            {
                return;
            }
            _activeProjectPath = info.Path;
            _project = info;
            RegisterOpenProject(info);
            PopulateTree(root);
            UpdateProjectStatus();
            RefreshOpenProjectMenu();
            WatchProjectDirectory(info.RootDirectory);
        }

        private void WatchProjectDirectory(string root)
        {
            try
            {
                if (_projectWatcher == null)
                {
                    return;
                }
                if (string.IsNullOrEmpty(root))
                {
                    _projectWatcher.Stop();
                    return;
                }
                _projectWatcher.Watch(root);
            }
            catch
            {
            }
        }

        /// <summary>
        /// 初始化 QuickAccess 注册表：注册命令面板和文件快速打开 Provider。
        /// 对应 VS Code 的 QuickAccessStandaloneActions。
        /// </summary>
        private void InitializeQuickAccess()
        {
            var registry = QuickAccessRegistry.Instance;

            // 注册命令面板 Provider（">" 前缀）
            registry.RegisterProvider(new CommandPaletteProvider());

            // 注册文件快速打开 Provider（无前缀）
            registry.RegisterProvider(new FileQuickOpenProvider(
                getOpenFiles: () =>
                {
                    var list = new List<string>();
                    foreach (var ed in _editors.Keys)
                    {
                        if (!string.IsNullOrEmpty(ed.FilePath))
                            list.Add(ed.FilePath);
                    }
                    return list;
                },
                getProjectFiles: CollectProjectFiles));
        }

        /// <summary>显示 QuickAccess 弹窗（VS Code 风格统一入口）。</summary>
        private void ShowQuickAccess(string initialInput = "")
        {
            var win = new QuickAccessWindow { Owner = this };
            win.OnItemSelected += item =>
            {
                // 根据 Data 类型处理
                if (item.Data is IdeCommand cmd)
                {
                    Log("执行命令: " + cmd.DisplayPath);
                    cmd.Execute();
                }
                else if (item.Data is string filePath)
                {
                    OpenEditor(filePath);
                }
            };
            if (!string.IsNullOrEmpty(initialInput))
                win.SetInput(initialInput);
            win.Show();
        }

        /// <summary>
        /// 扫描并注册用户主题目录里的 *.json / *.jsonc。
        /// 目录：&lt;程序目录&gt;\themes 与 %USERPROFILE%\.freepress\themes。
        /// 单个文件解析失败只跳过它，不影响启动。
        /// </summary>
        private void LoadUserThemes()
        {
            if (_themeManager == null)
            {
                return;
            }
            string[] folders =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes"),
                Path.Combine(UI.Wpf.IdeSettings.ConfigDirectory, "themes")
            };
            int loaded = 0;
            foreach (string folder in folders)
            {
                try
                {
                    if (!Directory.Exists(folder))
                    {
                        continue;
                    }
                    foreach (string file in Directory.GetFiles(folder, "*.json*"))
                    {
                        try
                        {
                            Themes.VsCodeTheme theme = Themes.VsCodeTheme.Load(file);
                            if (theme != null && !string.IsNullOrEmpty(theme.Name))
                            {
                                _themeManager.Register(theme);
                                loaded++;
                            }
                        }
                        catch (Exception ex)
                        {
                            Log("主题加载失败 " + Path.GetFileName(file) + ": " + ex.Message);
                        }
                    }
                }
                catch
                {
                }
            }
            if (loaded > 0)
            {
                Log("已加载 " + loaded + " 个用户主题。");
            }
        }

        /// <summary>把 ini 里保存的最近文件/工程灌回内存列表。</summary>
        private void RestoreRecentLists()
        {
            _recentProjects.Clear();
            _recentProjects.AddRange(_settings.RecentProjects.Where(p => !string.IsNullOrEmpty(p)));
            _recentFiles.Clear();
            _recentFiles.AddRange(_settings.RecentFiles.Where(p => !string.IsNullOrEmpty(p)));
        }

        /// <summary>恢复自动换行 / 字号 / 断点开关 / 语法来源（Alt+Z、Ctrl+= 改过的值下次启动仍然生效）。</summary>
        private void ApplyPersistedEditorOptions()
        {
            foreach (CodeEditor editor in _editors.Keys)
            {
                editor.WordWrap = _settings.WordWrap;
                if (_settings.FontSize > 0)
                {
                    editor.FontSize = _settings.FontSize;
                }
            }
            if (miWordWrap != null)
            {
                miWordWrap.IsChecked = _settings.WordWrap;
            }
            if (miBreakOnError != null)
            {
                miBreakOnError.IsChecked = _settings.BreakOnError;
            }
            _lispDebug.BreakOnError = _settings.BreakOnError;

            // 语法来源：启动时只恢复状态，不弹"扩展不可用"的提示框。
            // 若上次选的扩展这次找不到了，静默退回内置并在日志里说明，比开机弹窗友好。
            bool wantExtension = _settings.ExtensionGrammar;
            if (wantExtension && _extensions != null
                && _extensions.GetGrammarHighlighting(".lsp", "autolisp", ScopeColorOf) == null)
            {
                wantExtension = false;
                Log("上次选的 AutoCAD 扩展语法这次不可用，已退回内置高亮。");
            }
            CodeEditor.PreferExtensionGrammar = wantExtension;
            if (miLispGrammarExtension != null) { miLispGrammarExtension.IsChecked = wantExtension; }
            if (miLispGrammarBuiltin != null) { miLispGrammarBuiltin.IsChecked = !wantExtension; }
        }

        private void RestorePanelTabs()
        {
            try
            {
                if (_settings.LeftPanelTab >= 0)
                {
                    ShowLeftPanel(_settings.LeftPanelTab);
                }
                if (bottomTabs != null && _settings.BottomPanelTab >= 0
                    && _settings.BottomPanelTab < bottomTabs.Items.Count)
                {
                    bottomTabs.SelectedIndex = _settings.BottomPanelTab;
                }
            }
            catch
            {
                // 分页索引越界（比如以后改了 Tab 数量）就当没存过
            }
        }

        // ------------------------------------------------------------------
        // 偏好持久化
        // ------------------------------------------------------------------

        /// <summary>记一条最近打开的文件并写盘。</summary>
        private void RememberFile(string path)
        {
            if (UI.Wpf.IdeSettings.Touch(_recentFiles, path))
            {
                _settings.RecentFiles = new List<string>(_recentFiles);
                _settings.Save();
                RefreshRecentMenuSoon();
            }
        }

        /// <summary>记一条最近打开的工程并写盘。</summary>
        private void RememberProject(string path)
        {
            if (UI.Wpf.IdeSettings.Touch(_recentProjects, path))
            {
                _settings.RecentProjects = new List<string>(_recentProjects);
                _settings.Save();
                RefreshRecentMenuSoon();
            }
        }

        /// <summary>
        /// 延后到下一轮消息循环再重建最近菜单。
        /// 直接在当前点击处理里改 MenuItem.Items 会因为"菜单还在展开"抛
        /// InvalidOperationException（尤其是点了最近项之后又触发 RememberProject）。
        /// </summary>
        private void RefreshRecentMenuSoon()
        {
            Dispatcher.BeginInvoke(new Action(RefreshRecentMenu), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>面板分页变了就记下来（左侧树/大纲、下方输出/调试）。</summary>
        private void OnPanelTabChanged()
        {
            try
            {
                int bottom = bottomTabs != null ? bottomTabs.SelectedIndex : -1;
                if (bottom == _settings.BottomPanelTab)
                {
                    return;
                }
                if (bottom >= 0) { _settings.BottomPanelTab = bottom; }
                _settings.Save();
            }
            catch
            {
                // 记不住分页不是大问题，别影响交互
            }
        }

        /// <summary>
        /// 关窗时再存一次全部偏好。主题/面板分页本来都是"改了立刻存"，
        /// 但用户可能在存盘前后强杀进程、或者某项写盘失败过；这一道兜底成本极低。
        /// </summary>
        public void SavePreferencesNow()
        {
            try
            {
                _settings.RecentFiles = new List<string>(_recentFiles);
                _settings.RecentProjects = new List<string>(_recentProjects);
                _settings.OpenProjects = _openProjects.Select(p => p.Path)
                    .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                _settings.ActiveProject = _activeProjectPath ?? string.Empty;
                if (bottomTabs != null && bottomTabs.SelectedIndex >= 0)
                {
                    _settings.BottomPanelTab = bottomTabs.SelectedIndex;
                }
                if (_themeManager != null && _themeManager.Current != null)
                {
                    _settings.Theme = _themeManager.Current.Name;
                }
                _settings.Save();
            }
            catch
            {
            }
        }

        /// <summary>
        /// 把 IDE 的 GUI 能力交给工具层：AI 面板里模型调 ide_open_in_ide / ide_insert_text
        /// 时，实际操作的就是这里的编辑器。MCP/CLI 进程里这些委托为空，工具会返回说明而不是崩。
        /// </summary>
        private void WireAiBridge()
        {
            Ai.IdeToolRegistry.WorkspaceRoot = @"D:\FreePress";
            Ai.IdeToolRegistry.GetActiveFile = () =>
            {
                CodeEditor editor = CurrentEditor();
                return editor != null ? editor.FilePath : null;
            };
            Ai.IdeToolRegistry.GetSelection = () =>
            {
                CodeEditor editor = CurrentEditor();
                return editor != null ? editor.SelectedText : string.Empty;
            };
            // AI / MCP 改动工程文件后，界面上的树要跟着变
            Ai.IdeToolRegistry.ProjectFilesChanged = projectFile =>
            {
                SafeUi(() =>
                {
                    Log("AI 修改了工程文件：" + projectFile);
                    RefreshProjectTree();
                });
            };
            Ai.IdeToolRegistry.OpenFileInIde = path =>
            {
                try
                {
                    if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    {
                        return false;
                    }
                    OpenEditor(path);
                    return true;
                }
                catch
                {
                    return false;
                }
            };
            Ai.IdeToolRegistry.InsertIntoEditor = text =>
            {
                SafeUi(() =>
                {
                    CodeEditor editor = CurrentEditor();
                    if (editor == null)
                    {
                        return;
                    }
                    int offset = editor.CaretOffset;
                    editor.Document.Insert(offset, text ?? string.Empty);
                    editor.CaretOffset = offset + (text ?? string.Empty).Length;
                    editor.Focus();
                });
            };
        }

        private void RegisterCommands()
        {
            var registry = CommandRegistry.Instance;
            registry.RegisterRange(new[]
            {
                Cmd("file.new", "新建文件", "文件", "Ctrl+N", NewFile),
                Cmd("file.open", "打开文件", "文件", "Ctrl+O", OpenFileDialog),
                Cmd("file.save", "保存", "文件", "Ctrl+S", SaveCurrent),
                Cmd("file.saveAll", "保存全部", "文件", "Ctrl+Shift+S", SaveAll),
                Cmd("file.saveAs", "另存为", "文件", null, SaveCurrentAs),
                Cmd("file.closeTab", "关闭当前标签页", "文件", "Ctrl+W", CloseCurrentTab),
                Cmd("project.open", "打开解决方案/工程", "工程", null, OpenProjectDialog),
                Cmd("project.openFolder", "打开文件夹", "工程", null, OpenFolderDialog),
                Cmd("project.newCSharp", "新建 C# 工程", "工程", null, NewProjectDialog),
                Cmd("project.newLisp", "新建 LISP 工程", "工程", null, NewLispProjectDialog),
                Cmd("project.newFromTemplate", "从 CAD / UG 模板新建工程", "工程", null, OpenDevTemplatePicker),
                Cmd("project.props", "工程属性", "工程", null, ShowProjectProperties),
                Cmd("project.refresh", "刷新工程树", "工程", null, RefreshProjectTree),
                Cmd("project.close", "关闭工程", "工程", null, CloseProject),
                Cmd("project.reindex", "重建符号索引", "工程", null, RebuildIndexFromProject),
                Cmd("project.debugPlan", "工程调试方案（CAD / UG 联动 + FDCL）", "调试", null, ShowProjectDebugPlan),
                Cmd("project.preflight", "工程体检（SDK / 引用 / 工具链）", "工程", null, ShowProjectPreflight),
                Cmd("project.normalizePaths", "规范工程文件路径（相对路径）", "工程", null, NormalizeProjectPaths),
                Cmd("project.buildAll", "构建全部已打开的 .NET / CAD 工程", "工程", null, BuildAllOpenProjects),
                Cmd("fdcl.pack", "FDCL 打包（二进制 / 加密 / 内嵌 LSP）", "FDCL", null, ShowFdclPack),
                Cmd("build.build", "构建 / 检查", "构建", "Ctrl+B", Build),
                Cmd("build.run", "运行", "构建", "Ctrl+F5", Run),
                Cmd("build.openInCad", "在 CAD 中打开当前文件", "构建", null, OpenInCad),
                Cmd("debug.start", "开始调试 / 继续", "调试", "F5", StartOrContinueDebug),
                Cmd("debug.step", "步过", "调试", "F10", StepDebug),
                Cmd("debug.stepIn", "步入", "调试", "F11", StepInDebug),
                Cmd("debug.stepOut", "步出", "调试", "Shift+F11", StepOutDebug),
                Cmd("debug.stop", "停止调试", "调试", "Shift+F5", StopDebug),
                Cmd("debug.toggleBreakpoint", "切换断点", "调试", "F9", ToggleBreakpoint),
                Cmd("debug.editBreakpoint", "编辑断点条件", "调试", null, EditBreakpoint),
                Cmd("debug.breakOnError", "出错时中断（开关）", "调试", null,
                    () => { miBreakOnError.IsChecked = !miBreakOnError.IsChecked; _lispDebug.BreakOnError = miBreakOnError.IsChecked; SetStatus("出错时中断：" + (miBreakOnError.IsChecked ? "开" : "关")); }),
                Cmd("debug.attach", "附加到 AutoCAD（说明）", "调试", null, ShowAttachHelp),
                Cmd("debug.pluginHost", "以 CAD/NX 为宿主调试插件（net48 类库）", "调试", null, StartPluginDebugFromMenu),
                Cmd("debug.eval", "求值选中 / 当前行", "调试", "Ctrl+Enter", EvalSelection),
                Cmd("debug.addWatch", "添加监视", "调试", null, AddWatch),
                Cmd("debug.cadDebug", "在 CAD 中调试运行（断点生效）", "调试", "Ctrl+Shift+F5", DebugLispInCad),
                Cmd("errors.show", "查看运行期错误", "调试", null, ShowRuntimeIssues),
                Cmd("diagnostics.center", "诊断中心（全语言 / 全宿主）", "调试", null, ShowDiagnosticCenter),
                Cmd("errors.copy", "复制运行期错误详情", "调试", null, CopySelectedRuntimeIssue),
                Cmd("errors.clear", "清除运行期错误", "调试", null, ClearRuntimeIssues),
                Cmd("edit.undo", "撤销", "编辑", "Ctrl+Z", () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.Undo(); }),
                Cmd("edit.redo", "重做", "编辑", "Ctrl+Y", () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.Redo(); }),
                Cmd("edit.find", "查找 / 替换", "编辑", "Ctrl+F", () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.OpenSearch(); }),
                Cmd("edit.format", "格式化文档（窄风格）", "编辑", "Shift+Alt+F", () => FormatDocument(false)),
                Cmd("edit.formatWide", "格式化文档（宽风格）", "编辑", null, () => FormatDocument(true)),
                Cmd("edit.insertRegion", "插入代码区域 (#region)", "编辑", null, InsertRegion),
                Cmd("edit.genDoc", "为函数生成文档注释", "编辑", null, GenerateDocumentation),
                Cmd("edit.onlineHelp", "在线帮助（当前符号）", "编辑", null, OpenOnlineHelp),
                Cmd("project.addFile", "添加当前文件到工程", "工程", null, AddFileToProject),
                Cmd("project.removeFile", "从工程移除当前文件", "工程", null, RemoveFileFromProject),
                Cmd("project.findInProject", "在工程中查找", "工程", null, FindInProject),
                Cmd("project.replaceInProject", "在工程中替换", "工程", null, ReplaceInProject),
                Cmd("edit.toggleComment", "切换行注释", "编辑", "Ctrl+/", ToggleComment),
                Cmd("edit.matchBracket", "跳到配对括号", "编辑", "Ctrl+Shift+\\", JumpToMatchingBracket),
                Cmd("edit.toggleBookmark", "切换书签", "编辑", "Ctrl+F2", ToggleBookmark),
                Cmd("edit.nextBookmark", "下一个书签", "编辑", "Shift+F2", () => GotoBookmark(true)),
                Cmd("edit.prevBookmark", "上一个书签", "编辑", "Ctrl+Shift+F2", () => GotoBookmark(false)),
                Cmd("edit.insertLineBelow", "在下方插入一行", "编辑", "Ctrl+Shift+Enter", InsertLineBelow),
                Cmd("edit.indent", "选区缩进", "编辑", null, () => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.IndentSelection(false); } }),
                Cmd("edit.outdent", "选区反缩进", "编辑", null, () => { CodeEditor ed = CurrentEditor(); if (ed != null) { ed.IndentSelection(true); } }),
                Cmd("edit.renameInDocument", "文档内重命名当前符号", "编辑", null, RenameSymbolInDocument),
                Cmd("edit.extendSelection", "按括号扩大选区", "编辑", null, () => ExtendSelection(false)),
                Cmd("edit.shrinkSelection", "按括号收缩选区", "编辑", null, () => ExtendSelection(true)),
                Cmd("build.vlx", "编译为 VLX（AutoLISP）", "构建", "Ctrl+Shift+B", BuildVlx),
                Cmd("cad.load", "加载到 CAD（选版本 / 自动 NETLOAD）", "运行", "Ctrl+Alt+F5", LoadToCad),
                Cmd("build.vlx.vlforge", "编译为 VLX（VLForge 无需 CAD）", "构建", "Ctrl+Shift+Alt+B", BuildVlxWithVlForge),
                Cmd("build.fas.vlforge", "编译为 FAS（VLForge 无需 CAD）", "构建", null, BuildFasWithVlForge),
                Cmd("tools.obfuscation", "加密与混淆（.NET / AutoLISP）", "工具", null, ShowObfuscation),
                Cmd("tools.aiDiscovery", "本机 AI 软件探测与配置", "工具", null, ShowAiDiscovery),
                Cmd("tools.extensionManager", "扩展管理（启用 / 设置）", "工具", null, ShowExtensionManager),
                Cmd("tools.settingsFolder", "打开设置文件目录", "工具", null, OpenSettingsFolder),
                // ---- 实用组件接入（原来写了没人调用，现在都有入口）----
                Cmd("edit.normalizeLineTerminators", "清理异常行终止符（U+2028/U+2029/U+0085）", "编辑", null, NormalizeLineTerminators),
            Cmd("edit.localHistory", "本地历史…（保存时自动记录的快照）", "编辑", null, ShowLocalHistory),
                Cmd("edit.expandEmmet", "展开 Emmet 缩写（HTML / XAML）", "编辑", "Ctrl+Alt+Enter", ExpandEmmetAbbreviation),
                Cmd("edit.markdownPreview", "Markdown 预览当前文件", "编辑", "Ctrl+Shift+M", ShowMarkdownPreview),
                Cmd("view.toggleTabFocus", "切换 Tab 焦点模式", "视图", "Ctrl+M", ToggleTabFocusModeCommand),
                Cmd("tools.interactive", "表达式交互窗口", "工具", "Ctrl+Alt+I", ShowInteractiveWindow),
                Cmd("help.performanceReport", "性能报告（内存 / 线程 / 句柄）", "帮助", null, ShowPerformanceReport),
                Cmd("help.issueReporter", "报告问题…", "帮助", null, ShowIssueReporter),
            Cmd("edit.organizeUsings", "整理 using（C#）", "编辑", null, OrganizeUsings),
                Cmd("edit.implementInterface", "实现接口（生成骨架）", "编辑", null, ImplementInterfaceMembers),
                Cmd("edit.signatureHelp", "签名帮助（C#）", "编辑", "Ctrl+Shift+Space", ShowSignatureHelp),
                Cmd("build.scanCompiledLisp", "扫描编译型 LISP（.vlx/.fas）", "构建", null, ScanCompiledLisp),
                Cmd("build.lispLoadOrder", "按依赖排序 LISP 加载顺序", "构建", null, ShowLispLoadOrder),
                Cmd("project.updateIndexIncremental", "增量更新符号索引", "工程", null, UpdateLispIndexIncremental),
                Cmd("tools.nxApi", "NX Open API 查询", "工具", null, QueryNxOpenApi),
                Cmd("tools.geometry", "几何计算（距离 / 角度 / 中点）", "工具", null, ShowGeometryCalculator),
                Cmd("tools.opendclCheck", "ODCL 扩展控件检测", "工具", null, CheckOpenDclTiles),
                Cmd("tools.wiringAudit", "实用组件接入自检", "工具", null, RunWiringAuditFromMenu),
            Cmd("tools.componentHub", "组件工具台（公差/BOM/表达式/坐标/XAML 校验）", "工具", "Ctrl+Alt+U", ShowComponentTools),
                Cmd("edit.selectLine", "选中当前行", "编辑", "Ctrl+L", () =>
                {
                    CodeEditor editor = CurrentEditor();
                    if (editor != null) { editor.SelectCurrentLine(); }
                }),
                Cmd("edit.foldAll", "折叠全部", "编辑", "Ctrl+Alt+[", FoldAll),
                Cmd("edit.unfoldAll", "展开全部", "编辑", "Ctrl+Alt+]", UnfoldAll),
                Cmd("edit.wordWrap", "切换自动换行", "编辑", "Alt+Z", ToggleWordWrap),
                Cmd("edit.zoomIn", "放大字号", "编辑", "Ctrl+=", () => ZoomEditor(1)),
                Cmd("edit.zoomOut", "缩小字号", "编辑", "Ctrl+-", () => ZoomEditor(-1)),
                Cmd("edit.zoomReset", "重置字号", "编辑", "Ctrl+0", () => ZoomEditor(0)),
                Cmd("edit.moveLineUp", "上移当前行", "编辑", "Alt+↑",
                    () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.MoveLinesUp(); }),
                Cmd("edit.moveLineDown", "下移当前行", "编辑", "Alt+↓",
                    () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.MoveLinesDown(); }),
                Cmd("edit.duplicateLine", "向下复制当前行", "编辑", "Shift+Alt+↓",
                    () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.DuplicateLines(); }),
                Cmd("edit.deleteLine", "删除当前行", "编辑", "Ctrl+Shift+K",
                    () => { CodeEditor ed = CurrentEditor(); if (ed != null) ed.DeleteLines(); }),
                Cmd("view.nextTab", "下一个标签页", "视图", "Ctrl+Tab", () => CycleEditorTab(1)),
                Cmd("view.prevTab", "上一个标签页", "视图", "Ctrl+Shift+Tab", () => CycleEditorTab(-1)),
                Cmd("file.recent", "打开最近的文件 / 工程", "文件", null, ShowRecent),
                Cmd("edit.goToDefinition", "转到定义", "编辑", "F12", GoToDefinition),
                Cmd("edit.findReferences", "查找引用", "编辑", "Shift+F12", FindReferences),
                Cmd("edit.rename", "重命名符号", "编辑", "F2", RenameSymbol),
                Cmd("edit.goToLine", "转到行", "编辑", "Ctrl+G", GoToLineDialog),
                Cmd("view.palette", "命令面板", "视图", "Ctrl+Shift+P", () => ShowQuickAccess(">")),
                Cmd("view.quickOpen", "快速打开文件", "视图", "Ctrl+P", QuickOpen),
                Cmd("view.outline", "大纲", "视图", "Ctrl+Shift+O", ShowOutlinePicker),
                Cmd("view.functionLibrary", "函数库（可编辑）", "视图", "Ctrl+Alt+F", ShowFunctionLibrary),
                Cmd("view.functionLibraryPicker", "函数库（快速插入）", "视图", null, ShowFunctionLibraryPicker),
                Cmd("view.snippets", "代码片段", "视图", null, ShowSnippetPicker),
                Cmd("view.xamlPreview", "XAML 预览", "视图", null, OpenXamlPreviewForCurrent),
                Cmd("view.xamlDesigner", "XAML 设计器", "视图", null, OpenXamlDesignerForCurrent),
                Cmd("view.dclPreview", "DCL 预览（当前文件 / 内嵌）", "视图", "Ctrl+Alt+P", OpenDclPreviewForCurrent),
                Cmd("view.dclDesigner", "DCL 设计器", "视图", "Ctrl+Alt+D", OpenDclDesignerForCurrent),
                Cmd("view.dlxDesigner", "UG BlockStyler (DLX) 设计器", "视图", "Ctrl+Alt+X", OpenDlxDesignerForCurrent),
                Cmd("edit.dclExtract", "从当前 LISP 提取内嵌 DCL", "编辑", null, ExtractEmbeddedDcl),
                Cmd("ai.chat", "AI 助手面板", "AI", "Ctrl+Alt+A", OpenAiAssistant),
                Cmd("ai.askSelection", "问 AI（用当前选中内容）", "AI", null, AskAiWithSelection),
                Cmd("ai.explainSelection", "解释选中代码", "AI", "Ctrl+Alt+E", () => AskAiInline("explain")),
                Cmd("ai.rewriteSelection", "改写选中代码", "AI", null, () => AskAiInline("rewrite")),
                Cmd("ai.commentSelection", "给选中代码加注释", "AI", null, () => AskAiInline("comment")),
                Cmd("ai.settings", "AI 设置", "AI", null, ShowAiSettings),
                Cmd("ai.mcpHelp", "MCP 接入说明", "AI", null, ShowMcpHelp),
                Cmd("ai.lspHelp", "LSP 接入说明", "AI", null, ShowLspHelp),
                Cmd("ai.apiHelp", "HTTP API 接入说明", "AI", null, ShowApiHelp),
                Cmd("ai.skills", "技能（Skill）选择器", "AI", null, ShowSkillsPicker),
                Cmd("ai.inlineChat", "AI 内联编辑 (Ctrl+I)", "AI", "Ctrl+I", ShowInlineChat),
                Cmd("view.problems", "问题面板", "视图", null, ShowProblemsPanel),
                Cmd("view.terminal", "终端", "视图", "Ctrl+J", ShowTerminalPanel),
                Cmd("git.panel", "源代码管理面板", "Git", "Ctrl+Alt+G", OpenGitPanel),
                Cmd("git.stageFile", "暂存当前文件", "Git", null, StageCurrentFile),
                Cmd("git.fileHistory", "当前文件提交历史", "Git", null, ShowCurrentFileHistory),
                Cmd("git.blame", "当前文件逐行责问（blame）", "Git", null, ShowCurrentFileBlame),
                Cmd("git.refresh", "刷新 Git 状态", "Git", null, RefreshGitStatus),
                Cmd("view.themeDark", "主题：Dark+", "视图", null, () => ApplyThemeByName("Dark+ (内置)")),
                Cmd("view.themeLight", "主题：Light+", "视图", null, () => ApplyThemeByName("Light+ (内置)")),
                Cmd("view.importTheme", "从 VS Code 主题文件导入", "视图", null, ImportTheme),
                Cmd("ext.reload", "重新加载扩展", "扩展", null, () => ReloadExtensions(true)),
                Cmd("ext.list", "已加载扩展", "扩展", null, ShowExtensions),
                Cmd("ext.commands", "扩展提供的命令（仅查看）", "扩展", null, ShowExtensionCommands),
                Cmd("help.shortcuts", "快捷键一览", "帮助", null, ShowShortcuts),
                Cmd("help.about", "关于", "帮助", null, About)
            });
        }

        private static IdeCommand Cmd(string id, string title, string category, string key, Action action)
        {
            return new IdeCommand(id, title, category, key, action);
        }

        // ==================================================================
        // 命令面板 / 快速打开 / 大纲 / 片段 / 函数库
        // ==================================================================

        /// <summary>
        /// 命令面板。默认只列 **本 IDE 真正能执行** 的命令：
        /// 装了 20 多个 VS Code 扩展后，它们声明的 600 多条界面命令也会进注册表，
        /// 但那些命令依赖扩展的 Node 运行时、点了只能弹"不支持"。
        /// 全列出来会把 86 条可用的埋在 600 多条噪音里 —— 所以单独给「扩展命令」入口查看。
        /// </summary>
        private void ShowCommandPalette()
        {
            var items = CommandRegistry.Instance.All
                .Where(c => c.CanExecute && string.Equals(c.Source, "builtin", StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Category)
                .ThenBy(c => c.Title)
                .Select(c => new PickItem
                {
                    Label = c.DisplayPath,
                    Detail = c.KeyHint,
                    Tag = c,
                    Preview = "命令 ID: " + c.Id + Environment.NewLine + "来源: " + c.Source
                });
            var dlg = new ListPickerWindow("命令面板", "输入命令名，例如 格式化 / 调试 / 主题", items, true) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Selected != null)
            {
                var command = dlg.Selected.Tag as IdeCommand;
                if (command != null)
                {
                    Log("执行命令: " + command.DisplayPath);
                    command.Execute();
                }
            }
        }

        /// <summary>
        /// 扩展提供的命令清单（只读）。这些命令由扩展的 main.js 实现，本 IDE 跑不了 Node，
        /// 所以做成"能查到、知道有哪些、点了会说明原因"，而不是假装能用。
        /// </summary>
        private void ShowExtensionCommands()
        {
            var all = CommandRegistry.Instance.All
                .Where(c => !string.Equals(c.Source, "builtin", StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Source)
                .ThenBy(c => c.Title)
                .ToList();
            if (all.Count == 0)
            {
                MessageBox.Show("当前没有已加载的 VS Code 扩展命令。", "扩展命令",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var items = all.Select(c => new PickItem
            {
                Label = c.Title,
                Detail = c.Source,
                Tag = c,
                Preview = "命令 ID: " + c.Id + Environment.NewLine
                        + "来源: " + c.Source + Environment.NewLine
                        + "说明: 该命令由扩展的 Node 代码实现，本 IDE 无法直接执行；"
                        + "扩展声明的主题 / 代码片段 / 语法高亮是可用的。"
            }).ToList();
            var dlg = new ListPickerWindow("扩展命令（仅查看）",
                "输入筛选；这些命令需要 VS Code 运行时，点了会说明原因", items, true) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Selected != null)
            {
                var command = dlg.Selected.Tag as IdeCommand;
                if (command != null)
                {
                    command.Execute();
                }
            }
        }

        private void QuickOpen()
        {
            List<string> files = CollectProjectFiles();
            if (files.Count == 0)
            {
                MessageBox.Show("当前没有打开工程。先打开 sln / csproj / fplisp / prj 或文件夹。", "快速打开",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var items = files.Select(f => new PickItem
            {
                Label = Path.GetFileName(f),
                Detail = RelativeToProject(f),
                Tag = f,
                Preview = f
            }).ToList();
            var dlg = new ListPickerWindow("快速打开文件", "输入文件名（支持模糊匹配）", items, true) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Selected != null)
            {
                OpenEditor(dlg.Selected.Tag as string);
            }
        }

        private List<string> CollectProjectFiles()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProjectNode node in EnumerateTreeNodes())
            {
                if (!node.IsFolder && !string.IsNullOrEmpty(node.Path) && File.Exists(node.Path) && seen.Add(node.Path))
                {
                    list.Add(node.Path);
                }
            }
            if (_project != null)
            {
                foreach (string file in _project.LispFiles)
                {
                    if (File.Exists(file) && seen.Add(file))
                    {
                        list.Add(file);
                    }
                }
            }
            return list.OrderBy(f => f).ToList();
        }

        private IEnumerable<ProjectNode> EnumerateTreeNodes()
        {
            foreach (object item in projectTree.Items)
            {
                foreach (ProjectNode node in EnumerateTreeItem(item as TreeViewItem))
                {
                    yield return node;
                }
            }
        }

        private static IEnumerable<ProjectNode> EnumerateTreeItem(TreeViewItem item)
        {
            if (item == null)
            {
                yield break;
            }
            var node = item.Tag as ProjectNode;
            if (node != null)
            {
                yield return node;
            }
            foreach (object child in item.Items)
            {
                foreach (ProjectNode sub in EnumerateTreeItem(child as TreeViewItem))
                {
                    yield return sub;
                }
            }
        }

        private string RelativeToProject(string file)
        {
            string root = _project != null ? _project.RootDirectory : null;
            if (string.IsNullOrEmpty(root) || !file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetDirectoryName(file);
            }
            return file.Substring(root.Length).TrimStart('\\', '/');
        }

        private void ShowOutlinePicker()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                Log("没有打开的文件，无法显示大纲。");
                return;
            }
            List<LispOutlineItem> outline = editor.CodeLanguage == "Lisp"
                ? LispEditorServices.Outline(editor.Text)
                : CSharpOutline(editor.Text);
            if (outline.Count == 0)
            {
                MessageBox.Show("当前文件没有可识别的大纲项。", "大纲", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var items = outline.Select(o => new PickItem
            {
                Label = (o.IsCommand ? "⚡ " : "ƒ ") + o.Name,
                Detail = "第 " + o.Line + " 行",
                Tag = o,
                Preview = "跳转到 " + Path.GetFileName(editor.FilePath ?? "未命名") + " 第 " + o.Line + " 行"
            });
            var dlg = new ListPickerWindow("大纲 — " + (editor.FilePath == null ? "未命名" : Path.GetFileName(editor.FilePath)),
                "输入函数名筛选", items, true) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Selected != null)
            {
                var selected = dlg.Selected.Tag as LispOutlineItem;
                if (selected != null)
                {
                    editor.GoToLine(selected.Line);
                }
            }
        }

        /// <summary>
        /// C# 大纲：优先用 Roslyn 语法树（准确识别嵌套/泛型/方法签名），失败时退回正则。
        /// Roslyn 版来自 CSharpOutline.Collect()，这里把结果映射到 LispOutlineItem 供侧边栏复用。
        /// </summary>
        private static List<LispOutlineItem> CSharpOutline(string text)
        {
            var list = new List<LispOutlineItem>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }
            // 优先走 Roslyn 语法树
            try
            {
                var items = Editing.CSharpOutline.Collect(text);
                if (items.Count > 0)
                {
                    foreach (var item in items)
                    {
                        list.Add(new LispOutlineItem
                        {
                            Name = item.Name,
                            Line = item.Line,
                            // 借 IsCommand 表示"类型声明"（class/interface/struct/enum/record/namespace）
                            IsCommand = item.Kind == "class" || item.Kind == "interface" || item.Kind == "struct"
                                || item.Kind == "enum" || item.Kind == "record" || item.Kind == "namespace"
                        });
                    }
                    return list;
                }
            }
            catch
            {
                // Roslyn 失败则退回正则
            }
            // 正则兜底
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var pattern = new Regex(
                @"^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|protected|internal|static|sealed|abstract|partial|async|override|virtual|new)\s+)*" +
                @"(?:(class|interface|struct|enum|record)\s+(\w+)|(?:[\w<>\[\],\.\?]+\s+)+(\w+)\s*\()",
                RegexOptions.Compiled);
            for (int i = 0; i < lines.Length; i++)
            {
                Match match = pattern.Match(lines[i]);
                if (!match.Success)
                {
                    continue;
                }
                string name = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
                if (string.IsNullOrEmpty(name) || name == "if" || name == "for" || name == "while" || name == "switch")
                {
                    continue;
                }
                list.Add(new LispOutlineItem
                {
                    Name = name,
                    Line = i + 1,
                    IsCommand = match.Groups[1].Success
                });
            }
            return list;
        }

        /// <summary>
        /// 打开 AutoLISP 函数库窗口（可搜索、可编辑用户函数、可插入）。
        /// 外面套 try/catch：任何构造异常都变成一条提示，而不是让 IDE 直接消失。
        /// </summary>
        private void ShowFunctionLibrary()
        {
            try
            {
                var win = new Features.FunctionLibraryWindow { Owner = this };
                if (win.ShowDialog() == true && !string.IsNullOrEmpty(win.InsertText))
                {
                    CodeEditor editor = CurrentEditor();
                    if (editor != null && editor.CodeLanguage == "Lisp")
                    {
                        editor.InsertSnippet(win.InsertText);
                        editor.Focus();
                        SetStatus("已插入函数：" + win.InsertText);
                    }
                    else
                    {
                        SetStatus("函数名：" + win.InsertText + "（当前编辑器不是 LISP，未插入）");
                    }
                }
            }
            catch (Exception ex)
            {
                Log("函数库窗口打开失败: " + ex);
                MessageBox.Show("函数库窗口打开失败：\n\n" + ex.Message
                    + "\n\n（详细堆栈已写入 ide_crash.log）",
                    "函数库", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>旧版"搜索即插入"选择器，保留给命令面板用（大数据量时更快）。</summary>
        private void ShowFunctionLibraryPicker()
        {
            var items = new List<PickItem>();
            foreach (LispBuiltinFunction fn in LispFunctionDatabase.Instance.All
                .OrderBy(f => f.Category).ThenBy(f => f.Name))
            {
                string signature = string.IsNullOrEmpty(fn.Signature) ? "(" + fn.Name + " ...)" : fn.Signature;
                var preview = new System.Text.StringBuilder();
                preview.AppendLine(signature);
                if (!string.IsNullOrEmpty(fn.ReturnType))
                {
                    preview.AppendLine("返回: " + fn.ReturnType);
                }
                if (!string.IsNullOrEmpty(fn.DisplayDescription))
                {
                    preview.AppendLine().AppendLine(fn.DisplayDescription);
                }
                if (!string.IsNullOrEmpty(fn.DisplayParameters))
                {
                    preview.AppendLine().AppendLine("参数: " + fn.DisplayParameters);
                }
                if (!string.IsNullOrEmpty(fn.Example))
                {
                    preview.AppendLine().AppendLine("示例:").AppendLine(fn.Example);
                }
                items.Add(new PickItem
                {
                    Label = fn.Name,
                    Detail = string.IsNullOrEmpty(fn.Category) ? null : fn.Category,
                    Tag = fn,
                    Preview = preview.ToString()
                });
            }
            var dlg = new ListPickerWindow("AutoLISP 函数库（" + items.Count + " 个）", "输入函数名或分类", items, true) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.Selected != null)
            {
                var fn = dlg.Selected.Tag as LispBuiltinFunction;
                CodeEditor editor = CurrentEditor();
                if (fn != null && editor != null && editor.CodeLanguage == "Lisp")
                {
                    editor.InsertSnippet(fn.Name);
                }
            }
        }

        private void ShowSnippetPicker()
        {
            var items = new List<PickItem>();
            foreach (LispCompletionItem snippet in LispSnippetProvider.GetSnippets(string.Empty) ?? new List<LispCompletionItem>())
            {
                items.Add(new PickItem
                {
                    Label = snippet.Text,
                    Detail = string.IsNullOrEmpty(snippet.Description) ? "内置片段" : snippet.Description,
                    Tag = snippet,
                    Preview = snippet.SnippetTemplate
                });
            }
            foreach (VsCodeSnippet snippet in (_extensions != null ? _extensions.AllSnippets : Enumerable.Empty<VsCodeSnippet>()))
            {
                items.Add(new PickItem
                {
                    Label = snippet.Prefix,
                    Detail = snippet.Source + " · " + (snippet.Language ?? "any"),
                    Tag = snippet,
                    Preview = snippet.Description + Environment.NewLine + Environment.NewLine + snippet.Body
                });
            }
            if (items.Count == 0)
            {
                MessageBox.Show("没有可用片段。", "代码片段", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new ListPickerWindow("代码片段", "输入前缀筛选", items, true) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.Selected == null)
            {
                return;
            }
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            if (dlg.Selected.Tag is LispCompletionItem builtin)
            {
                editor.InsertSnippet(string.IsNullOrEmpty(builtin.SnippetTemplate) ? builtin.Text : builtin.SnippetTemplate);
            }
            else if (dlg.Selected.Tag is VsCodeSnippet ext)
            {
                editor.InsertSnippet(ext.Body);
            }
        }

        // ==================================================================
        // 导航：定义 / 引用 / 重命名
        // ==================================================================

        private string SymbolAtCaret(CodeEditor editor)
        {
            if (editor == null || editor.Document == null)
            {
                return string.Empty;
            }
            return LispEditorServices.SymbolAt(editor.Text, editor.TextArea.Caret.Offset);
        }

        private void GoToDefinition()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            string symbol = SymbolAtCaret(editor);
            if (string.IsNullOrEmpty(symbol))
            {
                SetStatus("光标处没有可识别的符号。");
                return;
            }

            if (editor.CodeLanguage == "Lisp")
            {
                LispFunctionDefinition definition = _lispIndex.FindDefinition(symbol);
                if (definition != null && !string.IsNullOrEmpty(definition.FilePath))
                {
                    Log("转到定义: " + symbol + " → " + definition.FilePath + ":" + definition.Line);
                    JumpToLocation(definition.FilePath, definition.Line);
                    return;
                }
                LispBuiltinFunction builtin = LispFunctionDatabase.Instance.Find(symbol);
                if (builtin != null)
                {
                    MessageBox.Show(string.IsNullOrEmpty(builtin.Signature) ? "(" + builtin.Name + " ...)" : builtin.Signature
                        + Environment.NewLine + Environment.NewLine + builtin.DisplayDescription,
                        "内置函数 " + builtin.Name, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                SetStatus("没找到 " + symbol + " 的定义（先打开工程并重建符号索引）。");
                return;
            }

            // C#：在工程里按 类型/成员 声明搜索
            var pattern = new Regex(@"\b(class|interface|struct|enum|record)\s+" + Regex.Escape(symbol) + @"\b|\b"
                + Regex.Escape(symbol) + @"\s*\(", RegexOptions.Compiled);
            foreach (string file in CollectProjectFiles().Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.Equals(file, editor.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string[] lines = SafeReadLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (pattern.IsMatch(lines[i]))
                    {
                        JumpToLocation(file, i + 1);
                        Log("转到定义: " + symbol + " → " + Path.GetFileName(file) + ":" + (i + 1));
                        return;
                    }
                }
            }
            SetStatus("没找到 " + symbol + " 的定义。");
        }

        private static string[] SafeReadLines(string file)
        {
            try { return File.ReadAllLines(file); }
            catch { return new string[0]; }
        }

        private void FindReferences()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            string symbol = SymbolAtCaret(editor);
            if (string.IsNullOrEmpty(symbol))
            {
                SetStatus("光标处没有可识别的符号。");
                return;
            }
            List<LispReference> references = LispReferenceSearcher.FindReferences(
                symbol, editor.FilePath, editor.Text, _lispIndex);

            _refRows.Clear();
            refResults.Items.Clear();
            foreach (LispReference reference in references)
            {
                var row = new ReferenceRow
                {
                    File = reference.FilePath,
                    Line = reference.Line,
                    Column = reference.Column,
                    Text = reference.LineText
                };
                _refRows.Add(row);
                refResults.Items.Add(row);
            }
            bottomTabs.SelectedIndex = 2;
            SetStatus("“" + symbol + "” 的引用：" + references.Count + " 处");
            Log("查找引用 " + symbol + "：" + references.Count + " 处");
        }

        private void RefResults_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var row = refResults.SelectedItem as ReferenceRow;
            if (row != null)
            {
                JumpToLocation(row.File, row.Line);
            }
        }

        private void RenameSymbol()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            if (editor.CodeLanguage != "Lisp")
            {
                MessageBox.Show("重命名目前只对 AutoLISP 符号开放（需要工程级索引保证不错改）。", "重命名",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string symbol = SymbolAtCaret(editor);
            if (string.IsNullOrEmpty(symbol))
            {
                SetStatus("光标处没有可识别的符号。");
                return;
            }
            string newName = Prompt("重命名符号", "把 “" + symbol + "” 重命名为：", symbol);
            if (string.IsNullOrEmpty(newName) || string.Equals(newName, symbol, StringComparison.Ordinal))
            {
                return;
            }
            if (!LispReferenceSearcher.IsValidSymbolName(newName))
            {
                MessageBox.Show("不是合法的 AutoLISP 符号名：" + newName, "重命名", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            List<LispReference> references = LispReferenceSearcher.FindReferences(
                symbol, editor.FilePath, editor.Text, _lispIndex);
            if (references.Count == 0)
            {
                MessageBox.Show("没有找到引用，未做修改。", "重命名", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show("将在 " + references.Select(r => r.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                + " 个文件里修改 " + references.Count + " 处，继续？", "重命名",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            int changed = 0;
            foreach (var group in references.GroupBy(r => r.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                string file = group.Key;
                CodeEditor open = FindEditor(file);
                string text = open != null ? open.Text : (File.Exists(file) ? File.ReadAllText(file) : null);
                if (text == null)
                {
                    continue;
                }
                string updated = text;
                foreach (LispReference reference in group.OrderByDescending(r => r.Offset))
                {
                    if (reference.Offset < 0 || reference.Offset + reference.Length > updated.Length)
                    {
                        continue;
                    }
                    updated = updated.Remove(reference.Offset, reference.Length).Insert(reference.Offset, newName);
                    changed++;
                }
                if (open != null)
                {
                    open.Document.Text = updated;
                }
                else
                {
                    File.WriteAllText(file, updated);
                }
                Log("重命名写入: " + file);
            }
            Log("重命名完成：" + symbol + " → " + newName + "，共 " + changed + " 处。");
            SetStatus("已重命名 " + symbol + " → " + newName + "（" + changed + " 处）");
            RebuildIndexFromProject();
        }

        private void GoToLineDialog()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            string value = Prompt("转到行", "行号（1 - " + editor.Document.LineCount + "）：", editor.TextArea.Caret.Line.ToString());
            int line;
            if (!string.IsNullOrEmpty(value) && int.TryParse(value, out line))
            {
                editor.GoToLine(line);
            }
        }

        // ==================================================================
        // 编辑增强
        // ==================================================================

        private void FormatDocument(bool wide)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                // 没有编辑器就静默返回：以前会走到下面弹"只对 AutoLISP 开放"，
                // 用户看到的是"什么都没打开，IDE 却报错"
                SetStatus("格式化：当前没有打开的文档。");
                return;
            }
            if (editor.CodeLanguage != "Lisp")
            {
                // 不用模态框：Shift+Alt 是输入法切换组合，和 Shift+Alt+F 共前缀，
                // 误触时弹窗会打断用户；状态栏提示足够，菜单项也会在非 Lisp 时置灰
                Log("格式化被跳过：当前文档不是 AutoLISP（" + editor.CodeLanguage + "）");
                SetStatus("格式化只支持 AutoLISP 文档（当前是 " + editor.CodeLanguage + "）。");
                return;
            }
            string error;
            int caretLine = editor.TextArea.Caret.Line;
            string formatted = LispEditorServices.FormatStyled(editor.Text, wide, out error);
            if (error != null)
            {
                MessageBox.Show("格式化失败: " + error, "格式化", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (string.Equals(formatted, editor.Text, StringComparison.Ordinal))
            {
                SetStatus("已经是格式化后的样式。");
                return;
            }
            editor.Document.Text = formatted;
            editor.GoToLine(Math.Min(caretLine, editor.Document.LineCount));
            SetStatus("已格式化文档（" + (wide ? "宽风格：参数对齐开括号" : "窄风格：按括号深度缩进") + "）。");
            Log("格式化: " + (editor.FilePath ?? "未命名"));
        }

        /// <summary>
        /// Ctrl+Shift+\ / Ctrl+Shift+]：跳到配对括号。
        /// 找不到配对时给状态栏提示，而不是"按了没反应"。
        /// </summary>
        /// <summary>折叠 / 展开全部（编辑菜单与快捷键共用）。</summary>
        private void FoldAll()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            SetStatus(editor.FoldAll() ? "已折叠全部区域" : "这个文件没有可折叠的区域");
        }

        private void UnfoldAll()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            SetStatus(editor.UnfoldAll() ? "已展开全部区域" : "没有可展开的区域");
        }

        /// <summary>Ctrl+F2：在光标行切换书签。</summary>
        private void ToggleBookmark()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            bool added = editor.ToggleBookmarkAtCaret();
            SetStatus((added ? "已加书签：第 " : "已取消书签：第 ") + editor.TextArea.Caret.Line + " 行（共 "
                + editor.GetBookmarks().Count + " 个）");
        }

        /// <summary>Shift+F2 / Ctrl+Shift+F2：在书签之间跳转。</summary>
        private void GotoBookmark(bool forward)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            bool moved = forward ? editor.GotoNextBookmark() : editor.GotoPreviousBookmark();
            if (!moved)
            {
                SetStatus("这个文件没有书签（Ctrl+F2 添加）");
                return;
            }
            UpdateCaretStatus(editor);
            SetStatus("书签：第 " + editor.TextArea.Caret.Line + " 行");
        }

        /// <summary>按括号扩选 / 收缩</summary>
        private void ExtendSelection(bool shrink)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            if (!editor.ExtendSelectionToBracket(shrink))
            {
                SetStatus(shrink ? "选区已经在一层括号内了" : "光标处找不到可用的外层括号");
                return;
            }
            SetStatus(shrink ? "已收缩一层选区" : "已扩到外层括号");
        }

        /// <summary>Ctrl+Shift+Enter：在下方插入一行（沿用当前缩进）。</summary>
        private void InsertLineBelow()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            editor.InsertLineBelow();
            UpdateCaretStatus(editor);
        }

        /// <summary>
        /// 只在本文件内重命名当前符号（工程级重命名是 F2，跨文件；这个是"就地改"）。
        /// 光标处取标识符，确认后按词边界整体替换。
        /// </summary>
        private void RenameSymbolInDocument()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            string symbol = editor.GetSymbolAtCaret();
            if (string.IsNullOrEmpty(symbol))
            {
                SetStatus("光标处没有可识别的符号");
                return;
            }
            string newName = Prompt("文档内重命名", "把 “" + symbol + "” 在本文件内重命名为：", symbol);
            if (string.IsNullOrEmpty(newName) || string.Equals(newName, symbol, StringComparison.Ordinal))
            {
                return;
            }
            int count = editor.RenameInDocument(symbol, newName);
            SetStatus(count > 0 ? "已重命名 " + count + " 处：" + symbol + " → " + newName : "没有找到可替换的位置");
            Log("文档内重命名: " + symbol + " → " + newName + "（" + count + " 处）");
        }

        private void JumpToMatchingBracket()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("没有打开的编辑器");
                return;
            }
            if (!editor.GotoMatchingBracket())
            {
                SetStatus("光标不在括号上，或该括号没有配对");
                return;
            }
            UpdateCaretStatus(editor);
            SetStatus("已跳到配对括号（第 " + editor.TextArea.Caret.Line + " 行）");
        }

        private void ToggleComment()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            int start = editor.SelectionStart;
            int length = editor.SelectionLength;
            int newStart, newEnd;
            string updated = LispEditorServices.ToggleComment(
                editor.Text, start, start + length, editor.CodeLanguage == "Lisp", out newStart, out newEnd);
            if (string.Equals(updated, editor.Text, StringComparison.Ordinal))
            {
                return;
            }
            editor.Document.Text = updated;
            editor.Select(newStart, Math.Max(0, newEnd - newStart));
            SetStatus("已切换注释。");
        }

        private void SaveCurrentAs()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "AutoLISP (*.lsp)|*.lsp|C# (*.cs)|*.cs|XAML (*.xaml)|*.xaml|所有文件|*.*",
                FileName = string.IsNullOrEmpty(editor.FilePath)
                    ? "untitled" + DefaultExtension(editor.CodeLanguage)
                    : Path.GetFileName(editor.FilePath)
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                File.WriteAllText(dlg.FileName, editor.Text, new System.Text.UTF8Encoding(false));
                editor.FilePath = dlg.FileName;
                editor.MarkSaved();
                editor.ApplyHighlight(dlg.FileName);
                if (_editors.ContainsKey(editor))
                {
                    _editors[editor].Header = Path.GetFileName(dlg.FileName);
                }
                Log("另存为: " + dlg.FileName);
                SetStatus("已保存 " + Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存失败: " + ex.Message, "另存为", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string DefaultExtension(string language)
        {
            switch (language)
            {
                case "Lisp": return ".lsp";
                case "XAML": return ".xaml";
                case "C#": return ".cs";
                case "JSON": return ".json";
                case "Markdown": return ".md";
                default: return ".txt";
            }
        }

        private void CloseCurrentTab()
        {
            TabItem tab = editorTabs.SelectedItem as TabItem;
            if (tab == null)
            {
                return;
            }
            // 确认、保存、解绑主题、清空态提示都收敛在 CloseTab 里，
            // 右键菜单的"关闭其他 / 关闭右侧 / 关闭全部"走同一套逻辑。
            CloseTab(tab);
        }

        /// <summary>
        /// 「打开最近」：合并工程与文件两条历史，最新的工程在前，其次文件。
        /// 对标 VS Code 的 File → Open Recent，其中工程用文件夹图标语义、文件按语言显示。
        /// 缺失的路径仍然列出（不给用户"明明开过却不见了"的困惑），选中时再提示原因。
        /// </summary>
        private void ShowRecent()
        {
            var items = new List<PickItem>();
            foreach (string project in _recentProjects)
            {
                items.Add(new PickItem
                {
                    Label = Path.GetFileName(project.TrimEnd('\\', '/')),
                    Detail = "工程 · " + project,
                    Tag = project,
                    Preview = project
                });
            }
            foreach (string file in _recentFiles)
            {
                if (_recentProjects.Any(p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                items.Add(new PickItem
                {
                    Label = Path.GetFileName(file),
                    Detail = "文件 · " + file,
                    Tag = file,
                    Preview = file
                });
            }
            if (items.Count == 0)
            {
                MessageBox.Show("还没有最近打开的文件或工程。\n\n打开一些文件后，这里会自动记录下来（重启仍然保留）。",
                    "打开最近", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new ListPickerWindow("打开最近", "输入名称筛选", items, true) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.Selected == null)
            {
                return;
            }
            string target = dlg.Selected.Tag as string;
            if (string.IsNullOrEmpty(target))
            {
                return;
            }
            OpenRecentTarget(target);
        }

        /// <summary>打开一条最近记录（工程/文件夹/源码文件都吃），失效项自动剔除。</summary>
        private void OpenRecentTarget(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                return;
            }
            // 目录与工程文件走 OpenProject；源码文件直接进编辑器
            if (Directory.Exists(target) || IsProjectFile(target))
            {
                OpenProject(target);
            }
            else if (File.Exists(target))
            {
                OpenEditor(target);
            }
            else
            {
                MessageBox.Show(Project.PathUtil.DescribeMissing(target) + "\n\n这一项已从最近列表移除。",
                    "打开最近", MessageBoxButton.OK, MessageBoxImage.Warning);
                _recentProjects.RemoveAll(p => string.Equals(p, target, StringComparison.OrdinalIgnoreCase));
                _recentFiles.RemoveAll(p => string.Equals(p, target, StringComparison.OrdinalIgnoreCase));
                _settings.RecentProjects = new List<string>(_recentProjects);
                _settings.RecentFiles = new List<string>(_recentFiles);
                _settings.Save();
                RefreshRecentMenu();
            }
        }

        /// <summary>
        /// 把"打开最近"菜单重建一遍：直接列出最近 10 个文件 + 8 个工程。
        ///
        /// 以前这里只是「打开最近...」一个入口，还得再弹一次选择器；而且记录只在内存里，
        /// 用户看到的就是"最近打开的项目文件都没有记录"。现在菜单里能直接看到条目。
        /// </summary>
        private void RefreshRecentMenu()
        {
            if (miRecent == null)
            {
                return;
            }
            miRecent.Items.Clear();
            int added = 0;

            foreach (string project in _recentProjects.Take(8))
            {
                string name = Path.GetFileName(project.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(name))
                {
                    name = project;
                }
                miRecent.Items.Add(MakeRecentItem("工程 · " + name, project, "工程：" + project));
                added++;
            }
            foreach (string file in _recentFiles.Take(10))
            {
                if (_recentProjects.Any(p => string.Equals(p, file, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                miRecent.Items.Add(MakeRecentItem("文件 · " + Path.GetFileName(file), file, "文件：" + file));
                added++;
            }

            if (added == 0)
            {
                miRecent.Items.Add(new MenuItem { Header = "（还没有记录）", IsEnabled = false });
            }
            miRecent.Items.Add(new Separator());
            MenuItem more = new MenuItem { Header = "更多（可搜索）..." };
            more.Click += (s, e) => ShowRecent();
            miRecent.Items.Add(more);
            MenuItem clear = new MenuItem { Header = "清除最近记录", IsEnabled = added > 0 };
            clear.Click += (s, e) =>
            {
                _recentFiles.Clear();
                _recentProjects.Clear();
                _settings.RecentFiles = new List<string>();
                _settings.RecentProjects = new List<string>();
                _settings.Save();
                RefreshRecentMenu();
                SetStatus("已清除最近打开记录");
            };
            miRecent.Items.Add(clear);
        }

        private MenuItem MakeRecentItem(string header, string path, string tooltip)
        {
            // 路径里的下划线会被 WPF 当成访问键，转义成双下划线
            var item = new MenuItem
            {
                Header = (header ?? string.Empty).Replace("_", "__"),
                ToolTip = tooltip,
                Tag = path
            };
            item.Click += (s, e) => OpenRecentTarget(item.Tag as string);
            return item;
        }

        private static bool IsProjectFile(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            return ext == ".sln" || ext == ".csproj" || ext == ".vbproj"
                || ext == ".fsproj" || ext == ".fplisp" || ext == ".prj";
        }

        private void OpenInCad()
        {
            CodeEditor editor = CurrentEditor();
            string path = editor != null ? editor.FilePath : null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                MessageBox.Show("先打开并保存一个 .lsp 文件，再在 CAD 中打开。", "在 CAD 中打开",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (editor.IsDirty)
            {
                SaveEditor(editor);
            }
            try
            {
                if (!CadLauncher.IsCadRunning())
                {
                    string executable = CadLauncher.FindCadExecutable(null);
                    if (string.IsNullOrEmpty(executable))
                    {
                        MessageBox.Show("没有找到 AutoCAD / 中望CAD 等可执行文件。\n可以在 D:\\FreePress\\FreePress.ini 里指定路径。",
                            "在 CAD 中打开", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    string message = CadLauncher.Launch(executable, path);
                    Log("启动 CAD: " + executable + " —— " + message);
                    SetStatus("已启动 CAD 并打开 " + Path.GetFileName(path));
                    return;
                }
                // CAD 已在运行：把文件路径放到剪贴板，方便在命令行 (load "...") 粘贴
                Clipboard.SetText("(load \"" + path.Replace("\\", "/") + "\")");
                Log("CAD 已在运行（" + CadLauncher.RunningCadTitle() + "），已把 (load ...) 命令复制到剪贴板。");
                SetStatus("已复制 (load ...) 到剪贴板，在 CAD 命令行粘贴执行");
            }
            catch (Exception ex)
            {
                MessageBox.Show("调用 CAD 失败: " + ex.Message, "在 CAD 中打开", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================================================================
        // 监视 / 求值
        // ==================================================================

        private LispInterpreter EvalInterpreter
        {
            get
            {
                if (_evalInterpreter == null)
                {
                    _evalInterpreter = new LispInterpreter { KeepEnvironment = true, TolerantMode = true };
                    _evalInterpreter.BeginSession("ide-console");
                }
                return _evalInterpreter;
            }
        }

        private void EvalSelection()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return;
            }
            string expression = editor.SelectedText;
            if (string.IsNullOrWhiteSpace(expression))
            {
                expression = LispEditorServices.ExpressionAtLine(editor.Text, editor.TextArea.Caret.Line);
            }
            expression = (expression ?? string.Empty).Trim();
            if (expression.Length == 0)
            {
                return;
            }
            string value = EvalInterpreter.EvaluateExpression(expression);
            runOutput.AppendText("> " + expression + Environment.NewLine + value + Environment.NewLine);
            runOutput.ScrollToEnd();
            _watch.Insert(0, new WatchEntry { Expression = expression, Value = value });
            RefreshWatchList();
            bottomTabs.SelectedIndex = 4;
            SetStatus("求值: " + expression + " = " + value);
        }

        private void AddWatch()
        {
            string expression = Prompt("添加监视", "要监视的表达式（如 (getvar \"OSMODE\") 或变量名）：", string.Empty);
            if (string.IsNullOrEmpty(expression))
            {
                return;
            }
            string value = EvalInterpreter.EvaluateExpression(expression);
            _watch.Add(new WatchEntry { Expression = expression, Value = value });
            RefreshWatchList();
            // 3 = 调试页（0 构建输出 / 1 运行输出 / 2 查找引用 / 3 调试 / 4 状态日志）。
            // 以前这里写的 4，加完监视跳到"状态/日志"，用户看不到刚加的那一条。
            bottomTabs.SelectedIndex = 3;
        }

        private void RefreshWatchList()
        {
            watchList.Items.Clear();
            foreach (WatchEntry entry in _watch)
            {
                watchList.Items.Add(entry.ToString());
            }
            UpdateDebugEmptyHints();
        }

        private void WatchList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ReevaluateSelectedWatch();
        }

        // ==================================================================
        // 大纲 / 状态栏
        // ==================================================================

        private void RefreshOutline()
        {
            if (outlineList == null)
            {
                return;
            }
            outlineList.Items.Clear();
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                if (outlineHeader != null) outlineHeader.Text = "当前文件大纲";
                RefreshLeftPanelHints();
                return;
            }
            string name = string.IsNullOrEmpty(editor.FilePath) ? "未命名" : Path.GetFileName(editor.FilePath);
            List<LispOutlineItem> outline = editor.CodeLanguage == "Lisp"
                ? LispEditorServices.Outline(editor.Text)
                : CSharpOutline(editor.Text);
            if (outlineHeader != null)
            {
                outlineHeader.Text = "大纲 — " + name + "（" + outline.Count + "）";
            }
            foreach (LispOutlineItem item in outline)
            {
                string kind = editor.CodeLanguage == "Lisp"
                    ? (item.IsCommand ? "命令" : "函数")
                    : (item.IsCommand ? "类型" : "成员");
                outlineList.Items.Add(new ListBoxItem
                {
                    Content = item.Name + "    " + kind + "  第 " + item.Line + " 行",
                    Tag = item
                });
            }
            RefreshLeftPanelHints();
        }

        private void OutlineList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            JumpToOutlineSelection();
        }

        private void OutlineList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                JumpToOutlineSelection();
                e.Handled = true;
            }
        }

        private void JumpToOutlineSelection()
        {
            var item = outlineList.SelectedItem as ListBoxItem;
            var outline = item != null ? item.Tag as LispOutlineItem : null;
            CodeEditor editor = CurrentEditor();
            if (outline != null && editor != null)
            {
                editor.GoToLine(outline.Line);
            }
        }

        private void UpdateEditorStatus()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                if (sbLanguage != null) sbLanguage.Text = "纯文本";
                if (sbPosition != null) sbPosition.Text = "行 1，列 1";
                return;
            }
            if (sbLanguage != null)
            {
                sbLanguage.Text = string.IsNullOrEmpty(editor.CodeLanguage) ? "纯文本" : editor.CodeLanguage;
            }
            UpdateCaretStatus(editor);
        }

        private void UpdateCaretStatus(CodeEditor editor)
        {
            if (editor == null || sbPosition == null || editor.TextArea == null)
            {
                return;
            }
            sbPosition.Text = "行 " + editor.TextArea.Caret.Line + "，列 " + editor.TextArea.Caret.Column;
            if (sbFormat != null)
            {
                sbFormat.Text = "UTF-8  " + (editor.Text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "CRLF" : "LF")
                    + "  空格:" + editor.Options.IndentationSize;
            }
        }

        // ==================================================================
        // 主题
        // ==================================================================

        /// <summary>供命令行（--theme）调用。</summary>
        public void ApplyThemeCommand(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            if (name.Equals("dark", StringComparison.OrdinalIgnoreCase))
            {
                ApplyThemeByName("Dark+ (内置)");
            }
            else if (name.Equals("light", StringComparison.OrdinalIgnoreCase))
            {
                ApplyThemeByName("Light+ (内置)");
            }
            else if (File.Exists(name))
            {
                try
                {
                    VsCodeTheme theme = VsCodeTheme.Load(name);
                    _themeManager.Register(theme);
                    _themeManager.Apply(theme, this);
                    Log("已应用主题文件: " + theme.Name);
                }
                catch (Exception ex)
                {
                    Log("主题文件加载失败: " + ex.Message);
                }
            }
            else
            {
                ApplyThemeByName(name);
            }
        }

        private void ApplyThemeByName(string name)
        {
            if (_themeManager == null || string.IsNullOrEmpty(name))
            {
                return;
            }
            VsCodeTheme theme = _themeManager.Themes.FirstOrDefault(t =>
                string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (theme == null)
            {
                // 上次用的可能是当时才导入、目录里也没留档的主题：再扫一次目录，
                // 还找不到才真回退（并明确告诉用户回退到哪个主题）。
                LoadUserThemes();
                theme = _themeManager.Themes.FirstOrDefault(t =>
                    string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            }
            if (theme == null)
            {
                Log("找不到主题: " + name + "，已改用 " + (_themeManager.Current != null ? _themeManager.Current.Name : "内置主题"));
                SetStatus("主题 " + name + " 不存在，已回退");
                return;
            }
            _themeManager.Apply(theme, this);

            // 菜单勾选跟着当前主题走 —— 否则用户点了菜单看不到任何反馈，像是"点了没反应"
            if (miThemeDark != null) { miThemeDark.IsChecked = theme.IsDark; }
            if (miThemeLight != null) { miThemeLight.IsChecked = !theme.IsDark; }

            // 记住选择，下次启动直接还原（以前这里被硬编码浅色覆盖，切深色重启就丢）
            if (!string.Equals(_settings.Theme, theme.Name, StringComparison.Ordinal))
            {
                _settings.Theme = theme.Name;
                _settings.Save();
            }
            Log("已应用主题: " + theme.Name + "（" + (theme.IsDark ? "深色" : "浅色") + "）");
        }

        private void ImportTheme()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "VS Code 主题 (*.json;*.jsonc;*.tmTheme)|*.json;*.jsonc;*.tmTheme|所有文件|*.*",
                Title = "选择 VS Code 颜色主题"
            };
            if (dlg.ShowDialog(this) != true)
            {
                return;
            }
            try
            {
                Themes.VsCodeTheme theme = Themes.VsCodeTheme.Load(dlg.FileName);

                // 关键：把主题文件复制到用户主题目录再加载。
                // 以前只 Register 到内存，重启后目录里没有这个文件 → 找不到上次的主题
                // → 静默退回内置主题，用户看到的就是"主题设置没保存"。
                string folder = Path.Combine(UI.Wpf.IdeSettings.ConfigDirectory, "themes");
                Directory.CreateDirectory(folder);
                string fileName = SanitizeFileName(theme.Name) + Path.GetExtension(dlg.FileName);
                string target = Path.Combine(folder, fileName);
                if (!string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(target),
                        StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(dlg.FileName, target, true);
                }
                // 从副本重新解析：include 的相对路径以副本位置为准，删掉原文件也不会坏
                theme = Themes.VsCodeTheme.Load(target);
                _themeManager.Register(theme);

                // 走 ApplyThemeByName 才会写进 ide.json（顺便更新菜单勾选）
                ApplyThemeByName(theme.Name);
                Log("已导入 VS Code 主题: " + theme.Name + "（颜色 " + theme.Colors.Count
                    + " 项，token 规则 " + theme.TokenColors.Count + " 条）→ " + target);
                SetStatus("已应用主题 " + theme.Name + "（已保存，重启仍生效）");
            }
            catch (Exception ex)
            {
                MessageBox.Show("主题解析失败: " + ex.Message, "导入主题", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>把主题名变成安全的文件名（去掉 \ / : * ? " &lt; &gt; | 等字符）。</summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "theme";
            }
            var builder = new System.Text.StringBuilder(name.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name)
            {
                builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            string result = builder.ToString().Trim();
            return result.Length == 0 ? "theme" : result;
        }

        private void OpenThemeFolder()
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }

        // ==================================================================
        // VS Code 扩展
        // ==================================================================

        private void ReloadExtensions(bool verbose)
        {
            if (_extensions == null)
            {
                _extensions = new VsCodeExtensionHost();
            }
            _extensions.Load(VsCodeExtensionHost.DefaultRoots(), _themeManager);
            WireExtensionGrammar();
            CommandRegistry.Instance.UnregisterBySource("vscode:");
            foreach (var extension in _extensions.Extensions)
            {
                foreach (string commandId in extension.Commands)
                {
                    var captured = commandId;
                    var ext = extension;
                    string cmdTitle;
                    if (!ext.CommandTitles.TryGetValue(captured, out cmdTitle))
                    {
                        cmdTitle = captured;
                    }
                    string capturedTitle = cmdTitle;
                    CommandRegistry.Instance.Register(new IdeCommand(
                        "vscode:" + captured, capturedTitle, "扩展命令", null,
                        () => ExecuteExtensionCommand(ext, captured, capturedTitle),
                        null, "vscode:" + ext.Id));
                }
            }
            if (verbose)
            {
                Log("扩展加载完成：" + _extensions.Extensions.Count + " 个，主题 " + _extensions.AllThemes.Count()
                    + " 套，片段 " + _extensions.AllSnippets.Count() + " 条。");
                SetStatus("扩展：" + _extensions.Extensions.Count + " 个");
            }
            else
            {
                Log("VS Code 扩展目录扫描完成：" + _extensions.Extensions.Count + " 个扩展。");
            }
            // 扩展声明的活动栏图标跟着刷新（禁用/重载后要同步消失或出现）
            RebuildActivityBarExtensions();
            // 同时刷新新的 Views 架构扩展容器
            RefreshWorkbenchExtensions();
        }

        /// <summary>只重建"扩展容器"这一段，内置的工程/大纲两项保持不动。</summary>
        private void RebuildActivityBarExtensions()
        {
            if (activityItems == null)
            {
                return;
            }
            // 删掉上一次追加的扩展项（从分隔线之后开始），保留内置两项 + 分隔线
            while (activityItems.Children.Count > 3)
            {
                activityItems.Children.RemoveAt(activityItems.Children.Count - 1);
            }
            while (_activityButtons.Count > 2)
            {
                _activityButtons.RemoveAt(_activityButtons.Count - 1);
            }
            BuildActivityBarExtensionItems();
            HighlightActivity(-1);
            // 推断当前左侧面板索引：pageProject 可见=0, pageOutline 可见=1, pageExtension 可见=2+
            if (pageProject != null && pageProject.Visibility == Visibility.Visible)
                HighlightActivity(0);
            else if (pageOutline != null && pageOutline.Visibility == Visibility.Visible)
                HighlightActivity(1);
        }

        /// <summary>
        /// 诊断探针（--errprobe）：打开某个源码文件，跑一遍语法诊断并把底部"问题/运行期错误"
        /// 页填上，可选地再把某一行标成运行期错误。给截图回归和自测用，返回一行结论。
        /// </summary>
        internal string AutomationErrorProbe(string file, int runtimeErrorLine)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
            {
                return "errprobe: 文件不存在 " + file;
            }
            OpenEditor(file);
            CodeEditor editor = FindEditor(file);
            if (editor == null)
            {
                return "errprobe: 打开编辑器失败 " + file;
            }
            editor.ForceDiagnostics();

            int errors = 0;
            int warnings = 0;
            try
            {
                var items = FreePress.Debugger.Core.LispFileInspector.CheckText(editor.Text, false).Diagnostics;
                foreach (var issue in items)
                {
                    if (issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Error) errors++;
                    else if (issue.Severity == FreePress.Debugger.Core.DiagnosticSeverity.Warning) warnings++;
                }
            }
            catch (Exception ex)
            {
                return "errprobe: 诊断异常 " + ex.Message;
            }

            if (runtimeErrorLine > 0)
            {
                AddLocalRuntimeIssue(new FreePress.Debugger.Core.LispRuntimeIssue
                {
                    FilePath = file,
                    Line = runtimeErrorLine,
                    Message = "探针：模拟运行期错误（第 " + runtimeErrorLine + " 行）"
                });
            }

            // 诊断写进 DiagnosticCollection 走了一次 Dispatcher.BeginInvoke，这里把队列跑空，
            // 保证"问题"页签和计数在截图前已经是最终状态。
            try
            {
                Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            catch
            {
            }
            RefreshProblemsPanel(true);
            TabItem problemsTab = FindBottomTab("问题");
            if (problemsTab != null)
            {
                bottomTabs.SelectedItem = problemsTab;
            }
            UpdateLayout();
            var collected = FreePressIde.Editing.DiagnosticCollection.Instance.GetAll();
            return "errprobe: " + Path.GetFileName(file) + " 错误 " + errors + " / 警告 " + warnings
                + "，集合 " + collected.Count + " 条，运行期错误 " + _runtimeIssues.Count + " 条，页签="
                + (bottomTabs != null ? (bottomTabs.SelectedItem as TabItem)?.Header : null);
        }

        /// <summary>诊断用：把关键 UI 状态拍成一行文本（截图自测时写入日志，便于判断"是没渲染还是没数据"）。</summary>
        public string DumpUiState()        {
            var sb = new System.Text.StringBuilder();
            sb.Append("tree=").Append(projectTree != null ? projectTree.Items.Count : -1).Append("项");
            if (projectTree != null && projectTree.Items.Count > 0)
            {
                var root = projectTree.Items[0] as TreeViewItem;
                sb.Append("[root='").Append(root != null ? root.Header : "?").Append("' 子=")
                  .Append(root != null ? root.Items.Count : -1).Append(" 展开=")
                  .Append(root != null && root.IsExpanded).Append("]");
            }
            sb.Append(" editors=").Append(_editors.Count);
            sb.Append(" theme=").Append(_themeManager != null && _themeManager.Current != null
                ? _themeManager.Current.Name : "none");
            sb.Append(" project='").Append(_activeProjectPath ?? "").Append("'");
            // 偏好是否真的被读到：截图回归时不用另外开窗口核对
            sb.Append(" wrap=").Append(_settings.WordWrap);
            sb.Append(" fontSize=").Append(_settings.FontSize > 0 ? _settings.FontSize.ToString("0.#") : "默认");
            sb.Append(" recent=").Append(_recentFiles.Count).Append("/").Append(_recentProjects.Count);
            sb.Append(" panel=")
              .Append(bottomTabs != null ? bottomTabs.SelectedIndex : -1);
            CodeEditor current = CurrentEditor();
            if (current != null)
            {
                sb.Append(" lang=").Append(current.CodeLanguage);
                sb.Append(" hl=").Append(current.SyntaxHighlighting != null ? current.SyntaxHighlighting.Name : "null");
                sb.Append(" wrapNow=").Append(current.WordWrap);
                sb.Append(" fs=").Append(current.FontSize.ToString("0.#"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 把扩展层接到编辑器：内置没有的语言（.dcl/.vbs/.py/.cmake…）用插件 tmLanguage 高亮；
        /// 同时给 AutoLISP 提供"内置 / 官方扩展语法"二选一的能力。
        /// </summary>
        private void WireExtensionGrammar()
        {
            CodeEditor.ExtensionGrammar = (string extension, out string languageId) =>
            {
                languageId = null;
                if (_extensions == null || string.IsNullOrEmpty(extension))
                {
                    return null;
                }
                languageId = _extensions.LanguageForExtension(extension);
                if (string.IsNullOrEmpty(languageId))
                {
                    return null;
                }
                return _extensions.GetGrammarHighlighting(extension, languageId, ScopeColorOf);
            };
            RefreshAllEditorsHighlighting();
        }

        /// <summary>scope（VS Code 语法作用域名）→ 当前主题里的前景色。</summary>
        private string ScopeColorOf(string scope)
        {
            if (_themeManager == null || _themeManager.Current == null || string.IsNullOrEmpty(scope))
            {
                return null;
            }
            TokenColorRule rule = _themeManager.Current.MatchScope(scope);
            return rule == null ? null : rule.Foreground;
        }

        private void RefreshAllEditorsHighlighting()
        {
            foreach (CodeEditor editor in _editors.Keys.ToList())
            {
                try
                {
                    editor.RefreshHighlighting();
                }
                catch
                {
                    // 单个编辑器刷新失败不影响其它标签
                }
            }
        }

        /// <summary>切换 AutoLISP 高亮来源（内置高亮 / AutoCAD 官方扩展的 tmLanguage）。</summary>
        private void SetLispGrammarSource(bool useExtension)
        {
            if (useExtension)
            {
                bool available = _extensions != null
                    && _extensions.GetGrammarHighlighting(".lsp", "autolisp", ScopeColorOf) != null;
                if (!available)
                {
                    MessageBox.Show(
                        "没有找到可用的 AutoLISP 扩展语法。\n\n"
                        + "本 IDE 会读取以下目录里的 VS Code 扩展：\n"
                        + string.Join("\n", VsCodeExtensionHost.DefaultRoots())
                        + "\n\n装好 autodesk.autolispext 后，用「扩展 → 重新加载扩展」刷新。\n"
                        + "在此之前继续使用内置高亮。",
                        "LISP 语法高亮", MessageBoxButton.OK, MessageBoxImage.Information);
                    useExtension = false;
                }
            }
            CodeEditor.PreferExtensionGrammar = useExtension;
            if (miLispGrammarExtension != null) miLispGrammarExtension.IsChecked = useExtension;
            if (miLispGrammarBuiltin != null) miLispGrammarBuiltin.IsChecked = !useExtension;
            if (_settings.ExtensionGrammar != useExtension)
            {
                _settings.ExtensionGrammar = useExtension;
                _settings.Save();
            }
            RefreshAllEditorsHighlighting();
            SetStatus("LISP 高亮来源：" + (useExtension ? "AutoCAD 官方扩展语法" : "内置高亮"));
        }

        /// <summary>关闭当前工程（等价 VS Code AutoLISP 扩展的 "Close Project"）：只清工程与树，不动已打开的标签页。</summary>
        private void CloseProject()
        {
            if (string.IsNullOrEmpty(_activeProjectPath))
            {
                SetStatus("当前没有打开的工程。");
                return;
            }
            string closedPath = _activeProjectPath;
            string closed = PathUtil.ShortName(closedPath);
            _openProjects.RemoveAll(p => string.Equals(p.Path, closedPath, StringComparison.OrdinalIgnoreCase));
            _projectRoots.Remove(closedPath);

            // 还有别的工程就自动切过去 —— 多工程时"关闭"不该把界面变成空的
            if (_openProjects.Count > 0)
            {
                string next = _openProjects[0].Path;
                _activeProjectPath = null;
                _project = null;
                SwitchProject(next);
                PersistWorkspace();
                SetStatus("已关闭工程: " + closed + "，已切换到 " + PathUtil.ShortName(next));
                Log("已关闭工程: " + closed + "，自动切换到: " + next);
                return;
            }

            _activeProjectPath = null;
            _project = null;
            _projectRoots.Clear();
            if (_projectWatcher != null)
            {
                _projectWatcher.Stop();
            }
            PersistWorkspace();
            RenderProjectTree();
            UpdateProjectStatus();
            RefreshOpenProjectMenu();
            SetStatus("已关闭工程: " + closed);
            Log("已关闭工程: " + closed + "（已打开的标签页保持不变）");
        }

        /// <summary>说明"附加到 CAD 进程"在本 IDE 里的可行做法。</summary>
        private void ShowAttachHelp()
        {
            MessageBox.Show(
                "VS Code 版的 AutoCAD 扩展可以 Attach 到正在运行的 acad.exe，因为它把调试器注入到 CAD 的 LISP 虚拟机里。"
                + "\n\n本 IDE 的解释器是独立的托管实现（FreePress.Debugger.Core），无法挂到 CAD 进程内部，所以不提供 Attach。"
                + "\n\n替代做法（推荐）："
                + "\n1) 用本 IDE 的断点/单步/监视在本地解释器里跑通逻辑（F5 开始、F10 单步）；"
                + "\n2) 涉及 CAD 专有函数的分支，用「构建 → 在 CAD 中打开当前文件」把源码发给 CAD 执行；"
                + "\n3) 需要看加载结果时，打开「状态/日志」标签页，CAD 侧的输出会随 NETLOAD 一起回显。",
                "附加到 AutoCAD", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowExtensions()        {
            if (_extensions == null || _extensions.Extensions.Count == 0)
            {
                MessageBox.Show("没有发现 VS Code 扩展。\n\n扫描目录：\n" +
                    string.Join("\n", VsCodeExtensionHost.DefaultRoots()) +
                    "\n\n把扩展解压到上述目录下的任一子目录即可。", "扩展",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var sb = new System.Text.StringBuilder();
            foreach (var extension in _extensions.Extensions)
            {
                sb.AppendLine(extension.DisplayName + "  " + extension.Version + (extension.Error != null ? "  [错误: " + extension.Error + "]" : string.Empty));
                sb.AppendLine("    " + extension.Id + "     " + extension.Describe());
                sb.AppendLine("    " + extension.Directory);
            }
            MessageBox.Show(sb.ToString(), "已加载扩展（" + _extensions.Extensions.Count + "）",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ==================================================================
        // 工具：加密混淆 / AI 探测 / 扩展管理
        // ==================================================================

        /// <summary>
        /// 构建 → 编译为 VLX。把当前 LISP 工程的源文件生成 .prj + build.scr，
        /// 再交给 AutoCAD 的 MAKELISPAPP（有 .prv 时用 _R 重建）。
        ///
        /// 可选"先保护源码"：保护后的副本进 Build\src，由它生成 .prj ——
        /// 这样 VLX 里的 FAS 是从低可读性源码编译出来的，双层保护。
        /// </summary>
        private void BuildVlx()
        {
            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                Log("未找到 LISP 文件，无法打包 VLX。");
                MessageBox.Show("没有可打包的 LISP 源文件。\n\n先打开一个 LISP 工程（.fplisp / .prj / 文件夹）。",
                    "编译为 VLX", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string suggestedName = _project != null && !string.IsNullOrEmpty(_project.Name)
                ? _project.Name : "FreePress";
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "VLX 应用包 (*.vlx)|*.vlx",
                FileName = suggestedName + ".vlx",
                Title = "输出 VLX",
                InitialDirectory = Path.GetDirectoryName(files[0])
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            MessageBoxResult protect = MessageBox.Show(
                "打包前是否先做源码保护？\n\n"
                + "是：先去注释 / 压缩 / 混淆形参（每步都做等价校验），再从保护后的副本编译；\n"
                + "否：直接用现有源码编译。",
                "编译为 VLX", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (protect == MessageBoxResult.Cancel)
            {
                return;
            }

            string work = Path.Combine(Path.GetDirectoryName(dialog.FileName) ?? ".",
                Path.GetFileNameWithoutExtension(dialog.FileName) + "_Build");
            var options = new Project.VlxBuildOptions
            {
                ProjectName = Path.GetFileNameWithoutExtension(dialog.FileName).ToUpperInvariant(),
                Sources = files,
                OutputVlx = dialog.FileName,
                WorkDirectory = work,
                ProtectSources = protect == MessageBoxResult.Yes,
                ProtectionLevel = Security.LispProtectionLevel.Compact,
                AcadExe = Project.LispVlxBuilder.FindAcadExe()
            };

            buildOutput.Items.Clear();
            bottomTabs.SelectedIndex = 0;
            SetStatus("正在打包 VLX…");
            Log("开始打包 VLX：" + files.Count + " 个源文件 → " + dialog.FileName);

            Task.Run(() =>
            {
                Project.VlxBuildResult result = Project.LispVlxBuilder.Build(options, line =>
                {
                    SafeUi(() => buildOutput.Items.Add(line));
                });
                SafeUi(() =>
                {
                    buildOutput.Items.Add(result.Message);
                    SetStatus(result.Success ? "VLX 构建成功。" : "VLX 构建未完成，见输出面板。");
                    Log(result.Message);
                    if (result.Success)
                    {
                        MessageBox.Show(result.Message, "编译为 VLX",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            });
        }

        /// <summary>
        /// 使用 VLForge 编译 LISP 源码为 FAS/VLX，无需 AutoCAD。
        /// VLForge 是 100% 独立的 AutoLISP 编译器，不依赖任何 Windows COM/DDE 组件。
        /// </summary>
        private void BuildVlxWithVlForge()
        {
            BuildWithVlForge(false);
        }

        /// <summary>
        /// 使用 VLForge 编译单个文件为 FAS。
        /// </summary>
        private void BuildFasWithVlForge()
        {
            BuildWithVlForge(true);
        }

        /// <summary>
        /// VLForge 编译核心逻辑。fasOnly=true 只生成 .fas，否则打包 .vlx。
        /// </summary>
        private void BuildWithVlForge(bool fasOnly)
        {
            var vlforge = Project.VlForgeService.Instance;
            if (!vlforge.IsAvailable)
            {
                Log("VLForge 不可用。请确保 packages/vlforge-v0.3.0-windows-x86_64/vlforge.exe 存在。");
                MessageBox.Show(
                    "VLForge 不可用。\n\n"
                    + "请确保以下文件存在：\n"
                    + "packages/vlforge-v0.3.0-windows-x86_64/vlforge.exe\n\n"
                    + "VLForge 是独立的 AutoLISP 编译器，无需安装 AutoCAD。\n"
                    + "下载地址：https://github.com/HexTTX/VLForge",
                    "VLForge 编译", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            List<string> files = ResolveLispFiles();
            if (files.Count == 0)
            {
                Log("未找到 LISP 文件。");
                MessageBox.Show("没有可编译的 LISP 源文件。\n\n先打开一个 LISP 工程（.fplisp / .prj / 文件夹）。",
                    "VLForge 编译", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string suggestedName = _project != null && !string.IsNullOrEmpty(_project.Name)
                ? _project.Name : "FreePress";

            Microsoft.Win32.SaveFileDialog dialog;
            string outputPath;

            if (fasOnly)
            {
                // FAS 模式：选择输出目录
                var folderDialog = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = "选择 FAS 输出目录",
                    SelectedPath = Path.GetDirectoryName(files[0]) ?? ""
                };
                if (folderDialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;
                outputPath = folderDialog.SelectedPath;
            }
            else
            {
                // VLX 模式：选择输出文件
                dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "VLX 应用包 (*.vlx)|*.vlx",
                    FileName = suggestedName + ".vlx",
                    Title = "VLForge 输出 VLX",
                    InitialDirectory = Path.GetDirectoryName(files[0])
                };
                if (dialog.ShowDialog(this) != true)
                    return;
                outputPath = dialog.FileName;
            }

            // 询问优化等级
            var optResult = MessageBox.Show(
                "使用全量链接优化（LSA）？\n\n"
                + "是 = 全量优化（死代码消除、跨文件链接，推荐）\n"
                + "否 = 标准编译（快速，保留全部符号）",
                "VLForge 优化等级", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (optResult == MessageBoxResult.Cancel)
                return;

            var optimization = optResult == MessageBoxResult.Yes
                ? Project.VlForgeOptimization.FullOptimize
                : Project.VlForgeOptimization.Standard;

            buildOutput.Items.Clear();
            bottomTabs.SelectedIndex = 0;
            SetStatus(fasOnly ? "VLForge 正在编译 FAS…" : "VLForge 正在打包 VLX…");
            Log($"VLForge 编译：{files.Count} 个源文件 → {outputPath}");
            Log($"VLForge 路径：{vlforge.VlForgePath}");

            Task.Run(() =>
            {
                Project.VlForgeBuildResult result;
                if (fasOnly)
                {
                    result = vlforge.BuildVlx(files, outputPath, optimization,
                        separateNamespace: false, protect: true,
                        log: line => SafeUi(() => buildOutput.Items.Add(line)));
                    // FAS 模式：重新指定输出目录
                    var fasOptions = new Project.VlForgeBuildOptions
                    {
                        InputFiles = files,
                        OutputPath = outputPath,
                        Optimization = optimization,
                        NoObjectFile = true,
                        NoPdb = true,
                        ForceRebuild = true
                    };
                    result = vlforge.Build(fasOptions,
                        line => SafeUi(() => buildOutput.Items.Add(line)));
                }
                else
                {
                    result = vlforge.BuildVlx(files, outputPath, optimization,
                        separateNamespace: false, protect: true,
                        log: line => SafeUi(() => buildOutput.Items.Add(line)));
                }

                SafeUi(() =>
                {
                    buildOutput.Items.Add(result.Message);
                    if (result.ProducedFiles.Count > 0)
                    {
                        buildOutput.Items.Add("产出文件：");
                        foreach (var f in result.ProducedFiles)
                            buildOutput.Items.Add("  " + f);
                    }
                    if (!string.IsNullOrEmpty(result.StdError))
                    {
                        buildOutput.Items.Add("[VLForge stderr]");
                        buildOutput.Items.Add(result.StdError);
                    }
                    SetStatus(result.Success ? "VLForge 编译成功。" : "VLForge 编译未完成，见输出面板。");
                    Log(result.Message);
                    if (result.Success)
                    {
                        // 解析诊断信息并注入问题面板
                        var diags = Project.VlForgeOutputParser.ParseDiagnostics(result.StdOutput);
                        if (diags.Count > 0)
                        {
                            var problems = Project.VlForgeOutputParser.ToProblemItems(diags);
                            foreach (var p in problems)
                            {
                                var diag = new Diagnostic
                                {
                                    Message = p.Message,
                                    Severity = p.Severity == "error" ? MarkerSeverity.Error : MarkerSeverity.Warning,
                                    StartLine = p.Line,
                                    StartColumn = p.Column,
                                    Source = p.Source ?? "VLForge",
                                    Code = p.Code
                                };
                                DiagnosticCollection.Instance.Add(p.File ?? "", diag);
                            }
                            Log($"VLForge 诊断：{problems.Count} 条");
                        }
                        MessageBox.Show(result.Message, "VLForge 编译",
                            MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            });
        }

        /// <summary>构建 → 加密与混淆（直接开窗口，省得到工具菜单找）。</summary>
        // ------------------------------------------------------------------
        // AutoCAD 连接
        //
        // 这三个入口解决的正是"点运行提示加载成功、CAD 里什么都没发生"：
        // 让用户能一眼看到现在到底连没连上，并且能从 IDE 直接把 CAD 拉起来。
        // ------------------------------------------------------------------

        /// <summary>刷新状态栏的 CAD 指示（每 3 秒一次，成本只有读一个心跳文件）。</summary>
        private void RefreshCadStatus()
        {
            if (sbCad == null)
            {
                return;
            }
            try
            {
                CadProbe probe = CadConnection.Probe();
                switch (probe.State)
                {
                    case CadState.Connected:
                        // 桥插件版本对不上时用警告色：旧插件在 CAD 进程里换不掉，
                        // 用户必须重启 AutoCAD 才会看到新行为。
                        sbCad.Text = probe.StalePlugin
                            ? "CAD：已连接 (PID " + probe.ProcessId + ") · 桥插件旧版"
                            : "CAD：已连接 (PID " + probe.ProcessId + ")";
                        sbCad.Foreground = probe.StalePlugin
                            ? TryBrush("IdeWarningBrush", Brushes.Orange)
                            : TryBrush("IdeSuccessBrush", Brushes.LimeGreen);
                        sbCad.ToolTip = probe.Detail;
                        break;
                    case CadState.RunningNotLoaded:
                        sbCad.Text = "CAD：已启动但未加载桥";
                        sbCad.Foreground = TryBrush("IdeWarningBrush", Brushes.Orange);
                        sbCad.ToolTip = probe.Detail + "\n" + CadConnection.NetloadHint();
                        break;
                    default:
                        sbCad.Text = "CAD：未启动";
                        sbCad.Foreground = TryBrush("ThirdlyTextBrush", Brushes.Gray);
                        sbCad.ToolTip = probe.Detail;
                        break;
                }
            }
            catch
            {
                // 状态栏刷新失败不能影响主流程
            }
        }

        /// <summary>从主题资源取画刷，取不到用回退值（状态栏这种地方不能因为缺资源就崩）。</summary>
        private Brush TryBrush(string key, Brush fallback)
        {
            try
            {
                object value = TryFindResource(key);
                return value as Brush ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private void CheckCadConnection()
        {
            CadProbe probe = CadConnection.Probe();
            RefreshCadStatus();
            string text = probe.Detail;
            if (probe.State != CadState.Connected)
            {
                text += "\n\n桥插件：" + (string.IsNullOrEmpty(CadConnection.FindBridgeDll())
                    ? "未找到 " + CadConnection.BridgeDllName
                    : CadConnection.FindBridgeDll())
                    + "\n在 CAD 命令行执行这条即可连上：\n" + CadConnection.NetloadHint();
            }
            Log("[CAD] " + probe.Detail);
            MessageBox.Show(text, "AutoCAD 连接", MessageBoxButton.OK,
                probe.State == CadState.Connected ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private void LaunchCadAndConnect()
        {
            if (CadConnection.Probe().State == CadState.Connected)
            {
                SetStatus("AutoCAD 已经连接。");
                return;
            }
            SetStatus("正在启动 AutoCAD…");
            Log("[CAD] 正在启动 AutoCAD…");
            Task.Run(() =>
            {
                string error = CadConnection.StartCadAndWait(180, Log);
                SafeUi(() =>
                {
                    RefreshCadStatus();
                    if (string.IsNullOrEmpty(error))
                    {
                        SetStatus("AutoCAD 已连接。");
                        Log("[CAD] 已连接，可以运行 / 调试 LISP 了。");
                    }
                    else
                    {
                        SetStatus("连接 AutoCAD 失败。");
                        Log("[CAD] " + error);
                        MessageBox.Show(error, "AutoCAD 连接", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                });
            });
        }

        private void RegisterCadAutoLoad()
        {
            string message;
            bool ok = CadConnection.RegisterAutoLoad(out message);
            Log("[CAD] " + message);
            MessageBox.Show(message, "登记自动加载", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private void CopyNetloadCommand()
        {
            string command = CadConnection.NetloadHint();
            try
            {
                Clipboard.SetText(command);
                SetStatus("NETLOAD 命令已复制，粘贴到 AutoCAD 命令行即可。");
                Log("[CAD] 已复制：" + command);
            }
            catch (Exception ex)
            {
                MessageBox.Show(command, "请手工复制到 AutoCAD 命令行（" + ex.Message + "）");
            }
        }

        private void ShowObfuscation()
        {
            try
            {
                // 当前编辑器是 .dll/.exe 之外的场景下也允许打开，窗口里自己选文件
                new Security.ObfuscationWindow { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                Log("打开混淆窗口失败: " + ex);
                MessageBox.Show("打开加密与混淆窗口失败：\n\n" + ex.Message,
                    "加密与混淆", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>工具 → 本机 AI 软件探测与配置。</summary>
        private void ShowAiDiscovery()
        {
            try
            {
                new Ai.AiDiscoveryWindow { Owner = this }.ShowDialog();
            }
            catch (Exception ex)
            {
                Log("打开 AI 探测窗口失败: " + ex);
                MessageBox.Show("打开 AI 探测窗口失败：\n\n" + ex.Message,
                    "本机 AI 软件", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>扩展管理：启用/禁用 + 看贡献 + 重载。</summary>
        private void ShowExtensionManager()
        {
            try
            {
                var window = new Plugins.ExtensionManagerWindow(_extensions, () => ReloadExtensions(false))
                {
                    Owner = this
                };
                window.ShowDialog();
                // 扩展可能被禁用/启用过，回来重刷一次高亮与命令表
                ReloadExtensions(false);
                RefreshAllEditorsHighlighting();
            }
            catch (Exception ex)
            {
                Log("打开扩展管理失败: " + ex);
                MessageBox.Show("打开扩展管理失败：\n\n" + ex.Message,
                    "扩展管理", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>打开 / 定位 IDE 的设置文件目录（ide.json、ai.json、extensions.json 都在这）。</summary>
        private void OpenSettingsFolder()
        {
            OpenFolderInExplorer(UI.Wpf.IdeSettings.ConfigDirectory, "设置目录");
        }

        /// <summary>在资源管理器里打开一个目录（不存在就建）。</summary>
        private void OpenFolderInExplorer(string folder, string label)
        {
            try
            {
                Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = folder,
                    UseShellExecute = true
                });
                SetStatus(label + ": " + folder);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开" + label + "失败: " + ex.Message, "工具",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OpenExtensionFolder()
        {
            string ideDir = Path.GetDirectoryName(typeof(MainWindow).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            string folder = Path.Combine(ideDir, "extensions");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }

        // ==================================================================
        // 帮助
        // ==================================================================

        /// <summary>
        /// 打开使用说明（docs/USER-GUIDE.html，用系统默认浏览器打开）。
        ///
        /// 为什么不塞进 MessageBox：整份指南有十几节、带表格和步骤图，塞弹窗里没法看，
        /// 也没法打印/搜索。HTML 版由 docs/USER-GUIDE.md 生成，改文档时两边一起改。
        /// </summary>
        private void ShowUserGuide()
        {
            try
            {
                string path = FindUserGuideFile();
                if (string.IsNullOrEmpty(path))
                {
                    MessageBox.Show(
                        "没找到使用说明文件。\n\n"
                        + "部署后应该在：<IDE 目录>\\docs\\USER-GUIDE.html\n"
                        + "源码里在：FreePressIde\\docs\\USER-GUIDE.html",
                        "使用说明", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
                SetStatus("已打开使用说明: " + path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开使用说明失败: " + ex.Message, "使用说明",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>沿程序目录向上找 docs/USER-GUIDE.html（开发时 exe 在 bin\Debug\net9.0-windows）。</summary>
        private static string FindUserGuideFile()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 7 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "docs", "USER-GUIDE.html");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\', '/'));
                if (parent == null)
                {
                    break;
                }
                dir = parent.FullName;
            }
            return null;
        }

        private void ShowShortcuts()
        {
            MessageBox.Show(
                "文件\n" +
                "  Ctrl+N            新建文件（AutoLISP / C# / XAML 模板）\n" +
                "  Ctrl+O            打开文件\n" +
                "  Ctrl+S / Ctrl+Shift+S   保存 / 全部保存\n" +
                "  Ctrl+W            关闭当前标签页\n" +
                "  Ctrl+P            快速打开文件\n" +
                "  Ctrl+Shift+P      命令面板\n\n" +
                "编辑\n" +
                "  Ctrl+F            查找 / 替换\n" +
                "  Ctrl+/            切换行注释\n" +
                "  Shift+Alt+F       格式化文档\n" +
                "  F12 / Shift+F12   转到定义 / 查找引用\n" +
                "  F2                重命名符号\n" +
                "  Ctrl+G            转到行\n" +
                "  Ctrl+Shift+O      大纲\n\n" +
                "编辑 · 行与视图（VS Code 同键）\n" +
                "  Alt+↑ / Alt+↓     上移 / 下移当前行（或选中行）\n" +
                "  Shift+Alt+↓       向下复制当前行\n" +
                "  Ctrl+Shift+K      删除当前行\n" +
                "  Alt+Z             切换自动换行\n" +
                "  Ctrl+= / Ctrl+-   放大 / 缩小字号\n" +
                "  Ctrl+0            重置字号\n" +
                "  Ctrl+Tab          下一个标签页（加 Shift 反向）\n" +
                "  Ctrl+1 ... Ctrl+9 跳到第 N 个标签页\n\n" +
                "构建 / 调试\n" +
                "  Ctrl+B            构建（LISP = 全工程检查）\n" +
                "  Ctrl+F5 / F5      运行 / 调试\n" +
                "  F10 / F11 / Shift+F11    步过 / 步入 / 步出\n" +
                "  Shift+F5                 停止调试\n" +
                "  F9                切换断点\n" +
                "  Ctrl+Enter        求值选中 / 当前行\n\n" +
                "面板 / 设计器\n" +
                "  Ctrl+Alt+A        AI 助手\n" +
                "  Ctrl+Alt+G        Git 面板\n" +
                "  Ctrl+Alt+D / P    DCL 设计器 / 预览\n" +
                "  Ctrl+Alt+X        XAML 设计器\n" +
                "  Ctrl+Alt+F        函数库\n" +
                "  Ctrl+Alt+E        解释选中代码\n" +
                "  Ctrl+Shift+F      在工程中查找\n",
                "快捷键一览", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ==================================================================
        // 对齐 AutoLISP 扩展：代码区域 / 文档注释 / 在线帮助 / 工程编辑
        // ==================================================================

        private void InsertRegion()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || editor.CodeLanguage != "Lisp")
            {
                SetStatus("插入代码区域仅用于 AutoLISP 文件。");
                return;
            }
            string name = Prompt("插入代码区域", "区域名称：", "区域");
            if (name == null)
            {
                return;
            }
            editor.InsertSnippet(LispEditorServices.BuildRegion(name.Trim()));
            SetStatus("已插入 #region（折叠器会识别）。");
        }

        private void GenerateDocumentation()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || editor.CodeLanguage != "Lisp")
            {
                SetStatus("生成文档注释仅用于 AutoLISP 文件。");
                return;
            }
            int line = editor.TextArea.Caret.Line;
            int insertLine;
            string doc = LispEditorServices.BuildDocumentation(editor.Text, line, out insertLine);
            if (string.IsNullOrEmpty(doc))
            {
                MessageBox.Show("当前行不是 (defun ...) 定义行。把光标放到函数定义那一行再试。", "生成文档注释",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string newLine = editor.Text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            int offset = editor.Document.GetLineByNumber(insertLine).Offset;
            editor.Document.Insert(offset, doc + newLine);
            SetStatus("已在第 " + insertLine + " 行前插入文档注释。");
            Log("生成文档注释: " + (editor.FilePath ?? "未命名") + " 第 " + insertLine + " 行");
        }

        private void OpenOnlineHelp()
        {
            CodeEditor editor = CurrentEditor();
            string symbol = SymbolAtCaret(editor);
            if (string.IsNullOrEmpty(symbol))
            {
                symbol = Prompt("在线帮助", "要查询的 AutoLISP 函数名：", string.Empty);
            }
            if (string.IsNullOrEmpty(symbol))
            {
                return;
            }
            symbol = symbol.Trim();
            LispBuiltinFunction fn = LispFunctionDatabase.Instance.Find(symbol);
            string local = fn != null ? LispFunctionDatabase.Instance.GetCallTip(symbol) : null;
            string url = "https://help.autodesk.com/view/OARX/2024/ENU/?query=" + Uri.EscapeDataString(symbol);
            string message = string.IsNullOrEmpty(local)
                ? "本地函数库没有 " + symbol + " 的说明。\n\n是否在浏览器中打开 Autodesk 帮助？"
                : local + "\n\n是否同时在浏览器中打开 Autodesk 帮助？";
            if (MessageBox.Show(message, "AutoLISP 帮助 — " + symbol, MessageBoxButton.YesNo,
                MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = url,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    Log("打开帮助失败: " + ex.Message);
                }
            }
        }

        /// <summary>菜单/命令面板入口：把"当前编辑器里的文件"加入工程。</summary>
        private void AddFileToProject()
        {
            CodeEditor editor = CurrentEditor();
            AddPathToProject(editor != null ? editor.FilePath : null);
        }

        /// <summary>把指定路径的文件加入当前 LISP 工程（工程树右键也走这里）。</summary>
        /// <summary>当前工程实际可编辑的工程文件（.sln 时落到它包含的 csproj）。</summary>
        private string EffectiveProjectFile()
        {
            string path = _activeProjectPath;
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            if (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
            {
                return _project != null && !string.IsNullOrEmpty(_project.CsprojPath)
                    ? _project.CsprojPath
                    : path;
            }
            return path;
        }

        /// <summary>把指定路径的文件加入当前工程（LISP / C# / C++ 都走 ProjectFileEditor）。</summary>
        private void AddPathToProject(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
            {
                MessageBox.Show("先把文件保存到磁盘，再加入工程。", "添加文件到工程",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string projectFile = EffectiveProjectFile();
            if (string.IsNullOrEmpty(projectFile))
            {
                MessageBox.Show("当前没有打开的工程。", "添加文件到工程",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                ProjectEditResult result = ProjectFileEditor.AddFiles(projectFile, new[] { file });
                if (!result.Changed)
                {
                    SetStatus(result.Message);
                    Log("未修改工程：" + result.Message);
                    return;
                }
                Log("已加入工程: " + Path.GetFileName(file) + " → " + Path.GetFileName(projectFile)
                    + "（" + result.Message + "）");
                SetStatus("已加入工程 " + Path.GetFileName(file));
                RefreshProjectTree();
                if (_project != null && _project.HasLisp)
                {
                    RebuildIndexFromProject();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("加入工程失败: " + ex.Message, "添加文件到工程", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>菜单/命令面板入口：把"当前编辑器里的文件"移出工程。</summary>
        private void RemoveFileFromProject()
        {
            CodeEditor editor = CurrentEditor();
            RemovePathFromProject(editor != null ? editor.FilePath : null);
        }

        /// <summary>把指定路径的文件从工程文件里移除（磁盘文件保留）。</summary>
        private void RemovePathFromProject(string file)
        {
            if (string.IsNullOrEmpty(file))
            {
                MessageBox.Show("先打开工程并选中要移除的文件。", "从工程移除文件",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string projectFile = EffectiveProjectFile();
            if (string.IsNullOrEmpty(projectFile))
            {
                MessageBox.Show("当前没有打开的工程。", "从工程移除文件",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                ProjectEditResult result = ProjectFileEditor.RemoveFiles(projectFile, new[] { file });
                if (!result.Changed)
                {
                    SetStatus(result.Message);
                    return;
                }
                Log("已从工程移除: " + Path.GetFileName(file) + "（" + result.Message + "）");
                SetStatus("已从工程移除 " + Path.GetFileName(file));
                RefreshProjectTree();
                if (_project != null && _project.HasLisp)
                {
                    RebuildIndexFromProject();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("移除失败: " + ex.Message, "从工程移除文件", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private static readonly string[] TextExtensions =
            { ".lsp", ".lisp", ".mnl", ".dcl", ".prj", ".fplisp", ".cs", ".xaml", ".xml", ".json", ".md", ".txt", ".ini" };

        private void FindInProject()
        {
            string keyword = Prompt("在工程中查找", "查找内容（按正则解析，纯文本也能用）：", string.Empty);
            if (string.IsNullOrEmpty(keyword))
            {
                return;
            }
            Regex regex;
            try
            {
                regex = new Regex(keyword, RegexOptions.Compiled);
            }
            catch
            {
                regex = new Regex(Regex.Escape(keyword), RegexOptions.Compiled);
            }

            _refRows.Clear();
            refResults.Items.Clear();
            int limit = 2000;
            foreach (string file in CollectProjectFiles())
            {
                if (TextExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()) == false)
                {
                    continue;
                }
                CodeEditor open = FindEditor(file);
                string text = open != null ? open.Text : (File.Exists(file) ? SafeReadAll(file) : null);
                if (text == null)
                {
                    continue;
                }
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach (Match match in regex.Matches(lines[i]))
                    {
                        var row = new ReferenceRow
                        {
                            File = file,
                            Line = i + 1,
                            Column = match.Index + 1,
                            Text = lines[i]
                        };
                        _refRows.Add(row);
                        refResults.Items.Add(row);
                        if (_refRows.Count >= limit)
                        {
                            break;
                        }
                    }
                    if (_refRows.Count >= limit)
                    {
                        break;
                    }
                }
                if (_refRows.Count >= limit)
                {
                    Log("查找结果超过 " + limit + " 条，已截断。");
                    break;
                }
            }
            bottomTabs.SelectedIndex = 2;
            SetStatus("工程内查找 “" + keyword + "”：" + _refRows.Count + " 处");
            Log("工程内查找 “" + keyword + "”：" + _refRows.Count + " 处");
        }

        private static string SafeReadAll(string file)
        {
            try { return File.ReadAllText(file); }
            catch { return null; }
        }

        private void ReplaceInProject()
        {
            string find = Prompt("在工程中替换", "查找内容：", string.Empty);
            if (string.IsNullOrEmpty(find))
            {
                return;
            }
            string replace = Prompt("在工程中替换", "替换为（“" + find + "”）：", string.Empty);
            if (replace == null)
            {
                return;
            }
            var regex = new Regex(Regex.Escape(find), RegexOptions.Compiled);
            var targets = new List<string>();
            foreach (string file in CollectProjectFiles())
            {
                if (TextExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()) == false)
                {
                    continue;
                }
                CodeEditor open = FindEditor(file);
                string text = open != null ? open.Text : (File.Exists(file) ? SafeReadAll(file) : null);
                if (text != null && text.IndexOf(find, StringComparison.Ordinal) >= 0)
                {
                    targets.Add(file);
                }
            }
            if (targets.Count == 0)
            {
                SetStatus("工程里没有匹配 “" + find + "” 的文件。");
                return;
            }
            if (MessageBox.Show("将在 " + targets.Count + " 个文件里把 “" + find + "” 替换为 “" + replace + "”，继续？",
                "在工程中替换", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }
            int files = 0;
            foreach (string file in targets)
            {
                CodeEditor open = FindEditor(file);
                string text = open != null ? open.Text : File.ReadAllText(file);
                string updated = regex.Replace(text, replace.Replace("$", "$$"));
                if (string.Equals(text, updated, StringComparison.Ordinal))
                {
                    continue;
                }
                if (open != null)
                {
                    open.Document.Text = updated;
                }
                else
                {
                    File.WriteAllText(file, updated);
                }
                files++;
                Log("替换写入: " + file);
            }
            SetStatus("替换完成：" + files + " 个文件");
            Log("工程内替换 “" + find + "” → “" + replace + "”，共 " + files + " 个文件。");
            RebuildIndexFromProject();
        }

        // ==================================================================
        // 索引
        // ==================================================================

        /// <summary>重建 LISP 工作区索引（定义/引用/重命名依赖它）。</summary>
        private void RebuildIndexFromProject()
        {
            List<string> files = _project != null && _project.LispFiles.Count > 0
                ? new List<string>(_project.LispFiles)
                : CollectProjectFiles().Where(IdeProjectInfo.IsLispSource).ToList();
            if (files.Count == 0)
            {
                Log("没有 LISP 文件可建索引。");
                return;
            }
            Task.Run(() =>
            {
                var index = new LispWorkspaceIndex();
                int ok = 0;
                foreach (string file in files)
                {
                    try
                    {
                        if (File.Exists(file))
                        {
                            index.AddFile(file);
                            ok++;
                        }
                    }
                    catch
                    {
                        // 单个文件解析失败跳过
                    }
                }
                SafeUi(() =>
                {
                    _lispIndex = index;
                    Log("符号索引：" + ok + " 个文件，可 F12 转到定义 / Shift+F12 查找引用 / F2 重命名。");
                });
            });
        }

        // ==================================================================
        // DCL：预览 / 设计器 / 从 LISP 提取内嵌对话框
        // ==================================================================

        /// <summary>
        /// 当前编辑器里的 DCL 文本：
        /// ① .dcl 文件直接用；② .lsp 里 (write-line "...") 拼出来的内嵌 DCL 现抽；
        /// ③ 其它情况（新建成 DCL 语言的未保存文档）就看内容里有没有 ": dialog"。
        /// </summary>
        private bool TryGetCurrentDcl(out string source, out string path, out string message)
        {
            source = null;
            path = null;
            message = null;
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                message = "请先打开一个 .dcl 文件，或一个含内嵌 DCL 的 AutoLISP 文件。";
                return false;
            }
            string text = editor.Text ?? string.Empty;
            string file = editor.FilePath ?? string.Empty;
            string ext = string.IsNullOrEmpty(file) ? string.Empty : Path.GetExtension(file).ToLowerInvariant();

            if (ext == ".dcl" || string.Equals(editor.CodeLanguage, "DCL", StringComparison.OrdinalIgnoreCase))
            {
                source = text;
                path = file;
                return true;
            }

            if (ext == ".lsp" || ext == ".lisp" || ext == ".mnl" || string.Equals(editor.CodeLanguage, "Lisp", StringComparison.OrdinalIgnoreCase))
            {
                List<Dcl.EmbeddedDcl> items = Dcl.DclExtractor.FromLisp(text, file);
                if (items.Count == 0)
                {
                    message = "这个 LISP 里没有找到 (write-line \"...\") 形式的 DCL。\n\n"
                        + "如果 DCL 是运行期用 (strcat ...) 整行拼出来的，可以先把生成的 .dcl 文件存盘再打开。";
                    return false;
                }
                source = Dcl.DclExtractor.BuildCombinedSource(items);
                path = file;
                int dynamic = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    dynamic += items[i].DynamicLines;
                }
                message = "从 " + Path.GetFileName(file) + " 提取 " + items.Count + " 段内嵌 DCL"
                    + (dynamic > 0 ? "（" + dynamic + " 行动态拼接行已省略）" : string.Empty);
                return true;
            }

            if (text.IndexOf(":dialog", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf(": dialog", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                source = text;
                path = file;
                return true;
            }

            message = "当前文件不是 DCL，也没有可提取的内嵌 DCL。";
            return false;
        }

        internal string AutomationDclProbe(bool openWindow)
        {
            CodeEditor editor = CurrentEditor();
            string file = editor != null && !string.IsNullOrEmpty(editor.FilePath)
                ? Path.GetFileName(editor.FilePath) : "(无)";
            string source;
            string path;
            string message;
            bool ok = TryGetCurrentDcl(out source, out path, out message);
            var sb = new System.Text.StringBuilder();
            int parts = 0;
            if (ok)
            {
                string ext = string.IsNullOrEmpty(path) ? "" : Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".lsp" || ext == ".lisp" || ext == ".mnl")
                {
                    parts = Dcl.DclExtractor.FromLisp(editor.Text ?? string.Empty, path).Count;
                }
                else
                {
                    parts = 1;
                }
            }
            sb.Append("editor=").Append(file)
              .Append(" ok=").Append(ok)
              .Append(" parts=").Append(parts);
            if (ok)
            {
                int dialog = 0;
                int tiles = 0;
                Dcl.DclDocument doc;
                string err;
                if (Dcl.DclParser.TryParse(source, out doc, out err))
                {
                    dialog = doc.Dialogs.Count;
                    tiles = doc.AllKeyTiles().Count;
                }
                sb.Append(" chars=").Append(source.Length)
                  .Append(" dialog=").Append(dialog)
                  .Append(" tiles=").Append(tiles);
                if (openWindow)
                {
                    try
                    {
                        Dcl.DclPreviewWindow window = new Dcl.DclPreviewWindow(source, path);
                        window.Owner = this;
                        window.Show();
                        sb.Append(" window=shown");
                    }
                    catch (Exception ex)
                    {
                        sb.Append(" window=FAIL:").Append(ex.Message);
                    }
                }
            }
            else
            {
                sb.Append(" message=").Append((message ?? string.Empty).Replace("\n", " "));
            }
            return sb.ToString();
        }

        private void OpenDclPreviewForCurrent()
        {
            string source;
            string path;
            string message;
            if (!TryGetCurrentDcl(out source, out path, out message))
            {
                MessageBox.Show(message, "DCL 预览", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Dcl.DclPreviewWindow window = new Dcl.DclPreviewWindow(source, path);
                window.Owner = this;
                window.Show();
                if (!string.IsNullOrEmpty(message))
                {
                    window.AppendLog(message);
                }
                SetStatus("DCL 预览：" + (string.IsNullOrEmpty(path) ? "未命名" : Path.GetFileName(path)));
            }
            catch (Exception ex)
            {
                MessageBox.Show("预览失败: " + ex.Message, "DCL 预览", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenDclDesignerForCurrent()
        {
            string source;
            string path;
            string message;
            if (!TryGetCurrentDcl(out source, out path, out message))
            {
                // 没有可用的 DCL 时给个示例，别让设计器空着
                Dcl.DclDesignerWindow empty = new Dcl.DclDesignerWindow();
                empty.Owner = this;
                empty.Show();
                SetStatus("DCL 设计器（示例）");
                return;
            }
            try
            {
                Dcl.DclDesignerWindow designer = new Dcl.DclDesignerWindow(source, path);
                designer.Owner = this;
                designer.Show();
                SetStatus("DCL 设计器：" + (string.IsNullOrEmpty(path) ? "未命名" : Path.GetFileName(path)));
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开设计器失败: " + ex.Message, "DCL 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ------------------------------------------------------------------
        // 从 CAD / UG 模板新建工程
        // ------------------------------------------------------------------

        /// <summary>
        /// 打开模板选择窗口：CAD C#/C++(ARX 多版本)/LISP，UG NXOpen C#/C++/GRIP/BlockStyler。
        /// 模板直接生成可编译的工程骨架与构建脚本。
        /// </summary>
        private void OpenDevTemplatePicker()
        {
            string folder = _project != null && !string.IsNullOrEmpty(_project.RootDirectory) && Directory.Exists(_project.RootDirectory)
                ? _project.RootDirectory
                : Environment.CurrentDirectory;
            try
            {
                var dlg = new DevTemplatePickerWindow(folder) { Owner = this };
                if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.CreatedDirectory))
                {
                    return;
                }
                SetStatus("已从模板创建工程：" + dlg.CreatedDirectory);
                // 以前只 RefreshProjectTree()：新建完工程树还停留在旧工程，用户得再手动打开一次。
                // 现在按工程文件优先级直接打开新工程（没有工程文件的 GRIP/OpenDCL 工程就打开目录）。
                string projectPath = PickCreatedProjectFile(dlg.CreatedFiles);
                OpenProject(string.IsNullOrEmpty(projectPath) ? dlg.CreatedDirectory : projectPath);
                if (dlg.CreatedFiles != null && dlg.CreatedFiles.Count > 0)
                {
                    string first = dlg.CreatedFiles.FirstOrDefault(IsTemplateSourceFile);
                    if (first != null)
                    {
                        switch (Path.GetExtension(first).ToLowerInvariant())
                        {
                            case ".dlx":
                                OpenDlxDesignerForPath(first);
                                break;
                            case ".fdcl":
                            case ".odcl":
                                OpenFdclDesignerForPath(first);
                                break;
                            case ".dcl":
                                OpenDclDesignerForPath(first);
                                break;
                            default:
                                OpenEditor(first);
                                break;
                        }
                    }
                }
                Log("从模板创建工程: " + dlg.CreatedDirectory);

                // 创建完给"下一步"：依赖、产物、加载方式与可执行步骤 —— 模板只生成文件是不够的。
                try
                {
                    var guide = new TemplateGuideWindow(dlg.CreatedTemplateId,
                        Path.GetFileName(dlg.CreatedDirectory.TrimEnd('\\', '/')),
                        dlg.CreatedDirectory, Build) { Owner = this };
                    guide.ShowDialog();
                }
                catch (Exception guideEx)
                {
                    Log("显示下一步失败（不影响工程）：" + guideEx.Message);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("从模板新建工程失败: " + ex.Message, "新建工程", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>模板产物里挑"工程文件"：sln &gt; vcxproj &gt; csproj &gt; prj/fplisp；没有则返回 null（按目录打开）。</summary>
        private static string PickCreatedProjectFile(IList<string> files)
        {
            if (files == null || files.Count == 0)
            {
                return null;
            }
            string[] priority = { ".sln", ".vcxproj", ".csproj", ".prj", ".fplisp" };
            foreach (string ext in priority)
            {
                string hit = files.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ext, StringComparison.OrdinalIgnoreCase));
                if (hit != null)
                {
                    return hit;
                }
            }
            return null;
        }

        private static bool IsTemplateSourceFile(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            switch (ext)
            {
                case ".lsp":
                case ".cs":
                case ".cpp":
                case ".c":
                case ".grip":
                case ".dcl":
                case ".odcl":
                case ".fdcl":
                case ".dlx":
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------
        // Fdcl 界面设计器（独立于 DCL，优先 HandyControl 控件）
        // ------------------------------------------------------------------

        /// <summary>打开 Fdcl 界面设计器。</summary>
        private void OpenFdclDesigner()
        {
            try
            {
                var designer = new FdclStudioWindow { Owner = this };
                designer.Show();
                SetStatus("Fdcl 界面设计器");
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 Fdcl 设计器失败: " + ex.Message, "Fdcl 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>从当前编辑器文件打开 Fdcl 设计器（支持 .fdcl/.odcl/.dcl/.lsp 文件）。</summary>
        private void OpenFdclDesignerForCurrent()
        {
            CodeEditor editor = CurrentEditor();
            string currentFile = editor != null ? (editor.FilePath ?? string.Empty) : string.Empty;
            OpenFdclDesignerForPath(currentFile);
        }

        /// <summary>按路径打开 Fdcl 设计器：.fdcl 直接读，其它（.odcl/.dcl/.lsp）先转换；路径无效时开空白设计器。</summary>
        private void OpenFdclDesignerForPath(string path)
        {
            string currentFile = path ?? string.Empty;
            if (string.IsNullOrEmpty(currentFile) || !File.Exists(currentFile))
            {
                OpenFdclDesigner();
                return;
            }
            string ext = Path.GetExtension(currentFile).ToLowerInvariant();
            if (ext != ".fdcl" && ext != ".odcl" && ext != ".dcl" && ext != ".lsp" && ext != ".lisp")
            {
                OpenFdclDesigner();
                return;
            }
            try
            {
                FdclDocument doc;
                if (ext == ".fdcl")
                {
                    doc = FdclSerializer.Load(currentFile);
                }
                else
                {
                    doc = OdclConverter.ConvertFromFile(currentFile);
                }
                var designer = new FdclStudioWindow { Owner = this };
                designer.LoadDocument(doc, currentFile);
                designer.Show();
                SetStatus("Fdcl 设计器：" + Path.GetFileName(currentFile));
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 Fdcl 设计器失败: " + ex.Message, "Fdcl 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ------------------------------------------------------------------
        // UG BlockStyler（.dlx）界面设计器
        // ------------------------------------------------------------------

        /// <summary>从当前编辑器打开 DLX 设计器；当前不是 .dlx 时开一个空白对话框。</summary>
        private void OpenDlxDesignerForCurrent()
        {
            CodeEditor editor = CurrentEditor();
            OpenDlxDesignerForPath(editor != null ? editor.FilePath : null);
        }

        /// <summary>按路径打开 DLX 设计器。路径为空或不是 .dlx 时新建一个对话框。</summary>
        private void OpenDlxDesignerForPath(string path)
        {
            try
            {
                Dlx.DlxDesignerWindow designer;
                if (!string.IsNullOrEmpty(path) && File.Exists(path) &&
                    string.Equals(Path.GetExtension(path), ".dlx", StringComparison.OrdinalIgnoreCase))
                {
                    designer = new Dlx.DlxDesignerWindow(path) { Owner = this };
                    SetStatus("UG BlockStyler 设计器：" + Path.GetFileName(path));
                }
                else
                {
                    designer = new Dlx.DlxDesignerWindow { Owner = this };
                    SetStatus("UG BlockStyler 设计器（新建对话框）");
                }
                designer.Show();
                Log("打开 DLX 设计器: " + (path ?? "(新建)"));
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 DLX 设计器失败: " + ex.Message, "UG BlockStyler 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        /// <summary>
        /// 工程树节点的右键菜单。VS 的"解决方案资源管理器"里最常用的几件事都在这里：
        /// 打开 / 打开方式 / 在资源管理器中显示 / 复制路径 / 新建 / 重命名 / 删除 / 设为启动。
        /// </summary>
        private ContextMenu BuildNodeContextMenu(ProjectNode node)
        {
            ContextMenu menu = new ContextMenu();
            if (node == null)
            {
                return menu;
            }
            string path = node.Path;
            bool isFile = !node.IsFolder && !node.IsProject && !string.IsNullOrEmpty(path) && File.Exists(path);

            if (isFile)
            {
                MenuItem open = new MenuItem { Header = "打开", FontWeight = FontWeights.SemiBold };
                open.Click += (s, e) => OpenNode(node);
                menu.Items.Add(open);

                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".xaml")
                {
                    MenuItem design = new MenuItem { Header = "在 XAML 设计器中打开" };
                    design.Click += (s, e) => OpenXamlDesigner(path);
                    menu.Items.Add(design);
                }
                MenuItem text = new MenuItem { Header = "用文本编辑器打开" };
                text.Click += (s, e) => OpenEditor(path);
                menu.Items.Add(text);

                if (ext == ".dcl")
                {
                    MenuItem dclDesign = new MenuItem { Header = "在 DCL 设计器中打开" };
                    dclDesign.Click += (s, e) => OpenDclDesignerForPath(path);
                    menu.Items.Add(dclDesign);
                }
                if (ext == ".dlx")
                {
                    MenuItem dlxDesign = new MenuItem { Header = "在 UG BlockStyler 设计器中打开" };
                    dlxDesign.Click += (s, e) => OpenDlxDesignerForPath(path);
                    menu.Items.Add(dlxDesign);
                }
                if (IdeProjectInfo.IsLispSource(path))
                {
                    MenuItem run = new MenuItem { Header = "在 CAD 中加载（NETLOAD/APPLOAD）" };
                    run.Click += (s, e) => { OpenEditor(path); OpenInCad(); };
                    menu.Items.Add(run);
                }
                menu.Items.Add(new Separator());
            }

            if (!string.IsNullOrEmpty(path) && (isFile || Directory.Exists(path)))
            {
                MenuItem reveal = new MenuItem { Header = "在资源管理器中显示" };
                reveal.Click += (s, e) => RevealInExplorer(path);
                menu.Items.Add(reveal);

                MenuItem copy = new MenuItem { Header = "复制完整路径" };
                copy.Click += (s, e) => CopyToClipboard(path);
                menu.Items.Add(copy);
                menu.Items.Add(new Separator());
            }

            if (node.IsFolder || node.IsProject)
            {
                string folder = node.IsProject && File.Exists(path) ? Path.GetDirectoryName(path) : path;
                MenuItem newFile = new MenuItem { Header = "新建文件…" };
                newFile.Click += (s, e) => NewFileInFolder(folder);
                menu.Items.Add(newFile);

                MenuItem newFolder = new MenuItem { Header = "新建文件夹…" };
                newFolder.Click += (s, e) => NewFolderIn(folder);
                menu.Items.Add(newFolder);

                MenuItem refresh = new MenuItem { Header = "刷新" };
                refresh.Click += (s, e) => RefreshProjectTree();
                menu.Items.Add(refresh);

                if (node.IsProject)
                {
                    MenuItem build = new MenuItem { Header = "构建此工程" };
                    build.Click += (s, e) => { OpenProject(path); Build(); };
                    menu.Items.Add(build);

                    MenuItem props = new MenuItem { Header = "工程属性…" };
                    props.Click += (s, e) => ShowProjectProperties();
                    menu.Items.Add(props);
                }
                menu.Items.Add(new Separator());
            }

            if (isFile)
            {
                if (IdeProjectInfo.IsLispSource(path) && !string.IsNullOrEmpty(_activeProjectPath))
                {
                    MenuItem startup = new MenuItem { Header = "设为工程启动文件" };
                    startup.Click += (s, e) => SetStartupFile(path);
                    menu.Items.Add(startup);
                }

                MenuItem addProject = new MenuItem { Header = "加入当前工程" };
                addProject.Click += (s, e) => AddPathToProject(path);
                menu.Items.Add(addProject);

                MenuItem removeProject = new MenuItem { Header = "从工程中移除（保留文件）" };
                removeProject.Click += (s, e) => RemovePathFromProject(path);
                menu.Items.Add(removeProject);
                menu.Items.Add(new Separator());

                MenuItem rename = new MenuItem { Header = "重命名…" };
                rename.Click += (s, e) => RenameNode(node);
                menu.Items.Add(rename);

                MenuItem del = new MenuItem { Header = "删除…" };
                del.Click += (s, e) => DeleteNode(node);
                menu.Items.Add(del);
            }

            if (menu.Items.Count == 0)
            {
                MenuItem noop = new MenuItem { Header = "（该项没有可用操作）", IsEnabled = false };
                menu.Items.Add(noop);
            }
            return menu;
        }

        /// <summary>按节点类型决定"打开"该走哪条链路（图片/设计器/文本）。</summary>
        private void OpenNode(ProjectNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.Path))
            {
                return;
            }
            string ext = Path.GetExtension(node.Path).ToLowerInvariant();
            if (ext == ".xaml") { OpenXamlDesigner(node.Path); return; }
            if (ext == ".dlx") { OpenDlxDesignerForPath(node.Path); return; }
            if (ext == ".fdb") { new FdclPackWindow(node.Path) { Owner = this }.ShowDialog(); return; }
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".bmp" || ext == ".ico")
            {
                new Xaml.ImageViewerWindow(node.Path).Show();
                return;
            }
            OpenEditor(node.Path);
        }

        private void RevealInExplorer(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }
                if (File.Exists(path))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
                }
                else if (Directory.Exists(path))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
                }
            }
            catch (Exception ex)
            {
                SetStatus("打开资源管理器失败: " + ex.Message);
            }
        }

        private void CopyToClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                SetStatus("已复制: " + text);
            }
            catch
            {
                SetStatus("复制失败（剪贴板被占用）");
            }
        }

        /// <summary>重命名磁盘文件（同步改名，避免"树上是新名字、磁盘还是旧名字"）。</summary>
        private void RenameNode(ProjectNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.Path) || !File.Exists(node.Path))
            {
                return;
            }
            PromptDialog dlg = new PromptDialog("重命名", "新文件名：", Path.GetFileName(node.Path));
            dlg.Owner = this;
            if (dlg.ShowDialog() != true)
            {
                return;
            }
            string name = (dlg.Value ?? string.Empty).Trim();
            if (name.Length == 0 || string.Equals(name, Path.GetFileName(node.Path), StringComparison.Ordinal))
            {
                return;
            }
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                MessageBox.Show("文件名包含非法字符。", "重命名", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string oldPath = node.Path;
            string target = Path.Combine(Path.GetDirectoryName(oldPath), name);
            if (File.Exists(target))
            {
                MessageBox.Show("目标文件已存在：" + target, "重命名", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                File.Move(oldPath, target);
            }
            catch (Exception ex)
            {
                MessageBox.Show("重命名失败: " + ex.Message, "重命名", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // 工程文件里的引用必须一起改：.prj 的 file= / .vcxproj 的 ClCompile Include /
            // 老式 .csproj 的 Compile Include 都不会自己跟着文件名走。
            int updated = SyncProjectReferences(oldPath, target);
            Log("已重命名: " + Path.GetFileName(oldPath) + " → " + name
                + (updated > 0 ? "（同步 " + updated + " 个工程文件）" : string.Empty));
            SetStatus("已重命名 " + name + (updated > 0 ? "，工程引用已同步" : string.Empty));
            RefreshProjectTree();
        }

        /// <summary>把重命名/移动同步到所有已打开工程的工程文件，返回改到引用的工程数。</summary>
        private int SyncProjectReferences(string oldPath, string newPath)
        {
            int updated = 0;
            foreach (string projectFile in ProjectFilesForSync())
            {
                try
                {
                    ProjectEditResult result = ProjectFileEditor.ReplacePath(projectFile, oldPath, newPath);
                    if (result.Changed)
                    {
                        updated++;
                        Log("  引用已更新：" + Path.GetFileName(projectFile) + " — " + result.Message);
                    }
                }
                catch (Exception ex)
                {
                    Log("  引用更新失败：" + projectFile + " — " + ex.Message);
                }
            }
            return updated;
        }

        /// <summary>所有可能引用该文件的工程文件（当前工程 + 其它已打开工程）。</summary>
        private IEnumerable<string> ProjectFilesForSync()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IdeProjectInfo info in _openProjects.ToList())
            {
                foreach (string candidate in new[] { info.Path, info.CsprojPath, info.CppProjectPath })
                {
                    if (string.IsNullOrEmpty(candidate))
                    {
                        continue;
                    }
                    if (Path.GetExtension(candidate).Equals(".sln", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!ProjectFileEditor.IsSupported(candidate))
                    {
                        continue;
                    }
                    if (seen.Add(candidate))
                    {
                        yield return candidate;
                    }
                }
            }
        }

        /// <summary>
        /// 删除文件。**优先送回收站**，不是直接抹掉 —— 手滑删错还能找回来。
        /// 回收站不可用时才退回普通删除（并且要二次确认）。
        /// </summary>
        private void DeleteNode(ProjectNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.Path) || !File.Exists(node.Path))
            {
                return;
            }
            MessageBoxResult confirm = MessageBox.Show(
                "确定删除这个文件吗？\n\n" + node.Path + "\n\n（会放进回收站，可从回收站还原；工程文件里的引用会同时移除）",
                "删除文件", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }
            string path = node.Path;
            // 先摘引用再删：反过来的话，删除成功后工程文件可能已经打不开/写入失败。
            int removedRefs = RemoveReferencesTo(path);
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                Log("已删除（回收站）: " + Path.GetFileName(path)
                    + (removedRefs > 0 ? "（同步清理 " + removedRefs + " 个工程文件引用）" : string.Empty));
                SetStatus("已删除 " + Path.GetFileName(path));
                RefreshProjectTree();
            }
            catch (Exception ex)
            {
                MessageBox.Show("删除失败: " + ex.Message, "删除文件", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>从所有已打开工程的工程文件里摘掉对某个文件的引用。</summary>
        private int RemoveReferencesTo(string file)
        {
            int changed = 0;
            foreach (string projectFile in ProjectFilesForSync())
            {
                try
                {
                    ProjectEditResult result = ProjectFileEditor.RemoveFiles(projectFile, new[] { file });
                    if (result.Changed)
                    {
                        changed++;
                        Log("  已从工程移除引用：" + Path.GetFileName(projectFile));
                    }
                }
                catch (Exception ex)
                {
                    Log("  移除引用失败：" + projectFile + " — " + ex.Message);
                }
            }
            return changed;
        }

        private void NewFileInFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                SetStatus("这个节点没有可用的目录。");
                return;
            }
            NewFileDialog dlg = new NewFileDialog(folder, _project != null ? _project.Name : string.Empty);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.FileName))
            {
                string full = Path.Combine(folder, dlg.FileName);
                try
                {
                    File.WriteAllText(full, dlg.FileContent ?? string.Empty, new System.Text.UTF8Encoding(false));
                    // 新建在工程目录里的源码要顺手进工程文件，否则 .prj / .vcxproj 里永远看不到它。
                    string projectFile = EffectiveProjectFile();
                    if (!string.IsNullOrEmpty(projectFile) && ProjectFileEditor.IsSupported(projectFile)
                        && full.StartsWith(Path.GetDirectoryName(projectFile) ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    {
                        ProjectEditResult added = ProjectFileEditor.AddFiles(projectFile, new[] { full });
                        if (added.Changed)
                        {
                            Log("新文件已加入工程：" + Path.GetFileName(full));
                        }
                    }
                    RefreshProjectTree();
                    OpenEditor(full);
                    SetStatus("已新建 " + dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("新建文件失败: " + ex.Message, "新建文件", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void NewFolderIn(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }
            PromptDialog dlg = new PromptDialog("新建文件夹", "文件夹名：", "NewFolder");
            dlg.Owner = this;
            if (dlg.ShowDialog() != true)
            {
                return;
            }
            string name = (dlg.Value ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(Path.Combine(folder, name));
                RefreshProjectTree();
                SetStatus("已新建文件夹 " + name);
            }
            catch (Exception ex)
            {
                MessageBox.Show("新建文件夹失败: " + ex.Message, "新建文件夹", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>把某个 LISP 文件设为工程的启动文件（调试时优先加载它）。</summary>
        private void SetStartupFile(string path)
        {
            if (string.IsNullOrEmpty(_activeProjectPath) || !File.Exists(path))
            {
                return;
            }
            try
            {
                string ext = Path.GetExtension(_activeProjectPath).ToLowerInvariant();
                if (ext == ".fplisp")
                {
                    LispProject project = LispProject.Load(_activeProjectPath);
                    project.ActiveFile = path;
                    project.Save();
                }
                else if (ext == ".prj")
                {
                    string[] lines = File.Exists(_activeProjectPath)
                        ? File.ReadAllLines(_activeProjectPath) : new string[0];
                    List<string> kept = lines.Where(l => !l.TrimStart().StartsWith("startup", StringComparison.OrdinalIgnoreCase)).ToList();
                    kept.Add("startup=" + path);
                    File.WriteAllLines(_activeProjectPath, kept.ToArray());
                }
                else
                {
                    SetStatus("目录型工程没有启动文件概念。");
                    return;
                }
                Log("启动文件: " + Path.GetFileName(path));
                SetStatus("启动文件已设为 " + Path.GetFileName(path));
                RefreshProjectTree();
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置启动文件失败: " + ex.Message, "启动文件", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>大纲列表的右键菜单：跳转 / 复制名称 / 查找引用 / 重命名。</summary>
        private void AttachOutlineContextMenu()
        {
            if (outlineList == null)
            {
                return;
            }
            ContextMenu menu = new ContextMenu();
            MenuItem go = new MenuItem { Header = "转到定义（跳到该行）", FontWeight = FontWeights.SemiBold };
            go.Click += (s, e) => JumpToOutlineSelection();
            menu.Items.Add(go);

            MenuItem copy = new MenuItem { Header = "复制名称" };
            copy.Click += (s, e) =>
            {
                LispOutlineItem item = SelectedOutlineItem();
                if (item != null) { CopyToClipboard(item.Name); }
            };
            menu.Items.Add(copy);

            MenuItem refs = new MenuItem { Header = "查找引用" };
            refs.Click += (s, e) =>
            {
                LispOutlineItem item = SelectedOutlineItem();
                if (item == null) { return; }
                JumpToOutlineSelection();
                SelectSymbolInCurrentEditor(item.Name);
                FindReferences();
            };
            menu.Items.Add(refs);

            MenuItem rename = new MenuItem { Header = "重命名符号…" };
            rename.Click += (s, e) =>
            {
                LispOutlineItem item = SelectedOutlineItem();
                if (item == null) { return; }
                JumpToOutlineSelection();
                SelectSymbolInCurrentEditor(item.Name);
                RenameSymbol();
            };
            menu.Items.Add(rename);

            outlineList.ContextMenu = menu;
        }

        private LispOutlineItem SelectedOutlineItem()
        {
            if (outlineList == null)
            {
                return null;
            }
            var item = outlineList.SelectedItem as ListBoxItem;
            return item != null ? item.Tag as LispOutlineItem : null;
        }

        /// <summary>
        /// 构建输出 / 查找引用 / 监视三块的右键菜单。
        /// 以前这三块只能双击跳转，想复制一行输出或删掉一个监视项没有入口 ——
        /// 补成与 VS Code 输出面板一致的操作集（复制、复制全部、清空）。
        /// </summary>
        private void AttachPanelContextMenus()
        {
            if (buildOutput != null)
            {
                ContextMenu menu = new ContextMenu();
                MenuItem copyLine = new MenuItem { Header = "复制选中行", FontWeight = FontWeights.SemiBold };
                copyLine.Click += (s, e) =>
                {
                    string text = buildOutput.SelectedItem as string;
                    if (!string.IsNullOrEmpty(text)) { CopyToClipboard(text); }
                };
                menu.Items.Add(copyLine);

                MenuItem copyAll = new MenuItem { Header = "复制全部输出" };
                copyAll.Click += (s, e) =>
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (object item in buildOutput.Items)
                    {
                        sb.AppendLine(item as string);
                    }
                    CopyToClipboard(sb.ToString());
                };
                menu.Items.Add(copyAll);

                MenuItem jump = new MenuItem { Header = "跳到对应位置" };
                jump.Click += (s, e) =>
                {
                    BuildIssue issue = BuildService.ParseLine(buildOutput.SelectedItem as string);
                    if (issue != null) { JumpToLocation(issue.File, issue.Line); }
                    else { SetStatus("这一行不是可跳转的编译/检查信息。"); }
                };
                menu.Items.Add(jump);

                menu.Items.Add(new Separator());
                MenuItem clear = new MenuItem { Header = "清空" };
                clear.Click += (s, e) => buildOutput.Items.Clear();
                menu.Items.Add(clear);
                buildOutput.ContextMenu = menu;
            }

            if (refResults != null)
            {
                ContextMenu menu = new ContextMenu();
                MenuItem copyLine = new MenuItem { Header = "复制选中行", FontWeight = FontWeights.SemiBold };
                copyLine.Click += (s, e) =>
                {
                    if (refResults.SelectedItem != null) { CopyToClipboard(refResults.SelectedItem.ToString()); }
                };
                menu.Items.Add(copyLine);

                MenuItem jump = new MenuItem { Header = "跳到该引用" };
                jump.Click += (s, e) =>
                {
                    var row = refResults.SelectedItem as ReferenceRow;
                    if (row != null) { JumpToLocation(row.File, row.Line); }
                };
                menu.Items.Add(jump);

                menu.Items.Add(new Separator());
                MenuItem clear = new MenuItem { Header = "清空结果" };
                clear.Click += (s, e) => { refResults.Items.Clear(); _refRows.Clear(); };
                menu.Items.Add(clear);
                refResults.ContextMenu = menu;
            }

            if (watchList != null)
            {
                ContextMenu menu = new ContextMenu();
                MenuItem reeval = new MenuItem { Header = "重新求值", FontWeight = FontWeights.SemiBold };
                reeval.Click += (s, e) => ReevaluateSelectedWatch();
                menu.Items.Add(reeval);

                MenuItem copyExpr = new MenuItem { Header = "复制表达式" };
                copyExpr.Click += (s, e) =>
                {
                    int index = watchList.SelectedIndex;
                    if (index >= 0 && index < _watch.Count) { CopyToClipboard(_watch[index].Expression); }
                };
                menu.Items.Add(copyExpr);

                MenuItem remove = new MenuItem { Header = "删除这一项" };
                remove.Click += (s, e) =>
                {
                    int index = watchList.SelectedIndex;
                    if (index >= 0 && index < _watch.Count)
                    {
                        _watch.RemoveAt(index);
                        RefreshWatchList();
                    }
                };
                menu.Items.Add(remove);

                menu.Items.Add(new Separator());
                MenuItem add = new MenuItem { Header = "添加监视…" };
                add.Click += (s, e) => AddWatch();
                menu.Items.Add(add);

                MenuItem clear = new MenuItem { Header = "清空全部" };
                clear.Click += (s, e) => { _watch.Clear(); RefreshWatchList(); };
                menu.Items.Add(clear);
                watchList.ContextMenu = menu;
            }
        }

        /// <summary>重新求值当前选中的监视项（右键与双击共用）。</summary>
        private void ReevaluateSelectedWatch()
        {
            int index = watchList != null ? watchList.SelectedIndex : -1;
            if (index < 0 || index >= _watch.Count)
            {
                return;
            }
            WatchEntry entry = _watch[index];
            entry.Value = EvalInterpreter.EvaluateExpression(entry.Expression);
            RefreshWatchList();
            SetStatus("重新求值: " + entry.Expression + " = " + entry.Value);
        }

        // ==================================================================
        // --menutest：菜单与命令的"有效性"回归
        // ==================================================================

        /// <summary>
        /// 无界面核对右键菜单与命令面板：
        ///   1) 每种工程节点（工程根 / 文件夹 / .lsp / .cs / .xaml / .dcl）都能构造出菜单；
        ///   2) 菜单项 Header 全部非空、没有相邻的两个分隔线、没有重复 Header；
        ///   3) 大纲 / 构建输出 / 查找引用 / 监视四个面板都有右键菜单且非空；
        ///   4) 命令面板每条命令都有执行体和标题，Id 不重复。
        /// 这些正是"看着有、点了没反应"最容易出问题的地方，固化成回归项。
        /// </summary>
        public void RunMenuSelfTest(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int failed = 0;
            log.AppendLine("MENUTEST  菜单 / 命令有效性核对");
            log.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine(new string('-', 62));

            // ---- 1. 工程树右键菜单 ----
            string tmpRoot = Path.Combine(Path.GetTempPath(), "freepress_menutest_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmpRoot);
                string lsp = Path.Combine(tmpRoot, "a.lsp");
                string cs = Path.Combine(tmpRoot, "b.cs");
                string xaml = Path.Combine(tmpRoot, "c.xaml");
                string dcl = Path.Combine(tmpRoot, "d.dcl");
                File.WriteAllText(lsp, "(defun c:x () (princ))" + Environment.NewLine, new System.Text.UTF8Encoding(false));
                File.WriteAllText(cs, "class B { }" + Environment.NewLine, new System.Text.UTF8Encoding(false));
                File.WriteAllText(xaml, "<UserControl xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" />" + Environment.NewLine, new System.Text.UTF8Encoding(false));
                File.WriteAllText(dcl, "x : dialog { label = \"t\"; }" + Environment.NewLine, new System.Text.UTF8Encoding(false));

                var cases = new List<Tuple<string, ProjectNode>>
                {
                    Tuple.Create("工程根", new ProjectNode { Name = "root", Path = tmpRoot, IsFolder = true, IsProject = true }),
                    Tuple.Create("文件夹", new ProjectNode { Name = "sub", Path = tmpRoot, IsFolder = true }),
                    Tuple.Create("LISP 文件", new ProjectNode { Name = "a.lsp", Path = lsp }),
                    Tuple.Create("C# 文件", new ProjectNode { Name = "b.cs", Path = cs, Kind = ProjectKind.CSharp }),
                    Tuple.Create("XAML 文件", new ProjectNode { Name = "c.xaml", Path = xaml }),
                    Tuple.Create("DCL 文件", new ProjectNode { Name = "d.dcl", Path = dcl }),
                    Tuple.Create("不存在的节点", new ProjectNode { Name = "gone", Path = Path.Combine(tmpRoot, "nope.lsp") })
                };

                foreach (var item in cases)
                {
                    int problems = 0;
                    ContextMenu menu;
                    try
                    {
                        menu = BuildNodeContextMenu(item.Item2);
                    }
                    catch (Exception ex)
                    {
                        log.AppendLine("[FAIL] " + item.Item1 + " 构造菜单抛异常: " + ex.Message);
                        failed++;
                        continue;
                    }
                    if (menu == null || menu.Items.Count == 0)
                    {
                        log.AppendLine("[FAIL] " + item.Item1 + " 菜单为空");
                        failed++;
                        continue;
                    }
                    var headers = new List<string>();
                    bool lastWasSeparator = false;
                    foreach (object raw in menu.Items)
                    {
                        MenuItem mi = raw as MenuItem;
                        if (mi == null)
                        {
                            // Separator
                            if (lastWasSeparator)
                            {
                                log.AppendLine("[WARN] " + item.Item1 + " 出现相邻分隔线");
                                problems++;
                            }
                            lastWasSeparator = true;
                            continue;
                        }
                        lastWasSeparator = false;
                        string header = mi.Header as string;
                        if (string.IsNullOrWhiteSpace(header))
                        {
                            log.AppendLine("[FAIL] " + item.Item1 + " 有空白 Header 的菜单项");
                            problems++;
                            continue;
                        }
                        if (headers.Contains(header))
                        {
                            log.AppendLine("[FAIL] " + item.Item1 + " 菜单项重复: " + header);
                            problems++;
                        }
                        headers.Add(header);
                    }
                    if (problems == 0)
                    {
                        log.AppendLine("[PASS] " + item.Item1 + " 菜单 " + headers.Count + " 项: "
                            + string.Join(" / ", headers));
                    }
                    else
                    {
                        failed += problems;
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmpRoot, true); } catch { }
            }

            // ---- 2. 四个面板的右键菜单 ----
            var panels = new List<Tuple<string, Control>>
            {
                Tuple.Create("大纲", (Control)outlineList),
                Tuple.Create("构建输出", (Control)buildOutput),
                Tuple.Create("查找引用", (Control)refResults),
                Tuple.Create("监视", (Control)watchList)
            };
            foreach (var panel in panels)
            {
                if (panel.Item2 == null)
                {
                    log.AppendLine("[FAIL] " + panel.Item1 + " 控件不存在");
                    failed++;
                    continue;
                }
                ContextMenu menu = panel.Item2.ContextMenu;
                if (menu == null || menu.Items.Count == 0)
                {
                    log.AppendLine("[FAIL] " + panel.Item1 + " 没有右键菜单");
                    failed++;
                    continue;
                }
                var headers = new List<string>();
                foreach (object raw in menu.Items)
                {
                    MenuItem mi = raw as MenuItem;
                    if (mi != null && mi.Header is string h && !string.IsNullOrWhiteSpace(h))
                    {
                        headers.Add(h);
                    }
                }
                log.AppendLine("[PASS] " + panel.Item1 + " 右键 " + headers.Count + " 项: "
                    + string.Join(" / ", headers));
            }

            // ---- 3. 通用选择器窗口（命令面板 / 快速打开 / 大纲 / 函数库 / 片段 / 扩展命令 / 打开最近 都靠它） ----
            // 这条是崩溃级回归：模板里把 FontSize 写成 int 会抛 ArgumentException，
            // 结果上面这一串入口全都"一点就崩"，而编译期完全看不出来。
            try
            {
                var probeItems = new List<PickItem>
                {
                    new PickItem { Label = "示例条目", Detail = "说明文字", Tag = "probe", Preview = "预览" }
                };
                var probe = new Features.ListPickerWindow("选择器自测", "输入筛选", probeItems, true);
                probe.Close();
                log.AppendLine("[PASS] 通用选择器窗口可构造（命令面板/快速打开/大纲/片段/打开最近共用）");
            }
            catch (Exception ex)
            {
                log.AppendLine("[FAIL] 通用选择器窗口构造失败: " + ex.GetType().Name + " " + ex.Message);
                failed++;
            }

            IList<IdeCommand> commands = Features.CommandRegistry.Instance.All;            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int badCommand = 0;
            foreach (IdeCommand command in commands)
            {
                if (command == null || string.IsNullOrEmpty(command.Id) || string.IsNullOrWhiteSpace(command.Title))
                {
                    log.AppendLine("[FAIL] 命令缺少 Id 或标题");
                    badCommand++;
                    continue;
                }
                if (!ids.Add(command.Id))
                {
                    log.AppendLine("[FAIL] 命令 Id 重复: " + command.Id);
                    badCommand++;
                }
            }
            if (badCommand == 0)
            {
                log.AppendLine("[PASS] 命令面板 " + commands.Count + " 条，Id 唯一且都有标题");
            }
            else
            {
                failed += badCommand;
            }

            // 按来源分组，看清内置与各扩展各贡献了多少（扩展命令多不代表有问题，但要可见）
            var bySource = commands
                .GroupBy(c => string.IsNullOrEmpty(c.Source) ? "(未知)" : c.Source)
                .OrderByDescending(g => g.Count());
            foreach (var group in bySource)
            {
                log.AppendLine("[INFO] 命令来源 " + group.Key + " = " + group.Count() + " 条");
            }

            // ---- 4. 快捷键提示与实际绑定的一致性（静态核对） ----
            var gestures = new List<string>();
            CollectGestureHints(this, gestures);
            log.AppendLine("[INFO] 界面声明的快捷键 " + gestures.Count + " 个: "
                + string.Join(", ", gestures.Distinct().OrderBy(x => x)));
            foreach (string gesture in gestures.Distinct())
            {
                if (!IsGestureHandled(gesture))
                {
                    log.AppendLine("[FAIL] 声明了快捷键但按键表里没实现: " + gesture);
                    failed++;
                }
            }

            // ---- 5. 诊断中心能构造、能绑定数据源 ----
            try
            {
                var diagWindow = new DiagnosticCenterWindow((f, l, c) => { });
                diagWindow.UpdateLayout();
                log.AppendLine("[PASS] 诊断中心窗口可构造/布局");
            }
            catch (Exception ex)
            {
                log.AppendLine("[FAIL] 诊断中心窗口构造失败: " + ex.Message);
                failed++;
            }

            log.AppendLine(new string('-', 62));
            log.AppendLine(failed == 0 ? "MENUTEST: ALL PASSED" : "MENUTEST: " + failed + " 项失败");
            File.WriteAllText(logPath, log.ToString(), new System.Text.UTF8Encoding(false));
            Console.WriteLine(log.ToString());

            if (failed > 0)
            {
                Environment.ExitCode = 1;
            }
            try { Application.Current.Shutdown(); } catch { }
        }

        /// <summary>
        /// 递归收集菜单里设的 InputGestureText。
        /// 用逻辑树而不是视觉树：菜单项在未展开时视觉树里是空的，视觉树遍历会一个都收不到。
        /// </summary>
        private static void CollectGestureHints(DependencyObject root, List<string> output)
        {
            if (root == null)
            {
                return;
            }
            MenuItem item = root as MenuItem;
            if (item != null && !string.IsNullOrEmpty(item.InputGestureText))
            {
                output.Add(item.InputGestureText);
            }
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject node = child as DependencyObject;
                if (node != null)
                {
                    CollectGestureHints(node, output);
                }
            }
        }

        /// <summary>
        /// 按键表里是否真的实现了这个组合键（与 MainWindow_PreviewKeyDown 保持一致）。
        /// Ctrl+Z / Ctrl+Y 由 AvalonEdit 自己处理撤销重做，不需要我们在 PreviewKeyDown 里拦，
        /// 所以这里也算"已实现"，否则会误报成失效快捷键。
        /// </summary>
        private static bool IsGestureHandled(string gesture)
        {
            // 菜单提示里允许写多个等价键（"Ctrl+B / F7"），逐个核对，全都有实现才算过。
            // 注意按 " / "（带空格）切分：Ctrl+/ 本身就是合法组合键，不能按裸斜杠切。
            if (gesture.IndexOf(" / ", StringComparison.Ordinal) >= 0)
            {
                foreach (string part in gesture.Split(new[] { " / " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!IsGestureHandled(part.Trim()))
                    {
                        return false;
                    }
                }
                return true;
            }
            switch (gesture)
            {
                case "Ctrl+N": case "Ctrl+O": case "Ctrl+S": case "Ctrl+Shift+S":
                case "Ctrl+W": case "Ctrl+P": case "Ctrl+Shift+P": case "Ctrl+F":
                case "Ctrl+G": case "Ctrl+/": case "Ctrl+B": case "Ctrl+F5":
                case "Ctrl+Shift+O": case "Ctrl+Shift+F": case "Ctrl+Shift+H":
                case "Ctrl+Enter": case "Ctrl+Tab": case "Ctrl+Shift+Tab": case "Ctrl+F4": case "Ctrl+Shift+K": case "Ctrl+Shift+B":
                case "Ctrl+=": case "Ctrl+-": case "Ctrl+0": case "Ctrl+L":
                case "Ctrl+F2": case "Shift+F2": case "Ctrl+Shift+F2":
                case "Ctrl+Shift+Enter":
                case "Ctrl+Z": case "Ctrl+Y":
                case "Ctrl+Alt+I": case "Ctrl+Alt+Enter": case "Ctrl+Shift+M": case "Ctrl+M":
                case "Ctrl+Alt+A": case "Ctrl+Alt+D": case "Ctrl+Alt+E":
                case "Ctrl+Alt+F": case "Ctrl+Alt+G": case "Ctrl+Alt+P":
                case "Ctrl+Alt+[": case "Ctrl+Alt+]": case "Ctrl+Alt+X":
                case "Ctrl+Alt+W": case "Ctrl+Alt+F5": case "Ctrl+Shift+F5":
                case "Ctrl+F7": case "Ctrl+J": case "Ctrl+K Z":
                case "F1": case "F2": case "F5": case "F7": case "F9": case "F10": case "F11": case "F12":
                case "Shift+F5": case "Shift+F11": case "Shift+F12": case "Shift+Alt+F":
                case "Shift+Alt+↓": case "Alt+Z": case "Alt+↑": case "Alt+↓":
                    return true;
                default:
                    return false;
            }
        }

        private void SelectSymbolInCurrentEditor(string name)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || string.IsNullOrEmpty(name))
            {
                return;
            }
            try
            {
                int index = editor.Text.IndexOf(name, StringComparison.Ordinal);
                if (index >= 0)
                {
                    editor.Select(index, name.Length);
                }
            }
            catch
            {
                // 选中失败不影响后续动作
            }
        }

        /// <summary>
        /// 打开 XAML 可视化设计器：当前文件就是 .xaml 时直接载入它，
        /// 否则开一个空白设计器（和 VS 的"视图 → 设计器"行为一致）。
        /// 双击工程树里的 .xaml 也走这里 —— 之前双击只会开文本编辑器，设计器等于没有入口。
        /// </summary>
        private void OpenXamlDesignerForCurrent()
        {
            CodeEditor editor = CurrentEditor();
            string path = editor != null ? editor.FilePath : null;
            OpenXamlDesigner(path);
        }

        /// <summary>按路径打开 XAML 设计器；同一个文件复用已开的窗口，避免开一堆重复窗口。</summary>
        private void OpenXamlDesigner(string path)
        {
            try
            {
                if (_xamlDesigner != null)
                {
                    try { _xamlDesigner.Close(); } catch { }
                    _xamlDesigner = null;
                }
                Xaml.WpfDesignerWindow designer = new Xaml.WpfDesignerWindow();
                designer.Owner = this;
                _xamlDesigner = designer;
                designer.Closed += (s, e) => { if (ReferenceEquals(_xamlDesigner, designer)) { _xamlDesigner = null; } };
                designer.Show();
                if (!string.IsNullOrEmpty(path) && File.Exists(path)
                    && string.Equals(Path.GetExtension(path), ".xaml", StringComparison.OrdinalIgnoreCase))
                {
                    designer.LoadFile(path);
                    SetStatus("XAML 设计器：" + Path.GetFileName(path));
                }
                else
                {
                    SetStatus("XAML 设计器");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 XAML 设计器失败: " + ex.Message, "XAML 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>按路径打开 DCL 设计器（工程树右键用）。</summary>
        private void OpenDclDesignerForPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                SetStatus("文件不存在: " + path);
                return;
            }
            try
            {
                string text = File.ReadAllText(path);
                Dcl.DclDesignerWindow designer = new Dcl.DclDesignerWindow(text, path);
                designer.Owner = this;
                designer.Show();
                SetStatus("DCL 设计器：" + Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 DCL 设计器失败: " + ex.Message, "DCL 设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>把内嵌 DCL 抽成一份独立的 .dcl 文档开在 IDE 里（可以直接改、可以保存）。</summary>
        private void ExtractEmbeddedDcl()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || string.IsNullOrEmpty(editor.FilePath))
            {
                MessageBox.Show("请先打开一个 AutoLISP 文件。", "提取内嵌 DCL",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            List<Dcl.EmbeddedDcl> items = Dcl.DclExtractor.FromFile(editor.FilePath);
            if (items.Count == 0)
            {
                MessageBox.Show("没有找到 (write-line \"...\") 形式的 DCL。", "提取内嵌 DCL",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string combined = Dcl.DclExtractor.BuildCombinedSource(items);
            string title = Path.GetFileNameWithoutExtension(editor.FilePath) + ".embedded.dcl";
            OpenDocumentText(title, combined, "DCL");
            int dynamic = 0;
            for (int i = 0; i < items.Count; i++)
            {
                dynamic += items[i].DynamicLines;
            }
            Log("从 " + Path.GetFileName(editor.FilePath) + " 提取 " + items.Count + " 段内嵌 DCL"
                + (dynamic > 0 ? "，" + dynamic + " 行动态拼接已用注释标出" : string.Empty) + "。");
            SetStatus("已提取内嵌 DCL：" + items.Count + " 段");
        }

        // ==================================================================
        // Zen 模式 / 底部面板开关（VS Code 同款）
        // ==================================================================

        private bool _zenMode;
        private Visibility _zenMenuVisibility;
        private Visibility _zenToolBarVisibility;
        private Visibility _zenStatusVisibility;
        private Visibility _zenActivityVisibility;
        private Visibility _zenLeftVisibility;
        private GridLength _zenLeftWidth = new GridLength(300);
        private GridLength _zenLeftSplitterWidth = new GridLength(6);
        private GridLength _zenBottomHeight = new GridLength(220);
        private double _zenBottomMinHeight = 90;
        private bool _zenBottomCollapsed;

        /// <summary>Zen 模式：隐藏菜单 / 工具栏 / 状态栏 / 活动栏 / 侧栏与底部面板，只留代码；Esc 退出。</summary>
        private void ToggleZenMode()
        {
            if (!_zenMode)
            {
                _zenMenuVisibility = mainMenu.Visibility;
                _zenToolBarVisibility = toolBarHost.Visibility;
                _zenStatusVisibility = mainStatusBar.Visibility;
                _zenActivityVisibility = activityBar.Visibility;
                _zenLeftVisibility = leftPanel.Visibility;
                _zenLeftWidth = leftPanelColumn.Width;
                _zenLeftSplitterWidth = leftSplitterColumn.Width;
                _zenBottomHeight = bottomPanelRow.Height;
                _zenBottomMinHeight = bottomPanelRow.MinHeight;
                _zenBottomCollapsed = bottomTabs.Visibility == Visibility.Collapsed;

                mainMenu.Visibility = Visibility.Collapsed;
                toolBarHost.Visibility = Visibility.Collapsed;
                mainStatusBar.Visibility = Visibility.Collapsed;
                activityBar.Visibility = Visibility.Collapsed;
                leftPanel.Visibility = Visibility.Collapsed;
                leftPanelColumn.Width = new GridLength(0);
                leftSplitterColumn.Width = new GridLength(0);
                bottomPanelRow.Height = new GridLength(0);
                bottomPanelRow.MinHeight = 0;
                SetStatus("Zen 模式：Esc 退出");
                _zenMode = true;
            }
            else
            {
                mainMenu.Visibility = _zenMenuVisibility;
                toolBarHost.Visibility = _zenToolBarVisibility;
                mainStatusBar.Visibility = _zenStatusVisibility;
                activityBar.Visibility = _zenActivityVisibility;
                leftPanel.Visibility = _zenLeftVisibility;
                leftPanelColumn.Width = _zenLeftWidth;
                leftSplitterColumn.Width = _zenLeftSplitterWidth;
                bottomPanelRow.Height = _zenBottomHeight;
                bottomPanelRow.MinHeight = _zenBottomMinHeight;
                bottomTabs.Visibility = _zenBottomCollapsed ? Visibility.Collapsed : Visibility.Visible;
                SetStatus("已退出 Zen 模式");
                _zenMode = false;
            }
        }

        /// <summary>Ctrl+J：显示 / 隐藏底部面板（VS Code 同键）。</summary>
        private void ToggleBottomPanel()
        {
            bool visible = bottomTabs.Visibility != Visibility.Visible || bottomPanelRow.Height.Value <= 0;
            if (visible)
            {
                bottomTabs.Visibility = Visibility.Visible;
                bottomPanelRow.Height = new GridLength(220);
                bottomPanelRow.MinHeight = 90;
                SetStatus("底部面板：显示");
            }
            else
            {
                bottomTabs.Visibility = Visibility.Collapsed;
                bottomPanelRow.Height = new GridLength(0);
                bottomPanelRow.MinHeight = 0;
                SetStatus("底部面板：隐藏");
            }
        }

        private Ai.AiChatWindow _aiWindow;

        private void OpenAiAssistant()
        {
            try
            {
                if (_aiWindow == null || !_aiWindow.IsLoaded)
                {
                    _aiWindow = new Ai.AiChatWindow();
                    _aiWindow.Owner = this;
                }
                _aiWindow.Show();
                _aiWindow.Activate();
                SetStatus("AI 助手：模型可读写工程 / 检查 LISP / 渲染 DCL");
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 AI 助手失败: " + ex.Message, "AI", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>把选中的代码（或当前文件）作为起点带到 AI 面板。</summary>
        private void AskAiWithSelection()
        {
            CodeEditor editor = CurrentEditor();
            string seed = null;
            if (editor != null)
            {
                string selection = editor.SelectedText;
                if (!string.IsNullOrEmpty(selection))
                {
                    string language = editor.CodeLanguage == "Lisp" ? "autolisp"
                        : editor.CodeLanguage == "DCL" ? "dcl"
                        : editor.CodeLanguage == "C#" ? "csharp" : string.Empty;
                    seed = "解释并改进这段代码：\n```" + language + "\n"
                        + (selection.Length > 6000 ? selection.Substring(0, 6000) + "\n…（已截断）" : selection)
                        + "\n```\n";
                }
                else
                {
                    string file = string.IsNullOrEmpty(editor.FilePath) ? "当前文件" : editor.FilePath;
                    seed = "检查 " + file + " 有什么问题，给出具体修改建议（必要时用工具读文件、跑语法检查）。";
                }
            }
            try
            {
                _aiWindow = new Ai.AiChatWindow(seed);
                _aiWindow.Owner = this;
                _aiWindow.Show();
                _aiWindow.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 AI 助手失败: " + ex.Message, "AI", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 内联 AI 编辑：对选中的一段代码直接给出"解释 / 改写 / 加注释"的结果。
        ///
        /// 走的是"带上下文的提示词 + 现有面板"而不是另做一套 UI：
        /// 面板里本来就能把结果「插入编辑器」「复制代码」，AI 还能用工具读整个文件，
        /// 比在编辑器里弹一个只能看的小窗更实用。
        /// </summary>
        private void AskAiInline(string mode)
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("先打开一个文件。");
                return;
            }
            string selection = editor.SelectedText;
            if (string.IsNullOrEmpty(selection))
            {
                SetStatus("先在编辑器里选中一段代码。");
                return;
            }
            if (selection.Length > 8000)
            {
                selection = selection.Substring(0, 8000) + "\n…（已截断）";
            }
            string language = editor.CodeLanguage == "Lisp" ? "autolisp"
                : editor.CodeLanguage == "DCL" ? "dcl"
                : editor.CodeLanguage == "C#" ? "csharp" : string.Empty;
            string file = string.IsNullOrEmpty(editor.FilePath) ? "当前文件" : editor.FilePath;
            string seed;
            switch (mode)
            {
                case "explain":
                    seed = "解释这段 " + (string.IsNullOrEmpty(language) ? string.Empty : language + " ")
                        + "代码做了什么（来自 " + file + "）。\n"
                        + "要求：先一句话说目的，再按执行顺序讲关键点，最后指出潜在问题（副作用/作用域/错误处理）。"
                        + "不要逐行翻译。\n```" + language + "\n" + selection + "\n```\n";
                    break;
                case "rewrite":
                    seed = "改写这段 " + (string.IsNullOrEmpty(language) ? string.Empty : language + " ")
                        + "代码（来自 " + file + "）。\n"
                        + "要求：保持对外行为完全一致；只改可读性/健壮性/性能明确的点；"
                        + "AutoLISP 注意变量必须放进 ( / ) 局部表、命令要能还原 OSMODE/CMDECHO。"
                        + "先给完整改好的代码块，再用要点说明改了什么以及为什么。\n"
                        + "```" + language + "\n" + selection + "\n```\n";
                    break;
                default:
                    seed = "给这段 " + (string.IsNullOrEmpty(language) ? string.Empty : language + " ")
                        + "代码加注释（来自 " + file + "）。\n"
                        + "要求：只加必要的注释——函数用途、非直观的算法、容易踩的坑；不要给每行都写废话。"
                        + "注释用与代码相同的语言风格（AutoLISP 用 ;，C# 用 //）。"
                        + "输出完整代码块，方便我直接替换。\n"
                        + "```" + language + "\n" + selection + "\n```\n";
                    break;
            }
            try
            {
                _aiWindow = new Ai.AiChatWindow(seed);
                _aiWindow.Owner = this;
                _aiWindow.Show();
                _aiWindow.Activate();
                SetStatus("已把选中代码发给 AI：" + (mode == "explain" ? "解释" : mode == "rewrite" ? "改写" : "加注释"));
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 AI 助手失败: " + ex.Message, "AI", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowAiSettings()
        {
            Ai.AiSettings settings = Ai.AiSettings.Load();
            Ai.AiSettingsWindow window = new Ai.AiSettingsWindow(settings);
            window.Owner = this;
            if (window.ShowDialog() == true)
            {
                window.Settings.Save();
                SetStatus("AI 设置已保存：" + window.Settings.Model + " @ " + window.Settings.Endpoint);
                Log("AI 设置: model=" + window.Settings.Model + " endpoint=" + window.Settings.Endpoint
                    + " key=" + (string.IsNullOrEmpty(window.Settings.ApiKey) ? "(空)" : "已设置"));
            }
        }

        private void ShowMcpHelp()
        {
            Ai.AiSnippetWindow window = new Ai.AiSnippetWindow(
                "MCP 服务器接入说明",
                "把下面这段写进支持 MCP 的客户端配置（Claude Desktop 的 claude_desktop_config.json、Cursor 的 mcp.json、"
                + "Cline 的 MCP Servers 等）。启动后模型就能直接调用本 IDE 的 17 个工具：读写文件、搜代码、"
                + "LISP 语法检查/格式化/求值、DCL 解析与 PNG 渲染、工程信息与构建。",
                Ai.AiChatWindow.McpSnippet(),
                Ai.IdeTools.HelpText());
            window.Owner = this;
            window.ShowDialog();
        }

        private void ShowLspHelp()
        {
            string exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.exe");
            string snippet =
                "// 任意 LSP 客户端（VS Code 的通用 LSP 插件 / Neovim 的 nvim-lspconfig / Zed / Emacs lsp-mode）\n"
                + "command: " + exe + "\n"
                + "args:    [\"--lsp\", \"--cwd\", \"" + Ai.IdeToolRegistry.WorkspaceRoot + "\"]\n"
                + "language: autolisp  (文件扩展名 .lsp/.lisp/.mnl)\n"
                + "language: dcl       (文件扩展名 .dcl)";
            Ai.AiSnippetWindow window = new Ai.AiSnippetWindow(
                "LSP 服务器接入说明",
                "本 IDE 自带 AutoLISP / DCL 语言服务器。挂到别的编辑器后，会得到与本 IDE 一致的补全、悬停文档、"
                + "跳定义、查引用、重命名、格式化、折叠、大纲和实时语法诊断 —— 函数文档用的是同一份内置函数库。",
                snippet,
                "已验证的客户端能力（LSP 3.17）：\n"
                + "  · textDocument/completion        内置函数 + 工程自定义函数 + 片段\n"
                + "  · textDocument/hover             签名 / 中文说明 / 参数 / 示例\n"
                + "  · textDocument/definition        F12 跳定义（工程索引）\n"
                + "  · textDocument/references        Shift+F12 查引用\n"
                + "  · textDocument/rename + prepare   F2 重命名\n"
                + "  · textDocument/formatting        窄风格缩进\n"
                + "  · textDocument/foldingRange      括号 / #region / DCL 花括号折叠\n"
                + "  · textDocument/documentSymbol    大纲（defun / 命令 / DCL 控件树）\n"
                + "  · textDocument/publishDiagnostics 打开/编辑即报语法错误\n");
            window.Owner = this;
            window.ShowDialog();
        }

        private void ShowApiHelp()
        {
            string exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.exe");
            string snippet =
                "# 启动本地 HTTP API（只监听回环，给 CAD 插件 / Python / 网页调用）\n"
                + "\"" + exe + "\" --api 8737 --cwd \"" + Ai.IdeToolRegistry.WorkspaceRoot + "\"\n"
                + "\n"
                + "# 探活 / 列工具 / 调工具\n"
                + "curl http://127.0.0.1:8737/health\n"
                + "curl http://127.0.0.1:8737/tools\n"
                + "curl -X POST http://127.0.0.1:8737/tools/ide_lisp_check \\\n"
                + "     -H \"Content-Type: application/json\" -d \"{\\\"text\\\":\\\"(princ 1)\\\"}\"\n"
                + "\n"
                + "# 对话（带工具调用回环）\n"
                + "curl -X POST http://127.0.0.1:8737/chat -H \"Content-Type: application/json\" \\\n"
                + "     -d \"{\\\"messages\\\":[{\\\"role\\\":\\\"user\\\",\\\"content\\\":\\\"检查 APP 目录的 LISP\\\"}]}\"\n"
                + "\n"
                + "# VBA / VBScript 也能用（WinHttp.WinHttpRequest.5.1）\n"
                + "Set h = CreateObject(\"WinHttp.WinHttpRequest.5.1\")\n"
                + "h.Open \"POST\", \"http://127.0.0.1:8737/tools/ide_git_status\", False\n"
                + "h.SetRequestHeader \"Content-Type\", \"application/json\"\n"
                + "h.Send \"{}\"\n"
                + "MsgBox h.ResponseText";
            Ai.AiSnippetWindow window = new Ai.AiSnippetWindow(
                "HTTP API 接入说明",
                "除了 MCP（AI 客户端）和 LSP（编辑器），还有一层普通 HTTP JSON API：任何能发 HTTP 的程序都能调，"
                + "包括 AutoCAD 插件（.NET/COM/VBA）、Python 脚本、网页前端。默认只监听 127.0.0.1；"
                + "要跨机访问必须加 --token 并要求客户端带 X-Api-Token。",
                snippet,
                "路由一览：\n"
                + "  GET  /health                 健康检查（工具数/技能数/工作区）\n"
                + "  GET  /tools                  工具清单 + JSON Schema\n"
                + "  POST /tools/{name}           调任意工具（与 MCP 同一批实现）\n"
                + "  POST /chat                   对话，带工具调用回环\n"
                + "  GET  /skills                 技能清单\n"
                + "  POST /skills/{name}/apply    套用技能，返回渲染好的提示词\n"
                + "  POST /lsp/diagnostics        检查 AutoLISP / DCL\n"
                + "  POST /dcl/render             DCL 渲染成 PNG\n"
                + "  GET  /openapi.json           OpenAPI 3.0 描述（代码生成/网关用）\n");
            window.Owner = this;
            window.ShowDialog();
        }

        // ==================================================================
        // Git：已迁移到新的 GitManagerWindow / GitAdvancedWindow / GitHistoryWindow
        // 以下方法保留为兼容入口，重定向到新实现。
        // ==================================================================

        private void OpenGitPanel()
        {
            // 重定向到新的 Git 管理窗口
            OpenGitManager();
        }

        private void StageCurrentFile()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || string.IsNullOrEmpty(editor.FilePath))
            {
                SetStatus("先打开一个文件。");
                return;
            }
            string root = GitService.FindRepository(editor.FilePath);
            if (root == null)
            {
                SetStatus("当前文件不在 git 仓库里。");
                return;
            }
            GitResult result = GitService.Stage(root,
                new[] { Ai.IdeTools.RelPath(root, editor.FilePath) }, false);
            SetStatus(result.Ok ? "已暂存 " + Path.GetFileName(editor.FilePath) : result.Combined);
            Log("git add: " + (result.Ok ? "OK" : result.Combined));
        }

        private void ShowCurrentFileHistory()
        {
            // 重定向到新的 Git 历史窗口
            CodeEditor editor = CurrentEditor();
            if (editor == null || string.IsNullOrEmpty(editor.FilePath))
            {
                SetStatus("先打开一个文件。");
                return;
            }
            string root = GitService.FindRepository(editor.FilePath);
            if (root == null)
            {
                SetStatus("当前文件不在 git 仓库里。");
                return;
            }
            var win = new Editing.GitHistoryWindow(root, editor.FilePath) { Owner = this };
            win.Show();
        }

        private void ShowCurrentFileBlame()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || string.IsNullOrEmpty(editor.FilePath))
            {
                SetStatus("先打开一个文件。");
                return;
            }
            string root = GitService.FindRepository(editor.FilePath);
            if (root == null)
            {
                SetStatus("当前文件不在 git 仓库里。");
                return;
            }
            string relative = Ai.IdeTools.RelPath(root, editor.FilePath);
            string blame = GitService.Blame(root, relative, 1, 200);
            Ai.AiSnippetWindow window = new Ai.AiSnippetWindow(
                Path.GetFileName(editor.FilePath) + " 的逐行责问（前 200 行）",
                "git blame —— 每一行最后一次是谁、哪个提交改的。",
                blame, null);
            window.Owner = this;
            window.ShowDialog();
        }

        private void RefreshGitStatus()
        {
            CodeEditor editor = CurrentEditor();
            string root = GitService.FindRepository(
                editor != null && !string.IsNullOrEmpty(editor.FilePath) ? editor.FilePath : Ai.IdeToolRegistry.WorkspaceRoot);
            if (root == null)
            {
                SetStatus("当前路径不是 git 仓库。");
                return;
            }
            System.Collections.Generic.List<Features.GitFileChange> changes = GitService.Status(root);
            SetStatus("Git " + GitService.CurrentBranch(root) + "：" + changes.Count + " 个变更");
        }

        /// <summary>技能选择器：选中后把渲染好的提示词带进 AI 面板（和面板里的「技能」按钮等价）。</summary>
        private void ShowSkillsPicker()
        {
            System.Collections.Generic.IList<Ai.Skill> skills = Ai.SkillLibrary.All();
            System.Collections.Generic.List<PickItem> items = new System.Collections.Generic.List<PickItem>();
            foreach (Ai.Skill skill in skills)
            {
                items.Add(new PickItem
                {
                    Label = skill.Name,
                    Detail = "[" + skill.Scope + "] " + (skill.Description ?? string.Empty),
                    Preview = skill.Body,
                    Tag = skill
                });
            }
            ListPickerWindow picker = new ListPickerWindow("技能（选中后带到 AI 面板）", "输入关键词筛选技能", items, true);
            picker.Owner = this;
            if (picker.ShowDialog() != true || picker.Selected == null)
            {
                return;
            }
            Ai.Skill selected = picker.Selected.Tag as Ai.Skill;
            if (selected == null)
            {
                return;
            }
            CodeEditor editor = CurrentEditor();
            string file = editor != null ? editor.FilePath : null;
            string selection = editor != null ? editor.SelectedText : null;
            string seed = Ai.SkillLibrary.Render(selected, string.Empty, file, selection,
                Ai.IdeToolRegistry.WorkspaceRoot);
            try
            {
                _aiWindow = new Ai.AiChatWindow(seed);
                _aiWindow.Owner = this;
                _aiWindow.Show();
                _aiWindow.Activate();
                SetStatus("已套用技能：" + selected.Name);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 AI 助手失败: " + ex.Message, "AI", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenAiDocs()
        {
            string[] candidates =
            {
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "docs", "AI-INTEGRATION.md"),
                @"D:\FreePressIDE\docs\AI-INTEGRATION.md"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(candidates[i])
                        {
                            UseShellExecute = true
                        });
                        return;
                    }
                    catch (Exception ex)
                    {
                        Log("打开文档失败: " + ex.Message);
                    }
                }
            }
            ShowMcpHelp();
        }

        // ════════════════════════════════════════════════════════════════
        //  VS Code AI InlineChat (Ctrl+I) + Problems + Terminal
        // ════════════════════════════════════════════════════════════════

        /// <summary>显示 AI 内联编辑（在当前编辑器中触发 Ctrl+I）。</summary>
        private void ShowInlineChat()
        {
            CodeEditor editor = CurrentEditor();
            if (editor != null)
            {
                editor.ShowInlineChat();
                editor.Focus();
            }
            else
            {
                SetStatus("没有打开的编辑器。");
            }
        }

        /// <summary>切换到问题面板。</summary>
        private void ShowProblemsPanel()
        {
            // 找到 Problems 面板的 Tab 并选中
            if (bottomTabs != null)
            {
                foreach (TabItem tab in bottomTabs.Items)
                {
                    if (string.Equals(tab.Header as string, "问题", StringComparison.OrdinalIgnoreCase))
                    {
                        bottomTabs.SelectedItem = tab;
                        return;
                    }
                }
                // 如果没有通过 Tab 找到（说明在 PanelPartControl 里），尝试通过 PanelRegistry
                var panel = Views.PanelRegistry.Instance.Get(Views.BuiltinPanelIds.Problems);
                if (panel != null && panel.ExistingContent is Views.ProblemsViewPanel pp)
                {
                    pp.Refresh();
                }
            }
        }

        /// <summary>切换到终端面板。</summary>
        private void ShowTerminalPanel()
        {
            if (bottomTabs != null)
            {
                foreach (TabItem tab in bottomTabs.Items)
                {
                    if (string.Equals(tab.Header as string, "终端", StringComparison.OrdinalIgnoreCase))
                    {
                        bottomTabs.SelectedItem = tab;
                        return;
                    }
                }
            }
        }

        // ==================================================================
        // --uiaudit：整窗菜单 / 控件 / 面板 / 命令的可用性体检
        // ==================================================================

        /// <summary>
        /// 运行期体检整窗骨架，专门抓"看着有、其实空/没接/点了没反应"这类问题：
        ///   1) 顶层菜单：每项有标题、展开后有叶子项（空子菜单=死菜单）；
        ///   2) 叶子菜单项：标题非空；同一窗口内快捷键不重复；
        ///   3) 关键具名控件在运行期都能 FindName 到（防 xaml 与代码漂移）；
        ///   4) 底部标签页：每页有标题、有内容宿主；
        ///   5) 大纲 / 构建输出 / 查找引用 / 监视 面板都有非空右键菜单；
        ///   6) 命令注册表：Id 不重复、标题非空、CanExecute 不抛异常；
        ///   7) 活动栏按钮数量与图标非空。
        /// </summary>
        public void RunUiAudit(string logPath)
        {
            var log = new System.Text.StringBuilder();
            int fail = 0;
            int warn = 0;
            int pass = 0;
            Action<bool, string> check = (ok, text) =>
            {
                if (ok) { pass++; log.AppendLine("[PASS] " + text); }
                else { fail++; log.AppendLine("[FAIL] " + text); }
            };

            log.AppendLine("UIAUDIT  整窗菜单 / 控件 / 面板 / 命令体检");
            log.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine("窗口: " + ActualWidth.ToString("0") + "×" + ActualHeight.ToString("0"));
            log.AppendLine(new string('-', 62));

            var allLeaf = new List<Tuple<string, string>>();   // 路径, 快捷键

            // ---- 1. 顶层菜单 ----
            log.AppendLine("【1】顶层菜单");
            if (mainMenu == null)
            {
                check(false, "mainMenu 不存在");
            }
            else
            {
                int topCount = 0;
                foreach (object raw in mainMenu.Items)
                {
                    MenuItem top = raw as MenuItem;
                    if (top == null)
                    {
                        continue;
                    }
                    topCount++;
                    string header = (top.Header as string) ?? "";
                    string path = header.Replace("_", "");
                    int leaf = 0;
                    int sub = 0;
                    CollectLeaves(top, path, allLeaf, ref leaf, ref sub);
                    if (string.IsNullOrWhiteSpace(header))
                    {
                        check(false, "顶层菜单有空标题");
                    }
                    else if (leaf == 0)
                    {
                        check(false, "顶层菜单「" + path + "」展开后没有任何可点项");
                    }
                    else
                    {
                        check(true, "菜单「" + path + "」直接项 " + top.Items.Count + " / 可点叶子 " + leaf);
                    }
                }
                check(topCount >= 8, "顶层菜单数量 " + topCount + "（期望 ≥ 8）");
            }

            // ---- 2. 叶子项标题与快捷键 ----
            log.AppendLine("【2】叶子菜单项与快捷键");
            int emptyHeader = allLeaf.Count(t => string.IsNullOrWhiteSpace(t.Item1));
            check(emptyHeader == 0, "叶子菜单项 " + allLeaf.Count + " 个，空标题 " + emptyHeader + " 个");
            var dupKeys = allLeaf
                .Where(t => !string.IsNullOrWhiteSpace(t.Item2))
                .GroupBy(t => t.Item2.Trim().ToLowerInvariant())
                .Where(g => g.Select(x => x.Item1).Distinct().Count() > 1)
                .ToList();
            foreach (var g in dupKeys)
            {
                warn++;
                log.AppendLine("[WARN] 快捷键 " + g.Key + " 被 " + g.Select(x => x.Item1).Distinct().Count() + " 项共用: "
                    + string.Join(" | ", g.Select(x => x.Item1).Distinct().Take(4)));
            }
            check(dupKeys.Count == 0, "快捷键冲突 " + dupKeys.Count + " 组");

            // ---- 3. 关键具名控件 ----
            log.AppendLine("【3】关键具名控件");
            string[] mustExist = { "mainMenu", "activityBar", "leftPanel", "editorTabs", "bottomTabs",
                                   "miDlxDesigner", "miFdclDesigner", "miDclDesigner" };
            foreach (string name in mustExist)
            {
                object found = FindName(name);
                check(found != null, "控件 " + name + (found != null ? "（" + found.GetType().Name + "）" : " 找不到"));
            }

            // ---- 4. 底部标签页 ----
            log.AppendLine("【4】底部标签页");
            if (bottomTabs == null)
            {
                check(false, "bottomTabs 不存在");
            }
            else
            {
                int tabs = 0;
                foreach (object raw in bottomTabs.Items)
                {
                    TabItem tab = raw as TabItem;
                    if (tab == null)
                    {
                        continue;
                    }
                    tabs++;
                    string h = (tab.Header as string) ?? "";
                    bool hasBody = tab.Content != null;
                    check(!string.IsNullOrWhiteSpace(h) && hasBody, "标签「" + h + "」内容" + (hasBody ? "有" : "空"));
                }
                check(tabs >= 3, "底部标签数量 " + tabs);
            }

            // ---- 5. 面板右键菜单 ----
            log.AppendLine("【5】面板右键菜单");
            var panels = new List<Tuple<string, Control>>
            {
                Tuple.Create("大纲", (Control)outlineList),
                Tuple.Create("构建输出", (Control)buildOutput),
                Tuple.Create("查找引用", (Control)refResults),
                Tuple.Create("监视", (Control)watchList)
            };
            foreach (var p in panels)
            {
                if (p.Item2 == null) { check(false, "面板 " + p.Item1 + " 控件不存在"); continue; }
                ContextMenu cm = p.Item2.ContextMenu;
                check(cm != null && cm.Items.Count > 0,
                    "面板 " + p.Item1 + " 右键菜单 " + (cm == null ? "为空" : cm.Items.Count + " 项"));
            }

            // ---- 6. 命令注册表 ----
            log.AppendLine("【6】命令注册表");
            IList<IdeCommand> cmds = Features.CommandRegistry.Instance.All;
            check(cmds.Count > 30, "已注册命令 " + cmds.Count + " 条");
            var dupIds = cmds.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList();
            check(dupIds.Count == 0, "命令 Id 重复 " + dupIds.Count + " 组");
            var noTitle = cmds.Count(c => string.IsNullOrWhiteSpace(c.Title));
            check(noTitle == 0, "命令标题为空 " + noTitle + " 条");
            int canThrow = 0;
            foreach (IdeCommand c in cmds)
            {
                try { bool unused = c.CanExecute; }
                catch { canThrow++; log.AppendLine("[FAIL] 命令 " + c.Id + " 的 CanExecute 抛异常"); }
            }
            if (canThrow == 0) { pass++; log.AppendLine("[PASS] 全部命令 CanExecute 未抛异常"); }
            else { fail += canThrow; }

            // ---- 7. 活动栏 ----
            log.AppendLine("【7】活动栏");
            if (activityBar == null)
            {
                check(false, "activityBar 不存在");
            }
            else
            {
                // 活动栏格子是 Border + 手型光标 + ToolTip 的"伪按钮"（不是 Button），
                // 所以按"可点元素"来数：Cursor=Hand 且有提示文字。
                int clickable = 0;
                int noTip = 0;
                CountClickable(activityBar, ref clickable, ref noTip);
                object itemsHost = FindName("activityItems");
                Panel itemsPanel = itemsHost as Panel;
                log.AppendLine("       activityItems.Children=" + (itemsPanel == null ? -1 : itemsPanel.Children.Count)
                    + (itemsPanel != null && itemsPanel.Children.Count > 0
                        ? " 首个=" + itemsPanel.Children[0].GetType().Name
                        : ""));
                check(clickable >= 2, "活动栏可点格子 " + clickable + " 个（期望 ≥ 2：工程 / 大纲）");
                check(noTip == 0, "活动栏缺提示文字的格子 " + noTip + " 个");
            }

            log.AppendLine(new string('-', 62));
            log.AppendLine("UIAUDIT: PASS " + pass + " / FAIL " + fail + " / WARN " + warn);
            try
            {
                File.WriteAllText(logPath, log.ToString(), new System.Text.UTF8Encoding(false));
            }
            catch { }
            App.Current.Shutdown(fail == 0 ? 0 : 1);
        }

        /// <summary>
        /// 数出"手型光标 + 有提示"的可点格子（活动栏 / 侧栏的自绘按钮都是这个形态）。
        /// 走逻辑树而不是可视树：可视树要等布局跑完才有子节点，无界面体检时经常还没排完。
        /// </summary>
        private static void CountClickable(DependencyObject root, ref int clickable, ref int noTip)
        {
            if (root == null)
            {
                return;
            }
            foreach (object raw in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject child = raw as DependencyObject;
                FrameworkElement fe = raw as FrameworkElement;
                if (fe != null && fe.Cursor == Cursors.Hand)
                {
                    clickable++;
                    object tip = fe.ToolTip;
                    if (tip == null || string.IsNullOrWhiteSpace(tip.ToString()))
                    {
                        noTip++;
                    }
                }
                if (child != null && !(child is TextBlock))
                {
                    CountClickable(child, ref clickable, ref noTip);
                }
            }
        }

        private static void CollectLeaves(MenuItem parent, string path, List<Tuple<string, string>> leaves,            ref int leafCount, ref int subCount)
        {
            foreach (object raw in parent.Items)
            {
                MenuItem mi = raw as MenuItem;
                if (mi == null)
                {
                    continue;
                }
                string header = ((mi.Header as string) ?? "").Replace("_", "");
                string child = string.IsNullOrEmpty(header) ? path : path + " › " + header;
                if (mi.Items.Count > 0)
                {
                    subCount++;
                    CollectLeaves(mi, child, leaves, ref leafCount, ref subCount);
                }
                else
                {
                    leafCount++;
                    leaves.Add(Tuple.Create(child, mi.InputGestureText ?? ""));
                }
            }
        }
    }
}

