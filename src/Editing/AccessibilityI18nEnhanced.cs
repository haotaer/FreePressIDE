using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/accessibility/
    //  参考: src/vs/workbench/contrib/accessibility/
    //  参考: src/vs/platform/keybinding/
    //
    //  Accessibility & i18n: 快捷键系统 + 屏幕阅读器 + NLS +
    //  无障碍模式 + 键盘布局
    // ════════════════════════════════════════════════════════════════

    /// <summary>快捷键绑定。对应 VS Code 的 IKeybindingItem。</summary>
    public sealed class EnhancedKeybindingItem
    {
        public string Id { get; set; }
        public string Command { get; set; }
        public string Key { get; set; }
        public string MacKey { get; set; }
        public string LinuxKey { get; set; }
        public string When { get; set; }
        public string Source { get; set; } = "default"; // default / extension / user
        public bool IsDefault { get; set; } = true;
    }

    /// <summary>解析后的快捷键。</summary>
    public sealed class ResolvedKeybinding
    {
        public string Command { get; set; }
        public KeyModifiers Modifiers { get; set; }
        public KeyChord Chord { get; set; }
        public string DisplayLabel { get; set; }
    }

    [Flags]
    public enum KeyModifiers
    {
        None = 0, Ctrl = 1, Shift = 2, Alt = 4, Cmd = 8,
        Win = 16, Meta = 32
    }

    /// <summary>键和弦。</summary>
    public sealed class KeyChord
    {
        public int KeyCode { get; set; }
        public KeyModifiers Modifiers { get; set; }
        public KeyChord SecondChord { get; set; } // 组合键（如 Ctrl+K Ctrl+C）
    }

    /// <summary>
    /// 快捷键服务。对应 VS Code 的 IKeybindingService。
    /// 支持：快捷键注册、解析、冲突检测、自定义绑定。
    /// </summary>
    public sealed class KeybindingService
    {
        private static readonly Lazy<KeybindingService> _instance = new Lazy<KeybindingService>(() => new KeybindingService());
        public static KeybindingService Instance => _instance.Value;

        private readonly List<EnhancedKeybindingItem> _keybindings = new List<EnhancedKeybindingItem>();
        private readonly Dictionary<string, List<EnhancedKeybindingItem>> _commandToKeybindings = new Dictionary<string, List<EnhancedKeybindingItem>>();

        public event Action<EnhancedKeybindingItem> OnKeybindingAdded;
        public event Action<EnhancedKeybindingItem> OnKeybindingRemoved;

        private KeybindingService()
        {
            RegisterDefaults();
        }

        private void RegisterDefaults()
        {
            // 文件操作
            Add(new EnhancedKeybindingItem { Command = "file.new", Key = "Ctrl+N", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "file.open", Key = "Ctrl+O", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "file.save", Key = "Ctrl+S", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "file.saveAll", Key = "Ctrl+K S", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "file.close", Key = "Ctrl+W", IsDefault = true });

            // 编辑
            Add(new EnhancedKeybindingItem { Command = "edit.undo", Key = "Ctrl+Z", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.redo", Key = "Ctrl+Y", IsDefault = true, MacKey = "Cmd+Shift+Z" });
            Add(new EnhancedKeybindingItem { Command = "edit.copy", Key = "Ctrl+C", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.cut", Key = "Ctrl+X", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.paste", Key = "Ctrl+V", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.find", Key = "Ctrl+F", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.replace", Key = "Ctrl+H", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.goToLine", Key = "Ctrl+G", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.selectAll", Key = "Ctrl+A", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "edit.format", Key = "Shift+Alt+F", IsDefault = true });

            // 命令面板
            Add(new EnhancedKeybindingItem { Command = "workbench.commandPalette", Key = "Ctrl+Shift+P", IsDefault = true, MacKey = "Cmd+Shift+P" });
            Add(new EnhancedKeybindingItem { Command = "workbench.quickOpen", Key = "Ctrl+P", IsDefault = true, MacKey = "Cmd+P" });

            // 构建
            Add(new EnhancedKeybindingItem { Command = "build.vlx", Key = "Ctrl+Shift+B", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "build.vlx.vlforge", Key = "Ctrl+Shift+Alt+B", IsDefault = true });

            // 终端
            Add(new EnhancedKeybindingItem { Command = "terminal.new", Key = "Ctrl+Shift+`", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "terminal.toggle", Key = "Ctrl+`", IsDefault = true });

            // 调试
            Add(new EnhancedKeybindingItem { Command = "debug.start", Key = "F5", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.stop", Key = "Shift+F5", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.continue", Key = "F5", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.stepOver", Key = "F10", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.stepInto", Key = "F11", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.stepOut", Key = "Shift+F11", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "debug.toggleBreakpoint", Key = "F9", IsDefault = true });

            // 视图
            Add(new EnhancedKeybindingItem { Command = "view.explorer", Key = "Ctrl+Shift+E", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "view.search", Key = "Ctrl+Shift+F", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "view.scm", Key = "Ctrl+Shift+G", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "view.debug", Key = "Ctrl+Shift+D", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "view.terminal", Key = "Ctrl+`", IsDefault = true });

            // 编辑器
            Add(new EnhancedKeybindingItem { Command = "editor.fold", Key = "Ctrl+Shift+[", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.unfold", Key = "Ctrl+Shift+]", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.foldAll", Key = "Ctrl+K Ctrl+0", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.unfoldAll", Key = "Ctrl+K Ctrl+J", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.comment", Key = "Ctrl+/", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.multiCursor.add", Key = "Ctrl+Alt+Up", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.multiCursor.addBelow", Key = "Ctrl+Alt+Down", IsDefault = true });
            Add(new EnhancedKeybindingItem { Command = "editor.selectAllMatches", Key = "Ctrl+Shift+L", IsDefault = true });
        }

        public void Add(EnhancedKeybindingItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Command)) return;
            if (string.IsNullOrEmpty(item.Id)) item.Id = Guid.NewGuid().ToString("N");
            _keybindings.Add(item);
            if (!_commandToKeybindings.ContainsKey(item.Command))
                _commandToKeybindings[item.Command] = new List<EnhancedKeybindingItem>();
            _commandToKeybindings[item.Command].Add(item);
            OnKeybindingAdded?.Invoke(item);
        }

        public void Remove(string id)
        {
            var item = _keybindings.FirstOrDefault(k => k.Id == id);
            if (item == null) return;
            _keybindings.Remove(item);
            if (_commandToKeybindings.TryGetValue(item.Command, out var list)) list.Remove(item);
            OnKeybindingRemoved?.Invoke(item);
        }

        /// <summary>解析快捷键字符串。</summary>
        public ResolvedKeybinding Resolve(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            var modifiers = KeyModifiers.None;
            var parts = key.Split('+');
            foreach (var part in parts.Take(parts.Length - 1))
            {
                switch (part.Trim().ToLower())
                {
                    case "ctrl": modifiers |= KeyModifiers.Ctrl; break;
                    case "shift": modifiers |= KeyModifiers.Shift; break;
                    case "alt": modifiers |= KeyModifiers.Alt; break;
                    case "cmd": modifiers |= KeyModifiers.Cmd; break;
                    case "win": modifiers |= KeyModifiers.Win; break;
                    case "meta": modifiers |= KeyModifiers.Meta; break;
                }
            }
            return new ResolvedKeybinding { Modifiers = modifiers, DisplayLabel = key };
        }

        /// <summary>获取命令对应的快捷键。</summary>
        public List<EnhancedKeybindingItem> GetKeybindingsForCommand(string command) =>
            _commandToKeybindings.TryGetValue(command, out var list) ? list.ToList() : new List<EnhancedKeybindingItem>();

        /// <summary>获取所有快捷键。</summary>
        public List<EnhancedKeybindingItem> GetAllKeybindings() => _keybindings.ToList();

        /// <summary>导出快捷键为 JSON。</summary>
        public string ExportToJson()
        {
            var sb = new StringBuilder();
            sb.Append("[");
            for (int i = 0; i < _keybindings.Count; i++)
            {
                if (i > 0) sb.Append(",");
                var kb = _keybindings[i];
                sb.Append($"{{\"command\":\"{kb.Command}\",\"key\":\"{kb.Key ?? ""}\"");
                if (!string.IsNullOrEmpty(kb.MacKey)) sb.Append($",\"mac\":\"{kb.MacKey}\"");
                if (!string.IsNullOrEmpty(kb.When)) sb.Append($",\"when\":\"{kb.When}\"");
                sb.Append($"}}");
            }
            sb.Append("]");
            return sb.ToString();
        }

        /// <summary>检查快捷键冲突。</summary>
        public List<(EnhancedKeybindingItem a, EnhancedKeybindingItem b)> DetectConflicts()
        {
            var conflicts = new List<(EnhancedKeybindingItem, EnhancedKeybindingItem)>();
            var byKey = _keybindings.GroupBy(k => k.Key).Where(g => g.Count() > 1);
            foreach (var group in byKey)
            {
                var items = group.ToList();
                for (int i = 0; i < items.Count; i++)
                    for (int j = i + 1; j < items.Count; j++)
                        conflicts.Add((items[i], items[j]));
            }
            return conflicts;
        }
    }

    // ── 屏幕阅读器支持 ──

    /// <summary>无障碍服务。对应 VS Code 的 AccessibilityService。</summary>
    public sealed class AccessibilityEnhancedService
    {
        private static readonly Lazy<AccessibilityEnhancedService> _instance = new Lazy<AccessibilityEnhancedService>(() => new AccessibilityEnhancedService());
        public static AccessibilityEnhancedService Instance => _instance.Value;

        public bool ScreenReaderOptimized { get; set; }
        public bool IsScreenReaderEnabled { get; set; }
        public string ScreenReaderName { get; set; }
        public bool AnnouncementEnabled { get; set; } = true;
        public bool TabFocusMode { get; set; }
        public bool HighContrast { get; set; }

        public event Action<string> OnAnnouncement;
        public event Action<bool> OnScreenReaderChanged;

        private AccessibilityEnhancedService() { }

        /// <summary>播报无障碍提示。</summary>
        public void Announce(string message)
        {
            if (AnnouncementEnabled && !string.IsNullOrEmpty(message))
                OnAnnouncement?.Invoke(message);
        }

        /// <summary>设置屏幕阅读器状态。</summary>
        public void SetScreenReaderOptimized(bool enabled)
        {
            ScreenReaderOptimized = enabled;
            OnScreenReaderChanged?.Invoke(enabled);
        }

        /// <summary>生成编辑器状态的无障碍描述。</summary>
        public string DescribeEditorState(int line, int column, int totalLines, string fileName, string language)
        {
            return $"编辑器: {fileName}, 语言 {language}, " +
                   $"第 {line} 行共 {totalLines} 行, 第 {column} 列";
        }

        /// <summary>生成搜索结果的无障碍描述。</summary>
        public string DescribeSearchResults(int matchCount, int fileCount, TimeSpan duration)
        {
            return $"搜索完成: {matchCount} 个结果在 {fileCount} 个文件中, 耗时 {duration.TotalMilliseconds:F0} 毫秒";
        }
    }

    // ── 国际化服务 ──

    /// <summary>国际化服务。对应 VS Code 的 NLS (National Language Support)。</summary>
    public sealed class NlsService
    {
        private static readonly Lazy<NlsService> _instance = new Lazy<NlsService>(() => new NlsService());
        public static NlsService Instance => _instance.Value;

        private CultureInfo _currentCulture = CultureInfo.CurrentCulture;
        private readonly Dictionary<string, Dictionary<string, string>> _translations = new Dictionary<string, Dictionary<string, string>>();
        private readonly string _localeDir;

        public CultureInfo CurrentCulture => _currentCulture;
        public string CurrentLanguage => _currentCulture.Name;
        public event Action<CultureInfo> OnLocaleChanged;

        private NlsService()
        {
            _localeDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FreePressIDE", "locales");
            LoadDefaultTranslations();
        }

        private void LoadDefaultTranslations()
        {
            // 简体中文
            _translations["zh-CN"] = new Dictionary<string, string>
            {
                ["editor.find"] = "查找",
                ["editor.replace"] = "替换",
                ["editor.selectAll"] = "全选",
                ["editor.comment"] = "注释/取消注释",
                ["editor.fold"] = "折叠",
                ["editor.unfold"] = "展开",
                ["file.new"] = "新建文件",
                ["file.open"] = "打开文件",
                ["file.save"] = "保存",
                ["file.saveAll"] = "全部保存",
                ["file.close"] = "关闭",
                ["build.vlx"] = "编译为 VLX",
                ["build.fas"] = "编译为 FAS",
                ["debug.start"] = "开始调试",
                ["debug.continue"] = "继续",
                ["debug.stop"] = "停止",
                ["debug.stepOver"] = "单步跳过",
                ["debug.stepInto"] = "单步进入",
                ["debug.stepOut"] = "单步跳出",
                ["terminal.new"] = "新建终端",
                ["workbench.commandPalette"] = "命令面板",
                ["workbench.quickOpen"] = "快速打开",
                ["search.replaceAll"] = "全部替换",
                ["view.explorer"] = "资源管理器",
                ["view.search"] = "搜索",
                ["view.scm"] = "源代码管理",
                ["view.debug"] = "调试",
                ["view.terminal"] = "终端",
                ["problems.title"] = "问题",
                ["output.title"] = "输出",
                ["vlforge.compiling"] = "VLForge 正在编译…",
                ["vlforge.success"] = "VLForge 编译成功",
                ["vlforge.failed"] = "VLForge 编译失败",
            };

            // English
            _translations["en-US"] = new Dictionary<string, string>
            {
                ["editor.find"] = "Find",
                ["editor.replace"] = "Replace",
                ["editor.selectAll"] = "Select All",
                ["editor.comment"] = "Toggle Comment",
                ["editor.fold"] = "Fold",
                ["editor.unfold"] = "Unfold",
                ["file.new"] = "New File",
                ["file.open"] = "Open File",
                ["file.save"] = "Save",
                ["file.saveAll"] = "Save All",
                ["file.close"] = "Close",
                ["build.vlx"] = "Build VLX",
                ["build.fas"] = "Build FAS",
                ["debug.start"] = "Start Debugging",
                ["debug.continue"] = "Continue",
                ["debug.stop"] = "Stop",
                ["debug.stepOver"] = "Step Over",
                ["debug.stepInto"] = "Step Into",
                ["debug.stepOut"] = "Step Out",
                ["terminal.new"] = "New Terminal",
                ["workbench.commandPalette"] = "Command Palette",
                ["workbench.quickOpen"] = "Quick Open",
                ["search.replaceAll"] = "Replace All",
                ["view.explorer"] = "Explorer",
                ["view.search"] = "Search",
                ["view.scm"] = "Source Control",
                ["view.debug"] = "Debug",
                ["view.terminal"] = "Terminal",
                ["problems.title"] = "Problems",
                ["output.title"] = "Output",
                ["vlforge.compiling"] = "VLForge compiling…",
                ["vlforge.success"] = "VLForge build succeeded",
                ["vlforge.failed"] = "VLForge build failed",
            };
        }

        /// <summary>翻译字符串。</summary>
        public string T(string key, params object[] args)
        {
            var lang = _currentCulture.Name;
            string text;
            if (_translations.TryGetValue(lang, out var dict) && dict.TryGetValue(key, out text))
            {
                // 已翻译
            }
            else if (_translations.TryGetValue("en-US", out var enDict) && enDict.TryGetValue(key, out text))
            {
                // 回退到英文
            }
            else
            {
                text = key; // 最后回退到 key 本身
            }

            if (args != null && args.Length > 0)
                text = string.Format(text, args);

            return text;
        }

        /// <summary>切换语言。</summary>
        public void SetLocale(CultureInfo culture)
        {
            _currentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            OnLocaleChanged?.Invoke(culture);
        }

        /// <summary>获取支持的语言列表。</summary>
        public List<(string Code, string DisplayName)> GetSupportedLanguages() =>
            new List<(string, string)>
            {
                ("zh-CN", "简体中文"),
                ("en-US", "English"),
                ("ja-JP", "日本語"),
            };

        /// <summary>加载自定义翻译文件。</summary>
        public void LoadTranslations(string languageCode, string jsonFilePath)
        {
            try
            {
                if (!File.Exists(jsonFilePath)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonFilePath));
                var dict = new Dictionary<string, string>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                    dict[prop.Name] = prop.Value.GetString();
                _translations[languageCode] = dict;
            }
            catch { }
        }
    }
}
