﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  71. Menu Registry 菜单注册表 — 参考: src/vs/platform/actions/
    //  VS Code: MenuRegistry 统一注册菜单项。
    // ════════════════════════════════════════════════════════════════

    public sealed class MenuItemDescriptor
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string Group { get; set; }
        public int Order { get; set; }
        public string CommandId { get; set; }
        public string Shortcut { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Checked { get; set; }
    }

    /// <summary>
    /// 菜单注册表。对应 VS Code 的 MenuRegistry。
    /// 统一管理菜单项注册，支持分组排序。
    /// </summary>
    public sealed class MenuRegistry
    {
        private static readonly Lazy<MenuRegistry> _instance = new Lazy<MenuRegistry>(() => new MenuRegistry());
        public static MenuRegistry Instance => _instance.Value;

        private readonly Dictionary<string, List<MenuItemDescriptor>> _menus = new Dictionary<string, List<MenuItemDescriptor>>(StringComparer.OrdinalIgnoreCase);

        private MenuRegistry() { }

        public void RegisterMenuItem(string menuId, MenuItemDescriptor item)
        {
            if (!_menus.ContainsKey(menuId)) _menus[menuId] = new List<MenuItemDescriptor>();
            _menus[menuId].Add(item);
            _menus[menuId].Sort((a, b) =>
            {
                int g = string.Compare(a.Group, b.Group, StringComparison.Ordinal);
                return g != 0 ? g : a.Order.CompareTo(b.Order);
            });
        }

        public List<MenuItemDescriptor> GetMenuItems(string menuId)
        {
            return _menus.TryGetValue(menuId, out var items) ? items.ToList() : new List<MenuItemDescriptor>();
        }

        public void UnregisterMenuItem(string menuId, string itemId)
        {
            if (_menus.TryGetValue(menuId, out var items))
                items.RemoveAll(i => i.Id == itemId);
        }

        // VS Code 标准 Menu ID
        public static readonly string EditorContext = "editor/context";
        public static readonly string EditorTitle = "editor/title";
        public static readonly string EditorTitleContext = "editor/title/context";
        public static readonly string ExplorerContext = "explorer/context";
        public static readonly string CommandPalette = "commandPalette";
        public static readonly string MenuBarFile = "menubar/file";
        public static readonly string MenuBarEdit = "menubar/edit";
        public static readonly string MenuBarView = "menubar/view";
        public static readonly string MenuBarGo = "menubar/go";
        public static readonly string MenuBarRun = "menubar/run";
        public static readonly string MenuBarTerminal = "menubar/terminal";
        public static readonly string MenuBarHelp = "menubar/help";
    }

    // ════════════════════════════════════════════════════════════════
    //  72. Context Menu Provider 上下文菜单提供器 — 参考: src/vs/editor/contrib/contextmenu/
    //  ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 上下文菜单提供器。对应 VS Code 的 ContextMenuController。
    /// 汇总编辑器右键菜单项，支持扩展贡献。
    /// </summary>
    public sealed class ContextMenuProvider
    {
        private readonly TextEditor _editor;

        public ContextMenuProvider(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        public ContextMenu Build()
        {
            var menu = new ContextMenu();
            IdeTheme.Bind(menu, ContextMenu.BackgroundProperty, IdeTheme.PanelKey);

            // 从 MenuRegistry 获取编辑器上下文菜单项
            var items = MenuRegistry.Instance.GetMenuItems(MenuRegistry.EditorContext);
            string lastGroup = null;
            foreach (var item in items)
            {
                if (lastGroup != null && lastGroup != item.Group)
                    menu.Items.Add(new Separator());
                lastGroup = item.Group;

                var mi = new MenuItem { Header = item.Title + (item.Shortcut != null ? "\t" + item.Shortcut : ""), IsEnabled = item.Enabled, IsChecked = item.Checked };
                mi.Click += (s, e) => FreePressIde.Features.CommandRegistry.Instance.ExecuteCommand(item.CommandId);
                menu.Items.Add(mi);
            }

            // 如果没有注册菜单项，添加默认项
            if (menu.Items.Count == 0)
            {
                var cut = new MenuItem { Header = "剪切\tCtrl+X" };
                cut.Click += (s, e) => Application.Current.MainWindow?.CommandBindings.OfType<CommandBinding>().FirstOrDefault()?.Command.Execute(null);
                menu.Items.Add(cut);

                var copy = new MenuItem { Header = "复制\tCtrl+C" };
                menu.Items.Add(copy);

                var paste = new MenuItem { Header = "粘贴\tCtrl+V" };
                menu.Items.Add(paste);

                menu.Items.Add(new Separator());

                var format = new MenuItem { Header = "格式化文档\tShift+Alt+F" };
                format.Click += (s, e) => new FormatController(_editor).FormatDocument();
                menu.Items.Add(format);

                var rename = new MenuItem { Header = "重命名符号\tF2" };
                rename.Click += (s, e) => new RenameController(_editor).Trigger();
                menu.Items.Add(rename);

                var gotoSym = new MenuItem { Header = "跳转到符号\tCtrl+Shift+O" };
                gotoSym.Click += (s, e) => new SymbolNavigator(_editor).ShowSymbolPicker();
                menu.Items.Add(gotoSym);
            }

            return menu;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  73. View Container Registry 视图容器注册 — 参考: src/vs/workbench/api/common/
    //  VS Code: extensions contribute view containers to sidebar.
    // ════════════════════════════════════════════════════════════════

    public sealed class ViewContainerDescriptor
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Icon { get; set; }
        public Func<FrameworkElement> ContentFactory { get; set; }
        public string Side { get; set; } = "left"; // "left" | "right" | "bottom"
        public int Order { get; set; } = 100;
        public bool DefaultVisible { get; set; } = true;
    }

    /// <summary>
    /// 视图容器注册表。对应 VS Code 的 ViewContainerRegistry。
    /// </summary>
    public sealed class ViewContainerRegistry
    {
        private static readonly Lazy<ViewContainerRegistry> _instance = new Lazy<ViewContainerRegistry>(() => new ViewContainerRegistry());
        public static ViewContainerRegistry Instance => _instance.Value;

        private readonly List<ViewContainerDescriptor> _containers = new List<ViewContainerDescriptor>();

        public Action OnDidChange { get; set; }

        private ViewContainerRegistry() { }

        public void RegisterContainer(ViewContainerDescriptor container)
        {
            if (_containers.Any(c => c.Id == container.Id)) return;
            _containers.Add(container);
            _containers.Sort((a, b) => a.Order.CompareTo(b.Order));
            OnDidChange?.Invoke();
        }

        public List<ViewContainerDescriptor> GetContainers(string side = null)
        {
            return string.IsNullOrEmpty(side)
                ? _containers.ToList()
                : _containers.Where(c => c.Side == side).ToList();
        }

        public ViewContainerDescriptor GetContainer(string id) => _containers.FirstOrDefault(c => c.Id == id);
    }

    // ════════════════════════════════════════════════════════════════
    //  74. Toolbar 工具栏 — 参考: src/vs/workbench/browser/parts/editor/
    //  VS Code: editor title toolbar with action buttons.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器工具栏。对应 VS Code 的 EditorTitleControl。
    /// 显示在编辑器标签页右侧的操作按钮。
    /// </summary>
    public sealed class EditorToolbar : UserControl
    {
        private readonly ObservableCollection<ToolbarButton> _buttons = new ObservableCollection<ToolbarButton>();

        public EditorToolbar()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var itemsControl = new ItemsControl { ItemsSource = _buttons };
            itemsControl.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(StackPanel)));
            panel.Children.Add(itemsControl);
            Content = panel;
        }

        public void AddButton(string icon, string tooltip, Action onClick)
        {
            var btn = new Button
            {
                Content = icon,
                ToolTip = tooltip,
                Padding = new Thickness(4),
                Margin = new Thickness(1, 0, 1, 0),
                FontSize = 12
            };
            IdeTheme.Outline(btn);
            btn.Click += (s, e) => onClick();
            _buttons.Add(new ToolbarButton { Button = btn });
        }

        public void AddSeparator()
        {
            _buttons.Add(new ToolbarButton { Separator = new Separator { Width = 1, Margin = new Thickness(2, 0, 2, 0) } });
        }
    }

    public sealed class ToolbarButton
    {
        public Button Button { get; set; }
        public Separator Separator { get; set; }
    }

    // ════════════════════════════════════════════════════════════════
    //  75. Editor Group 编辑器组 — 参考: src/vs/workbench/common/editor/
    //  VS Code: editor group manages multiple tabs, split view.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器组。对应 VS Code 的 EditorGroup。
    /// 管理一组编辑器标签页，支持分屏。
    /// </summary>
#if false // DUPLICATE EditorGroup
    public sealed class EditorGroup
    {
        public int Id { get; }
        public List<EditorTab> Tabs { get; } = new List<EditorTab>();
        public EditorTab ActiveTab { get; set; }
        public EditorGroup Parent { get; set; }
        public List<EditorGroup> Children { get; } = new List<EditorGroup>();
        public Orientation SplitOrientation { get; set; } = Orientation.Horizontal;

        private static int _nextId = 0;

        public EditorGroup()
        {
            Id = ++_nextId;
        }

        public EditorTab OpenTab(string filePath, TextEditor editor)
        {
            var existing = Tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (existing != null) { ActiveTab = existing; return existing; }
            var tab = new EditorTab { FilePath = filePath, Editor = editor, Title = Path.GetFileName(filePath) };
            Tabs.Add(tab);
            ActiveTab = tab;
            return tab;
        }

        public void CloseTab(EditorTab tab)
        {
            Tabs.Remove(tab);
            if (ActiveTab == tab) ActiveTab = Tabs.LastOrDefault();
        }

        public EditorGroup Split(Orientation orientation)
        {
            var child = new EditorGroup { Parent = this, SplitOrientation = orientation };
            Children.Add(child);
            return child;
        }
    }
#endif // EditorGroup

#if false // DUPLICATE EditorTab
    public sealed class EditorTab
    {
        public string FilePath { get; set; }
        public string Title { get; set; }
        public TextEditor Editor { get; set; }
        public bool IsDirty { get; set; }
        public bool IsPinned { get; set; }
        public bool IsPreview { get; set; }
    }
#endif // EditorTab

    // ════════════════════════════════════════════════════════════════
    //  76. Status Bar Item 状态栏项 — 参考: src/vs/workbench/api/common/statusbarActionItem/
    //  VS Code: StatusBarItem with priority, alignment, tooltip.
    // ════════════════════════════════════════════════════════════════

    public sealed class StatusBarItemDescriptor
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Tooltip { get; set; }
        public string Icon { get; set; }
        public int Priority { get; set; } = 0;
        public string Alignment { get; set; } = "right"; // "left" | "right"
        public Action OnClick { get; set; }
        public bool Visible { get; set; } = true;
    }

    /// <summary>
    /// 状态栏项管理器。对应 VS Code 的 StatusbarService。
    /// </summary>
    public sealed class StatusbarManager
    {
        private static readonly Lazy<StatusbarManager> _instance = new Lazy<StatusbarManager>(() => new StatusbarManager());
        public static StatusbarManager Instance => _instance.Value;

        private readonly List<StatusBarItemDescriptor> _items = new List<StatusBarItemDescriptor>();

        public Action OnDidChange { get; set; }

        private StatusbarManager() { }

        public void Register(StatusBarItemDescriptor item)
        {
            if (!_items.Any(i => i.Id == item.Id)) _items.Add(item);
            else { var existing = _items.First(i => i.Id == item.Id); existing.Text = item.Text; existing.Tooltip = item.Tooltip; existing.Visible = item.Visible; }
            OnDidChange?.Invoke();
        }

        public void Unregister(string id)
        {
            _items.RemoveAll(i => i.Id == id);
            OnDidChange?.Invoke();
        }

        public void Update(string id, string text, string tooltip = null)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item != null) { item.Text = text; if (tooltip != null) item.Tooltip = tooltip; OnDidChange?.Invoke(); }
        }

        public List<StatusBarItemDescriptor> GetItems(string alignment = null)
        {
            var items = _items.Where(i => i.Visible).ToList();
            if (!string.IsNullOrEmpty(alignment)) items = items.Where(i => i.Alignment == alignment).ToList();
            items.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            return items;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  77. Theme Service 主题服务 — 参考: src/vs/workbench/services/themes/
    //  VS Code: theme management, color customization.
    // ════════════════════════════════════════════════════════════════

    public sealed class ThemeDescriptor
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Base { get; set; } // "dark" | "light"
        public Dictionary<string, string> Colors { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> TokenColors { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// 主题服务。对应 VS Code 的 WorkbenchThemeService。
    /// </summary>
#if false // DUPLICATE ThemeService
    public sealed class ThemeService
    {
        private static readonly Lazy<ThemeService> _instance = new Lazy<ThemeService>(() => new ThemeService());
        public static ThemeService Instance => _instance.Value;

        private readonly List<ThemeDescriptor> _themes = new List<ThemeDescriptor>();
        private string _currentThemeId;

        public string CurrentThemeId => _currentThemeId;
        public Action<string> OnThemeChanged { get; set; }

        private ThemeService()
        {
            // 内置主题
            _themes.Add(new ThemeDescriptor
            {
                Id = "dark-default", Label = "深色（默认）", Base = "dark",
                Colors = new Dictionary<string, string>
                {
                    { "editor.background", "#1E1E1E" }, { "editor.foreground", "#D4D4D4" },
                    { "activityBar.background", "#333333" }, { "sidebar.background", "#252526" },
                    { "statusBar.background", "#007ACC" }, { "panel.background", "#1E1E1E" }
                }
            });
            _themes.Add(new ThemeDescriptor
            {
                Id = "light-default", Label = "浅色（默认）", Base = "light",
                Colors = new Dictionary<string, string>
                {
                    { "editor.background", "#FFFFFF" }, { "editor.foreground", "#000000" },
                    { "activityBar.background", "#2C2C2C" }, { "sidebar.background", "#F3F3F3" },
                    { "statusBar.background", "#007ACC" }, { "panel.background", "#FFFFFF" }
                }
            });
            _themes.Add(new ThemeDescriptor
            {
                Id = "dark-contrast", Label = "深色高对比度", Base = "dark",
                Colors = new Dictionary<string, string>
                {
                    { "editor.background", "#000000" }, { "editor.foreground", "#FFFFFF" },
                    { "activityBar.background", "#000000" }, { "sidebar.background", "#000000" },
                    { "statusBar.background", "#000000" }, { "panel.background", "#000000" }
                }
            });
            _currentThemeId = "dark-default";
        }

        public List<ThemeDescriptor> GetThemes() => _themes.ToList();
        public ThemeDescriptor GetCurrentTheme() => _themes.FirstOrDefault(t => t.Id == _currentThemeId);

        public void SetTheme(string themeId)
        {
            if (_themes.Any(t => t.Id == themeId)) { _currentThemeId = themeId; OnThemeChanged?.Invoke(themeId); }
        }

        public string GetColor(string key)
        {
            var theme = GetCurrentTheme();
            return theme?.Colors.TryGetValue(key, out var color) == true ? color : null;
        }
    }
#endif // ThemeService

    // ════════════════════════════════════════════════════════════════
    //  78. Extension Host 扩展宿主 — 参考: src/vs/workbench/services/extensions/
    //  VS Code: extension activation, lifecycle management.
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionDescriptor
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Publisher { get; set; }
        public string Description { get; set; }
        public string MainPath { get; set; }
        public string[] Categories { get; set; }
        public string[] ActivationEvents { get; set; }
        public Dictionary<string, string> Contributes { get; set; } = new Dictionary<string, string>();
        public ExtensionState State { get; set; } = ExtensionState.Uninstalled;
    }

#if false // DUPLICATE ExtensionState
    public enum ExtensionState { Uninstalled, Installed, Activated, Disabled }
#endif // ExtensionState

    /// <summary>
    /// 扩展宿主服务。对应 VS Code 的 ExtensionService。
    /// 管理扩展安装、激活、生命周期。
    /// </summary>
#if false // DUPLICATE ExtensionHost
    public sealed class ExtensionHost
    {
        private static readonly Lazy<ExtensionHost> _instance = new Lazy<ExtensionHost>(() => new ExtensionHost());
        public static ExtensionHost Instance => _instance.Value;

        private readonly List<ExtensionDescriptor> _extensions = new List<ExtensionDescriptor>();
        private readonly HashSet<string> _activatedExtensions = new HashSet<string>();

        public Action<ExtensionDescriptor> OnExtensionActivated { get; set; }
        public Action<ExtensionDescriptor> OnExtensionDeactivated { get; set; }

        private ExtensionHost() { }

        public void Install(ExtensionDescriptor ext)
        {
            if (!_extensions.Any(e => e.Id == ext.Id))
            {
                _extensions.Add(ext);
                ext.State = ExtensionState.Installed;
            }
        }

        public void Uninstall(string extensionId)
        {
            var ext = _extensions.FirstOrDefault(e => e.Id == extensionId);
            if (ext != null) { Deactivate(extensionId); _extensions.Remove(ext); ext.State = ExtensionState.Uninstalled; }
        }

        public void Activate(string extensionId)
        {
            var ext = _extensions.FirstOrDefault(e => e.Id == extensionId);
            if (ext == null || ext.State == ExtensionState.Activated) return;
            ext.State = ExtensionState.Activated;
            _activatedExtensions.Add(extensionId);
            OnExtensionActivated?.Invoke(ext);
        }

        public void Deactivate(string extensionId)
        {
            var ext = _extensions.FirstOrDefault(e => e.Id == extensionId);
            if (ext == null || ext.State != ExtensionState.Activated) return;
            ext.State = ExtensionState.Installed;
            _activatedExtensions.Remove(extensionId);
            OnExtensionDeactivated?.Invoke(ext);
        }

        public List<ExtensionDescriptor> GetExtensions(ExtensionState? state = null)
        {
            return state.HasValue ? _extensions.Where(e => e.State == state.Value).ToList() : _extensions.ToList();
        }

        public bool IsActive(string extensionId) => _activatedExtensions.Contains(extensionId);
    }
#endif // ExtensionHost

    // ════════════════════════════════════════════════════════════════
    //  79. Quick Pick 快速选择 — 参考: src/vs/platform/quickinput/
    //  VS Code: QuickPick for multi-select, multi-step input.
    // ════════════════════════════════════════════════════════════════

    public sealed class QuickPickItem
    {
        public string Label { get; set; }
        public string Description { get; set; }
        public string Detail { get; set; }
        public bool Picked { get; set; }
        public object Tag { get; set; }
        public string Icon { get; set; }
        public bool AlwaysShow { get; set; }
    }

    /// <summary>
    /// 快速选择窗口。对应 VS Code 的 QuickPick。
    /// 支持多选、多步骤输入。
    /// </summary>
    public sealed class QuickPickWindow : Window
    {
        private readonly TextBox _input;
        private readonly ListBox _list;
        private readonly List<QuickPickItem> _allItems;
        private readonly bool _canPickMany;
        private List<QuickPickItem> _filtered;

        public List<QuickPickItem> SelectedItems { get; private set; } = new List<QuickPickItem>();
        public QuickPickItem SelectedItem { get; private set; }

        public QuickPickWindow(string title, string placeholder, List<QuickPickItem> items, bool canPickMany = false)
        {
            Title = title;
            Width = 600; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            _allItems = items ?? new List<QuickPickItem>();
            _canPickMany = canPickMany;
            _filtered = _allItems.ToList();

            var panel = new DockPanel { Margin = new Thickness(8) };
            _input = new TextBox { FontSize = 13, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            var hint = new TextBlock { Text = placeholder ?? "输入筛选...", FontSize = 10, Opacity = 0.6, Margin = new Thickness(2, 0, 0, 4) };
            var inputPanel = new StackPanel();
            inputPanel.Children.Add(hint);
            inputPanel.Children.Add(_input);
            DockPanel.SetDock(inputPanel, Dock.Top);
            panel.Children.Add(inputPanel);

            _list = new ListBox { FontSize = 12 };
            IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            if (canPickMany)
            {
                _list.SelectionMode = SelectionMode.Multiple;
                var checkboxPanel = new StackPanel();
                var selectAllBtn = new Button { Content = "全选", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
                var okBtn = new Button { Content = "确定", Padding = new Thickness(8, 2, 8, 2) };
                selectAllBtn.Click += (s, e) => { foreach (var item in _filtered) item.Picked = !item.Picked; RefreshList(); };
                okBtn.Click += (s, e) => { SelectedItems = _filtered.Where(i => i.Picked).ToList(); Close(); };
                checkboxPanel.Children.Add(selectAllBtn);
                checkboxPanel.Children.Add(okBtn);
                DockPanel.SetDock(checkboxPanel, Dock.Bottom);
                panel.Children.Add(checkboxPanel);
            }
            panel.Children.Add(_list);
            Content = panel;

            RefreshList();
            _input.TextChanged += (s, e) => { string q = _input.Text; _filtered = string.IsNullOrEmpty(q) ? _allItems.ToList() : _allItems.Where(i => (i.Label?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) || (i.Description?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) || (i.Detail?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList(); RefreshList(); };
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    if (canPickMany) { SelectedItems = _filtered.Where(i => i.Picked).ToList(); }
                    else { int idx = _list.SelectedIndex; if (idx >= 0 && idx < _filtered.Count) SelectedItem = _filtered[idx]; }
                    Close();
                }
                if (e.Key == Key.Escape) Close();
                if (e.Key == Key.Down && _list.SelectedIndex < _list.Items.Count - 1) _list.SelectedIndex++;
                if (e.Key == Key.Up && _list.SelectedIndex > 0) _list.SelectedIndex--;
            };
            _list.MouseDoubleClick += (s, e) =>
            {
                int idx = _list.SelectedIndex;
                if (idx >= 0 && idx < _filtered.Count) { SelectedItem = _filtered[idx]; Close(); }
            };

            Loaded += (s, e) => _input.Focus();
        }

        private void RefreshList()
        {
            _list.Items.Clear();
            foreach (var item in _filtered)
            {
                string prefix = _canPickMany ? (item.Picked ? "[x] " : "[ ] ") : (item.Icon != null ? item.Icon + " " : "");
                string text = prefix + item.Label;
                if (!string.IsNullOrEmpty(item.Description)) text += " — " + item.Description;
                if (!string.IsNullOrEmpty(item.Detail)) text += "\n  " + item.Detail;
                _list.Items.Add(text);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  80. Storage Service 存储服务 — 参考: src/vs/platform/storage/
    //  VS Code: workspace/global state persistence.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 存储服务。对应 VS Code 的 StorageService。
    /// 管理 workspace 和 global 级别的键值持久化。
    /// </summary>
    public sealed class StorageService
    {
        private static readonly Lazy<StorageService> _instance = new Lazy<StorageService>(() => new StorageService());
        public static StorageService Instance => _instance.Value;

        private readonly Dictionary<string, object> _globalState = new Dictionary<string, object>();
        private readonly Dictionary<string, object> _workspaceState = new Dictionary<string, object>();
        private string _globalStatePath;
        private string _workspaceStatePath;

        private StorageService()
        {
            _globalStatePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FreePressIDE", "globalState.json");
            LoadState(_globalStatePath, _globalState);
        }

        public void SetWorkspacePath(string workspaceRoot)
        {
            _workspaceStatePath = Path.Combine(workspaceRoot, ".vscode", "workspaceState.json");
            _workspaceState.Clear();
            LoadState(_workspaceStatePath, _workspaceState);
        }

        public T Get<T>(string key, T defaultValue = default, bool workspace = false)
        {
            var dict = workspace ? _workspaceState : _globalState;
            if (dict.TryGetValue(key, out var v))
            {
                if (v is T t) return t;
                try { return (T)Convert.ChangeType(v, typeof(T)); } catch { }
            }
            return defaultValue;
        }

        public void Set(string key, object value, bool workspace = false)
        {
            var dict = workspace ? _workspaceState : _globalState;
            dict[key] = value;
            SaveState(workspace ? _workspaceStatePath : _globalStatePath, workspace ? _workspaceState : _globalState);
        }

        public void Remove(string key, bool workspace = false)
        {
            var dict = workspace ? _workspaceState : _globalState;
            dict.Remove(key);
            SaveState(workspace ? _workspaceStatePath : _globalStatePath, workspace ? _workspaceState : _globalState);
        }

        private static void LoadState(string path, Dictionary<string, object> dict)
        {
            if (!File.Exists(path)) return;
            try
            {
                var json = File.ReadAllText(path);
                var matches = Regex.Matches(json, @"""([^""]+)""\s*:\s*(""?[^"",}]*""?)");
                foreach (Match m in matches)
                {
                    string key = m.Groups[1].Value;
                    string val = m.Groups[2].Value.Trim('"');
                    if (bool.TryParse(val, out bool b)) dict[key] = b;
                    else if (int.TryParse(val, out int i)) dict[key] = i;
                    else if (double.TryParse(val, out double d)) dict[key] = d;
                    else dict[key] = val;
                }
            }
            catch { }
        }

        private static void SaveState(string path, Dictionary<string, object> dict)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder();
                sb.AppendLine("{");
                bool first = true;
                foreach (var kv in dict)
                {
                    if (!first) sb.AppendLine(",");
                    first = false;
                    sb.Append("  \"").Append(kv.Key).Append("\": ");
                    if (kv.Value is bool b) sb.Append(b ? "true" : "false");
                    else if (kv.Value is int || kv.Value is double) sb.Append(kv.Value);
                    else sb.Append("\"").Append(kv.Value).Append("\"");
                }
                sb.AppendLine();
                sb.AppendLine("}");
                File.WriteAllText(path, sb.ToString());
            }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  81. Editor Zoom Manager 编辑器组管理 — 参考: src/vs/workbench/common/editor/editorGroup
    //  分屏编辑器布局管理
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器布局管理器。对应 VS Code 的 EditorGroupView。
    /// 管理多组编辑器的分屏布局。
    /// </summary>
    public sealed class EditorLayoutManager
    {
        private readonly EditorGroup _rootGroup;
        private readonly Grid _container;
        private readonly List<EditorGroup> _allGroups = new List<EditorGroup>();

        public EditorGroup ActiveGroup { get; private set; }
        public Action<EditorGroup> OnGroupActivated { get; set; }

        public EditorLayoutManager(Grid container)
        {
            _container = container ?? throw new ArgumentNullException(nameof(container));
            _rootGroup = new EditorGroup();
            _allGroups.Add(_rootGroup);
            ActiveGroup = _rootGroup;
        }

        public EditorGroup SplitGroup(EditorGroup source, Orientation orientation)
        {
            var newGroup = source.Split(orientation);
            _allGroups.Add(newGroup);
            RenderLayout();
            return newGroup;
        }

        public void CloseGroup(EditorGroup group)
        {
            if (group == _rootGroup || _allGroups.Count <= 1) return;
            _allGroups.Remove(group);
            if (group.Parent != null) group.Parent.Children.Remove(group);
            if (ActiveGroup == group) ActiveGroup = _allGroups.FirstOrDefault() ?? _rootGroup;
            RenderLayout();
        }

        public void ActivateGroup(EditorGroup group)
        {
            ActiveGroup = group;
            OnGroupActivated?.Invoke(group);
        }

        public List<EditorGroup> GetAllGroups() => _allGroups.ToList();

        private void RenderLayout()
        {
            _container.Children.Clear();
            _container.ColumnDefinitions.Clear();
            _container.RowDefinitions.Clear();

            // 简化：只支持水平分屏
            int columns = _allGroups.Count;
            for (int i = 0; i < columns; i++)
                _container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 添加分隔线
            for (int i = 0; i < _allGroups.Count; i++)
            {
                var group = _allGroups[i];
                var tabControl = new TabControl();
                foreach (var tab in group.Tabs)
                {
                    var tabItem = new TabItem { Header = (tab.IsDirty ? "● " : "") + tab.Title };
                    if (tab.Editor != null)
                    {
                        var scrollViewer = new ScrollViewer { Content = tab.Editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                        tabItem.Content = scrollViewer;
                    }
                    tabControl.Items.Add(tabItem);
                }
                Grid.SetColumn(tabControl, i);
                _container.Children.Add(tabControl);

                // 添加分隔线
                if (i < _allGroups.Count - 1)
                {
                    var splitter = new GridSplitter { Width = 4, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
                    Grid.SetColumn(splitter, i);
                    _container.Children.Add(splitter);
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  82. Editor Options 编辑器选项 — 参考: src/vs/editor/common/config/editorOptions/
    //  VS Code: comprehensive editor configuration.
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编辑器选项。对应 VS Code 的 IEditorOptions。
    /// </summary>
    public sealed class EditorOptions
    {
        public int TabSize { get; set; } = 4;
        public string InsertSpaces { get; set; } = "true"; // "true" | "false" | "auto"
        public int FontSize { get; set; } = 13;
        public string FontFamily { get; set; } = "Consolas";
        public int LineHeight { get; set; } = 19;
        public bool WordWrap { get; set; } = false;
        public string WordWrapColumn { get; set; } = "80";
        public bool MinimapEnabled { get; set; } = true;
        public bool RenderIndentGuides { get; set; } = true;
        public bool RenderWhitespace { get; set; } = false; // "none" | "boundary" | "all"
                public bool RenderControlCharacters { get; set; } = false;
    }
}
