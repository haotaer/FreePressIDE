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
    //  内置视图面板：将 IDE 专有功能注册为 ViewPane。
    //  对应 VS Code 里 built-in views（Explorer / Outline / Debug 等）。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 项目树视图面板。对应 VS Code 的 Explorer。
    /// 将现有的 TreeView 包装为 ViewPane，保留原有交互逻辑。
    /// </summary>
    public sealed class ProjectTreePane : ViewPane
    {
        private readonly TreeView _treeView;
        private readonly Action _onRefresh;
        private readonly Func<IEnumerable<object>> _getRoots;
        private readonly Func<object, IEnumerable<object>> _getChildren;

        /// <summary>创建项目树面板。</summary>
        /// <param name="existingTreeView">现有的 TreeView 控件（可重用，避免丢失已绑定的事件）。</param>
        /// <param name="onRefresh">刷新回调。</param>
        public ProjectTreePane(TreeView existingTreeView, Action onRefresh = null)
            : base("freepress.projectTree", "工程")
        {
            _treeView = existingTreeView ?? new TreeView();
            _onRefresh = onRefresh;
            _treeView.Background = Brushes.Transparent;
            _treeView.BorderThickness = new Thickness(0);
            _treeView.Padding = new Thickness(0);
            _treeView.Margin = new Thickness(0);
            IdeTheme.Bind(_treeView, TreeView.ForegroundProperty, IdeTheme.PanelTextKey);

            AddAction("⟳", "刷新", () => _onRefresh?.Invoke());
            SetBody(_treeView);
        }

        /// <summary>更新树视图。</summary>
        public void UpdateTree(object rootItems)
        {
            if (_treeView != null)
            {
                _treeView.ItemsSource = rootItems as System.Collections.IEnumerable;
            }
        }
    }

    /// <summary>
    /// 大纲视图面板。对应 VS Code 的 Outline。
    /// </summary>
    public sealed class OutlinePane : ViewPane
    {
        private readonly ListBox _listBox;
        private readonly Action _onRefresh;

        /// <summary>创建大纲面板。</summary>
        /// <param name="existingListBox">现有的 ListBox 控件。</param>
        /// <param name="onRefresh">刷新回调。</param>
        public OutlinePane(ListBox existingListBox, Action onRefresh = null)
            : base("freepress.outline", "大纲")
        {
            _listBox = existingListBox ?? new ListBox();
            _onRefresh = onRefresh;
            _listBox.Background = Brushes.Transparent;
            _listBox.BorderThickness = new Thickness(0);
            _listBox.Padding = new Thickness(0);
            _listBox.Margin = new Thickness(0);
            IdeTheme.Bind(_listBox, ListBox.ForegroundProperty, IdeTheme.PanelTextKey);

            AddAction("⟳", "刷新", () => _onRefresh?.Invoke());
            SetBody(_listBox);
        }

        /// <summary>更新大纲列表。</summary>
        public void UpdateOutline(IEnumerable<object> items)
        {
            if (_listBox != null)
            {
                _listBox.ItemsSource = items as System.Collections.IEnumerable;
            }
        }
    }

    /// <summary>
    /// 扩展容器面板。对应 VS Code 的 Extensions View。
    /// 展示扩展的命令列表和设置项。
    /// </summary>
    public sealed class ExtensionContainerPane : ViewPane
    {
        /// <summary>创建扩展容器面板。</summary>
        /// <param name="containerTitle">容器标题。</param>
        /// <param name="contentBuilder">构建内容的回调。</param>
        public ExtensionContainerPane(string containerTitle, Func<FrameworkElement> contentBuilder)
            : base("freepress.extension." + containerTitle, containerTitle)
        {
            if (contentBuilder != null)
            {
                FrameworkElement content = contentBuilder();
                if (content != null)
                    SetBody(content);
            }
            else
            {
                ShowWelcome("此扩展没有提供可显示的内容。");
            }
        }
    }

    /// <summary>
    /// 简单内容面板。用于在 ViewPane 中包装任意内容。
    /// </summary>
    public sealed class SimpleContentPane : ViewPane
    {
        /// <summary>创建简单内容面板。</summary>
        public SimpleContentPane(string id, string title, FrameworkElement content)
            : base(id, title)
        {
            if (content != null)
                SetBody(content);
            else
                ShowWelcome("无内容。");
        }
    }

    /// <summary>
    /// 调试面板。对应 VS Code 的 Debug 视图。
    /// </summary>
    public sealed class DebugPane : ViewPane
    {
        private readonly Func<FrameworkElement> _buildContent;

        /// <summary>创建调试面板。</summary>
        public DebugPane(string id, string title, Func<FrameworkElement> buildContent)
            : base(id, title)
        {
            _buildContent = buildContent;
            try
            {
                FrameworkElement content = _buildContent?.Invoke();
                if (content != null)
                    SetBody(content);
                else
                    ShowWelcome("没有活跃的调试会话。\n开始调试（F5）后这里会显示局部变量、调用栈和监视。");
            }
            catch
            {
                ShowWelcome("调试面板初始化失败。");
            }
        }

        /// <summary>刷新调试面板内容。</summary>
        public void RefreshContent()
        {
            try
            {
                FrameworkElement content = _buildContent?.Invoke();
                if (content != null)
                    SetBody(content);
            }
            catch { }
        }
    }

    /// <summary>
    /// AI 助手面板。对应 VS Code 的 Chat 视图。
    /// </summary>
    public sealed class AiPane : ViewPane
    {
        private readonly Func<FrameworkElement> _buildContent;

        /// <summary>创建 AI 面板。</summary>
        public AiPane(Func<FrameworkElement> buildContent)
            : base("freepress.ai", "AI 助手")
        {
            _buildContent = buildContent;
            try
            {
                FrameworkElement content = _buildContent?.Invoke();
                if (content != null)
                    SetBody(content);
                else
                    ShowWelcome("AI 助手未配置。\n请在「AI → AI 设置」中配置 endpoint 和 API Key。",
                        ("打开 AI 设置", () => { }));
            }
            catch
            {
                ShowWelcome("AI 面板初始化失败。");
            }
        }

        /// <summary>刷新 AI 面板内容。</summary>
        public void RefreshContent()
        {
            try
            {
                FrameworkElement content = _buildContent?.Invoke();
                if (content != null)
                    SetBody(content);
            }
            catch { }
        }
    }

    /// <summary>
    /// Git 面板。对应 VS Code 的 Source Control 视图。
    /// </summary>
    public sealed class GitPane : ViewPane
    {
        /// <summary>创建 Git 面板。</summary>
        public GitPane(Action onOpenGitWindow, Action onRefresh)
            : base("freepress.git", "源代码管理")
        {
            ShowWelcome("没有打开的工程或工程不包含 Git 仓库。",
                ("打开 Git 面板", () => onOpenGitWindow?.Invoke()),
                ("刷新状态", () => onRefresh?.Invoke()));

            AddAction("⟳", "刷新", () => onRefresh?.Invoke());
        }
    }
}
