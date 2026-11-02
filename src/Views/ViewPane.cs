using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/browser/parts/views/viewPane.ts
    //  ViewPane = 一个可折叠的面板，有标题栏 + 操作按钮区 + 内容区。
    //  对应 VS Code 里的大纲、时间线、搜索结果等面板。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 视图面板基类。对应 VS Code 的 ViewPane。
    /// 每个面板包含：折叠箭头 + 标题 + 操作工具栏 + 内容区。
    /// </summary>
    public abstract class ViewPane : UserControl
    {
        /// <summary>视图 ID。</summary>
        public string Id { get; }

        /// <summary>显示名称。</summary>
        public string Title { get; protected set; }

        /// <summary>标题描述（显示在标题下方）。</summary>
        public string TitleDescription { get; protected set; }

        /// <summary>是否展开。</summary>
        public bool IsExpanded { get; private set; } = true;

        /// <summary>是否可见（逻辑可见性，与 WPF 的 UIElement.IsVisible 区分）。</summary>
        public bool IsViewVisible { get; set; } = true;

        /// <summary>是否可切换可见性。</summary>
        public bool CanToggleVisibility { get; set; } = true;

        /// <summary>是否总是显示操作按钮。</summary>
        public bool AlwaysShowActions { get; set; }

        /// <summary>展开状态变更事件。</summary>
        public event Action<ViewPane> OnDidChangeExpanded;
        /// <summary>标题区变更事件。</summary>
        public event Action OnDidChangeTitleArea;

        // ---- UI 元素 ----
        protected Border _headerContainer;
        protected TextBlock _twistyIcon;
        protected TextBlock _titleText;
        protected TextBlock _descriptionText;
        protected ItemsControl _actionsContainer;
        protected Border _bodyContainer;
        protected ContentControl _bodyContent;

        /// <summary>操作按钮列表（标题栏右侧）。</summary>
        protected readonly List<ViewPaneAction> _actions = new List<ViewPaneAction>();

        /// <summary>
        /// 创建视图面板。
        /// </summary>
        /// <param name="id">视图 ID</param>
        /// <param name="title">显示标题</param>
        protected ViewPane(string id, string title)
        {
            Id = id;
            Title = title;
            IsExpanded = true;
            BuildUI();
        }

        /// <summary>构建 UI 结构。</summary>
        private void BuildUI()
        {
            var root = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
            };
            IdeTheme.Bind(root, Border.BorderBrushProperty, IdeTheme.BorderKey);
            IdeTheme.Bind(root, Border.BackgroundProperty, IdeTheme.PanelKey);

            var mainStack = new StackPanel();

            // ── 标题栏 ──
            _headerContainer = new Border
            {
                Padding = new Thickness(8, 4, 4, 4),
                Cursor = Cursors.Hand,
                Height = 28
            };
            IdeTheme.Bind(_headerContainer, Border.BackgroundProperty, IdeTheme.SectionKey);

            var headerPanel = new DockPanel { LastChildFill = true };

            // 折叠箭头
            _twistyIcon = new TextBlock
            {
                Text = "▾",
                FontSize = 10,
                Width = 16,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            IdeTheme.Bind(_twistyIcon, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            DockPanel.SetDock(_twistyIcon, Dock.Left);
            headerPanel.Children.Add(_twistyIcon);

            // 标题
            _titleText = new TextBlock
            {
                Text = Title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            IdeTheme.Bind(_titleText, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            headerPanel.Children.Add(_titleText);

            // 描述（可选）
            _descriptionText = new TextBlock
            {
                FontSize = 10,
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            IdeTheme.Bind(_descriptionText, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            headerPanel.Children.Add(_descriptionText);

            // 操作按钮容器
            _actionsContainer = new ItemsControl
            {
                HorizontalAlignment = HorizontalAlignment.Right
            };
            // ItemsPanelTemplate 需要 FrameworkElementFactory 而非 Func<object>
            var factory = new FrameworkElementFactory(typeof(StackPanel));
            factory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            _actionsContainer.ItemsPanel = new ItemsPanelTemplate(factory);
            DockPanel.SetDock(_actionsContainer, Dock.Right);
            headerPanel.Children.Add(_actionsContainer);

            _headerContainer.Child = headerPanel;
            _headerContainer.MouseLeftButtonDown += OnHeaderClick;
            mainStack.Children.Add(_headerContainer);

            // ── 内容区 ──
            _bodyContainer = new Border();
            _bodyContent = new ContentControl();
            _bodyContainer.Child = _bodyContent;
            mainStack.Children.Add(_bodyContainer);

            root.Child = mainStack;
            Content = root;

            UpdateTwisty();
            UpdateActionsVisibility();
        }

        /// <summary>标题点击：切换展开/折叠。</summary>
        private void OnHeaderClick(object sender, MouseButtonEventArgs e)
        {
            SetExpanded(!IsExpanded);
        }

        /// <summary>设置展开/折叠状态。</summary>
        public bool SetExpanded(bool expanded)
        {
            if (IsExpanded == expanded) return false;
            IsExpanded = expanded;
            _bodyContainer.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            UpdateTwisty();
            UpdateActionsVisibility();
            OnDidChangeExpanded?.Invoke(this);
            return true;
        }

        /// <summary>更新折叠箭头方向。</summary>
        private void UpdateTwisty()
        {
            if (_twistyIcon != null)
            {
                _twistyIcon.Text = IsExpanded ? "▾" : "▸";
            }
        }

        /// <summary>更新操作按钮可见性。</summary>
        private void UpdateActionsVisibility()
        {
            if (_actionsContainer != null)
            {
                _actionsContainer.Visibility = (IsExpanded || AlwaysShowActions)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }

        /// <summary>添加操作按钮到标题栏。</summary>
        public void AddAction(string icon, string tooltip, Action onClick)
        {
            var action = new ViewPaneAction
            {
                Icon = icon,
                Tooltip = tooltip,
                OnClick = onClick
            };

            var button = new Button
            {
                Content = action.Icon,
                ToolTip = action.Tooltip,
                Width = 22,
                Height = 22,
                Padding = new Thickness(2),
                Margin = new Thickness(1, 0, 1, 0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0)
            };
            IdeTheme.Bind(button, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
            button.Click += (s, e) => action.OnClick?.Invoke();
            _actionsContainer.Items.Add(button);
            _actions.Add(action);
            UpdateActionsVisibility();
        }

        /// <summary>设置内容控件。</summary>
        protected void SetBody(FrameworkElement content)
        {
            DetachFromCurrentParent(content);
            _bodyContent.Content = content;
        }

        /// <summary>
        /// 复用已有控件时先把它从原父容器摘下来。
        /// 否则 ContentControl 在布局阶段会把已有 Visual 父级的元素再次挂到新父级，
        /// 抛 "在指定子级连接到新的父 Visual 之前必须断开与当前父 Visual 的连接"。
        /// </summary>
        private static void DetachFromCurrentParent(FrameworkElement content)
        {
            if (content == null)
            {
                return;
            }

            DependencyObject parent = content.Parent;
            if (parent == null)
            {
                parent = VisualTreeHelper.GetParent(content);
            }
            if (parent == null)
            {
                parent = LogicalTreeHelper.GetParent(content);
            }

            Panel panel = parent as Panel;
            if (panel != null)
            {
                panel.Children.Remove(content);
                return;
            }

            ContentControl contentControl = parent as ContentControl;
            if (contentControl != null)
            {
                if (ReferenceEquals(contentControl.Content, content))
                {
                    contentControl.Content = null;
                }
                return;
            }

            ContentPresenter presenter = parent as ContentPresenter;
            if (presenter != null)
            {
                if (ReferenceEquals(presenter.Content, content))
                {
                    presenter.Content = null;
                }
                return;
            }

            Decorator decorator = parent as Decorator;
            if (decorator != null)
            {
                if (ReferenceEquals(decorator.Child, content))
                {
                    decorator.Child = null;
                }
                return;
            }

            ItemsControl itemsControl = parent as ItemsControl;
            if (itemsControl != null)
            {
                itemsControl.Items.Remove(content);
            }
        }


        /// <summary>设置描述文字。</summary>
        public void SetTitleDescription(string description)
        {
            TitleDescription = description;
            if (_descriptionText != null)
            {
                _descriptionText.Text = description ?? string.Empty;
                _descriptionText.Visibility = string.IsNullOrEmpty(description)
                    ? Visibility.Collapsed : Visibility.Visible;
            }
            OnDidChangeTitleArea?.Invoke();
        }

        /// <summary>设置标题。</summary>
        public void SetTitle(string title)
        {
            Title = title;
            if (_titleText != null) _titleText.Text = title;
            OnDidChangeTitleArea?.Invoke();
        }

        /// <summary>当面板被设为可见/不可见时调用（供子类重写）。</summary>
        public virtual void OnVisible(bool visible) { }

        /// <summary>当面板尺寸变化时调用（供子类重写）。</summary>
        public virtual void OnLayout(double width, double height) { }

        /// <summary>显示欢迎页面（空状态提示）。</summary>
        protected void ShowWelcome(string message, params (string label, Action action)[] buttons)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(12, 8, 12, 8),
                HorizontalAlignment = HorizontalAlignment.Center
            };

            if (!string.IsNullOrEmpty(message))
            {
                var text = new TextBlock
                {
                    Text = message,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.7,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                IdeTheme.Bind(text, TextBlock.ForegroundProperty, IdeTheme.PanelTextKey);
                panel.Children.Add(text);
            }

            foreach (var (label, action) in buttons)
            {
                var btn = new Button
                {
                    Content = label,
                    Padding = new Thickness(12, 4, 12, 4),
                    Margin = new Thickness(0, 2, 0, 2),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                IdeTheme.Outline(btn);
                btn.Click += (s, e) => action?.Invoke();
                panel.Children.Add(btn);
            }

            SetBody(panel);
        }
    }

    /// <summary>视图面板操作按钮。</summary>
    public sealed class ViewPaneAction
    {
        public string Icon { get; set; }
        public string Tooltip { get; set; }
        public Action OnClick { get; set; }
    }
}
