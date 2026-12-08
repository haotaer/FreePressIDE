using System;
using System.Collections.Generic;
using System.Linq;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/actions/common/actions.ts (WorkbenchMenuRegistry / MenuId)
    //  和 src/vs/platform/contextkey/common/contextkey.ts (ContextKeyService)
    //
    //  VS Code 的菜单系统不是写死的 XAML，而是"声明式贡献"：
    //    1. 定义 MenuId（如 ViewTitle / EditorContext / CommandPalette）
    //    2. 扩展/内置代码向 WorkbenchMenuRegistry 注册"在哪个菜单放什么命令"
    //    3. 运行时 MenuService 根据 ContextKey 过滤 + 排序，动态生成菜单项
    //
    //  本实现把这套机制搬到 WPF：
    //    MenuId        → 字符串标识（CommandPalette / ViewTitle / EditorContext…）
    //    WorkbenchMenuRegistry  → 全局注册表，存储 MenuItem 贡献
    //    ContextKeyService → 上下文键值存储，驱动 UI 可见性
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 菜单 ID。对应 VS Code 的 MenuId。
    /// 每个菜单 ID 标识一个"菜单位置"，如编辑器右键菜单、视图标题栏、命令面板。
    /// </summary>
    public static class MenuIds
    {
        /// <summary>命令面板（Ctrl+Shift+P）。</summary>
        public const string CommandPalette = "CommandPalette";
        /// <summary>编辑器右键菜单。</summary>
        public const string EditorContext = "EditorContext";
        /// <summary>编辑器标题栏操作。</summary>
        public const string EditorTitle = "EditorTitle";
        /// <summary>视图面板标题栏操作。</summary>
        public const string ViewTitle = "ViewTitle";
        /// <summary>视图面板标题栏右键菜单。</summary>
        public const string ViewTitleContext = "ViewTitleContext";
        /// <summary>视图容器标题栏。</summary>
        public const string ViewContainerTitle = "ViewContainerTitle";
        /// <summary>活动栏右键菜单。</summary>
        public const string ActivityBarContext = "ActivityBarContext";
        /// <summary>项目树右键菜单。</summary>
        public const string ExplorerContext = "ExplorerContext";
        /// <summary>状态栏菜单。</summary>
        public const string StatusBarMenu = "StatusBarMenu";
        /// <summary>底部面板标题。</summary>
        public const string PanelTitle = "PanelTitle";
        /// <summary>主菜单 → 文件。</summary>
        public const string MenubarFile = "MenubarFile";
        /// <summary>主菜单 → 编辑。</summary>
        public const string MenubarEdit = "MenubarEdit";
        /// <summary>主菜单 → 视图。</summary>
        public const string MenubarView = "MenubarView";
        /// <summary>主菜单 → 工具。</summary>
        public const string MenubarTools = "MenubarTools";
        /// <summary>全局活动菜单（底部齿轮）。</summary>
        public const string GlobalActivity = "GlobalActivity";
    }

    /// <summary>
    /// 菜单项贡献。对应 VS Code 的 IMenuItem。
    /// </summary>
    public sealed class MenuItemContribution
    {
        /// <summary>菜单 ID（放在哪个菜单里）。</summary>
        public string MenuId { get; set; }

        /// <summary>命令 ID（点击时执行）。</summary>
        public string CommandId { get; set; }

        /// <summary>显示标题（覆盖命令默认标题）。</summary>
        public string Title { get; set; }

        /// <summary>分组（navigation 组排在最前）。</summary>
        public string Group { get; set; } = "navigation";

        /// <summary>组内排序。</summary>
        public double Order { get; set; }

        /// <summary>when 表达式（ContextKey 条件，为 true 时显示）。</summary>
        public string When { get; set; }

        /// <summary>图标（geometry 字符串或文件路径）。</summary>
        public string Icon { get; set; }

        /// <summary>是否为分隔符。</summary>
        public bool IsSeparator { get; set; }

        /// <summary>贡献来源（扩展 ID 或 builtin）。</summary>
        public string Source { get; set; } = "builtin";
    }

    /// <summary>
    /// 菜单注册表。对应 VS Code 的 WorkbenchMenuRegistry。
    /// 存储所有菜单项贡献，按 MenuId 分组。
    /// </summary>
    public sealed class WorkbenchMenuRegistry
    {
        private static readonly WorkbenchMenuRegistry _instance = new WorkbenchMenuRegistry();
        public static WorkbenchMenuRegistry Instance => _instance;

        private readonly Dictionary<string, List<MenuItemContribution>> _items =
            new Dictionary<string, List<MenuItemContribution>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>菜单变更事件。</summary>
        public event Action<string> OnDidChangeMenu;

        /// <summary>注册一个菜单项贡献。</summary>
        public void AppendMenuItem(MenuItemContribution item)
        {
            if (item == null || string.IsNullOrEmpty(item.MenuId)) return;
            if (!_items.TryGetValue(item.MenuId, out List<MenuItemContribution> list))
            {
                list = new List<MenuItemContribution>();
                _items[item.MenuId] = list;
            }
            list.Add(item);
            OnDidChangeMenu?.Invoke(item.MenuId);
        }

        /// <summary>快捷方法：注册命令到菜单。</summary>
        public void AppendMenuItem(string menuId, string commandId, string title = null,
            string group = "navigation", double order = 0, string when = null,
            string icon = null, string source = "builtin")
        {
            AppendMenuItem(new MenuItemContribution
            {
                MenuId = menuId,
                CommandId = commandId,
                Title = title,
                Group = group,
                Order = order,
                When = when,
                Icon = icon,
                Source = source
            });
        }

        /// <summary>注册分隔符。</summary>
        public void AppendSeparator(string menuId, string group = "navigation", double order = double.MaxValue)
        {
            AppendMenuItem(new MenuItemContribution
            {
                MenuId = menuId,
                Group = group,
                Order = order,
                IsSeparator = true
            });
        }

        /// <summary>获取菜单项列表（已排序、已过滤）。</summary>
        public List<MenuItemContribution> GetMenuItems(string menuId, IContextKeyService contextService = null)
        {
            if (string.IsNullOrEmpty(menuId) || !_items.TryGetValue(menuId, out List<MenuItemContribution> list))
                return new List<MenuItemContribution>();

            // 过滤 when 条件
            var filtered = list.Where(item =>
            {
                if (string.IsNullOrEmpty(item.When)) return true;
                if (contextService == null) return true;
                return contextService.Evaluate(item.When);
            }).ToList();

            // 排序：navigation 组在前，然后按 Order
            return filtered.OrderBy(i => i.Group == "navigation" ? 0 : 1)
                          .ThenBy(i => i.Order)
                          .ToList();
        }

        /// <summary>注销指定来源的所有菜单项。</summary>
        public void UnregisterBySource(string source)
        {
            if (string.IsNullOrEmpty(source)) return;
            foreach (var key in _items.Keys.ToList())
            {
                _items[key].RemoveAll(i => string.Equals(i.Source, source, StringComparison.OrdinalIgnoreCase));
                OnDidChangeMenu?.Invoke(key);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  ContextKeyService — 参考 VS Code 的 ContextKeyService
    //  上下文键值存储：驱动 UI 可见性（如 "editorIsOpen" / "debugging"）
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 上下文键服务。对应 VS Code 的 IContextKeyService。
    /// 管理一组键值对，菜单项/视图的 when 表达式根据这些键值判断是否可见。
    /// </summary>
    public sealed class IContextKeyService
    {
        private readonly Dictionary<string, object> _keys =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>上下文变更事件。</summary>
        public event Action OnDidChangeContext;

        /// <summary>设置上下文键值。</summary>
        public void SetKeyValue(string key, object value)
        {
            if (string.IsNullOrEmpty(key)) return;
            _keys[key] = value;
            OnDidChangeContext?.Invoke();
        }

        /// <summary>获取上下文键值。</summary>
        public T GetKeyValue<T>(string key, T defaultValue = default(T))
        {
            if (string.IsNullOrEmpty(key)) return defaultValue;
            if (!_keys.TryGetValue(key, out object value)) return defaultValue;
            if (value is T typed) return typed;
            try { return (T)Convert.ChangeType(value, typeof(T)); }
            catch { return defaultValue; }
        }

        /// <summary>键是否已定义（值不为 null）。</summary>
        public bool IsDefined(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return _keys.ContainsKey(key) && _keys[key] != null;
        }

        /// <summary>
        /// 求值 when 表达式。
        /// 支持简单语法：
        ///   "key"              → 键已定义时 true
        ///   "!key"             → 键未定义时 true
        ///   "key == value"     → 键等于值
        ///   "key != value"     → 键不等于值
        ///   "a && b"           → 逻辑与
        ///   "a || b"           → 逻辑或
        /// </summary>
        public bool Evaluate(string when)
        {
            if (string.IsNullOrWhiteSpace(when)) return true;
            try
            {
                // 处理 || (Or)
                string[] orParts = when.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string orPart in orParts)
                {
                    if (EvaluateAnd(orPart.Trim())) return true;
                }
                return false;
            }
            catch { return true; } // 表达式解析失败时默认可见
        }

        private bool EvaluateAnd(string expr)
        {
            string[] andParts = expr.Split(new[] { "&&" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in andParts)
            {
                if (!EvaluateAtom(part.Trim())) return false;
            }
            return true;
        }

        private bool EvaluateAtom(string atom)
        {
            if (string.IsNullOrEmpty(atom)) return true;

            // ==
            int eqIdx = atom.IndexOf("==");
            if (eqIdx >= 0)
            {
                string key = atom.Substring(0, eqIdx).Trim();
                string val = atom.Substring(eqIdx + 2).Trim().Trim('"', '\'');
                object actual;
                if (!_keys.TryGetValue(key, out actual)) return false;
                return string.Equals(Convert.ToString(actual), val, StringComparison.OrdinalIgnoreCase);
            }

            // !=
            int neqIdx = atom.IndexOf("!=");
            if (neqIdx >= 0)
            {
                string key = atom.Substring(0, neqIdx).Trim();
                string val = atom.Substring(neqIdx + 2).Trim().Trim('"', '\'');
                object actual;
                if (!_keys.TryGetValue(key, out actual)) return true;
                return !string.Equals(Convert.ToString(actual), val, StringComparison.OrdinalIgnoreCase);
            }

            // !key (negation)
            if (atom.StartsWith("!"))
            {
                string key = atom.Substring(1).Trim();
                return !IsDefined(key);
            }

            // key (defined check)
            return IsDefined(atom.Trim());
        }
    }

    /// <summary>全局 ContextKeyService 单例。</summary>
    public static class WorkbenchContext
    {
        /// <summary>全局上下文服务实例。</summary>
        public static readonly IContextKeyService Instance = new IContextKeyService();

        // 常用上下文键名
        public const string EditorIsOpen = "editorIsOpen";
        public const string Debugging = "debugging";
        public const string ProjectOpen = "projectOpen";
        public const string EditorLanguage = "editorLanguage";
        public const string SidebarVisible = "sidebarVisible";
        public const string PanelVisible = "panelVisible";

        /// <summary>设置编辑器是否打开。</summary>
        public static void SetEditorOpen(bool open)
            => Instance.SetKeyValue(EditorIsOpen, open);

        /// <summary>设置是否在调试中。</summary>
        public static void SetDebugging(bool debugging)
            => Instance.SetKeyValue(Debugging, debugging);

        /// <summary>设置是否打开了工程。</summary>
        public static void SetProjectOpen(bool open)
            => Instance.SetKeyValue(ProjectOpen, open);

        /// <summary>设置当前编辑器语言。</summary>
        public static void SetEditorLanguage(string language)
            => Instance.SetKeyValue(EditorLanguage, language);
    }
}
