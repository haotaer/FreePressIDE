using System;
using System.Collections.Generic;
using System.Linq;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/services/views/common/viewDescriptorService.ts
    //  ViewDescriptorService 连接 WorkbenchViewContainerRegistry 和 ViewsRegistry，
    //  管理容器内视图的可见性、排序、移动等。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 视图描述符服务。对应 VS Code 的 ViewDescriptorService。
    /// 管理视图容器的视图列表、可见性状态、持久化。
    /// </summary>
    public sealed class ViewDescriptorService
    {
        private static readonly ViewDescriptorService _instance = new ViewDescriptorService();
        public static ViewDescriptorService Instance => _instance;

        // 容器 ID → 面板容器实例缓存
        private readonly Dictionary<string, ViewPaneContainer> _containers =
            new Dictionary<string, ViewPaneContainer>(StringComparer.OrdinalIgnoreCase);

        // 容器 ID → 视图可见性缓存
        private readonly Dictionary<string, HashSet<string>> _visibleViews =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        // 视图 ID → 所在容器 ID
        private readonly Dictionary<string, string> _viewToContainer =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>视图位置变更事件。</summary>
        public event Action<string> OnDidChangeContainer;
        /// <summary>视图可见性变更事件。</summary>
        public event Action<string, bool> OnDidChangeViewVisibility;

        /// <summary>注册面板容器实例。</summary>
        public void RegisterContainer(ViewPaneContainer container)
        {
            if (container == null || string.IsNullOrEmpty(container.ContainerId)) return;
            _containers[container.ContainerId] = container;

            // 恢复该容器所有视图
            var views = ViewsRegistry.Instance.GetViews(container.ContainerId);
            foreach (var view in views)
            {
                AddViewToContainer(container, view);
            }
        }

        /// <summary>将视图添加到容器。</summary>
        private void AddViewToContainer(ViewPaneContainer container, ViewDescriptor view)
        {
            if (view.PaneFactory == null) return;

            // 检查可见性
            bool visible = IsViewVisible(container.ContainerId, view.Id);
            if (!visible && view.HideByDefault) return;

            // 检查是否已存在
            ViewPane existing = container.FindPane(view.Id);
            if (existing != null) return;

            ViewPane pane = view.PaneFactory();
            if (pane == null) return;

            pane.CanToggleVisibility = view.CanToggleVisibility;
            container.AddPane(pane);

            _viewToContainer[view.Id] = container.ContainerId;

            // 设置初始折叠状态
            if (view.Collapsed) pane.SetExpanded(false);
        }

        /// <summary>切换视图可见性。</summary>
        public void ToggleViewVisibility(string viewId)
        {
            if (!_viewToContainer.TryGetValue(viewId, out string containerId)) return;
            if (!_containers.TryGetValue(containerId, out ViewPaneContainer container)) return;

            ViewPane pane = container.FindPane(viewId);
            if (pane == null)
            {
                // 当前不可见 → 显示
                ViewDescriptor desc = ViewsRegistry.Instance.GetView(viewId);
                if (desc != null && desc.PaneFactory != null)
                {
                    ViewPane newPane = desc.PaneFactory();
                    container.AddPane(newPane);
                    SetViewVisible(containerId, viewId, true);
                    OnDidChangeViewVisibility?.Invoke(viewId, true);
                }
            }
            else
            {
                // 当前可见 → 隐藏
                container.RemovePane(pane);
                SetViewVisible(containerId, viewId, false);
                OnDidChangeViewVisibility?.Invoke(viewId, false);
            }
        }

        /// <summary>获取容器中当前可见的视图 ID 列表。</summary>
        public List<string> GetVisibleViewIds(string containerId)
        {
            if (_visibleViews.TryGetValue(containerId, out HashSet<string> set))
                return set.ToList();
            // 默认所有视图可见
            return ViewsRegistry.Instance.GetViews(containerId).Select(v => v.Id).ToList();
        }

        /// <summary>视图是否可见。</summary>
        public bool IsViewVisible(string containerId, string viewId)
        {
            if (_visibleViews.TryGetValue(containerId, out HashSet<string> set))
                return set.Contains(viewId);
            return true; // 默认可见
        }

        /// <summary>设置视图可见性状态。</summary>
        private void SetViewVisible(string containerId, string viewId, bool visible)
        {
            if (!_visibleViews.TryGetValue(containerId, out HashSet<string> set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _visibleViews[containerId] = set;
            }
            if (visible) set.Add(viewId);
            else set.Remove(viewId);
        }

        /// <summary>获取容器实例。</summary>
        public ViewPaneContainer GetContainer(string containerId)
        {
            _containers.TryGetValue(containerId, out ViewPaneContainer container);
            return container;
        }

        /// <summary>获取视图所在容器 ID。</summary>
        public string GetContainerId(string viewId)
        {
            _viewToContainer.TryGetValue(viewId, out string containerId);
            return containerId;
        }

        /// <summary>获取视图所在位置。</summary>
        public ViewContainerLocation? GetViewLocation(string viewId)
        {
            string containerId = GetContainerId(viewId);
            if (string.IsNullOrEmpty(containerId)) return null;
            WorkbenchViewContainer desc = WorkbenchViewContainerRegistry.Instance.Get(containerId);
            if (desc == null) return null;
            return WorkbenchViewContainerRegistry.Instance.GetLocation(desc);
        }

        /// <summary>监听视图注册事件，自动加载到已注册的容器中。</summary>
        public void WireViewRegistry()
        {
            ViewsRegistry.Instance.OnDidAddView += (containerId, view) =>
            {
                if (_containers.TryGetValue(containerId, out ViewPaneContainer container))
                {
                    AddViewToContainer(container, view);
                }
            };
            ViewsRegistry.Instance.OnDidRemoveView += (containerId, view) =>
            {
                if (_containers.TryGetValue(containerId, out ViewPaneContainer container))
                {
                    ViewPane pane = container.FindPane(view.Id);
                    if (pane != null) container.RemovePane(pane);
                }
            };
        }
    }
}
