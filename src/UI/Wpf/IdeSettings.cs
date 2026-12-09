using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// IDE 的界面偏好（主题、面板分页、最近文件等）。
    ///
    /// 存到 %USERPROFILE%\.freepress\ide.json，和 ai.json 放一起，方便用户一起备份/迁移。
    /// 设计原则：**任何一项读写失败都不能影响 IDE 启动** —— 全部 try/catch 吞掉，
    /// 配置文件坏了就当没有，用内置默认值。
    ///
    /// 为什么要有这个类：主题以前每次启动都被强制写成浅色（InitializeFeatures 里硬编码），
    /// "打开最近"的列表只在内存里从没被填充过 —— 都是"看着有、实际不生效"的功能。
    /// </summary>
    public sealed class IdeSettings
    {
        /// <summary>主题名，对应 ThemeManager 里的 VsCodeTheme.Name。</summary>
        public string Theme = "Light+ (内置)";

        /// <summary>true = 用 AutoCAD 官方扩展的 tmLanguage 高亮；false = 内置高亮。</summary>
        public bool ExtensionGrammar;

        /// <summary>调试时遇到 LISP 错误是否暂停。</summary>
        public bool BreakOnError;

        /// <summary>左侧面板当前分页（工程 / 大纲 ...）。</summary>
        public int LeftPanelTab;

        /// <summary>下方面板当前分页（构建输出 / 运行输出 / 查找引用 / 调试 / 日志）。</summary>
        public int BottomPanelTab;

        /// <summary>编辑器自动换行（VS Code 的 Alt+Z）。</summary>
        public bool WordWrap;

        /// <summary>编辑器字号，0 表示不覆盖，用控件默认值。</summary>
        public double FontSize;

        /// <summary>最近打开的文件，最新的在前，最多 <see cref="MaxRecent"/> 条。</summary>
        public List<string> RecentFiles = new List<string>();

        /// <summary>最近打开的工程，最新的在前。</summary>
        public List<string> RecentProjects = new List<string>();

        /// <summary>上次退出时还开着的工程（工作区），启动时恢复。</summary>
        public List<string> OpenProjects = new List<string>();

        /// <summary>上次退出时处于活动状态的工程。</summary>
        public string ActiveProject = string.Empty;

        public const int MaxRecent = 15;

        public static string ConfigDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".freepress");
            }
        }

        public static string ConfigPath
        {
            get
            {
                // 允许用环境变量把配置重定向到别处：
                //   * 自测（--settingstest）用临时文件，不会破坏用户的真实偏好；
                //   * 绿色版/U 盘部署也能把配置放在程序目录。
                string overridePath = Environment.GetEnvironmentVariable("FREEPRESS_IDE_CONFIG");
                if (!string.IsNullOrEmpty(overridePath))
                {
                    return overridePath;
                }
                return Path.Combine(ConfigDirectory, "ide.json");
            }
        }

        public static IdeSettings Load()
        {
            IdeSettings settings = new IdeSettings();
            try
            {
                string path = ConfigPath;
                if (!File.Exists(path))
                {
                    return settings;
                }
                using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return settings;
                    }
                    settings.Theme = ReadString(root, "theme", settings.Theme);
                    settings.ExtensionGrammar = ReadBool(root, "extensionGrammar", settings.ExtensionGrammar);
                    settings.BreakOnError = ReadBool(root, "breakOnError", settings.BreakOnError);
                    settings.LeftPanelTab = ReadInt(root, "leftPanelTab", settings.LeftPanelTab);
                    settings.BottomPanelTab = ReadInt(root, "bottomPanelTab", settings.BottomPanelTab);
                    settings.WordWrap = ReadBool(root, "wordWrap", settings.WordWrap);
                    settings.FontSize = ReadDouble(root, "fontSize", settings.FontSize);
                    settings.RecentFiles = ReadStringList(root, "recentFiles");
                    settings.RecentProjects = ReadStringList(root, "recentProjects");
                    settings.OpenProjects = ReadStringList(root, "openProjects");
                    settings.ActiveProject = ReadString(root, "activeProject", settings.ActiveProject);
                }
            }
            catch
            {
                // 配置坏了就用默认值，绝不让 IDE 起不来
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDirectory);
                var payload = new Dictionary<string, object>
                {
                    { "theme", Theme ?? "Light+ (内置)" },
                    { "extensionGrammar", ExtensionGrammar },
                    { "breakOnError", BreakOnError },
                    { "leftPanelTab", LeftPanelTab },
                    { "bottomPanelTab", BottomPanelTab },
                    { "wordWrap", WordWrap },
                    { "fontSize", FontSize },
                    { "recentFiles", RecentFiles ?? new List<string>() },
                    { "recentProjects", RecentProjects ?? new List<string>() },
                    { "openProjects", OpenProjects ?? new List<string>() },
                    { "activeProject", ActiveProject ?? string.Empty }
                };
                string json = JsonSerializer.Serialize(payload,
                    new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        // 不转义 "+" （主题名 Dark+ / Light+ 否则会变成 \u002B，用户手改配置看不懂）
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    });
                File.WriteAllText(ConfigPath, json, new System.Text.UTF8Encoding(false));
            }
            catch
            {
                // 写不进去（只读目录 / 权限）也不影响使用，静默放弃
            }
        }

        /// <summary>把一条路径挤到列表最前面并去重、截断。返回列表是否真的变了。</summary>
        public static bool Touch(List<string> list, string value)
        {
            if (list == null || string.IsNullOrEmpty(value))
            {
                return false;
            }
            // 必须先归一化：同一个文件可能以 "D:/x/y.lsp"、"D:\x\y.lsp"、"D:\x\..\x\y.lsp"
            // 三种写法进来，不归一化就会在"最近打开"里重复出现同一条目。
            string normalized = NormalizePath(value);
            int existing = list.FindIndex(x =>
                string.Equals(NormalizePath(x), normalized, StringComparison.OrdinalIgnoreCase));
            if (existing == 0 && string.Equals(list[0], normalized, StringComparison.Ordinal))
            {
                return false;
            }
            if (existing >= 0)
            {
                list.RemoveAt(existing);
            }
            list.Insert(0, normalized);
            while (list.Count > MaxRecent)
            {
                list.RemoveAt(list.Count - 1);
            }
            return true;
        }

        /// <summary>统一成 Windows 全路径（正斜杠转反斜杠、消掉 ..）。失败时原样返回。</summary>
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }

        // ------------------------------------------------------------------
        // 读取辅助：类型不对就当没有，不抛
        // ------------------------------------------------------------------

        private static string ReadString(JsonElement root, string name, string fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String)
            {
                string text = value.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
            return fallback;
        }

        private static bool ReadBool(JsonElement root, string name, bool fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value)
                && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
            {
                return value.GetBoolean();
            }
            return fallback;
        }

        private static int ReadInt(JsonElement root, string name, int fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number)
            {
                int number;
                if (value.TryGetInt32(out number) && number >= 0)
                {
                    return number;
                }
            }
            return fallback;
        }

        private static double ReadDouble(JsonElement root, string name, double fallback)
        {
            JsonElement value;
            if (root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number)
            {
                double number = value.GetDouble();
                if (number > 0 && number < 100)
                {
                    return number;
                }
            }
            return fallback;
        }

        private static List<string> ReadStringList(JsonElement root, string name)
        {
            var list = new List<string>();
            JsonElement value;
            if (!root.TryGetProperty(name, out value) || value.ValueKind != JsonValueKind.Array)
            {
                return list;
            }
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string text = item.GetString();
                    if (!string.IsNullOrEmpty(text) && list.Count < MaxRecent)
                    {
                        list.Add(text);
                    }
                }
            }
            return list;
        }
    }
}
