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
    //  参考: src/vs/workbench/browser/parts/statusbar/statusbarPart.ts
    //  和 src/vs/workbench/services/statusbar/browser/statusbar.ts
    //
    //  VS Code 的状态栏不是写死的，而是"贡献点"机制：
    //    - 内置代码和扩展通过 createStatusBarItem 向状态栏添加条目
    //    - 每个条目有 id / text / tooltip / alignment(left|right) / priority / command
    //    - 状态栏按 priority 排序渲染
    //
    //  本实现把现有 StatusBar 升级为贡献点驱动的模型：
    //    StatusBarPresenter → 全局注册表
    //    StatusBarEntry  → 一条贡献
    // ════════════════════════════════════════════════════════════════════

    /// <summary>状态栏对齐方式。</summary>
    public enum StatusBarAlignment
    {
        /// <summary>左侧。</summary>
        Left = 0,
        /// <summary>右侧。</summary>
        Right = 1
    }

    /// <summary>
    /// 状态栏条目。对应 VS Code 的 IStatusbarEntry。
    /// </summary>
    public sealed class StatusBarEntry
    {
        /// <summary>唯一 ID。</summary>
        public string Id { get; set; }

        /// <summary>显示文字。</summary>
        public string Text { get; set; }

        /// <summary>提示文字。</summary>
        public string Tooltip { get; set; }

        /// <summary>对齐方式。</summary>
        public StatusBarAlignment Alignment { get; set; } = StatusBarAlignment.Left;

        /// <summary>优先级（数字越大越靠左/右）。</summary>
        public double Priority { get; set; }

        /// <summary>点击时执行的命令 ID。</summary>
        public string Command { get; set; }

        /// <summary>图标。</summary>
        public string Icon { get; set; }

        /// <summary>背景色（可选，如错误用红色）。</summary>
        public string BackgroundColorKey { get; set; }

        /// <summary>前景色。</summary>
        public string ForegroundColorKey { get; set; }

        /// <summary>贡献来源。</summary>
        public string Source { get; set; } = "builtin";

        /// <summary>when 条件。</summary>
        public string When { get; set; }
    }

    /// <summary>
    /// 状态栏服务。对应 VS Code 的 IStatusbarService。
    /// 管理状态栏贡献点：注册/注销/排序/渲染。
    /// </summary>
    public sealed class StatusBarPresenter
    {
        private static readonly StatusBarPresenter _instance = new StatusBarPresenter();
        public static StatusBarPresenter Instance => _instance;

        private readonly List<StatusBarEntry> _entries = new List<StatusBarEntry>();

        /// <summary>条目变更事件。</summary>
        public event Action OnDidChange;

        /// <summary>注册或更新状态栏条目。</summary>
        public void SetEntry(StatusBarEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Id)) return;

            // 移除同 ID 的旧条目
            _entries.RemoveAll(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            _entries.Add(entry);
            OnDidChange?.Invoke();
        }

        /// <summary>快捷注册。</summary>
        public void SetEntry(string id, string text, StatusBarAlignment alignment = StatusBarAlignment.Left,
            double priority = 0, string tooltip = null, string command = null,
            string source = "builtin")
        {
            SetEntry(new StatusBarEntry
            {
                Id = id,
                Text = text,
                Alignment = alignment,
                Priority = priority,
                Tooltip = tooltip,
                Command = command,
                Source = source
            });
        }

        /// <summary>移除条目。</summary>
        public void RemoveEntry(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            _entries.RemoveAll(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
            OnDidChange?.Invoke();
        }

        /// <summary>注销来源的所有条目。</summary>
        public void UnregisterBySource(string source)
        {
            if (string.IsNullOrEmpty(source)) return;
            _entries.RemoveAll(e => string.Equals(e.Source, source, StringComparison.OrdinalIgnoreCase));
            OnDidChange?.Invoke();
        }

        /// <summary>获取左侧条目（按 priority 降序）。</summary>
        public List<StatusBarEntry> GetLeftEntries(IContextKeyService ctx = null)
        {
            return FilterAndSort(StatusBarAlignment.Left, ctx);
        }

        /// <summary>获取右侧条目（按 priority 降序）。</summary>
        public List<StatusBarEntry> GetRightEntries(IContextKeyService ctx = null)
        {
            return FilterAndSort(StatusBarAlignment.Right, ctx);
        }

        private List<StatusBarEntry> FilterAndSort(StatusBarAlignment align, IContextKeyService ctx)
        {
            return _entries
                .Where(e => e.Alignment == align)
                .Where(e => string.IsNullOrEmpty(e.When) || ctx == null || ctx.Evaluate(e.When))
                .OrderByDescending(e => e.Priority)
                .ToList();
        }
    }

    /// <summary>
    /// 状态栏控件。将 StatusBarPresenter 的贡献渲染为 WPF StatusBar。
    /// 对应 VS Code 的 StatusbarPart（渲染层）。
    /// </summary>
    public class StatusBarControl : UserControl
    {
        private readonly DockPanel _rootPanel;
        private readonly StackPanel _leftPanel;
        private readonly StackPanel _rightPanel;

        /// <summary>创建状态栏。</summary>
        public StatusBarControl()
        {
            Height = 24;
            HorizontalAlignment = HorizontalAlignment.Stretch;

            _rootPanel = new DockPanel { LastChildFill = false };
            IdeTheme.Bind(_rootPanel, Panel.BackgroundProperty, IdeTheme.SectionKey);

            _leftPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            _rightPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(_rightPanel, Dock.Right);

            _rootPanel.Children.Add(_rightPanel);
            _rootPanel.Children.Add(_leftPanel);

            Content = _rootPanel;

            StatusBarPresenter.Instance.OnDidChange += Rebuild;
        }

        /// <summary>重建状态栏条目。</summary>
        public void Rebuild()
        {
            _leftPanel.Children.Clear();
            _rightPanel.Children.Clear();

            var leftEntries = StatusBarPresenter.Instance.GetLeftEntries(WorkbenchContext.Instance);
            var rightEntries = StatusBarPresenter.Instance.GetRightEntries(WorkbenchContext.Instance);

            foreach (var entry in leftEntries)
                _leftPanel.Children.Add(CreateEntryItem(entry));

            foreach (var entry in rightEntries)
                _rightPanel.Children.Add(CreateEntryItem(entry));
        }

        /// <summary>创建单个状态栏条目控件。</summary>
        private FrameworkElement CreateEntryItem(StatusBarEntry entry)
        {
            var border = new Border
            {
                Padding = new Thickness(6, 0, 6, 0),
                Cursor = string.IsNullOrEmpty(entry.Command) ? Cursors.Arrow : Cursors.Hand
            };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.SectionKey);

            var panel = new StackPanel { Orientation = Orientation.Horizontal };

            // 图标
            if (!string.IsNullOrEmpty(entry.Icon))
            {
                var iconText = new TextBlock
                {
                    Text = entry.Icon,
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                IdeTheme.Bind(iconText, TextBlock.ForegroundProperty, IdeTheme.ForegroundKey);
                panel.Children.Add(iconText);
            }

            // 文字
            var text = new TextBlock
            {
                Text = entry.Text ?? string.Empty,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.Bind(text, TextBlock.ForegroundProperty, IdeTheme.ForegroundKey);
            panel.Children.Add(text);

            border.Child = panel;

            if (!string.IsNullOrEmpty(entry.Tooltip))
                border.ToolTip = entry.Tooltip;

            if (!string.IsNullOrEmpty(entry.Command))
            {
                border.MouseLeftButtonDown += (s, e) =>
                {
                    Features.CommandRegistry.Instance.Run(entry.Command);
                };
                border.MouseEnter += (s, e) =>
                {
                    try
                    {
                        object hover = Application.Current?.TryFindResource("IdeHoverBrush");
                        border.Background = hover as Brush ?? Brushes.DimGray;
                    }
                    catch { }
                };
                border.MouseLeave += (s, e) =>
                {
                    IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.SectionKey);
                };
            }

            return border;
        }
    }
}
