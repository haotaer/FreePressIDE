using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/parts/activitybar/activitybarPart.ts
    //  ActivityBar = 最左侧的窄图标条（48px 宽）。
    //  VS Code 里它由 PaneCompositeBar 驱动：每个 ViewContainer 对应一个图标。
    //  点击图标 → 打开/关闭对应的侧边栏面板。
    //
    //  本实现用 WorkbenchViewContainerRegistry 作为数据源，
    //  内置容器（工程/大纲/搜索/调试/AI）+ 扩展贡献容器都在同一个注册表里，
    //  活动栏只是把注册表里的容器列表渲染成图标。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 活动栏。对应 VS Code 的 ActivitybarPart。
    /// 从 WorkbenchViewContainerRegistry 动态生成图标，支持 badge / 拖拽排序 / 右键菜单。
    /// </summary>
    public class ActivityBarControl : UserControl
    {
        // ---- UI 元素 ----
        private readonly StackPanel _topItems;      // 上半部分（容器图标）
        private readonly StackPanel _bottomItems;   // 下半部分（设置/账号等）
        private readonly List<ActivityBarButton> _buttons = new List<ActivityBarButton>();
        private int _activeIndex = -1;

        // ---- Badge 存储 ----
        private readonly Dictionary<string, string> _badges = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // ---- 拖拽排序状态 ----
        private ActivityBarButton _dragSource;
        private bool _isDragging;

        /// <summary>当前激活的容器 ID。</summary>
        public string ActiveContainerId { get; private set; }

        /// <summary>容器激活事件。</summary>
        public event Action<string> OnContainerActivated;
        /// <summary>容器右键菜单事件。</summary>
        public event Action<string, Point> OnContainerContextMenu;
        /// <summary>容器拖拽排序事件。</summary>
        public event Action<string, string> OnContainerMoved; // (fromId, toId)

        /// <summary>常量：活动栏宽度。</summary>
        public const double ActivityBarWidth = 48;
        /// <summary>常量：图标按钮高度。</summary>
        public const double ActionHeight = 48;

        /// <summary>创建活动栏。</summary>
        public ActivityBarControl()
        {
            Width = ActivityBarWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Stretch;

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            IdeTheme.Bind(rootGrid, Panel.BackgroundProperty, IdeTheme.SectionKey);

            // 上半部分：容器图标
            var topScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _topItems = new StackPanel { Orientation = Orientation.Vertical };
            topScroll.Content = _topItems;
            Grid.SetRow(topScroll, 0);
            rootGrid.Children.Add(topScroll);

            // 下半部分：底部按钮（设置等）
            _bottomItems = new StackPanel { Orientation = Orientation.Vertical };
            Grid.SetRow(_bottomItems, 1);
            rootGrid.Children.Add(_bottomItems);

            Content = rootGrid;

            // 监听注册表变更
            WorkbenchViewContainerRegistry.Instance.OnDidRegister += OnContainerRegistered;
            WorkbenchViewContainerRegistry.Instance.OnDidDeregister += OnContainerDeregistered;

            // 初始加载已注册的容器
            RebuildButtons();
        }

        /// <summary>容器注册时追加图标。</summary>
        private void OnContainerRegistered(WorkbenchViewContainer container, ViewContainerLocation location)
        {
            if (location != ViewContainerLocation.Sidebar) return;
            RebuildButtons();
        }

        /// <summary>容器注销时移除图标。</summary>
        private void OnContainerDeregistered(WorkbenchViewContainer container, ViewContainerLocation location)
        {
            if (location != ViewContainerLocation.Sidebar) return;
            RebuildButtons();
        }

        /// <summary>重建所有按钮。</summary>
        public void RebuildButtons()
        {
            _topItems.Children.Clear();
            _buttons.Clear();

            var containers = WorkbenchViewContainerRegistry.Instance.GetViewContainers(ViewContainerLocation.Sidebar);
            bool firstSeparatorAdded = false;

            foreach (var container in containers)
            {
                // 内置和扩展之间加分隔线
                if (!firstSeparatorAdded && !container.IsBuiltin && _buttons.Count > 0)
                {
                    AddSeparator();
                    firstSeparatorAdded = true;
                }

                AddContainerButton(container);
            }

            // 保持选中状态
            if (!string.IsNullOrEmpty(ActiveContainerId))
            {
                int idx = _buttons.FindIndex(b =>
                    b.Container != null &&
                    string.Equals(b.Container.Id, ActiveContainerId, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) HighlightButton(idx);
            }
        }

        /// <summary>添加一个容器图标按钮。</summary>
        private void AddContainerButton(WorkbenchViewContainer container)
        {
            var icon = CreateContainerIcon(container);
            var button = new ActivityBarButton(container, icon);

            button.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                ActivateContainer(container.Id);
            };
            button.MouseRightButtonDown += (s, e) =>
            {
                e.Handled = true;
                OnContainerContextMenu?.Invoke(container.Id, e.GetPosition(button));
            };
            button.MouseEnter += (s, e) =>
            {
                if (!button.IsActive)
                    button.Background = GetBrush("IdeHoverBrush", Brushes.DimGray);
            };
            button.MouseLeave += (s, e) =>
            {
                if (!button.IsActive)
                    button.Background = Brushes.Transparent;
            };

            // 拖拽支持
            button.AllowDrop = true;
            button.MouseMove += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && _dragSource == null)
                {
                    _dragSource = button;
                    _isDragging = true;
                    DragDrop.DoDragDrop(button, container.Id, DragDropEffects.Move);
                }
            };
            button.DragOver += (s, e) =>
            {
                if (_isDragging && _dragSource != null && _dragSource != button)
                    e.Effects = DragDropEffects.Move;
                else
                    e.Effects = DragDropEffects.None;
                e.Handled = true;
            };
            button.Drop += (s, e) =>
            {
                if (_isDragging && _dragSource != null && _dragSource != button)
                {
                    OnContainerMoved?.Invoke(_dragSource.Container?.Id, container.Id);
                }
                _dragSource = null;
                _isDragging = false;
                e.Handled = true;
            };
            button.DragLeave += (s, e) =>
            {
                e.Handled = true;
            };

            _buttons.Add(button);
            _topItems.Children.Add(button);
        }

        /// <summary>添加分隔线。</summary>
        private void AddSeparator()
        {
            var line = new Border
            {
                Height = 1,
                Width = 28,
                Margin = new Thickness(10, 4, 10, 4),
                Background = GetBrush("IdeBorderBrush", Brushes.DimGray)
            };
            _topItems.Children.Add(line);
        }

        /// <summary>激活容器（点击图标时调用）。</summary>
        public void ActivateContainer(string containerId)
        {
            if (string.IsNullOrEmpty(containerId)) return;

            // 如果已激活，点击同一图标则隐藏侧边栏
            if (string.Equals(ActiveContainerId, containerId, StringComparison.OrdinalIgnoreCase))
            {
                // 取消激活
                ActiveContainerId = null;
                HighlightButton(-1);
                OnContainerActivated?.Invoke(null);
                return;
            }

            ActiveContainerId = containerId;
            int idx = _buttons.FindIndex(b =>
                b.Container != null &&
                string.Equals(b.Container.Id, containerId, StringComparison.OrdinalIgnoreCase));
            HighlightButton(idx);
            OnContainerActivated?.Invoke(containerId);
        }

        /// <summary>高亮指定按钮。</summary>
        private void HighlightButton(int index)
        {
            _activeIndex = index;
            for (int i = 0; i < _buttons.Count; i++)
            {
                _buttons[i].IsActive = (i == index);
            }
        }

        /// <summary>设置容器 badge。</summary>
        public void SetBadge(string containerId, string badge)
        {
            if (string.IsNullOrEmpty(containerId)) return;
            if (string.IsNullOrEmpty(badge))
                _badges.Remove(containerId);
            else
                _badges[containerId] = badge;

            // 更新对应按钮的 badge
            var button = _buttons.FirstOrDefault(b =>
                b.Container != null &&
                string.Equals(b.Container.Id, containerId, StringComparison.OrdinalIgnoreCase));
            if (button != null) button.SetBadge(badge);
        }

        /// <summary>获取当前所有按钮（供外部使用）。</summary>
        public IReadOnlyList<ActivityBarButton> GetButtons() => _buttons;

        /// <summary>添加底部图标。</summary>
        public ActivityBarButton AddBottomButton(string title, string iconGeometry, Action onClick)
        {
            var icon = new Path
            {
                Data = Geometry.Parse(iconGeometry),
                Stretch = Stretch.Uniform,
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = GetBrush("IdePanelTextBrush", Brushes.Gainsboro)
            };
            var button = new ActivityBarButton(null, icon)
            {
                Width = ActivityBarWidth,
                Height = 44
            };
            button.ToolTip = title;
            button.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                onClick?.Invoke();
            };
            button.MouseEnter += (s, e) =>
            {
                button.Background = GetBrush("IdeHoverBrush", Brushes.DimGray);
            };
            button.MouseLeave += (s, e) =>
            {
                button.Background = Brushes.Transparent;
            };
            _bottomItems.Children.Add(button);
            return button;
        }

        /// <summary>创建容器图标。</summary>
        private UIElement CreateContainerIcon(WorkbenchViewContainer container)
        {
            Brush brush = GetBrush("IdePanelTextBrush", Brushes.Gainsboro);
            double size = 22;

            // 图标类型
            if (!string.IsNullOrEmpty(container.Icon))
            {
                string kind = container.IconKind ?? "geometry";
                if (string.Equals(kind, "file", StringComparison.OrdinalIgnoreCase))
                {
                    string ext = System.IO.Path.GetExtension(container.Icon).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".bmp")
                    {
                        try
                        {
                            return new Image
                            {
                                Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(container.Icon)),
                                Width = size,
                                Height = size,
                                Stretch = Stretch.Uniform
                            };
                        }
                        catch { }
                    }
                    else if (ext == ".svg")
                    {
                        try
                        {
                            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
                            var doc = System.Xml.Linq.XDocument.Load(container.Icon);
                            foreach (var node in doc.Descendants())
                            {
                                if (!string.Equals(node.Name.LocalName, "path", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                var d = (string)node.Attribute("d");
                                if (string.IsNullOrWhiteSpace(d)) continue;
                                try { group.Children.Add(Geometry.Parse(d)); }
                                catch { }
                            }
                            if (group.Children.Count > 0)
                            {
                                return new Path
                                {
                                    Data = group,
                                    Fill = brush,
                                    Stretch = Stretch.Uniform,
                                    Width = size,
                                    Height = size
                                };
                            }
                        }
                        catch { }
                    }
                }
                else
                {
                    // geometry 字符串
                    try
                    {
                        return new Path
                        {
                            Data = Geometry.Parse(container.Icon),
                            Stretch = Stretch.Uniform,
                            Width = size,
                            Height = size,
                            Fill = brush
                        };
                    }
                    catch { }
                }
            }

            // 退化：首字
            return new TextBlock
            {
                Text = string.IsNullOrEmpty(container.Title) ? "？"
                    : container.Title.Substring(0, 1),
                FontSize = 14,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>获取资源画刷。</summary>
        private static Brush GetBrush(string key, Brush fallback)
        {
            try
            {
                object value = Application.Current?.TryFindResource(key);
                return value as Brush ?? fallback;
            }
            catch { return fallback; }
        }
    }

    /// <summary>活动栏按钮。</summary>
    public class ActivityBarButton : Border
    {
        public WorkbenchViewContainer Container { get; }
        public bool IsActive { get; set; }

        private readonly Border _badgeBorder;
        private readonly TextBlock _badgeText;

        public ActivityBarButton(WorkbenchViewContainer container, UIElement icon)
        {
            Container = container;
            Width = ActivityBarControl.ActivityBarWidth;
            Height = ActivityBarControl.ActionHeight;
            Background = Brushes.Transparent;
            BorderThickness = new Thickness(2, 0, 0, 0);
            BorderBrush = Brushes.Transparent;
            Cursor = Cursors.Hand;
            ToolTip = container?.Title;

            var grid = new Grid();
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.Children.Add(icon);

            // Badge（右上角小圆点/数字）
            _badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Width = 16,
                Height = 16,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 4, 0),
                Visibility = Visibility.Collapsed
            };
            try
            {
                _badgeBorder.SetResourceReference(Border.BackgroundProperty, "IdeAccentBrush");
            }
            catch { _badgeBorder.Background = Brushes.DodgerBlue; }

            _badgeText = new TextBlock
            {
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White
            };
            _badgeBorder.Child = _badgeText;
            grid.Children.Add(_badgeBorder);

            Child = grid;
        }

        /// <summary>设置 badge 文字。</summary>
        public void SetBadge(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                _badgeBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                _badgeText.Text = text;
                _badgeBorder.Visibility = Visibility.Visible;
            }
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (!IsActive)
            {
                try
                {
                    object hover = Application.Current?.TryFindResource("IdeHoverBrush");
                    Background = hover as Brush ?? Brushes.DimGray;
                }
                catch { Background = Brushes.DimGray; }
            }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (!IsActive)
            {
                Background = Brushes.Transparent;
            }
        }
    }
}
