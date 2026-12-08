using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/common/views.ts
    //  将 VS Code 的 ViewContainer / ViewDescriptor / Registry 架构映射到 WPF。
    //
    //  核心概念:
    //    ViewContainerLocation  → 视图容器位置（侧边栏 / 底部面板 / 辅助栏）
    //    ViewContainer          → 一个活动栏图标对应的容器（如"资源管理器""搜索"）
    //    ViewDescriptor         → 容器内的一个视图（如"大纲""时间线"）
    //    WorkbenchViewContainerRegistry  → 全局注册表，管理所有容器
    //    ViewsRegistry          → 管理容器内的视图
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 视图容器位置。对应 VS Code 的 ViewContainerLocation 枚举。
    /// </summary>
    public enum ViewContainerLocation
    {
        /// <summary>左侧侧边栏（活动栏图标 → 侧边面板）。</summary>
        Sidebar = 0,
        /// <summary>底部面板（终端/输出/问题）。</summary>
        Panel = 1,
        /// <summary>辅助侧边栏（右侧）。</summary>
        AuxiliaryBar = 2
    }

    /// <summary>
    /// 视图容器描述符。对应 VS Code 的 IViewContainerDescriptor。
    /// 一个容器 = 活动栏上的一个图标 + 侧边栏里的一个面板区域。
    /// </summary>
    public sealed class WorkbenchViewContainer
    {
        /// <summary>容器唯一 ID，如 "workbench.view.explorer"。</summary>
        public string Id { get; set; }

        /// <summary>显示标题。</summary>
        public string Title { get; set; }

        /// <summary>图标：可以是 Path Data 字符串、文件路径或 null（用首字）。</summary>
        public string Icon { get; set; }

        /// <summary>图标类型：geometry / file / text。</summary>
        public string IconKind { get; set; }

        /// <summary>排序权重，小的在前。</summary>
        public int Order { get; set; }

        /// <summary>存储 ID（持久化用）。</summary>
        public string StorageId { get; set; }

        /// <summary>贡献此容器的扩展 ID（内置为 null）。</summary>
        public string ExtensionId { get; set; }

        /// <summary>是否只在有活跃视图时显示。</summary>
        public bool HideIfEmpty { get; set; }

        /// <summary>是否为内置容器。</summary>
        public bool IsBuiltin { get; set; }

        /// <summary>创建视图面板容器的工厂。</summary>
        public Func<ViewPaneContainer> ContainerFactory { get; set; }
    }

    /// <summary>
    /// 视图描述符。对应 VS Code 的 IViewDescriptor。
    /// 一个视图 = 容器内的一个可折叠面板。
    /// </summary>
    public sealed class ViewDescriptor
    {
        /// <summary>视图唯一 ID。</summary>
        public string Id { get; set; }

        /// <summary>显示名称。</summary>
        public string Name { get; set; }

        /// <summary>所属容器 ID。</summary>
        public string ContainerId { get; set; }

        /// <summary>排序权重。</summary>
        public int Order { get; set; }

        /// <summary>是否默认折叠。</summary>
        public bool Collapsed { get; set; }

        /// <summary>是否可切换可见性。</summary>
        public bool CanToggleVisibility { get; set; } = true;

        /// <summary>是否默认隐藏。</summary>
        public bool HideByDefault { get; set; }

        /// <summary>贡献此视图的扩展 ID。</summary>
        public string ExtensionId { get; set; }

        /// <summary>创建视图面板的工厂。</summary>
        public Func<ViewPane> PaneFactory { get; set; }
    }

    /// <summary>
    /// 视图容器注册表。对应 VS Code 的 ViewContainersRegistry。
    /// 管理所有视图容器的注册/注销/查询。
    /// </summary>
    public sealed class WorkbenchViewContainerRegistry
    {
        private static readonly WorkbenchViewContainerRegistry _instance = new WorkbenchViewContainerRegistry();
        public static WorkbenchViewContainerRegistry Instance => _instance;

        private readonly List<WorkbenchViewContainer> _containers = new List<WorkbenchViewContainer>();
        private readonly Dictionary<string, ViewContainerLocation> _locations =
            new Dictionary<string, ViewContainerLocation>(StringComparer.OrdinalIgnoreCase);

        /// <summary>容器注册事件。</summary>
        public event Action<WorkbenchViewContainer, ViewContainerLocation> OnDidRegister;
        /// <summary>容器注销事件。</summary>
        public event Action<WorkbenchViewContainer, ViewContainerLocation> OnDidDeregister;

        /// <summary>所有已注册容器。</summary>
        public IReadOnlyList<WorkbenchViewContainer> All => _containers;

        /// <summary>
        /// 注册一个视图容器。
        /// </summary>
        public WorkbenchViewContainer RegisterViewContainer(
            WorkbenchViewContainer descriptor,
            ViewContainerLocation location)
        {
            if (descriptor == null || string.IsNullOrEmpty(descriptor.Id))
                return null;

            // 已存在则返回已有实例
            WorkbenchViewContainer existing = Get(descriptor.Id);
            if (existing != null)
                return existing;

            _containers.Add(descriptor);
            _locations[descriptor.Id] = location;
            OnDidRegister?.Invoke(descriptor, location);
            return descriptor;
        }

        /// <summary>注销容器。</summary>
        public void DeregisterViewContainer(WorkbenchViewContainer container)
        {
            if (container == null) return;
            if (!_containers.Remove(container)) return;
            _locations.Remove(container.Id);
            ViewContainerLocation loc = GetLocation(container);
            OnDidDeregister?.Invoke(container, loc);
        }

        /// <summary>按 ID 获取容器。</summary>
        public WorkbenchViewContainer Get(string id)
        {
            return _containers.FirstOrDefault(c =>
                string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>获取指定位置的所有容器。</summary>
        public List<WorkbenchViewContainer> GetViewContainers(ViewContainerLocation location)
        {
            return _containers.Where(c => GetLocation(c) == location)
                              .OrderBy(c => c.Order)
                              .ToList();
        }

        /// <summary>获取容器位置。</summary>
        public ViewContainerLocation GetLocation(WorkbenchViewContainer container)
        {
            if (container == null) return ViewContainerLocation.Sidebar;
            _locations.TryGetValue(container.Id, out ViewContainerLocation loc);
            return loc;
        }

        /// <summary>获取指定位置的默认容器。</summary>
        public WorkbenchViewContainer GetDefault(ViewContainerLocation location)
        {
            return GetViewContainers(location).FirstOrDefault(c => c.IsBuiltin)
                ?? GetViewContainers(location).FirstOrDefault();
        }
    }

    /// <summary>
    /// 视图注册表。对应 VS Code 的 ViewsRegistry。
    /// 管理容器内的视图列表。
    /// </summary>
    public sealed class ViewsRegistry
    {
        private static readonly ViewsRegistry _instance = new ViewsRegistry();
        public static ViewsRegistry Instance => _instance;

        private readonly Dictionary<string, List<ViewDescriptor>> _views =
            new Dictionary<string, List<ViewDescriptor>>(StringComparer.OrdinalIgnoreCase);

        public event Action<string, ViewDescriptor> OnDidAddView;
        public event Action<string, ViewDescriptor> OnDidRemoveView;

        /// <summary>向容器注册一个视图。</summary>
        public void RegisterView(ViewDescriptor view)
        {
            if (view == null || string.IsNullOrEmpty(view.Id) || string.IsNullOrEmpty(view.ContainerId))
                return;

            if (!_views.TryGetValue(view.ContainerId, out List<ViewDescriptor> list))
            {
                list = new List<ViewDescriptor>();
                _views[view.ContainerId] = list;
            }

            // 去重
            if (list.Any(v => string.Equals(v.Id, view.Id, StringComparison.OrdinalIgnoreCase)))
                return;

            list.Add(view);
            list.Sort((a, b) => a.Order.CompareTo(b.Order));
            OnDidAddView?.Invoke(view.ContainerId, view);
        }

        /// <summary>从容器注销一个视图。</summary>
        public void DeregisterView(ViewDescriptor view)
        {
            if (view == null || string.IsNullOrEmpty(view.ContainerId)) return;
            if (!_views.TryGetValue(view.ContainerId, out List<ViewDescriptor> list)) return;
            if (list.Remove(view))
                OnDidRemoveView?.Invoke(view.ContainerId, view);
        }

        /// <summary>获取容器内的所有视图。</summary>
        public List<ViewDescriptor> GetViews(string containerId)
        {
            if (string.IsNullOrEmpty(containerId)) return new List<ViewDescriptor>();
            if (!_views.TryGetValue(containerId, out List<ViewDescriptor> list))
                return new List<ViewDescriptor>();
            return list.OrderBy(v => v.Order).ToList();
        }

        /// <summary>按视图 ID 获取视图。</summary>
        public ViewDescriptor GetView(string viewId)
        {
            foreach (var kv in _views)
            {
                ViewDescriptor found = kv.Value.FirstOrDefault(v =>
                    string.Equals(v.Id, viewId, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            return null;
        }
    }
}
