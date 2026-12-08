using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FreePressIde.Features;
using FreePressIde.Themes;
using ICSharpCode.AvalonEdit.Highlighting;

namespace FreePressIde.Plugins
{
    /// <summary>VS Code 扩展里的一条代码片段（contributes.snippets）。</summary>
    public sealed class VsCodeSnippet
    {
        public string Prefix { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }
        public string Language { get; set; }
        public string Source { get; set; }

        /// <summary>Body 里的 $1/${1:x} 直接交给 CodeEditor.InsertSnippet 处理。</summary>
        public override string ToString()
        {
            return string.IsNullOrEmpty(Prefix) ? (Description ?? Body ?? string.Empty) : Prefix;
        }
    }

    /// <summary>扩展声明的一条 TextMate 语法。</summary>
    public sealed class VsCodeGrammar
    {
        public string Language { get; set; }
        public string ScopeName { get; set; }
        public string Path { get; set; }
    }

    /// <summary>
    /// 扩展声明的一条设置项（contributes.configuration.properties）。
    ///
    /// VS Code 的设置页就是按这个结构自动生成的：bool → 勾选框，enum → 下拉，
    /// 其余 → 输入框。以前本 IDE 完全没有这一层，用户只能"双击扩展 → 打开 package.json"
    /// 自己看 JSON，等于没有设置界面。
    /// </summary>
    public sealed class VsCodeSettingDefinition
    {
        /// <summary>完整设置键，例如 autolispext.format.enable。</summary>
        public string Key { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        /// <summary>boolean / string / number / integer / array / object。</summary>
        public string Type { get; set; }
        public List<string> EnumValues { get; private set; }
        /// <summary>默认值的显示形式（一律按字符串存，取值时再按 Type 解释）。</summary>
        public string DefaultValue { get; set; }
        /// <summary>归属哪个扩展（保存时按扩展归组）。</summary>
        public string ExtensionId { get; set; }

        public VsCodeSettingDefinition()
        {
            EnumValues = new List<string>();
            Type = "string";
        }

        public bool IsBoolean
        {
            get { return string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsNumber
        {
            get
            {
                return string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Type, "integer", StringComparison.OrdinalIgnoreCase);
            }
        }

        public bool HasEnum
        {
            get { return EnumValues != null && EnumValues.Count > 0; }
        }

        /// <summary>下拉/输入框上显示的标题：有 title 用 title，否则用键的最后一段。</summary>
        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(Title))
                {
                    return Title;
                }
                string key = Key ?? string.Empty;
                int dot = key.LastIndexOf('.');
                return dot >= 0 && dot + 1 < key.Length ? key.Substring(dot + 1) : key;
            }
        }

        public override string ToString()
        {
            return DisplayTitle + "  (" + Key + ")";
        }
    }

    /// <summary>扩展声明的一个视图容器（contributes.viewsContainers 里的 activitybar / panel 项）。</summary>
    public sealed class VsCodeViewContainer
    {
        /// <summary>容器 id，例如 Autolisp-PMSideBar。</summary>
        public string Id { get; set; }
        /// <summary>显示标题（已展开 %nls% 占位）。</summary>
        public string Title { get; set; }
        /// <summary>activitybar / panel / secondarySidebar …</summary>
        public string Kind { get; set; }
        /// <summary>图标文件绝对路径；声明成 $(codicon) 时为空。</summary>
        public string IconPath { get; set; }
        public string ExtensionId { get; set; }
        public string ExtensionName { get; set; }
        public List<VsCodeViewContribution> Views { get; private set; }

        public VsCodeViewContainer()
        {
            Views = new List<VsCodeViewContribution>();
        }

        public bool IsActivityBar
        {
            get { return string.Equals(Kind, "activitybar", StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>扩展声明的一个视图（contributes.views / viewsContainers）。</summary>
    public sealed class VsCodeViewContribution
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>activitybar / panel / explorer …</summary>
        public string ContainerId { get; set; }
        public string ContainerTitle { get; set; }

        public override string ToString()
        {
            return (string.IsNullOrEmpty(Name) ? Id : Name)
                + (string.IsNullOrEmpty(ContainerTitle) ? string.Empty : "  ·  " + ContainerTitle);
        }
    }

    /// <summary>一个已发现的 VS Code 扩展。</summary>
    public sealed class VsCodeExtension
    {
        public string Directory { get; set; }
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Version { get; set; }
        public string Publisher { get; set; }
        public List<string> Languages { get; private set; }
        public List<string> Commands { get; private set; }
        public List<VsCodeSnippet> Snippets { get; private set; }
        public List<VsCodeTheme> Themes { get; private set; }
        public List<VsCodeGrammar> Grammars { get; private set; }
        /// <summary>contributes.configuration 里的设置项（设置页据此生成 UI）。</summary>
        public List<VsCodeSettingDefinition> Settings { get; private set; }
        /// <summary>contributes.views 里的视图（活动栏/面板）。</summary>
        public List<VsCodeViewContribution> Views { get; private set; }
        /// <summary>contributes.viewsContainers 里的容器（活动栏图标就是它）。</summary>
        public List<VsCodeViewContainer> Containers { get; private set; }
        /// <summary>命令 id → 显示标题（contributes.commands.title）。</summary>
        public Dictionary<string, string> CommandTitles { get; private set; }
        /// <summary>扩展自带的本地化表（package.nls*.json），用来展开 "%key%" 占位。</summary>
        public Dictionary<string, string> Nls { get; set; }
        public bool HasJavaScriptMain { get; set; }
        public string Error { get; set; }

        public VsCodeExtension()
        {
            Languages = new List<string>();
            Commands = new List<string>();
            Snippets = new List<VsCodeSnippet>();
            Themes = new List<VsCodeTheme>();
            Grammars = new List<VsCodeGrammar>();
            Settings = new List<VsCodeSettingDefinition>();
            Views = new List<VsCodeViewContribution>();
            Containers = new List<VsCodeViewContainer>();
            CommandTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Nls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>扩展声明了某种语言的语法/片段（用于状态栏与能力提示）。</summary>
        public string Describe()
        {
            var parts = new List<string>();
            if (Languages.Count > 0) parts.Add("语言 " + Languages.Count);
            if (Grammars.Count > 0) parts.Add("语法 " + Grammars.Count);
            if (Snippets.Count > 0) parts.Add("片段 " + Snippets.Count);
            if (Themes.Count > 0) parts.Add("主题 " + Themes.Count);
            if (Commands.Count > 0) parts.Add("命令 " + Commands.Count);
            if (Settings.Count > 0) parts.Add("设置 " + Settings.Count);
            if (Views.Count > 0) parts.Add("视图 " + Views.Count);
            return parts.Count == 0 ? "无可加载贡献" : string.Join("，", parts);
        }

        public override string ToString()
        {
            return DisplayName + "  (" + Id + " " + Version + ")";
        }
    }

    /// <summary>
    /// VS Code 扩展兼容层。
    ///
    /// 能做的（真实生效）：
    ///   · contributes.themes   → 主题进"视图 → 主题"，可选中即生效（VS Code 主题 JSON 原样解析）
    ///   · contributes.snippets → 片段进 LISP/C#/XAML 补全与"代码片段"选择器
    ///   · contributes.languages→ 扩展名 → 语言 ID，状态栏与高亮选择用它
    ///   · contributes.grammars → TextMate 语法转成 AvalonEdit 高亮（match / begin-end）
    ///   · contributes.commands → 注册到命令面板（可见、可搜；需要 JS 运行时的会明确提示）
    ///
    /// 不能做的：扩展的 main（JS）不会执行 —— 本 IDE 没有 Node 运行时，
    /// 依赖 vscode API 的命令会显示"需要 VS Code 运行时"。
    /// </summary>
    public sealed class VsCodeExtensionHost
    {
        private readonly List<VsCodeExtension> _extensions = new List<VsCodeExtension>();
        private readonly List<VsCodeExtension> _disabled = new List<VsCodeExtension>();
        private readonly ExtensionSettings _settings = ExtensionSettings.Load();
        private readonly Dictionary<string, IHighlightingDefinition> _grammarCache =
            new Dictionary<string, IHighlightingDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _extensionToLanguage =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IList<VsCodeExtension> Extensions
        {
            get { return _extensions; }
        }

        /// <summary>被用户禁用的扩展（扫描到了但不加载：语法/片段/主题/命令都不生效）。</summary>
        public IList<VsCodeExtension> DisabledExtensions
        {
            get { return _disabled; }
        }

        /// <summary>启用/禁用状态（由扩展管理窗口读写）。</summary>
        public ExtensionSettings Settings
        {
            get { return _settings; }
        }

        /// <summary>把磁盘上的禁用表重新读进来（用户在窗口里改完调一次再 Load）。</summary>
        public void ReloadSettings()
        {
            ExtensionSettings fresh = ExtensionSettings.Load();
            _settings.Disabled.Clear();
            _settings.Disabled.AddRange(fresh.Disabled);
        }

        public IEnumerable<VsCodeSnippet> AllSnippets
        {
            get { return _extensions.SelectMany(e => e.Snippets); }
        }

        public IEnumerable<VsCodeTheme> AllThemes
        {
            get { return _extensions.SelectMany(e => e.Themes); }
        }

        /// <summary>语法转换失败记录（诊断用：扩展面板/自测可显示"为什么某个语法没生效"）。</summary>
        public IList<string> GrammarErrors
        {
            get { return _grammarErrors; }
        }
        private readonly List<string> _grammarErrors = new List<string>();

        /// <summary>扩展根目录：IDE 旁的 extensions\ 与用户 ~/.vscode/extensions（只读复用）。</summary>
        public static List<string> DefaultRoots()
        {
            var roots = new List<string>();
            try
            {
                string ideDir = Path.GetDirectoryName(typeof(VsCodeExtensionHost).Assembly.Location);
                if (!string.IsNullOrEmpty(ideDir))
                {
                    roots.Add(Path.Combine(ideDir, "extensions"));
                }
            }
            catch
            {
                // 取宿主目录失败时只扫用户目录
            }
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    roots.Add(Path.Combine(profile, ".vscode", "extensions"));
                }
            }
            catch
            {
                // 忽略
            }
            return roots;
        }

        /// <summary>
        /// 扫描并加载。themeRoots 由 ThemeManager 提供，用于把扩展主题注册进去。
        /// </summary>
        public void Load(IEnumerable<string> roots, ThemeManager themes)
        {
            _extensions.Clear();
            _extensionToLanguage.Clear();
            _grammarCache.Clear();
            _disabled.Clear();

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                {
                    continue;
                }
                IEnumerable<string> dirs;
                try
                {
                    dirs = Directory.GetDirectories(root);
                }
                catch
                {
                    continue;
                }
                foreach (string dir in dirs)
                {
                    string manifest = Path.Combine(dir, "package.json");
                    if (!File.Exists(manifest))
                    {
                        continue;
                    }
                    VsCodeExtension extension = LoadOne(dir, manifest);
                    if (extension != null)
                    {
                        // 用户禁用的扩展照样扫描出来（管理窗口要能看到、能再打开），
                        // 但不进 _extensions —— 语法/片段/主题/命令都不会被用到。
                        if (_settings.IsDisabled(extension.Id, extension.Version))
                        {
                            _disabled.Add(extension);
                            continue;
                        }
                        _extensions.Add(extension);
                    }
                }
            }

            // 主题统一注册（扩展自带的 VS Code 主题可直接选用）
            if (themes != null)
            {
                foreach (VsCodeTheme theme in AllThemes)
                {
                    themes.Register(theme);
                }
            }

            RegisterCommands();
        }

        private VsCodeExtension LoadOne(string dir, string manifestPath)
        {
            var extension = new VsCodeExtension { Directory = dir };
            try
            {
                string json = TextMateConverter.StripComments(File.ReadAllText(manifestPath));
                using (JsonDocument doc = JsonDocument.Parse(json))
                {
                    JsonElement root = doc.RootElement;
                    extension.Id = ReadString(root, "name") ?? Path.GetFileName(dir);
                    extension.DisplayName = ReadString(root, "displayName") ?? extension.Id;
                    extension.Version = ReadString(root, "version") ?? "0.0.0";
                    extension.Publisher = ReadString(root, "publisher");
                    extension.HasJavaScriptMain = root.TryGetProperty("main", out _);

                    JsonElement contributes;
                    if (!root.TryGetProperty("contributes", out contributes)
                        || contributes.ValueKind != JsonValueKind.Object)
                    {
                        return extension;
                    }

                    // 扩展的 displayName / 设置标题常用 "%key%" 占位，真正文字在 package.nls*.json 里。
                    // 不解析的话设置页只会显示 "autolispext.configuration.maxlinechars.desc%"，等于没说明。
                    extension.Nls = LoadNls(dir);
                    extension.DisplayName = ResolveText(extension.DisplayName, extension.Nls);

                    LoadLanguages(contributes, extension, dir);
                    LoadGrammars(contributes, extension, dir);
                    LoadSnippets(contributes, extension, dir);
                    LoadThemes(contributes, extension, dir);
                    LoadCommands(contributes, extension);
                    LoadConfiguration(contributes, extension);
                    LoadViews(contributes, extension);
                }
            }
            catch (Exception ex)
            {
                extension.Error = ex.Message;
            }
            return extension;
        }

        /// <summary>
        /// 读扩展的本地化表：package.nls.json（默认）+ package.nls.&lt;语言&gt;.json（覆盖）。
        /// VS Code 里 "displayName": "%ext.displayName%" 这种写法就靠它翻译。
        /// 语言按 UI 区域依次试 zh-cn / zh-hans / zh / en。
        /// </summary>
        private static Dictionary<string, string> LoadNls(string dir)
        {
            var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var files = new List<string> { Path.Combine(dir, "package.nls.json") };
            string[] locales = { "zh-cn", "zh-hans", "zh", "en" };
            foreach (string locale in locales)
            {
                files.Add(Path.Combine(dir, "package.nls." + locale + ".json"));
            }
            foreach (string file in files)
            {
                try
                {
                    if (!File.Exists(file))
                    {
                        continue;
                    }
                    using (JsonDocument doc = JsonDocument.Parse(
                        TextMateConverter.StripComments(File.ReadAllText(file))))
                    {
                        if (doc.RootElement.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }
                        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
                        {
                            if (property.Value.ValueKind == JsonValueKind.String)
                            {
                                table[property.Name] = property.Value.GetString() ?? string.Empty;
                            }
                        }
                    }
                }
                catch
                {
                    // 单个 nls 文件坏了只影响文字显示，不该让整个扩展加载失败
                }
            }
            return table;
        }

        /// <summary>把 "%key%" 换成 nls 里的文字；查不到就原样返回（至少能看到 key）。</summary>
        private static string ResolveText(string raw, Dictionary<string, string> nls)
        {
            if (string.IsNullOrEmpty(raw) || nls == null || nls.Count == 0 || raw.IndexOf('%') < 0)
            {
                return raw;
            }
            string text = raw;
            int guard = 0;
            while (guard++ < 10)
            {
                int start = text.IndexOf('%');
                if (start < 0)
                {
                    break;
                }
                int end = text.IndexOf('%', start + 1);
                if (end < 0)
                {
                    break;
                }
                string key = text.Substring(start + 1, end - start - 1);
                string value;
                if (!nls.TryGetValue(key, out value))
                {
                    break;
                }
                text = text.Substring(0, start) + value + text.Substring(end + 1);
            }
            return text;
        }

        private void LoadLanguages(JsonElement contributes, VsCodeExtension extension, string dir)
        {
            JsonElement languages;
            if (!contributes.TryGetProperty("languages", out languages) || languages.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement language in languages.EnumerateArray())
            {
                string id = ReadString(language, "id");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }
                extension.Languages.Add(id);
                JsonElement extensions;
                if (language.TryGetProperty("extensions", out extensions) && extensions.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in extensions.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }
                        string ext = (item.GetString() ?? string.Empty).Trim();
                        if (ext.Length > 0 && !_extensionToLanguage.ContainsKey(ext))
                        {
                            _extensionToLanguage[ext] = id;
                        }
                    }
                }
            }
        }

        private void LoadGrammars(JsonElement contributes, VsCodeExtension extension, string dir)
        {
            JsonElement grammars;
            if (!contributes.TryGetProperty("grammars", out grammars) || grammars.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement grammar in grammars.EnumerateArray())
            {
                string path = ReadString(grammar, "path");
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }
                string full = Path.Combine(dir, path.Replace('/', '\\'));
                if (File.Exists(full))
                {
                    extension.Grammars.Add(new VsCodeGrammar
                    {
                        Language = ReadString(grammar, "language"),
                        ScopeName = ReadString(grammar, "scopeName"),
                        Path = full
                    });
                }
            }
        }

        private void LoadSnippets(JsonElement contributes, VsCodeExtension extension, string dir)
        {
            JsonElement snippets;
            if (!contributes.TryGetProperty("snippets", out snippets) || snippets.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement entry in snippets.EnumerateArray())
            {
                string language = ReadString(entry, "language");
                string path = ReadString(entry, "path");
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }
                string full = Path.Combine(dir, path.Replace('/', '\\'));
                if (!File.Exists(full))
                {
                    continue;
                }
                try
                {
                    string json = TextMateConverter.StripComments(File.ReadAllText(full));
                    using (JsonDocument doc = JsonDocument.Parse(json))
                    {
                        foreach (JsonProperty property in doc.RootElement.EnumerateObject())
                        {
                            string body = ReadSnippetBody(property.Value);
                            if (string.IsNullOrEmpty(body))
                            {
                                continue;
                            }
                            var snippet = new VsCodeSnippet
                            {
                                Prefix = property.Name,
                                Body = body,
                                Description = ReadString(property.Value, "description") ?? property.Name,
                                Language = language,
                                Source = extension.Id
                            };
                            string prefixElement = ReadString(property.Value, "prefix");
                            if (!string.IsNullOrEmpty(prefixElement))
                            {
                                snippet.Prefix = prefixElement;
                            }
                            else
                            {
                                JsonElement prefixJson;
                                if (property.Value.TryGetProperty("prefix", out prefixJson)
                                    && prefixJson.ValueKind == JsonValueKind.Array && prefixJson.GetArrayLength() > 0)
                                {
                                    snippet.Prefix = prefixJson[0].GetString();
                                }
                            }
                            extension.Snippets.Add(snippet);
                        }
                    }
                }
                catch (Exception ex)
                {
                    extension.Error = "片段解析失败: " + ex.Message;
                }
            }
        }

        private void LoadThemes(JsonElement contributes, VsCodeExtension extension, string dir)
        {
            JsonElement themes;
            if (!contributes.TryGetProperty("themes", out themes) || themes.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement entry in themes.EnumerateArray())
            {
                string path = ReadString(entry, "path");
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }
                string full = Path.Combine(dir, path.Replace('/', '\\'));
                if (!File.Exists(full))
                {
                    continue;
                }
                try
                {
                    VsCodeTheme theme = VsCodeTheme.Load(full);
                    string label = ReadString(entry, "label");
                    if (!string.IsNullOrEmpty(label))
                    {
                        theme.Name = label;
                    }
                    extension.Themes.Add(theme);
                }
                catch
                {
                    // 单个主题坏了不影响扩展其它能力
                }
            }
        }

        private void LoadCommands(JsonElement contributes, VsCodeExtension extension)
        {
            JsonElement commands;
            if (!contributes.TryGetProperty("commands", out commands) || commands.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement command in commands.EnumerateArray())
            {
                string id = ReadString(command, "command");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }
                extension.Commands.Add(id);
                string title = ResolveText(ReadString(command, "title"), extension.Nls);
                if (!string.IsNullOrEmpty(title))
                {
                    extension.CommandTitles[id] = title;
                }
            }
        }

        /// <summary>
        /// 解析 contributes.configuration → 设置项定义。
        ///
        /// VS Code 允许两种写法：一个对象 {title, properties}，或者这种对象的数组。
        /// 属性里的默认值可能是任意 JSON 类型，这里统一转成字符串存（boolean 用 true/false，
        /// 数组用逗号分隔），设置页按 Type 再解释回去。
        /// </summary>
        private void LoadConfiguration(JsonElement contributes, VsCodeExtension extension)
        {
            JsonElement configuration;
            if (!contributes.TryGetProperty("configuration", out configuration))
            {
                return;
            }
            try
            {
                if (configuration.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in configuration.EnumerateArray())
                    {
                        LoadConfigurationObject(item, extension);
                    }
                }
                else if (configuration.ValueKind == JsonValueKind.Object)
                {
                    LoadConfigurationObject(configuration, extension);
                }
            }
            catch (Exception ex)
            {
                extension.Error = (extension.Error == null ? string.Empty : extension.Error + "；")
                    + "配置解析失败: " + ex.Message;
            }
        }

        private static void LoadConfigurationObject(JsonElement node, VsCodeExtension extension)
        {
            JsonElement properties;
            if (!node.TryGetProperty("properties", out properties) || properties.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            foreach (JsonProperty property in properties.EnumerateObject())
            {
                var definition = new VsCodeSettingDefinition
                {
                    Key = property.Name,
                    ExtensionId = extension.Id,
                    Title = ResolveText(ReadString(property.Value, "title"), extension.Nls),
                    Description = ResolveText(ReadString(property.Value, "description"), extension.Nls)
                };
                if (string.IsNullOrEmpty(definition.Description))
                {
                    definition.Description = ResolveText(ReadString(property.Value, "markdownDescription"), extension.Nls);
                }
                string type = ReadString(property.Value, "type");
                if (!string.IsNullOrEmpty(type))
                {
                    definition.Type = type;
                }
                JsonElement enumValues;
                if (property.Value.TryGetProperty("enum", out enumValues) && enumValues.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in enumValues.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            definition.EnumValues.Add(item.GetString());
                        }
                        else
                        {
                            definition.EnumValues.Add(item.ToString());
                        }
                    }
                }
                else
                {
                    // 有些扩展写成 enumDescriptions + items.enum，退一步也认
                    JsonElement items;
                    if (property.Value.TryGetProperty("items", out items)
                        && items.ValueKind == JsonValueKind.Object
                        && items.TryGetProperty("enum", out enumValues)
                        && enumValues.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in enumValues.EnumerateArray())
                        {
                            definition.EnumValues.Add(item.ValueKind == JsonValueKind.String
                                ? item.GetString() : item.ToString());
                        }
                    }
                }
                JsonElement defaultValue;
                if (property.Value.TryGetProperty("default", out defaultValue))
                {
                    definition.DefaultValue = JsonValueToText(defaultValue);
                }
                extension.Settings.Add(definition);
            }
        }

        /// <summary>把 JSON 值转成设置页能直接放进输入框的文本。</summary>
        private static string JsonValueToText(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    return value.GetString() ?? string.Empty;
                case JsonValueKind.True:
                    return "true";
                case JsonValueKind.False:
                    return "false";
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return string.Empty;
                case JsonValueKind.Array:
                    {
                        var parts = new List<string>();
                        foreach (JsonElement item in value.EnumerateArray())
                        {
                            parts.Add(item.ValueKind == JsonValueKind.String ? (item.GetString() ?? string.Empty) : item.ToString());
                        }
                        return string.Join(", ", parts.ToArray());
                    }
                default:
                    return value.ToString();
            }
        }

        /// <summary>解析 contributes.viewsContainers + contributes.views（活动栏/面板里的条目）。</summary>
        private void LoadViews(JsonElement contributes, VsCodeExtension extension)
        {
            var containers = new Dictionary<string, VsCodeViewContainer>(StringComparer.OrdinalIgnoreCase);
            JsonElement containersNode;
            if (contributes.TryGetProperty("viewsContainers", out containersNode)
                && containersNode.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty group in containersNode.EnumerateObject())
                {
                    if (group.Value.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }
                    foreach (JsonElement container in group.Value.EnumerateArray())
                    {
                        string id = ReadString(container, "id");
                        if (string.IsNullOrEmpty(id))
                        {
                            continue;
                        }
                        string title = ResolveText(ReadString(container, "title"), extension.Nls);
                        string icon = ReadString(container, "icon");
                        string iconPath = null;
                        // icon 可以是图片路径，也可以是 "$(codicon-id)" 这种图标字体引用
                        if (!string.IsNullOrEmpty(icon) && !icon.StartsWith("$(", StringComparison.Ordinal))
                        {
                            try
                            {
                                string candidate = Path.GetFullPath(Path.Combine(extension.Directory, icon));
                                if (File.Exists(candidate))
                                {
                                    iconPath = candidate;
                                }
                            }
                            catch
                            {
                            }
                        }
                        containers[id] = new VsCodeViewContainer
                        {
                            Id = id,
                            Title = string.IsNullOrEmpty(title) ? id : title,
                            Kind = group.Name,
                            IconPath = iconPath,
                            ExtensionId = extension.Id,
                            ExtensionName = extension.DisplayName
                        };
                    }
                }
            }

            JsonElement views;
            if (contributes.TryGetProperty("views", out views) && views.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty group in views.EnumerateObject())
                {
                    if (group.Value.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }
                    VsCodeViewContainer container;
                    containers.TryGetValue(group.Name, out container);
                    foreach (JsonElement view in group.Value.EnumerateArray())
                    {
                        string id = ReadString(view, "id");
                        if (string.IsNullOrEmpty(id))
                        {
                            continue;
                        }
                        var contribution = new VsCodeViewContribution
                        {
                            Id = id,
                            Name = ResolveText(ReadString(view, "name"), extension.Nls) ?? id,
                            ContainerId = group.Name,
                            ContainerTitle = container != null ? container.Title : group.Name
                        };
                        extension.Views.Add(contribution);
                        if (container != null)
                        {
                            container.Views.Add(contribution);
                        }
                    }
                }
            }
            extension.Containers.AddRange(containers.Values);
        }

        /// <summary>把扩展命令注册进命令面板。没有 JS 运行时的明确提示，避免"点了没反应"。</summary>
        private void RegisterCommands()
        {
            foreach (VsCodeExtension extension in _extensions)
            {
                foreach (string commandId in extension.Commands)
                {
                    string id = "vscode:" + commandId;
                    // 命令面板显示扩展声明的标题（已过 nls），只显示 id 的话一堆 autolispext.xxx 没法认
                    string declaredTitle;
                    string title = extension.CommandTitles.TryGetValue(commandId, out declaredTitle)
                        && !string.IsNullOrEmpty(declaredTitle)
                        ? declaredTitle + "（" + extension.DisplayName + "）"
                        : commandId;
                    string source = "vscode:" + extension.Id;
                    var captured = commandId;
                    var ext = extension;
                    CommandRegistry.Instance.Register(new IdeCommand(
                        id, title, "扩展命令", null,
                        () => ShowUnsupported(ext, captured),
                        null, source));
                }
            }
        }

        private static void ShowUnsupported(VsCodeExtension extension, string commandId)
        {
            System.Windows.MessageBox.Show(
                "扩展命令：" + commandId + "\n来自扩展：" + extension.DisplayName + " (" + extension.Id + ")\n\n" +
                "该扩展的界面命令由 VS Code 的 Node 运行时执行，本 IDE 无法直接运行 main.js。\n" +
                "可用的部分是：扩展声明的主题、代码片段、语法高亮与语言注册。",
                "扩展命令", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------

        /// <summary>按文件扩展名找扩展声明的语言 ID（没有返回 null）。</summary>
        public string LanguageForExtension(string fileExtension)
        {
            if (string.IsNullOrEmpty(fileExtension))
            {
                return null;
            }
            string key = fileExtension.StartsWith(".", StringComparison.Ordinal) ? fileExtension : "." + fileExtension;
            string language;
            return _extensionToLanguage.TryGetValue(key, out language) ? language : null;
        }

        /// <summary>
        /// 用扩展里的 TextMate 语法为该文件造一个高亮定义（缓存）。
        /// 找的是"语言 ID 匹配"的语法；找不到返回 null，由内置高亮接管。
        /// </summary>
        public IHighlightingDefinition GetGrammarHighlighting(string fileExtension, string languageId,
            Func<string, string> scopeColor)
        {
            if (string.IsNullOrEmpty(fileExtension))
            {
                return null;
            }
            string cacheKey = fileExtension.ToLowerInvariant();
            IHighlightingDefinition cached;
            if (_grammarCache.TryGetValue(cacheKey, out cached))
            {
                return cached;
            }
            foreach (VsCodeExtension extension in _extensions)
            {
                foreach (VsCodeGrammar grammar in extension.Grammars)
                {
                    // 语言 ID 对不上就跳过；扩展没写 language 时才按"第一个语法"兜底
                    if (!string.IsNullOrEmpty(languageId) && !string.IsNullOrEmpty(grammar.Language)
                        && !string.Equals(grammar.Language, languageId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    try
                    {
                        IHighlightingDefinition definition =
                            TextMateConverter.Convert(grammar.Path, new[] { fileExtension }, scopeColor);
                        if (definition != null)
                        {
                            _grammarCache[cacheKey] = definition;
                            return definition;
                        }
                    }
                    catch (Exception ex)
                    {
                        // 语法转换失败退回内置高亮；记录原因便于排查
                        _grammarErrors.Add(Path.GetFileName(grammar.Path) + ": " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            _grammarCache[cacheKey] = null;
            return null;
        }

        /// <summary>清除语法缓存（重新加载扩展/切换主题后调用）。</summary>
        public void InvalidateGrammars()
        {
            _grammarCache.Clear();
        }

        private static string ReadSnippetBody(JsonElement element)
        {
            JsonElement body;
            if (!element.TryGetProperty("body", out body))
            {
                return null;
            }
            if (body.ValueKind == JsonValueKind.String)
            {
                return body.GetString();
            }
            if (body.ValueKind == JsonValueKind.Array)
            {
                return string.Join("\n", body.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()));
            }
            return null;
        }

        private static string ReadString(JsonElement element, string name)
        {
            JsonElement value;
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            return null;
        }
    }
}
