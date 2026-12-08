using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using FreePressIde.Features;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  WorkbenchServices 是所有 VS Code 架构服务的统一入口。
    //
    //  参考 VS Code 的 workbench.ts：VS Code 启动时创建各种 Service 并注入
    //  到 InstantiationService 容器中。本 IDE 用静态单例替代 DI 容器。
    //
    //  调用 WorkbenchServices.Initialize() 后以下服务就绑好了：
    //    - WorkbenchViewContainerRegistry     → 视图容器注册
    //    - ViewsRegistry             → 视图注册
    //    - ViewDescriptorService     → 视图管理
    //    - WorkbenchMenuRegistry              → 菜单贡献点
    //    - ContextKeyService          → 上下文键
    //    - StatusBarPresenter           → 状态栏贡献点
    //    - PanelRegistry              → 底部面板注册
    //    - ProgressService             → 进度/角标
    //    - QuickAccessRegistry         → 快速打开/命令面板
    //    - WorkspaceConfigurationService        → 设置管理
    //    - ExtensionContributionService → 扩展贡献注册
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 工作台服务入口。统一初始化所有 VS Code 架构映射的服务。
    /// </summary>
    public static class WorkbenchServices
    {
        private static bool _initialized = false;

        /// <summary>是否已初始化。</summary>
        public static bool IsInitialized => _initialized;

        /// <summary>
        /// 初始化所有服务。在 MainWindow 构造后调用一次。
        /// </summary>
        public static void Initialize()
        {
            if (_initialized) return;

            // 1. 注册 QuickAccess Provider
            QuickAccessRegistry.Instance.RegisterProvider(new CommandPaletteProvider());

            // 2. 注册内置状态栏条目
            RegisterBuiltinStatusBarEntries();

            // 3. 初始化 ContextKey 默认值
            WorkbenchContext.SetEditorOpen(false);
            WorkbenchContext.SetDebugging(false);
            WorkbenchContext.SetProjectOpen(false);
            WorkbenchContext.SetEditorLanguage("plaintext");

            _initialized = true;
        }

        /// <summary>注册内置状态栏条目。</summary>
        private static void RegisterBuiltinStatusBarEntries()
        {
            // 左侧
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.message", "就绪",
                StatusBarAlignment.Left, 100,
                tooltip: "当前状态", source: "builtin");

            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.project", "未打开工程",
                StatusBarAlignment.Left, 90,
                tooltip: "当前工程", source: "builtin");

            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.target", "目标：—",
                StatusBarAlignment.Left, 80,
                tooltip: "构建/运行/调试的作用对象", source: "builtin");

            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.cad", "CAD：未连接",
                StatusBarAlignment.Left, 70,
                tooltip: "AutoCAD 连接状态", source: "builtin");

            // 右侧
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.position", "行 1，列 1",
                StatusBarAlignment.Right, 100,
                tooltip: "光标位置", source: "builtin");

            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.language", "纯文本",
                StatusBarAlignment.Right, 90,
                tooltip: "当前语言", source: "builtin");

            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.encoding", "UTF-8  CRLF  空格:4",
                StatusBarAlignment.Right, 80,
                tooltip: "编码 / 行尾 / 缩进", source: "builtin");
        }

        /// <summary>
        /// 注册扩展贡献。扩展加载后调用。
        /// </summary>
        public static void RegisterExtensions(Plugins.VsCodeExtensionHost host)
        {
            ExtensionContributionService.RegisterAll(host);
        }

        /// <summary>
        /// 更新状态栏消息。
        /// </summary>
        public static void SetStatusMessage(string message)
        {
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.message", message,
                StatusBarAlignment.Left, 100, source: "builtin");
        }

        /// <summary>
        /// 更新状态栏工程名。
        /// </summary>
        public static void SetProjectName(string name)
        {
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.project", name ?? "未打开工程",
                StatusBarAlignment.Left, 90, source: "builtin");
        }

        /// <summary>
        /// 更新状态栏 CAD 状态。
        /// </summary>
        public static void SetCadStatus(string status)
        {
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.cad", status ?? "CAD：未连接",
                StatusBarAlignment.Left, 70, source: "builtin");
        }

        /// <summary>
        /// 更新状态栏光标位置。
        /// </summary>
        public static void SetCursorPosition(int line, int column)
        {
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.position",
                string.Format("行 {0}，列 {1}", line, column),
                StatusBarAlignment.Right, 100, source: "builtin");
        }

        /// <summary>
        /// 更新状态栏语言。
        /// </summary>
        public static void SetLanguage(string language)
        {
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.language", language ?? "纯文本",
                StatusBarAlignment.Right, 90, source: "builtin");
            WorkbenchContext.SetEditorLanguage(language ?? "plaintext");
        }

        /// <summary>
        /// 更新状态栏编码格式。
        /// </summary>
        public static void SetEncoding(string encoding, string lineEnding, string indent)
        {
            string text = string.Format("{0}  {1}  {2}",
                encoding ?? "UTF-8", lineEnding ?? "CRLF", indent ?? "空格:4");
            StatusBarPresenter.Instance.SetEntry(
                "freepress.status.encoding", text,
                StatusBarAlignment.Right, 80, source: "builtin");
        }
    }
}
