using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/parts/views/viewPaneContainer.ts
    //  ViewPaneContainer = 一个容器里的多个 ViewPane 的垂直堆叠。
    //  对应 VS Code 里 Explorer 下面的"打开编辑器""文件夹""时间线"等多个面板。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 视图面板容器。对应 VS Code 的 ViewPaneContainer。
    /// 将多个 ViewPane 垂直堆叠在一个 ScrollViewer 中，
    /// 每个面板可独立折叠/展开。
    /// </summary>
    public class ViewPaneContainer : UserControl
    {
        /// <summary>容器 ID。</summary>
        public string ContainerId { get; }

        /// <summary>容器标题。</summary>
        public string Title { get; set; }

        /// <summary>容器位置。</summary>
        public ViewContainerLocation Location { get; set; }

        // ---- UI 元素 ----
        private readonly ScrollViewer _scrollViewer;
        private readonly StackPanel _paneStack;
        private readonly List<ViewPaneEntry> _panes = new List<ViewPaneEntry>();

        /// <summary>面板列表变化事件。</summary>
        public event Action OnDidAddPane;
        public event Action OnDidRemovePane;

        /// <summary>
        /// 创建视图面板容器。
        /// </summary>
        public ViewPaneContainer(string containerId, string title = null)
        {
            ContainerId = containerId;
            Title = title ?? containerId;

            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            IdeTheme.Bind(_scrollViewer, ScrollViewer.BackgroundProperty, IdeTheme.PanelKey);

            _paneStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            _scrollViewer.Content = _paneStack;
            Content = _scrollViewer;
        }

        /// <summary>添加一个面板到容器。</summary>
        public void AddPane(ViewPane pane)
        {
            if (pane == null) return;

            var entry = new ViewPaneEntry { Pane = pane };
            _panes.Add(entry);
            _paneStack.Children.Add(pane);
            OnDidAddPane?.Invoke();
        }

        /// <summary>移除一个面板。</summary>
        public void RemovePane(ViewPane pane)
        {
            if (pane == null) return;
            var entry = _panes.Find(e => ReferenceEquals(e.Pane, pane));
            if (entry == null) return;
            _panes.Remove(entry);
            _paneStack.Children.Remove(pane);
            OnDidRemovePane?.Invoke();
        }

        /// <summary>获取所有面板。</summary>
        public IReadOnlyList<ViewPane> GetPanes()
        {
            var list = new List<ViewPane>();
            foreach (var e in _panes) list.Add(e.Pane);
            return list;
        }

        /// <summary>展开所有面板。</summary>
        public void ExpandAll()
        {
            foreach (var e in _panes) e.Pane.SetExpanded(true);
        }

        /// <summary>折叠所有面板。</summary>
        public void CollapseAll()
        {
            foreach (var e in _panes) e.Pane.SetExpanded(false);
        }

        /// <summary>按 ID 查找面板。</summary>
        public ViewPane FindPane(string paneId)
        {
            foreach (var e in _panes)
            {
                if (string.Equals(e.Pane.Id, paneId, StringComparison.OrdinalIgnoreCase))
                    return e.Pane;
            }
            return null;
        }

        /// <summary>设置所有面板可见性。</summary>
        public void SetAllVisible(bool visible)
        {
            foreach (var e in _panes)
            {
                e.Pane.IsViewVisible = visible;
                e.Pane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                e.Pane.OnVisible(visible);
            }
        }

        /// <summary>更新所有面板布局。</summary>
        public void LayoutPanes(double width, double height)
        {
            foreach (var e in _panes)
            {
                e.Pane.OnLayout(width, height);
            }
        }
    }

    /// <summary>面板条目（面板 + 状态）。</summary>
    internal sealed class ViewPaneEntry
    {
        public ViewPane Pane;
        public bool Visible = true;
    }
}
