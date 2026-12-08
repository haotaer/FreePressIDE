using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/layout.ts (WorkbenchLayout)
    //  WorkbenchLayout 是整个布局的协调器：它把 ActivityBar、SidebarPart、
    //  编辑器区域和底部面板组合在一起。
    //
    //  在 MainWindow.xaml 里这些控件已经在 XAML 中定义好了（activityBar,
    //  leftPanel, editorTabs, bottomTabs 等），WorkbenchLayout 的工作就是
    //  把它们和新的 Views 架构连起来：
    //    - ActivityBarControl 替代旧的 StackPanel
    //    - SidebarPart 替代旧的 pageProject/pageOutline/pageExtension
    //    - 内置容器注册到 WorkbenchViewContainerRegistry
    //    - 扩展容器自动注册到 WorkbenchViewContainerRegistry
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 工作台布局协调器。对应 VS Code 的 WorkbenchLayout。
    /// 负责:
    ///   1. 初始化内置视图容器（工程、大纲、搜索、调试、Git、AI）
    ///   2. 注册扩展贡献的视图容器
    ///   3. 连接 ActivityBarControl 和 SidebarPart
    ///   4. 处理容器切换逻辑
    /// </summary>
    public sealed class WorkbenchLayout
    {
        // ---- 核心组件 ----
        public ActivityBarControl ActivityBar { get; private set; }
        public SidebarPart Sidebar { get; private set; }

        // ---- 内置容器 ID ----
        public const string ContainerProject = "freepress.container.project";
        public const string ContainerOutline = "freepress.container.outline";
        public const string ContainerDebug = "freepress.container.debug";
        public const string ContainerGit = "freepress.container.git";
        public const string ContainerAi = "freepress.container.ai";

        // ---- 内置视图 ID ----
        public const string ViewProject = "freepress.view.projectTree";
        public const string ViewOutline = "freepress.view.outline";

        /// <summary>初始化工作台布局。</summary>
        /// <param name="existingProjectTree">现有的项目树 TreeView（可重用）。</param>
        /// <param name="existingOutlineList">现有的大纲 ListBox（可重用）。</param>
        /// <param name="getDebugContent">获取调试面板内容的回调。</param>
        /// <param name="getAiContent">获取 AI 面板内容的回调。</param>
        /// <param name="onOpenGitWindow">打开 Git 窗口的回调。</param>
        /// <param name="onRefreshProject">刷新项目树的回调。</param>
        /// <param name="onRefreshOutline">刷新大纲的回调。</param>
        /// <param name="onRefreshGit">刷新 Git 状态的回调。</param>
        public void Initialize(
            TreeView existingProjectTree,
            ListBox existingOutlineList,
            Func<FrameworkElement> getDebugContent,
            Func<FrameworkElement> getAiContent,
            Action onOpenGitWindow,
            Action onRefreshProject,
            Action onRefreshOutline,
            Action onRefreshGit)
        {
            // 创建核心控件
            ActivityBar = new ActivityBarControl();
            Sidebar = new SidebarPart();

            // 连接活动栏 ↔ 侧边栏
            ActivityBar.OnContainerActivated += (containerId) =>
            {
                if (string.IsNullOrEmpty(containerId))
                    Sidebar.HideContainer();
                else
                    Sidebar.OpenContainer(containerId);
            };

            // 初始化 ViewDescriptorService 监听
            ViewDescriptorService.Instance.WireViewRegistry();

            // 注册内置容器
            RegisterBuiltinContainers(
                existingProjectTree,
                existingOutlineList,
                getDebugContent,
                getAiContent,
                onOpenGitWindow,
                onRefreshProject,
                onRefreshOutline,
                onRefreshGit);

            // 注册扩展容器
            RegisterExtensionContainers();

            // 设置默认激活的容器
            ActivityBar.ActivateContainer(ContainerProject);
        }

        /// <summary>注册内置视图容器。</summary>
        private void RegisterBuiltinContainers(
            TreeView projectTree,
            ListBox outlineList,
            Func<FrameworkElement> getDebugContent,
            Func<FrameworkElement> getAiContent,
            Action onOpenGitWindow,
            Action onRefreshProject,
            Action onRefreshOutline,
            Action onRefreshGit)
        {
            // ── 工程容器 ──
            WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                new WorkbenchViewContainer
                {
                    Id = ContainerProject,
                    Title = "工程",
                    Icon = "M2,5 L9,5 L11,7 L21,7 L21,19 L2,19 Z",
                    IconKind = "geometry",
                    Order = 0,
                    IsBuiltin = true,
                    ContainerFactory = () =>
                    {
                        var container = new ViewPaneContainer(ContainerProject, "工程");
                        var pane = new ProjectTreePane(projectTree, onRefreshProject);
                        container.AddPane(pane);
                        return container;
                    }
                }, ViewContainerLocation.Sidebar);

            // ── 大纲容器 ──
            WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                new WorkbenchViewContainer
                {
                    Id = ContainerOutline,
                    Title = "大纲",
                    Icon = "M2,5 H21 V7 H2 Z M2,11 H21 V13 H2 Z M2,17 H21 V19 H2 Z",
                    IconKind = "geometry",
                    Order = 1,
                    IsBuiltin = true,
                    ContainerFactory = () =>
                    {
                        var container = new ViewPaneContainer(ContainerOutline, "大纲");
                        var pane = new OutlinePane(outlineList, onRefreshOutline);
                        container.AddPane(pane);
                        return container;
                    }
                }, ViewContainerLocation.Sidebar);

            // ── 调试容器 ──
            if (getDebugContent != null)
            {
                WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                    new WorkbenchViewContainer
                    {
                        Id = ContainerDebug,
                        Title = "调试",
                        Icon = "M10,2 A8,8 0 1,0 10,18 A8,8 0 1,0 10,2 Z M10,6 A4,4 0 1,0 10,14 A4,4 0 1,0 10,6 Z",
                        IconKind = "geometry",
                        Order = 10,
                        IsBuiltin = true,
                        ContainerFactory = () =>
                        {
                            var container = new ViewPaneContainer(ContainerDebug, "调试");
                            var pane = new DebugPane("freepress.debug", "调试", getDebugContent);
                            container.AddPane(pane);
                            return container;
                        }
                    }, ViewContainerLocation.Sidebar);
            }

            // ── Git 容器 ──
            WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                new WorkbenchViewContainer
                {
                    Id = ContainerGit,
                    Title = "源代码管理",
                    Icon = "M6,3 A3,3 0 0,1 9,6 A3,3 0 0,1 6,9 A3,3 0 0,1 3,6 A3,3 0 0,1 6,3 Z M6,9 L6,21 M6,15 L3,15 L3,21",
                    IconKind = "geometry",
                    Order = 11,
                    IsBuiltin = true,
                    ContainerFactory = () =>
                    {
                        var container = new ViewPaneContainer(ContainerGit, "源代码管理");
                        var pane = new GitPane(onOpenGitWindow, onRefreshGit);
                        container.AddPane(pane);
                        return container;
                    }
                }, ViewContainerLocation.Sidebar);

            // ── AI 容器 ──
            if (getAiContent != null)
            {
                WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                    new WorkbenchViewContainer
                    {
                        Id = ContainerAi,
                        Title = "AI 助手",
                        Icon = "M12,2 L13,5 L16,5 L14,7 L15,10 L12,8 L9,10 L10,7 L8,5 L11,5 Z M6,12 L18,12 L18,20 L6,20 Z",
                        IconKind = "geometry",
                        Order = 12,
                        IsBuiltin = true,
                        ContainerFactory = () =>
                        {
                            var container = new ViewPaneContainer(ContainerAi, "AI 助手");
                            var pane = new AiPane(getAiContent);
                            container.AddPane(pane);
                            return container;
                        }
                    }, ViewContainerLocation.Sidebar);
            }

            // 活动栏底部：设置按钮
            if (ActivityBar != null)
            {
                ActivityBar.AddBottomButton("管理", "M12,8 A4,4 0 1,0 12,16 A4,4 0 1,0 12,8 Z M12,1 L13,4 L16,4 L14,6 L15,9 L12,7 L9,9 L10,6 L8,4 L11,4 Z M12,15 L12,23 M3,12 L21,12",
                    () => { });
            }
        }

        /// <summary>注册扩展贡献的视图容器。</summary>
        /// <param name="extensionContainers">扩展容器列表。</param>
        public void RegisterExtensionContainers(
            IEnumerable<Plugins.VsCodeViewContainer> extensionContainers = null)
        {
            if (extensionContainers == null) return;

            foreach (var extContainer in extensionContainers)
            {
                if (!extContainer.IsActivityBar) continue;

                // 检查是否已注册（避免重复）
                WorkbenchViewContainer existing = WorkbenchViewContainerRegistry.Instance.Get(extContainer.Id);
                if (existing != null) continue;

                string iconPath = extContainer.IconPath;
                string iconKind = "text";

                // 如果有图标文件，用文件类型
                if (!string.IsNullOrEmpty(iconPath))
                {
                    string ext = System.IO.Path.GetExtension(iconPath).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".bmp" || ext == ".svg")
                        iconKind = "file";
                }

                // 容器 ID 带扩展前缀避免冲突
                string containerId = "ext." + extContainer.Id;

                WorkbenchViewContainerRegistry.Instance.RegisterViewContainer(
                    new WorkbenchViewContainer
                    {
                        Id = containerId,
                        Title = extContainer.Title ?? extContainer.Id,
                        Icon = iconPath,
                        IconKind = iconKind,
                        Order = 100 + extensionContainers.ToList().IndexOf(extContainer),
                        IsBuiltin = false,
                        ExtensionId = extContainer.ExtensionId,
                        ContainerFactory = () =>
                        {
                            var container = new ViewPaneContainer(containerId, extContainer.Title);

                            // 为每个声明的视图创建面板
                            foreach (var view in extContainer.Views)
                            {
                                // 扩展视图目前用简单内容面板包装
                                // 未来支持 TreeViewProvider 时可替换
                                var pane = new ExtensionContainerPane(view.Name,
                                    () => BuildExtensionViewContent(extContainer, view));
                                container.AddPane(pane);
                            }

                            if (container.GetPanes().Count == 0)
                            {
                                // 没有声明视图，显示扩展信息
                                var infoPane = new ExtensionContainerPane(extContainer.Title,
                                    () => BuildExtensionInfoContent(extContainer));
                                container.AddPane(infoPane);
                            }

                            return container;
                        }
                    }, ViewContainerLocation.Sidebar);
            }
        }

        /// <summary>构建扩展视图内容。</summary>
        private FrameworkElement BuildExtensionViewContent(
            Plugins.VsCodeViewContainer container,
            Plugins.VsCodeViewContribution view)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8)
            };
            var panel = new StackPanel();

            var title = new TextBlock
            {
                Text = view.Name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            IdeTheme.Fore(title);
            panel.Children.Add(title);

            var id = new TextBlock
            {
                Text = view.Id,
                FontSize = 10,
                Opacity = 0.6,
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 0, 0, 8)
            };
            IdeTheme.ForeDim(id);
            panel.Children.Add(id);

            scroll.Content = panel;
            return scroll;
        }

        /// <summary>构建扩展信息内容。</summary>
        private FrameworkElement BuildExtensionInfoContent(Plugins.VsCodeViewContainer container)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8)
            };
            var panel = new StackPanel();

            var title = new TextBlock
            {
                Text = container.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            };
            IdeTheme.Fore(title);
            panel.Children.Add(title);

            var source = new TextBlock
            {
                Text = "来自扩展：" + container.ExtensionName,
                FontSize = 11,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            IdeTheme.ForeDim(source);
            panel.Children.Add(source);

            if (container.Views.Count > 0)
            {
                var viewsLabel = new TextBlock
                {
                    Text = "声明的视图（" + container.Views.Count + "）",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 8, 0, 4)
                };
                IdeTheme.Fore(viewsLabel);
                panel.Children.Add(viewsLabel);

                foreach (var view in container.Views)
                {
                    var viewText = new TextBlock
                    {
                        Text = "· " + view.Name + " (" + view.Id + ")",
                        FontSize = 11,
                        Opacity = 0.8,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    IdeTheme.ForeDim(viewText);
                    panel.Children.Add(viewText);
                }
            }

            scroll.Content = panel;
            return scroll;
        }

        /// <summary>刷新所有容器（扩展重新加载后调用）。</summary>
        /// <param name="extensionContainers">新的扩展容器列表。</param>
        public void RefreshExtensions(IEnumerable<Plugins.VsCodeViewContainer> extensionContainers = null)
        {
            // 注销旧的扩展容器
            var existing = WorkbenchViewContainerRegistry.Instance.GetViewContainers(ViewContainerLocation.Sidebar)
                .Where(c => !c.IsBuiltin)
                .ToList();
            foreach (var c in existing)
                WorkbenchViewContainerRegistry.Instance.DeregisterViewContainer(c);

            // 重新注册
            RegisterExtensionContainers(extensionContainers);

            // 重建活动栏
            ActivityBar?.RebuildButtons();
        }

        /// <summary>激活指定容器。</summary>
        public void ActivateContainer(string containerId)
        {
            ActivityBar?.ActivateContainer(containerId);
        }

        /// <summary>设置容器 badge。</summary>
        public void SetBadge(string containerId, string badge)
        {
            ActivityBar?.SetBadge(containerId, badge);
        }
    }
}
