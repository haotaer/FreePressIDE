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
    //  参考: src/vs/workbench/browser/parts/panel/panelPart.ts
    //
    //  VS Code 的底部面板（终端/输出/问题/调试控制台）是注册制的：
    //    - 内置和扩展通过 registerPanel 注册面板
    //    - 面板有 id / title / icon / order
    //    - 用户可以切换显示哪个面板，也可以隐藏整个底部面板
    //
    //  本实现把现有的 bottomTabs（构建输出/运行输出/查找引用/调试/日志）
    //  升级为注册制，方便扩展和内置功能统一管理。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 底部面板条目。对应 VS Code 的 IPanelDescriptor。
    /// </summary>
    public sealed class PanelPartDescriptor
    {
        /// <summary>面板 ID。</summary>
        public string Id { get; set; }

        /// <summary>显示标题。</summary>
        public string Title { get; set; }

        /// <summary>图标。</summary>
        public string Icon { get; set; }

        /// <summary>排序。</summary>
        public double Order { get; set; }

        /// <summary>内容工厂（创建面板内容）。</summary>
        public Func<FrameworkElement> ContentFactory { get; set; }

        /// <summary>已有控件（如果不需要工厂，直接复用现有控件）。</summary>
        public FrameworkElement ExistingContent { get; set; }

        /// <summary>贡献来源。</summary>
        public string Source { get; set; } = "builtin";

        /// <summary>when 条件。</summary>
        public string When { get; set; }

        /// <summary>是否单例（只有一个实例）。</summary>
        public bool SingleInstance { get; set; } = true;
    }

    /// <summary>
    /// 底部面板注册表。对应 VS Code 的 PanelRegistry。
    /// </summary>
    public sealed class PanelRegistry
    {
        private static readonly PanelRegistry _instance = new PanelRegistry();
        public static PanelRegistry Instance => _instance;

        private readonly List<PanelPartDescriptor> _panels = new List<PanelPartDescriptor>();

        public event Action OnDidChange;

        /// <summary>注册面板。</summary>
        public void RegisterPanel(PanelPartDescriptor panel)
        {
            if (panel == null || string.IsNullOrEmpty(panel.Id)) return;
            _panels.RemoveAll(p => string.Equals(p.Id, panel.Id, StringComparison.OrdinalIgnoreCase));
            _panels.Add(panel);
            _panels.Sort((a, b) => a.Order.CompareTo(b.Order));
            OnDidChange?.Invoke();
        }

        /// <summary>注销面板。</summary>
        public void DeregisterPanel(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            _panels.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            OnDidChange?.Invoke();
        }

        /// <summary>注销来源的所有面板。</summary>
        public void UnregisterBySource(string source)
        {
            if (string.IsNullOrEmpty(source)) return;
            _panels.RemoveAll(p => string.Equals(p.Source, source, StringComparison.OrdinalIgnoreCase));
            OnDidChange?.Invoke();
        }

        /// <summary>获取所有面板。</summary>
        public List<PanelPartDescriptor> GetAll(IContextKeyService ctx = null)
        {
            return _panels.Where(p =>
                string.IsNullOrEmpty(p.When) || ctx == null || ctx.Evaluate(p.When)
            ).ToList();
        }

        /// <summary>按 ID 获取面板。</summary>
        public PanelPartDescriptor Get(string id)
        {
            return _panels.FirstOrDefault(p =>
                string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 底部面板控件。对应 VS Code 的 PanelPart。
    /// 渲染为 TabControl，每个注册的面板是一个 TabItem。
    /// </summary>
    public class PanelPartControl : UserControl
    {
        private readonly TabControl _tabControl;
        private readonly Dictionary<string, TabItem> _tabCache =
            new Dictionary<string, TabItem>(StringComparer.OrdinalIgnoreCase);

        /// <summary>当前活跃面板 ID。</summary>
        public string ActivePanelId { get; private set; }

        /// <summary>面板切换事件。</summary>
        public event Action<string> OnPanelChanged;

        /// <summary>面板是否可见（逻辑层面，与 UIElement.IsVisible 区分）。</summary>
        public bool IsPanelVisible { get; set; } = true;

        /// <summary>创建底部面板。</summary>
        public PanelPartControl()
        {
            _tabControl = new TabControl
            {
                Background = (Brush)new SolidColorBrush(Color.FromArgb(0, 0, 0, 0))
            };
            IdeTheme.Bind(_tabControl, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_tabControl, Control.ForegroundProperty, IdeTheme.ForegroundKey);

            Content = _tabControl;

            _tabControl.SelectionChanged += (s, e) =>
            {
                if (_tabControl.SelectedItem is TabItem tab && tab.Tag is string id)
                {
                    ActivePanelId = id;
                    OnPanelChanged?.Invoke(id);
                }
            };

            PanelRegistry.Instance.OnDidChange += Rebuild;
        }

        /// <summary>重建面板标签页。</summary>
        public void Rebuild()
        {
            // 记住当前选中
            string prevActive = ActivePanelId;

            _tabControl.Items.Clear();
            _tabCache.Clear();

            var panels = PanelRegistry.Instance.GetAll(WorkbenchContext.Instance);
            foreach (var panel in panels)
            {
                var tab = new TabItem
                {
                    Header = panel.Title ?? panel.Id,
                    Tag = panel.Id
                };

                FrameworkElement content = panel.ExistingContent;
                if (content == null && panel.ContentFactory != null)
                {
                    try { content = panel.ContentFactory(); }
                    catch { content = CreateErrorContent(panel.Id); }
                }
                if (content != null)
                {
                    tab.Content = content;
                }

                _tabControl.Items.Add(tab);
                _tabCache[panel.Id] = tab;
            }

            // 恢复选中
            if (!string.IsNullOrEmpty(prevActive) && _tabCache.TryGetValue(prevActive, out TabItem prevTab))
            {
                _tabControl.SelectedItem = prevTab;
            }
            else if (_tabControl.Items.Count > 0)
            {
                _tabControl.SelectedIndex = 0;
            }
        }

        /// <summary>切换到指定面板。</summary>
        public void ShowPanel(string panelId)
        {
            if (string.IsNullOrEmpty(panelId)) return;
            if (_tabCache.TryGetValue(panelId, out TabItem tab))
            {
                _tabControl.SelectedItem = tab;
            }
        }

        /// <summary>显示/隐藏底部面板。</summary>
        public void SetVisible(bool visible)
        {
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private FrameworkElement CreateErrorContent(string panelId)
        {
            var text = new TextBlock
            {
                Text = "面板 '" + panelId + "' 内容创建失败",
                Padding = new Thickness(8),
                Opacity = 0.7
            };
            IdeTheme.ForeDim(text);
            return text;
        }
    }

    /// <summary>
    /// 内置面板 ID 常量。
    /// </summary>
    public static class BuiltinPanelIds
    {
        public const string BuildOutput = "freepress.panel.buildOutput";
        public const string RunOutput = "freepress.panel.runOutput";
        public const string FindReferences = "freepress.panel.findReferences";
        public const string Debug = "freepress.panel.debug";
        public const string Log = "freepress.panel.log";
        public const string Problems = "freepress.panel.problems";
        public const string Terminal = "freepress.panel.terminal";
    }
}
