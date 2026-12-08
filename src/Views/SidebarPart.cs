using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/parts/sidebar/sidebarPart.ts
    //  SidebarPart = 活动栏旁边的面板区域。
    //  当用户点击活动栏图标时，SidebarPart 显示对应的 ViewPaneContainer。
    //  VS Code 里 SidebarPart 继承 AbstractPaneCompositePart，
    //  这里简化为直接管理 ViewPaneContainer 的切换。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 侧边栏面板。对应 VS Code 的 SidebarPart。
    /// 管理多个 ViewPaneContainer 的显示/隐藏，一次只显示一个。
    /// </summary>
    public class SidebarPart : UserControl
    {
        // ---- 状态 ----
        private readonly Grid _rootGrid;
        private readonly Border _titleBar;
        private readonly TextBlock _titleText;
        private readonly StackPanel _titleActions;
        private readonly ContentControl _contentHost;
        private readonly TextBlock _emptyHint;

        /// <summary>当前活跃的容器 ID。</summary>
        public string ActiveContainerId { get; private set; }

        /// <summary>当前活跃的面板容器。</summary>
        public ViewPaneContainer ActiveContainer { get; private set; }

        // 容器缓存
        private readonly Dictionary<string, ViewPaneContainer> _containerCache =
            new Dictionary<string, ViewPaneContainer>(StringComparer.OrdinalIgnoreCase);

        /// <summary>容器打开事件。</summary>
        public event Action<string> OnDidContainerOpen;
        /// <summary>容器关闭事件。</summary>
        public event Action<string> OnDidContainerClose;

        /// <summary>最小宽度。</summary>
        public new const double MinWidth = 170;
        /// <summary>默认宽度。</summary>
        public const double DefaultWidth = 300;

        /// <summary>创建侧边栏面板。</summary>
        public SidebarPart()
        {
            base.MinWidth = MinWidth;
            Width = DefaultWidth;

            _rootGrid = new Grid();
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ── 标题栏 ──
            _titleBar = new Border
            {
                Padding = new Thickness(10, 6, 4, 6),
                Height = 35
            };
            IdeTheme.Bind(_titleBar, Border.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(_titleBar, Border.BorderBrushProperty, IdeTheme.BorderKey);
            _titleBar.BorderThickness = new Thickness(0, 0, 0, 1);

            var titlePanel = new DockPanel { LastChildFill = true };

            _titleText = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            IdeTheme.Bind(_titleText, TextBlock.ForegroundProperty, IdeTheme.ForegroundKey);
            titlePanel.Children.Add(_titleText);

            _titleActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(_titleActions, Dock.Right);
            titlePanel.Children.Add(_titleActions);

            _titleBar.Child = titlePanel;
            Grid.SetRow(_titleBar, 0);
            _rootGrid.Children.Add(_titleBar);

            // ── 内容区 ──
            _contentHost = new ContentControl();
            Grid.SetRow(_contentHost, 1);
            _rootGrid.Children.Add(_contentHost);

            // ── 空态提示 ──
            _emptyHint = new TextBlock
            {
                Text = "选择左侧活动栏图标打开面板",
                FontSize = 12,
                Opacity = 0.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(16)
            };
            IdeTheme.Bind(_emptyHint, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            Grid.SetRow(_emptyHint, 1);
            _rootGrid.Children.Add(_emptyHint);

            Content = _rootGrid;

            // 背景绑定
            IdeTheme.Bind(_rootGrid, Panel.BackgroundProperty, IdeTheme.PanelKey);
        }

        /// <summary>打开指定容器。</summary>
        public void OpenContainer(string containerId)
        {
            if (string.IsNullOrEmpty(containerId))
            {
                HideContainer();
                return;
            }

            // 如果已经是当前容器，不重复打开
            if (string.Equals(ActiveContainerId, containerId, StringComparison.OrdinalIgnoreCase))
                return;

            // 先关闭当前容器
            if (!string.IsNullOrEmpty(ActiveContainerId))
            {
                OnDidContainerClose?.Invoke(ActiveContainerId);
            }

            // 获取或创建容器
            ViewPaneContainer container = GetOrCreateContainer(containerId);
            if (container == null)
            {
                HideContainer();
                return;
            }

            // 显示容器
            ActiveContainerId = containerId;
            ActiveContainer = container;
            _titleText.Text = container.Title ?? containerId;
            _contentHost.Content = container;
            _emptyHint.Visibility = Visibility.Collapsed;
            _titleBar.Visibility = Visibility.Visible;
            OnDidContainerOpen?.Invoke(containerId);
        }

        /// <summary>隐藏当前容器。</summary>
        public void HideContainer()
        {
            string prev = ActiveContainerId;
            ActiveContainerId = null;
            ActiveContainer = null;
            _contentHost.Content = null;
            _titleBar.Visibility = Visibility.Collapsed;
            _emptyHint.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(prev))
                OnDidContainerClose?.Invoke(prev);
        }

        /// <summary>获取或创建容器实例。</summary>
        private ViewPaneContainer GetOrCreateContainer(string containerId)
        {
            // 检查缓存
            if (_containerCache.TryGetValue(containerId, out ViewPaneContainer cached))
                return cached;

            // 从注册表获取描述符
            WorkbenchViewContainer desc = WorkbenchViewContainerRegistry.Instance.Get(containerId);
            if (desc == null) return null;

            // 使用工厂创建容器
            ViewPaneContainer container = desc.ContainerFactory?.Invoke();
            if (container == null)
            {
                // 创建空容器
                container = new ViewPaneContainer(containerId, desc.Title);
            }

            container.Location = WorkbenchViewContainerRegistry.Instance.GetLocation(desc);

            // 注册到 ViewDescriptorService
            ViewDescriptorService.Instance.RegisterContainer(container);

            _containerCache[containerId] = container;
            return container;
        }

        /// <summary>添加标题栏操作按钮。</summary>
        public void AddTitleAction(string icon, string tooltip, Action onClick)
        {
            var button = new Button
            {
                Content = icon,
                ToolTip = tooltip,
                Width = 24,
                Height = 24,
                Padding = new Thickness(2),
                Margin = new Thickness(1, 0, 1, 0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            IdeTheme.Bind(button, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            button.Click += (s, e) => onClick?.Invoke();
            _titleActions.Children.Add(button);
        }

        /// <summary>设置标题。</summary>
        public void SetTitle(string title)
        {
            _titleText.Text = title;
        }
    }
}
