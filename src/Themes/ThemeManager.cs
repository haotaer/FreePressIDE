using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;

namespace FreePressIde.Themes
{
    /// <summary>
    /// VS Code 主题模型：直接读 VS Code 的 *.json 颜色主题（含 include 继承）。
    /// colors 里是界面/编辑器颜色，tokenColors 里是语法着色。
    /// </summary>
    public sealed class VsCodeTheme
    {
        public string Name { get; set; }
        public string Type { get; set; }                 // dark / light / hc
        public string FilePath { get; set; }
        public Dictionary<string, string> Colors { get; private set; }
        public List<TokenColorRule> TokenColors { get; private set; }

        public VsCodeTheme()
        {
            Name = "untitled";
            Type = "dark";
            Colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            TokenColors = new List<TokenColorRule>();
        }

        public bool IsDark
        {
            get { return !string.Equals(Type, "light", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>取颜色（带 VS Code 常用回退键）。找不到返回 null。</summary>
        public string Get(params string[] keys)
        {
            foreach (string key in keys)
            {
                string value;
                if (Colors.TryGetValue(key, out value) && !string.IsNullOrEmpty(value))
                {
                    return value;
                }
            }
            return null;
        }

        /// <summary>按 scope 前缀找 token 颜色（后定义优先，符合 VS Code 的覆盖语义）。</summary>
        public TokenColorRule MatchScope(string scope)
        {
            TokenColorRule best = null;
            int bestLen = -1;
            foreach (TokenColorRule rule in TokenColors)
            {
                foreach (string pattern in rule.Scopes)
                {
                    if (string.IsNullOrEmpty(pattern))
                    {
                        continue;
                    }
                    bool hit = pattern == scope
                        || scope.StartsWith(pattern + ".", StringComparison.OrdinalIgnoreCase)
                        || (pattern.EndsWith(".*", StringComparison.Ordinal)
                            && scope.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase));
                    if (hit && pattern.Length >= bestLen)
                    {
                        best = rule;
                        bestLen = pattern.Length;
                    }
                }
            }
            return best;
        }

        public static VsCodeTheme Load(string path)
        {
            return Load(path, 0);
        }

        private static VsCodeTheme Load(string path, int depth)
        {
            if (depth > 6 || !File.Exists(path))
            {
                throw new FileNotFoundException("主题文件不存在：" + path, path);
            }
            VsCodeTheme theme = new VsCodeTheme { FilePath = path };
            string declaredType = null;
            using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
            {
                JsonElement root = doc.RootElement;
                theme.Name = ReadString(root, "name") ?? Path.GetFileNameWithoutExtension(path);
                declaredType = ReadString(root, "type");
                theme.Type = declaredType;   // 可能为空，等颜色读完再按背景亮度推断

                // include：先继承基础主题，再被本文件覆盖
                string include = ReadString(root, "include");
                if (!string.IsNullOrEmpty(include))
                {
                    string basePath = include.StartsWith("./", StringComparison.Ordinal)
                        ? Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, include.Substring(2))
                        : Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, include);
                    if (File.Exists(basePath))
                    {
                        try
                        {
                            VsCodeTheme parent = Load(basePath, depth + 1);
                            foreach (var kv in parent.Colors)
                            {
                                theme.Colors[kv.Key] = kv.Value;
                            }
                            theme.TokenColors.AddRange(parent.TokenColors);
                            if (string.IsNullOrEmpty(theme.Type))
                            {
                                theme.Type = parent.Type;
                            }
                        }
                        catch
                        {
                            // 基础主题坏了不影响当前主题
                        }
                    }
                }

                JsonElement element;
                if (root.TryGetProperty("colors", out element) && element.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        if (property.Value.ValueKind == JsonValueKind.String)
                        {
                            theme.Colors[property.Name] = property.Value.GetString();
                        }
                    }
                }

                if (root.TryGetProperty("tokenColors", out element) && element.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        TokenColorRule rule = new TokenColorRule();
                        JsonElement scopeElement;
                        if (item.TryGetProperty("scope", out scopeElement))
                        {
                            if (scopeElement.ValueKind == JsonValueKind.String)
                            {
                                foreach (string s in (scopeElement.GetString() ?? string.Empty).Split(','))
                                {
                                    rule.Scopes.Add(s.Trim());
                                }
                            }
                            else if (scopeElement.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement s in scopeElement.EnumerateArray())
                                {
                                    if (s.ValueKind == JsonValueKind.String)
                                    {
                                        rule.Scopes.Add((s.GetString() ?? string.Empty).Trim());
                                    }
                                }
                            }
                        }
                        JsonElement settings;
                        if (item.TryGetProperty("settings", out settings))
                        {
                            rule.Foreground = ReadString(settings, "foreground");
                            rule.Background = ReadString(settings, "background");
                            rule.FontStyle = ReadString(settings, "fontStyle");
                        }
                        if (rule.Scopes.Count > 0 && (!string.IsNullOrEmpty(rule.Foreground) || !string.IsNullOrEmpty(rule.FontStyle)))
                        {
                            theme.TokenColors.Add(rule);
                        }
                    }
                }
            }
            // 很多插件主题不写 type 字段（例如 cpptools-themes），按编辑器背景亮度推断，
            // 否则"2017 Light"会被当成深色主题，控件配色直接反掉。
            if (string.IsNullOrEmpty(declaredType))
            {
                theme.Type = GuessType(theme);
            }
            return theme;
        }

        /// <summary>按 editor.background（缺省看 foreground）的亮度判断 dark / light。</summary>
        private static string GuessType(VsCodeTheme theme)
        {
            string bg = theme.Get("editor.background", "foreground");
            if (string.IsNullOrEmpty(bg) || bg[0] != '#' || bg.Length < 7)
            {
                return "dark";
            }
            int r, g, b;
            if (!int.TryParse(bg.Substring(1, 2), System.Globalization.NumberStyles.HexNumber, null, out r)
                || !int.TryParse(bg.Substring(3, 2), System.Globalization.NumberStyles.HexNumber, null, out g)
                || !int.TryParse(bg.Substring(5, 2), System.Globalization.NumberStyles.HexNumber, null, out b))
            {
                return "dark";
            }
            // 相对亮度（ITU-R BT.601 近似）
            double luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            return luminance > 0.5 ? "light" : "dark";
        }

        private static string ReadString(JsonElement element, string name)
        {
            JsonElement value;
            if (element.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            return null;
        }
    }

    /// <summary>一条 token 颜色规则（VS Code 的 tokenColors 项）。</summary>
    public sealed class TokenColorRule
    {
        public List<string> Scopes { get; private set; }
        public string Foreground { get; set; }
        public string Background { get; set; }
        public string FontStyle { get; set; }

        public TokenColorRule()
        {
            Scopes = new List<string>();
        }
    }

    /// <summary>
    /// 主题管理：内置深浅两套 + 可导入任意 VS Code 主题。
    /// 作用范围 = 界面外壳（窗口/面板/状态栏）+ 编辑器（背景/前景/选区/行号/当前行）+ 语法着色。
    /// </summary>
    public sealed class ThemeManager
    {
        private readonly List<VsCodeTheme> _themes = new List<VsCodeTheme>();
        private readonly List<ICSharpCode.AvalonEdit.TextEditor> _editors = new List<ICSharpCode.AvalonEdit.TextEditor>();

        public VsCodeTheme Current { get; private set; }

        public event Action<VsCodeTheme> Applied;

        public IList<VsCodeTheme> Themes
        {
            get { return _themes; }
        }

        public ThemeManager()
        {
            BuildBuiltIn();
            Current = _themes[0];
            Instance = this;
        }

        /// <summary>
        /// 全局当前主题。二级窗口（Git / AI / DCL / XAML 设计器…）不在 MainWindow 的字段里，
        /// 只能通过这里拿到"现在是什么主题"，否则它们永远停在浅色。
        /// </summary>
        public static ThemeManager Instance { get; private set; }

        /// <summary>
        /// 保证全局主题实例存在。二级窗口可能在 MainWindow 之前创建
        /// （比如 --designer / --dcldesigner 这类"直接开某个窗口"的入口），
        /// 那时 Instance 还是 null，窗口就会退回浅色默认模板。
        /// </summary>
        public static ThemeManager Ensure()
        {
            if (Instance == null)
            {
                Instance = new ThemeManager();
            }
            return Instance;
        }

        /// <summary>按名字挑主题（找不到返回 null）。</summary>
        public static VsCodeTheme Find(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            foreach (VsCodeTheme theme in Ensure().Themes)
            {
                if (string.Equals(theme.Name, name, StringComparison.OrdinalIgnoreCase)
                    || (theme.Name ?? string.Empty).StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    return theme;
                }
            }
            return null;
        }

        /// <summary>把当前主题铺到任意窗口（二级窗口构造时调用）。</summary>
        public static void ApplyCurrent(Window window)
        {
            if (window == null)
            {
                return;
            }
            ThemeManager manager = Ensure();
            manager.ApplyWindow(manager.Current, window);
        }

        public void TrackEditor(ICSharpCode.AvalonEdit.TextEditor editor)
        {
            if (editor == null || _editors.Contains(editor))
            {
                return;
            }
            _editors.Add(editor);
            ApplyEditor(Current, editor);
        }

        public void UntrackEditor(ICSharpCode.AvalonEdit.TextEditor editor)
        {
            _editors.Remove(editor);
        }

        public VsCodeTheme Register(VsCodeTheme theme)
        {
            if (theme == null)
            {
                return null;
            }
            int index = _themes.FindIndex(t => string.Equals(t.Name, theme.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.FilePath, theme.FilePath, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _themes[index] = theme;
            }
            else
            {
                _themes.Add(theme);
            }
            return theme;
        }

        public void Apply(VsCodeTheme theme, Window window)
        {
            if (theme == null)
            {
                return;
            }
            Current = theme;
            ApplyWindow(theme, window);
            foreach (ICSharpCode.AvalonEdit.TextEditor editor in _editors.ToList())
            {
                ApplyEditor(theme, editor);
            }
            ApplySyntaxColors(theme);
            Action<VsCodeTheme> handler = Applied;
            if (handler != null)
            {
                try { handler(theme); } catch { }
            }
        }

        // ------------------------------------------------------------------

        private static Color ParseColor(string value, Color fallback)
        {
            if (string.IsNullOrEmpty(value))
            {
                return fallback;
            }
            try
            {
                value = value.Trim();
                if (value.StartsWith("#", StringComparison.Ordinal) && (value.Length == 7 || value.Length == 9))
                {
                    uint argb = 0xFF000000;
                    if (value.Length == 9)
                    {
                        argb = uint.Parse(value.Substring(1, 8), NumberStyles.HexNumber);
                    }
                    else
                    {
                        argb = 0xFF000000 | uint.Parse(value.Substring(1, 6), NumberStyles.HexNumber);
                    }
                    return Color.FromArgb((byte)((argb >> 24) & 0xFF), (byte)((argb >> 16) & 0xFF),
                        (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
                }
            }
            catch
            {
                // 颜色格式不认识就用回退值
            }
            return fallback;
        }

        private void ApplyWindow(VsCodeTheme theme, Window window)
        {
            Color background = ParseColor(theme.Get("editor.background", "panel.background"), theme.IsDark
                ? Color.FromRgb(0x1E, 0x1E, 0x1E) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            Color foreground = ParseColor(theme.Get("editor.foreground", "foreground"), theme.IsDark
                ? Color.FromRgb(0xD4, 0xD4, 0xD4) : Color.FromRgb(0x33, 0x33, 0x33));
            Color panel = ParseColor(theme.Get("sideBar.background", "panel.background"), theme.IsDark
                ? Color.FromRgb(0x25, 0x25, 0x26) : Color.FromRgb(0xF3, 0xF3, 0xF3));
            Color panelText = ParseColor(theme.Get("sideBar.foreground"), foreground);
            Color sectionBg = ParseColor(theme.Get("titleBar.activeBackground", "activityBar.background"), theme.IsDark
                ? Color.FromRgb(0x2D, 0x2D, 0x2D) : Color.FromRgb(0xE8, 0xE8, 0xE8));
            Color accent = ParseColor(theme.Get("focusBorder", "button.background"), theme.IsDark
                ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8));
            Color border = ParseColor(theme.Get("panel.border", "editorGroup.border"), theme.IsDark
                ? Color.FromRgb(0x3C, 0x3C, 0x3C) : Color.FromRgb(0xD0, 0xD0, 0xD0));

            // 先把颜色写进全局调色板。调色板里的画刷实例是固定的，只改 Color ——
            // 所以这里不需要（也不应该）再造新画刷，否则任何"切换前抓过画刷"的控件
            // 都会停在旧颜色上（白标签栏、白底选中行都是这个原因）。
            var colors = new ThemeColors
            {
                Background = background,
                Panel = panel,
                Section = sectionBg,
                Foreground = foreground,
                DimForeground = Blend(foreground, background, 0.72),
                Border = border,
                Accent = accent,
                InputBackground = ParseColor(theme.Get("input.background", "dropdown.background"),
                    // 注意 Blend(前景, 背景, keep) 里 keep 是**第一个**参数的权重。
                    // 这里要的是"面板色向白色提亮 6%"，所以白色必须放第一位；
                    // 写成 Blend(panel, White, 0.06) 会得到 94% 白 ≈ #F1F1F1 ——
                    // 深色主题下所有输入框（源码框/属性框/搜索框）都变成白底浅灰字。
                    theme.IsDark ? Blend(Colors.White, panel, 0.06) : Color.FromRgb(0xFF, 0xFF, 0xFF)),
                ButtonBackground = ParseColor(theme.Get("button.background"), sectionBg),
                Thumb = Blend(foreground, background, theme.IsDark ? 0.28 : 0.35),
                Success = theme.IsDark ? Color.FromRgb(0x6A, 0x99, 0x55) : Color.FromRgb(0x0A, 0x6B, 0x3A),
                Error = theme.IsDark ? Color.FromRgb(0xF4, 0x47, 0x47) : Color.FromRgb(0xC6, 0x28, 0x28),
                Warning = theme.IsDark ? Color.FromRgb(0xD7, 0xBA, 0x7D) : Color.FromRgb(0xB2, 0x6B, 0x00)
            };
            IdePalette.Set(colors);

            if (window != null)
            {
                // 窗口资源也指向同一批语义色（XAML 里的 DynamicResource 走这里）。
                // 注意**不要**写 window.Background = IdePalette.Background：
                // 那是把"这一刻的画刷"钉成本地值，切主题后窗口底色就不跟着变了。
                IdePalette.Register(window.Resources);
                window.SetResourceReference(Control.BackgroundProperty, "IdeBackgroundBrush");
                window.SetResourceReference(Control.ForegroundProperty, "IdeForegroundBrush");

                // 面板/状态栏/分组标题统一上色（按名称找，找不到就跳过）
                Paint(window, "treeHeader", sectionBg, foreground);
                Paint(window, "outlineHeader", sectionBg, foreground);
                Paint(window, "leftTabs", panel, panelText);
                Paint(window, "projectTree", panel, panelText);
                Paint(window, "outlineList", panel, panelText);
                Paint(window, "sbStatus", sectionBg, foreground);
                Paint(window, "sbProject", sectionBg, foreground);
                ApplyChrome(window, sectionBg, foreground, border);
                ApplyTabs(window, background, panel, sectionBg, foreground, accent, border);
                ApplyItemSelection(window, background, panelText, sectionBg, accent);
                ApplyTitleBar(window, theme.IsDark);
            }
        }

        // ------------------------------------------------------------------
        // TabControl / TabItem

        /// <summary>
        /// TabItem 是"最不听话"的一类：主界面里三个 TabControl 都写了 Style="{x:Null}"
        /// （为了不让 HandyControl 的模板嵌进来），于是它们退回 WPF 经典模板 ——
        /// 深色主题下就是白底黑字的方块，左侧"工程/大纲"和底部"构建输出/调试"全是这样。
        ///
        /// 现在统一换成 App.xaml 里的 IdeFlatTabItem：颜色全在样式触发器里（DynamicResource）。
        /// 这里**不再**给 TabItem 赋 Color/Brush —— 旧实现把"切换时刻的 SolidColorBrush"
        /// 写成本地值，同时用一个闭包把它存进 SelectionChanged，于是切回深色主题后
        /// 只要再点一下标签页，标签栏就被旧画刷刷回浅色（用户看到的"莫名出现一行白色"）。
        /// </summary>
        private void ApplyTabs(Window window, Color background, Color panel, Color section,
            Color foreground, Color accent, Color border)
        {
            Style flat = null;
            Application app = Application.Current;
            if (app != null)
            {
                flat = app.TryFindResource("IdeFlatTabItem") as Style;
            }

            foreach (TabControl control in FindLogical<TabControl>(window))
            {
                control.SetResourceReference(Control.BackgroundProperty, "IdePanelBrush");
                control.SetResourceReference(Control.ForegroundProperty, "IdeForegroundBrush");
                control.SetResourceReference(Control.BorderBrushProperty, "IdeBorderBrush");
                if (flat != null && control.ItemContainerStyle == null)
                {
                    control.ItemContainerStyle = flat;
                }
                // 容器可能已经在 XAML 里指定了样式：只补一个可读的最小内边距
                foreach (object item in control.Items)
                {
                    var tab = item as TabItem;
                    if (tab != null && tab.Padding.Left < 8)
                    {
                        tab.Padding = new Thickness(12, 5, 12, 5);
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // 列表 / 树的选中态

        /// <summary>
        /// 列表/树的容器样式。**只建一次**，颜色全部 DynamicResource：
        ///  · 旧实现每次切主题都 new 一批 Style + new 一批 SolidColorBrush，
        ///    已经挂在列表上的旧 Style 不会被替换（有些列表是代码里 new 的、切主题时不在树里），
        ///    于是"失去焦点后选中行变白底"这种问题会时好时坏。
        ///  · 现在样式里的画刷是"资源引用"，不是颜色值，天然跟随主题；
        ///    未激活选中态由触发器显式给强调色（不再落到系统的浅灰白）。
        /// </summary>
        private static Style _flatListItemStyle;
        private static Style _flatTreeItemStyle;

        private static Style ListItemStyle()
        {
            if (_flatListItemStyle != null)
            {
                return _flatListItemStyle;
            }
            Application app = Application.Current;
            Style fromApp = app != null ? app.TryFindResource("IdeFlatListItem") as Style : null;
            if (fromApp != null)
            {
                return _flatListItemStyle = fromApp;
            }
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty,
                new DynamicResourceExtension("IdePanelTextBrush")));
            style.Triggers.Add(MakeTrigger(ListBoxItem.IsSelectedProperty,
                "IdeAccentBrush", "IdeOnAccentBrush"));
            style.Triggers.Add(MakeHoverTrigger("IdeSectionBrush", "IdePanelTextBrush"));
            return _flatListItemStyle = style;
        }

        private static Style TreeItemStyle()
        {
            if (_flatTreeItemStyle != null)
            {
                return _flatTreeItemStyle;
            }
            Application app = Application.Current;
            Style fromApp = app != null ? app.TryFindResource(typeof(TreeViewItem)) as Style : null;
            if (fromApp != null)
            {
                return _flatTreeItemStyle = fromApp;
            }
            var style = new Style(typeof(TreeViewItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty,
                new DynamicResourceExtension("IdePanelTextBrush")));
            style.Triggers.Add(MakeTrigger(TreeViewItem.IsSelectedProperty,
                "IdeAccentBrush", "IdeOnAccentBrush"));
            return _flatTreeItemStyle = style;
        }

        private static void ApplyItemSelection(Window window, Color background, Color text,
            Color section, Color accent)
        {
            Style listItem = ListItemStyle();
            window.Resources[typeof(ListBoxItem)] = listItem;
            foreach (ListBox list in FindLogical<ListBox>(window))
            {
                if (!ReferenceEquals(list.ItemContainerStyle, listItem))
                {
                    list.ItemContainerStyle = listItem;
                }
            }

            Style treeItem = TreeItemStyle();
            window.Resources[typeof(TreeViewItem)] = treeItem;
            foreach (TreeView tree in FindLogical<TreeView>(window))
            {
                if (!ReferenceEquals(tree.ItemContainerStyle, treeItem))
                {
                    tree.ItemContainerStyle = treeItem;
                }
            }
        }

        private static Trigger MakeTrigger(DependencyProperty property, string backgroundKey, string foregroundKey)
        {
            Trigger trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(backgroundKey)));
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(foregroundKey)));
            return trigger;
        }

        private static MultiTrigger MakeHoverTrigger(string hoverBackgroundKey, string foregroundKey)
        {
            // 必须同时满足"鼠标在上"且"没被选中"，否则鼠标划过选中行会把强调色盖掉
            MultiTrigger trigger = new MultiTrigger();
            trigger.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
            trigger.Conditions.Add(new Condition(ListBoxItem.IsSelectedProperty, false));
            trigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(hoverBackgroundKey)));
            trigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(foregroundKey)));
            return trigger;
        }

        // ------------------------------------------------------------------
        // 系统标题栏

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private const int DwmwaUseImmersiveDarkMode = 20;   // Win10 20H1+
        private const int DwmwaUseImmersiveDarkModeOld = 19; // Win10 1809~1909

        /// <summary>
        /// 系统标题栏不吃 WPF 的颜色，深色主题下顶上会留一条刺眼的白。走 DWM 的
        /// "immersive dark mode" 让标题栏跟着变深；老系统不支持就静默跳过。
        /// </summary>
        public static void ApplyTitleBar(Window window, bool dark)
        {
            if (window == null)
            {
                return;
            }
            try
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero)
                {
                    // 还没建句柄（构造期），等 SourceInitialized 再来一次
                    window.SourceInitialized += (s, e) =>
                    {
                        try
                        {
                            IntPtr h = new WindowInteropHelper(window).Handle;
                            int flag = dark ? 1 : 0;
                            if (DwmSetWindowAttribute(h, DwmwaUseImmersiveDarkMode, ref flag, sizeof(int)) != 0)
                            {
                                DwmSetWindowAttribute(h, DwmwaUseImmersiveDarkModeOld, ref flag, sizeof(int));
                            }
                        }
                        catch
                        {
                            // 系统不支持就算了
                        }
                    };
                    return;
                }
                int value = dark ? 1 : 0;
                if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeOld, ref value, sizeof(int));
                }
            }
            catch
            {
                // 非 Windows 或 DWM 不可用时忽略
            }
        }

        /// <summary>把前景色向背景色方向淡出，得到"次要文字色"（VS Code 里没有直接的次级文字键）。</summary>
        private static Color Blend(Color foreground, Color background, double keep)
        {
            Func<byte, byte, byte> mix = (f, b) => (byte)Math.Max(0, Math.Min(255, f * keep + b * (1 - keep)));
            return Color.FromRgb(mix(foreground.R, background.R),
                mix(foreground.G, background.G),
                mix(foreground.B, background.B));
        }

        /// <summary>
        /// 菜单栏 / 工具栏 / 状态栏这些"窗口装饰"用的是 WPF 原生模板，不吃 HandyControl 的主题键，
        /// 只能按类型找到控件后直接上色，否则深色主题下顶部会是刺眼的浅灰一条。
        /// </summary>
        private static void ApplyChrome(Window window, Color sectionBg, Color foreground, Color border)
        {
            var bg = new SolidColorBrush(sectionBg);
            var fg = new SolidColorBrush(foreground);
            var bd = new SolidColorBrush(border);

            foreach (Menu menu in FindAll<Menu>(window))
            {
                menu.Background = bg;
                menu.Foreground = fg;
                menu.BorderBrush = bd;
            }
            foreach (ToolBarTray tray in FindAll<ToolBarTray>(window))
            {
                tray.Background = bg;
            }
            foreach (ToolBar bar in FindAll<ToolBar>(window))
            {
                bar.Background = bg;
                bar.Foreground = fg;
                bar.BorderBrush = bd;
                // 工具栏里的按钮文字不会自动继承，逐个改
                foreach (object child in bar.Items)
                {
                    var control = child as System.Windows.Controls.Control;
                    if (control != null)
                    {
                        control.Foreground = fg;
                        control.Background = bg;
                    }
                }
            }
            foreach (StatusBar bar in FindAll<StatusBar>(window))
            {
                bar.Background = bg;
                bar.Foreground = fg;
                bar.BorderBrush = bd;
                foreach (object item in bar.Items)
                {
                    var statusItem = item as System.Windows.Controls.Primitives.StatusBarItem;
                    if (statusItem != null)
                    {
                        statusItem.Foreground = fg;
                        statusItem.Background = bg;
                    }
                }
            }
        }

        private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
            {
                yield break;
            }
            int count = 0;
            try
            {
                count = VisualTreeHelper.GetChildrenCount(root);
            }
            catch
            {
                yield break;
            }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                T typed = child as T;
                if (typed != null)
                {
                    yield return typed;
                }
                foreach (T nested in FindAll<T>(child))
                {
                    yield return nested;
                }
            }
        }

        /// <summary>
        /// 逻辑树遍历。TabControl 的 TabItem、ContentControl 里的内容在窗口还没渲染时
        /// 用 VisualTreeHelper 是找不到的（视觉树里只有已实例化的容器），所以按逻辑树找。
        /// </summary>
        private static IEnumerable<T> FindLogical<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null)
            {
                yield break;
            }
            var pending = new Stack<DependencyObject>();
            var seen = new HashSet<DependencyObject>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                DependencyObject current = pending.Pop();
                if (current == null || !seen.Add(current))
                {
                    continue;
                }
                T typed = current as T;
                if (typed != null && !ReferenceEquals(current, root))
                {
                    yield return typed;
                }
                IEnumerable<object> children = null;
                try
                {
                    children = LogicalTreeHelper.GetChildren(current).Cast<object>();
                }
                catch
                {
                    children = null;
                }
                if (children != null)
                {
                    foreach (object child in children)
                    {
                        var element = child as DependencyObject;
                        if (element != null)
                        {
                            pending.Push(element);
                        }
                    }
                }
            }
        }

        private static void Paint(Window window, string name, Color background, Color foreground)        {
            var element = window.FindName(name) as System.Windows.Controls.Control;
            if (element == null)
            {
                var block = window.FindName(name) as System.Windows.Controls.TextBlock;
                if (block != null)
                {
                    block.Background = new SolidColorBrush(background);
                    block.Foreground = new SolidColorBrush(foreground);
                }
                return;
            }
            element.Background = new SolidColorBrush(background);
            element.Foreground = new SolidColorBrush(foreground);
        }

        private void ApplyEditor(VsCodeTheme theme, ICSharpCode.AvalonEdit.TextEditor editor)
        {
            if (theme == null || editor == null)
            {
                return;
            }
            Color background = ParseColor(theme.Get("editor.background"), theme.IsDark
                ? Color.FromRgb(0x1E, 0x1E, 0x1E) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            Color foreground = ParseColor(theme.Get("editor.foreground"), theme.IsDark
                ? Color.FromRgb(0xD4, 0xD4, 0xD4) : Color.FromRgb(0x33, 0x33, 0x33));
            Color selection = ParseColor(theme.Get("editor.selectionBackground"), theme.IsDark
                ? Color.FromRgb(0x26, 0x4F, 0x78) : Color.FromRgb(0xAD, 0xD6, 0xFF));
            Color line = ParseColor(theme.Get("editor.lineHighlightBackground"), theme.IsDark
                ? Color.FromRgb(0x2A, 0x2D, 0x2E) : Color.FromRgb(0xF5, 0xF7, 0xF9));
            Color lineNumber = ParseColor(theme.Get("editorLineNumber.foreground"), theme.IsDark
                ? Color.FromRgb(0x85, 0x85, 0x85) : Color.FromRgb(0x23, 0x7A, 0x99));

            editor.Background = new SolidColorBrush(background);
            editor.Foreground = new SolidColorBrush(foreground);
            editor.LineNumbersForeground = new SolidColorBrush(lineNumber);
            if (editor.TextArea != null)
            {
                editor.TextArea.SelectionBrush = new SolidColorBrush(selection);
                editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(line);
                editor.TextArea.TextView.CurrentLineBorder = null;
            }
        }

        // ------------------------------------------------------------------
        // 语法着色：把 VS Code 的 tokenColors 作用到 AvalonEdit 的高亮定义上
        // ------------------------------------------------------------------

        /// <summary>
        /// 语言 → (我们的颜色名 → VS Code scope)。不同语言的高亮定义里颜色名不一样，
        /// 映射表把 VS Code 主题的 scope 落到对应的颜色名上。
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, string>> ScopeMap =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                {
                    "C#", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Comment", "comment" },
                        { "String", "string" },
                        { "Char", "string.quoted.single" },
                        { "Keyword", "keyword" },
                        { "NumberLiteral", "constant.numeric" },
                        { "MethodCall", "entity.name.function" },
                        { "Class", "entity.name.type.class" },
                        { "Interface", "entity.name.type.interface" },
                        { "Struct", "entity.name.type.struct" },
                        { "Enum", "entity.name.type.enum" },
                        { "Delegate", "entity.name.type.delegate" },
                        { "Preprocessor", "meta.preprocessor" },
                        { "ThisOrBaseReference", "variable.language.this" },
                        { "GetSet", "keyword.other" },
                        { "Punctuation", "punctuation" }
                    }
                },
                {
                    "XML", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Comment", "comment" },
                        { "XmlTag", "entity.name.tag" },
                        { "AttributeName", "entity.other.attribute-name" },
                        { "AttributeValue", "string.quoted.double" },
                        { "AttributeQuote", "punctuation.definition.string" },
                        { "XmlDoc", "comment.block.documentation" },
                        { "Text", "text.xml" }
                    }
                },
                {
                    "AutoLISP", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Comment", "comment" },
                        { "String", "string" },
                        { "Number", "constant.numeric" },
                        { "Keyword", "keyword" },
                        { "Builtin", "entity.name.function" },
                        { "Command", "entity.name.function.command" },
                        { "Global", "variable.other.global" }
                    }
                }
            };

        public static void ApplySyntaxColors(VsCodeTheme theme)
        {
            if (theme == null)
            {
                return;
            }

            // AutoLISP 的高亮定义是按需新建的，改共享实例没用 —— 把颜色交给 LispHighlight，
            // 让它下次 Build 时直接用主题色，再让各编辑器重新套一次高亮。
            var lispColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in ScopeMap["AutoLISP"])
            {
                TokenColorRule rule = theme.MatchScope(pair.Value);
                if (rule != null && !string.IsNullOrEmpty(rule.Foreground))
                {
                    lispColors[pair.Key] = rule.Foreground;
                }
            }
            Editing.LispHighlight.SetThemeColors(lispColors);

            foreach (var language in ScopeMap)
            {
                IHighlightingDefinition definition = ResolveDefinition(language.Key);
                if (definition == null)
                {
                    continue;
                }
                ApplyToDefinition(theme, definition, language.Value);
            }
        }

        private static IHighlightingDefinition ResolveDefinition(string name)
        {
            try
            {
                if (string.Equals(name, "AutoLISP", StringComparison.OrdinalIgnoreCase))
                {
                    return Editing.LispHighlight.Load();
                }
                return HighlightingManager.Instance.GetDefinition(name);
            }
            catch
            {
                return null;
            }
        }

        private static void ApplyToDefinition(VsCodeTheme theme, IHighlightingDefinition definition,
            Dictionary<string, string> map)
        {
            foreach (var pair in map)
            {
                foreach (HighlightingColor color in definition.NamedHighlightingColors)
                {
                    if (!string.Equals(color.Name, pair.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    TokenColorRule rule = theme.MatchScope(pair.Value);
                    if (rule == null)
                    {
                        continue;
                    }
                    try
                    {
                        if (!string.IsNullOrEmpty(rule.Foreground))
                        {
                            color.Foreground = new SimpleHighlightingBrush(ParseColor(rule.Foreground, Colors.Black));
                        }
                        if (!string.IsNullOrEmpty(rule.FontStyle))
                        {
                            FontStyle style = FontStyles.Normal;
                            FontWeight weight = FontWeights.Normal;
                            if (rule.FontStyle.Contains("bold"))
                            {
                                weight = FontWeights.Bold;
                            }
                            if (rule.FontStyle.Contains("italic"))
                            {
                                style = FontStyles.Italic;
                            }
                            color.FontWeight = weight;
                            color.FontStyle = style;
                        }
                    }
                    catch
                    {
                        // 定义被冻结时无法改色，跳过
                    }
                }
            }
        }

        // ------------------------------------------------------------------

        private void BuildBuiltIn()
        {
            _themes.Add(BuildDarkPlus());
            _themes.Add(BuildLightPlus());
        }

        /// <summary>内置 Dark+（取自 VS Code 默认深色主题的关键颜色与常用 token 色）。</summary>
        public static VsCodeTheme BuildDarkPlus()
        {
            VsCodeTheme theme = new VsCodeTheme { Name = "Dark+ (内置)", Type = "dark", FilePath = "<builtin:dark>" };
            theme.Colors["editor.background"] = "#1E1E1E";
            theme.Colors["editor.foreground"] = "#D4D4D4";
            theme.Colors["sideBar.background"] = "#252526";
            theme.Colors["sideBar.foreground"] = "#CCCCCC";
            theme.Colors["activityBar.background"] = "#333333";
            theme.Colors["titleBar.activeBackground"] = "#3C3C3C";
            theme.Colors["panel.background"] = "#1E1E1E";
            theme.Colors["panel.border"] = "#3C3C3C";
            theme.Colors["editor.selectionBackground"] = "#264F78";
            theme.Colors["editor.lineHighlightBackground"] = "#2A2D2E";
            theme.Colors["editorLineNumber.foreground"] = "#858585";
            theme.Colors["focusBorder"] = "#007FD4";
            theme.Colors["button.background"] = "#0E639C";

            AddRule(theme, "#6A9955", "comment");
            AddRule(theme, "#CE9178", "string");
            AddRule(theme, "#569CD6", "keyword");
            AddRule(theme, "#C586C0", "keyword.control");
            AddRule(theme, "#B5CEA8", "constant.numeric");
            AddRule(theme, "#DCDCAA", "entity.name.function");
            AddRule(theme, "#4EC9B0", "entity.name.type.class", "entity.name.type");
            AddRule(theme, "#9CDCFE", "variable", "variable.other");
            AddRule(theme, "#CE9178", "string.quoted.double", "string.quoted.single");
            AddRule(theme, "#569CD6", "entity.name.tag");
            AddRule(theme, "#9CDCFE", "entity.other.attribute-name");
            AddRule(theme, "#D7BA7D", "punctuation");
            return theme;
        }

        /// <summary>内置 Light+。</summary>
        public static VsCodeTheme BuildLightPlus()
        {
            VsCodeTheme theme = new VsCodeTheme { Name = "Light+ (内置)", Type = "light", FilePath = "<builtin:light>" };
            theme.Colors["editor.background"] = "#FFFFFF";
            theme.Colors["editor.foreground"] = "#000000";
            theme.Colors["sideBar.background"] = "#F3F3F3";
            theme.Colors["sideBar.foreground"] = "#333333";
            theme.Colors["activityBar.background"] = "#2C2C2C";
            theme.Colors["titleBar.activeBackground"] = "#DDDDDD";
            theme.Colors["panel.background"] = "#FFFFFF";
            theme.Colors["panel.border"] = "#E5E5E5";
            theme.Colors["editor.selectionBackground"] = "#ADD6FF";
            theme.Colors["editor.lineHighlightBackground"] = "#F5F7F9";
            theme.Colors["editorLineNumber.foreground"] = "#237893";
            theme.Colors["focusBorder"] = "#0090F1";
            theme.Colors["button.background"] = "#007ACC";

            AddRule(theme, "#008000", "comment");
            AddRule(theme, "#A31515", "string");
            AddRule(theme, "#0000FF", "keyword");
            AddRule(theme, "#AF00DB", "keyword.control");
            AddRule(theme, "#098658", "constant.numeric");
            AddRule(theme, "#795E26", "entity.name.function");
            AddRule(theme, "#267F99", "entity.name.type.class", "entity.name.type");
            AddRule(theme, "#001080", "variable", "variable.other");
            AddRule(theme, "#A31515", "string.quoted.double", "string.quoted.single");
            AddRule(theme, "#800000", "entity.name.tag");
            AddRule(theme, "#FF0000", "entity.other.attribute-name");
            AddRule(theme, "#000000", "punctuation");
            return theme;
        }

        private static void AddRule(VsCodeTheme theme, string foreground, params string[] scopes)
        {
            TokenColorRule rule = new TokenColorRule { Foreground = foreground };
            rule.Scopes.AddRange(scopes);
            theme.TokenColors.Add(rule);
        }
    }
}
