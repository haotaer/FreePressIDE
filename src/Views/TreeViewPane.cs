using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/parts/views/treeView.ts
    //  TreeViewPane = 让扩展贡献的视图以树形结构展示。
    //  VS Code 里扩展通过 registerTreeDataProvider 注册数据源，
    //  本 IDE 通过 ITreeDataProvider 接口提供同样的数据绑定。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 树形数据提供者接口。对应 VS Code 的 TreeDataProvider。
    /// 扩展实现此接口来提供树形数据。
    /// </summary>
    public interface ITreeDataProvider
    {
        /// <summary>获取根节点。</summary>
        IEnumerable<TreeItem> GetRoots();
        /// <summary>获取子节点。</summary>
        IEnumerable<TreeItem> GetChildren(TreeItem parent);
        /// <summary>节点是否可展开。</summary>
        bool HasChildren(TreeItem item);
        /// <summary>节点点击回调。</summary>
        Action<TreeItem> ItemClickCallback { get; set; }
        /// <summary>刷新数据。</summary>
        void Refresh();
        /// <summary>刷新事件。</summary>
        event Action OnDidRefresh;
    }

    /// <summary>
    /// 树形节点。对应 VS Code 的 ITreeItem。
    /// </summary>
    public sealed class TreeItem
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Icon { get; set; }      // 图标（geometry 或 文件路径）
        public string Tooltip { get; set; }
        public bool IsCollapsible { get; set; }
        public bool IsCollapsed { get; set; }
        public object Data { get; set; }
        public TreeItem Parent { get; set; }
        public int Level { get; set; }

        public TreeItem()
        {
            IsCollapsible = true;
            IsCollapsed = true;
        }
    }

    /// <summary>
    /// 树形视图面板。对应 VS Code 的 TreeViewPane。
    /// 将 ITreeDataProvider 的数据渲染为 WPF TreeView。
    /// </summary>
    public class TreeViewPane : ViewPane
    {
        private readonly ITreeDataProvider _provider;
        private readonly TreeView _treeView;
        private readonly ObservableCollection<TreeViewItemNode> _rootNodes;

        /// <summary>创建树形视图面板。</summary>
        public TreeViewPane(string id, string title, ITreeDataProvider provider)
            : base(id, title)
        {
            _provider = provider;
            _rootNodes = new ObservableCollection<TreeViewItemNode>();

            _treeView = new TreeView
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(0)
            };
            IdeTheme.Bind(_treeView, TreeView.ForegroundProperty, IdeTheme.PanelTextKey);
            _treeView.ItemsSource = _rootNodes;

            // 添加操作按钮：刷新
            AddAction("⟳", "刷新", () => DoRefresh());

            SetBody(_treeView);

            // 绑定数据刷新事件
            if (_provider != null)
            {
                _provider.OnDidRefresh += DoRefresh;
            }

            // 首次加载
            DoRefresh();
        }

        /// <summary>刷新树形数据。</summary>
        private void DoRefresh()
        {
            if (_provider == null) return;
            _rootNodes.Clear();
            try
            {
                foreach (TreeItem root in _provider.GetRoots())
                {
                    _rootNodes.Add(BuildNode(root));
                }
            }
            catch (Exception ex)
            {
                ShowWelcome("加载数据失败：" + ex.Message);
            }
        }

        /// <summary>构建 TreeViewItem 节点。</summary>
        private TreeViewItemNode BuildNode(TreeItem item)
        {
            var node = new TreeViewItemNode(item)
            {
                Header = item.Label ?? string.Empty,
                Padding = new Thickness(item.Level * 12, 1, 0, 1),
                FontSize = 11.5,
                Cursor = Cursors.Hand
            };
            IdeTheme.Bind(node, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);

            if (!string.IsNullOrEmpty(item.Tooltip))
                node.ToolTip = item.Tooltip;

            // 图标
            if (!string.IsNullOrEmpty(item.Icon))
            {
                var iconText = new TextBlock
                {
                    Text = item.Icon,
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                node.HeaderTemplate = null;
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                panel.Children.Add(iconText);
                panel.Children.Add(new TextBlock { Text = item.Label ?? string.Empty, FontSize = 11.5 });
                node.Header = panel;
            }

            // 点击事件
            node.MouseLeftButtonDown += (s, e) =>
            {
                _provider?.ItemClickCallback?.Invoke(item);
            };

            // 懒加载子节点
            if (item.IsCollapsible && !item.IsCollapsed)
            {
                LoadChildren(node, item);
            }
            else if (item.IsCollapsible && _provider != null && _provider.HasChildren(item))
            {
                // 添加一个占位子节点（展开时懒加载）
                node.Items.Add(new TreeViewItemNode(new TreeItem { Label = "..." }) { IsDummy = true });
            }

            // 展开时懒加载
            node.Expanded += (s, e) =>
            {
                if (node.IsDummy) return;
                if (node.HasLoadedChildren) return;
                LoadChildren(node, item);
                node.HasLoadedChildren = true;
                item.IsCollapsed = false;
            };

            node.Collapsed += (s, e) =>
            {
                item.IsCollapsed = true;
            };

            return node;
        }

        /// <summary>加载子节点。</summary>
        private void LoadChildren(TreeViewItemNode node, TreeItem item)
        {
            if (_provider == null) return;
            // 移除占位
            node.Items.Clear();
            try
            {
                foreach (TreeItem child in _provider.GetChildren(item))
                {
                    child.Parent = item;
                    child.Level = item.Level + 1;
                    node.Items.Add(BuildNode(child));
                }
            }
            catch
            {
                // 加载失败静默处理
            }
        }

        /// <summary>展开所有节点。</summary>
        public void ExpandAll()
        {
            foreach (var node in _rootNodes)
            {
                ExpandNode(node);
            }
        }

        private void ExpandNode(TreeViewItemNode node)
        {
            node.IsExpanded = true;
            foreach (var child in node.Items.OfType<TreeViewItemNode>())
            {
                ExpandNode(child);
            }
        }

        /// <summary>折叠所有节点。</summary>
        public void CollapseAll()
        {
            foreach (var node in _rootNodes)
            {
                node.IsExpanded = false;
            }
        }
    }

    /// <summary>TreeViewItem 扩展：附加 TreeItem 数据 + 懒加载标记。</summary>
    public class TreeViewItemNode : TreeViewItem
    {
        public TreeItem TreeItem { get; }
        public bool HasLoadedChildren { get; set; }
        public bool IsDummy { get; set; }

        public TreeViewItemNode() { }
        public TreeViewItemNode(TreeItem item) { TreeItem = item; }
    }
}
