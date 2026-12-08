using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  316. Extension Host 扩展宿主 — 参考: workbench/services/extensions
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionManifest_Old19
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string MainPath { get; set; }
        public string ExtensionPath { get; set; }
        public List<string> Categories { get; set; } = new List<string>();
        public bool Enabled { get; set; } = true;
    }

    public enum ExtensionState { Uninstalled, Installed, Activated, Disabled, Error }

    public sealed class ExtensionInfo
    {
        public ExtensionManifest_Old19 Manifest { get; set; }
        public ExtensionState State { get; set; } = ExtensionState.Uninstalled;
        public string Error { get; set; }
        public DateTime InstalledAt { get; set; }
    }

    public sealed class ExtensionHost
    {
        private static readonly Lazy<ExtensionHost> _instance = new Lazy<ExtensionHost>(() => new ExtensionHost());
        public static ExtensionHost Instance => _instance.Value;
        private readonly List<ExtensionInfo> _extensions = new List<ExtensionInfo>();
        public Action<ExtensionInfo> OnExtensionActivated { get; set; }
        public Action<string> OnOutput { get; set; }
        private ExtensionHost() { }

        public List<ExtensionInfo> GetExtensions() => _extensions.ToList();
        public ExtensionInfo GetExtension(string id) => _extensions.FirstOrDefault(e => (e.Manifest.Publisher + "." + e.Manifest.Name) == id);

        public void Install(ExtensionManifest_Old19 manifest)
        {
            var info = new ExtensionInfo { Manifest = manifest, State = ExtensionState.Installed, InstalledAt = DateTime.Now };
            _extensions.Add(info);
            OnOutput?.Invoke("扩展已安装: " + manifest.DisplayName + "\n");
        }

        public void Uninstall(string id) { var info = GetExtension(id); if (info != null) { _extensions.Remove(info); OnOutput?.Invoke("扩展已卸载: " + id + "\n"); } }

        public void Activate(string id)
        {
            var info = GetExtension(id);
            if (info == null || info.State == ExtensionState.Activated) return;
            info.State = ExtensionState.Activated;
            OnExtensionActivated?.Invoke(info);
            OnOutput?.Invoke("扩展已激活: " + info.Manifest.DisplayName + "\n");
        }

        public void Deactivate(string id)
        {
            var info = GetExtension(id);
            if (info == null || info.State != ExtensionState.Activated) return;
            info.State = ExtensionState.Installed;
            OnOutput?.Invoke("扩展已停用: " + id + "\n");
        }

        public void ScanExtensions(string extensionsDir)
        {
            try
            {
                if (!Directory.Exists(extensionsDir)) return;
                foreach (var dir in Directory.GetDirectories(extensionsDir))
                {
                    var packageJson = Path.Combine(dir, "package.json");
                    if (!File.Exists(packageJson)) continue;
                    var manifest = ParsePackageJson(File.ReadAllText(packageJson));
                    manifest.ExtensionPath = dir;
                    if (GetExtension(manifest.Publisher + "." + manifest.Name) == null) Install(manifest);
                }
                OnOutput?.Invoke("扫描扩展完成: " + _extensions.Count + " 个已安装\n");
            }
            catch (Exception ex) { OnOutput?.Invoke("扫描扩展失败: " + ex.Message + "\n"); }
        }

        private static ExtensionManifest_Old19 ParsePackageJson(string json)
        {
            var m = new ExtensionManifest_Old19();
            m.Name = Regex.Match(json, @"""name""\s*:\s*""([^""]+)""").Groups[1].Value;
            m.Publisher = Regex.Match(json, @"""publisher""\s*:\s*""([^""]+)""").Groups[1].Value;
            m.Version = Regex.Match(json, @"""version""\s*:\s*""([^""]+)""").Groups[1].Value;
            m.DisplayName = Regex.Match(json, @"""displayName""\s*:\s*""([^""]+)""").Groups[1].Value;
            m.Description = Regex.Match(json, @"""description""\s*:\s*""([^""]+)""").Groups[1].Value;
            m.MainPath = Regex.Match(json, @"""main""\s*:\s*""([^""]+)""").Groups[1].Value;
            if (string.IsNullOrEmpty(m.DisplayName)) m.DisplayName = m.Name;
            return m;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  317. Extension Service 扩展服务 — 参考: workbench/services/extensions
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionService
    {
        private static readonly Lazy<ExtensionService> _instance = new Lazy<ExtensionService>(() => new ExtensionService());
        public static ExtensionService Instance => _instance.Value;
        private ExtensionService() { }

        public List<ExtensionInfo> GetInstalled() => ExtensionHost.Instance.GetExtensions();
        public List<ExtensionInfo> GetActive() => ExtensionHost.Instance.GetExtensions().Where(e => e.State == ExtensionState.Activated).ToList();
        public void Activate(string id) => ExtensionHost.Instance.Activate(id);
        public void Deactivate(string id) => ExtensionHost.Instance.Deactivate(id);
        public void Install(ExtensionManifest_Old19 manifest) => ExtensionHost.Instance.Install(manifest);
        public void Uninstall(string id) => ExtensionHost.Instance.Uninstall(id);
        public void EnableAll() { foreach (var e in ExtensionHost.Instance.GetExtensions().Where(e => e.State == ExtensionState.Disabled)) { e.State = ExtensionState.Installed; e.Manifest.Enabled = true; } }
        public void DisableAll() { foreach (var e in ExtensionHost.Instance.GetExtensions().Where(e => e.State == ExtensionState.Installed)) { e.State = ExtensionState.Disabled; e.Manifest.Enabled = false; } }
        public string GetExtensionId(string publisher, string name) => publisher + "." + name;
    }

    // ════════════════════════════════════════════════════════════════
    //  318. Extension Gallery 扩展商店 — 参考: extensionGalleryService
    // ════════════════════════════════════════════════════════════════

    public sealed class GalleryExtension
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Version { get; set; }
        public int InstallCount { get; set; }
        public double Rating { get; set; }
        public List<string> Categories { get; set; } = new List<string>();
    }

    public sealed class ExtensionGalleryService
    {
        private static readonly Lazy<ExtensionGalleryService> _instance = new Lazy<ExtensionGalleryService>(() => new ExtensionGalleryService());
        public static ExtensionGalleryService Instance => _instance.Value;
        private readonly List<GalleryExtension> _gallery = new List<GalleryExtension>();
        private ExtensionGalleryService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _gallery.Add(new GalleryExtension { Id = "ms-dotnettools.csharp", Name = "csharp", Publisher = "ms-dotnettools", DisplayName = "C# Dev Kit", Description = "C# 开发工具包", Version = "1.0.0", InstallCount = 5000000, Rating = 4.5, Categories = new List<string> { "Programming Languages" } });
            _gallery.Add(new GalleryExtension { Id = "ms-python.python", Name = "python", Publisher = "ms-python", DisplayName = "Python", Description = "Python 语言支持", Version = "1.0.0", InstallCount = 80000000, Rating = 4.5, Categories = new List<string> { "Programming Languages" } });
            _gallery.Add(new GalleryExtension { Id = "ms-vscode.git", Name = "git", Publisher = "ms-vscode", DisplayName = "Git Integration", Description = "Git 版本控制集成", Version = "1.0.0", InstallCount = 100000000, Rating = 4.8, Categories = new List<string> { "SCM Providers" } });
            _gallery.Add(new GalleryExtension { Id = "github.copilot", Name = "copilot", Publisher = "github", DisplayName = "GitHub Copilot", Description = "AI 代码助手", Version = "1.0.0", InstallCount = 5000000, Rating = 4.3, Categories = new List<string> { "AI" } });
            _gallery.Add(new GalleryExtension { Id = "ms-vscode.debug", Name = "debug", Publisher = "ms-vscode", DisplayName = "Debug Tools", Description = "调试工具集", Version = "1.0.0", InstallCount = 2000000, Rating = 4.6, Categories = new List<string> { "Debuggers" } });
        }

        public List<GalleryExtension> Search(string query)
        {
            if (string.IsNullOrEmpty(query)) return _gallery.ToList();
            return _gallery.Where(e => e.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || e.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || e.Categories.Any(c => c.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        }

        public void Install(string id)
        {
            var ext = _gallery.FirstOrDefault(e => e.Id == id);
            if (ext == null) { NotificationService.Instance.Info("扩展未找到: " + id); return; }
            var manifest = new ExtensionManifest_Old19 { Name = ext.Name, Publisher = ext.Publisher, Version = ext.Version, DisplayName = ext.DisplayName, Description = ext.Description };
            ExtensionHost.Instance.Install(manifest);
        }
    }

    public sealed class ExtensionGalleryWindow : Window
    {
        private readonly TextBox _search;
        private readonly ListView _list;

        public ExtensionGalleryWindow()
        {
            Title = "扩展商店"; Width = 800; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            _search = new TextBox { FontSize = 14, Padding = new Thickness(6) }; IdeTheme.Bind(_search, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_search);
            _search.TextChanged += (s, e) => Refresh();
            DockPanel.SetDock(_search, Dock.Top); panel.Children.Add(_search);
            var gridView = new GridView();
            gridView.Columns.Add(new GridViewColumn { Header = "扩展", Width = 200, DisplayMemberBinding = new System.Windows.Data.Binding("DisplayName") });
            gridView.Columns.Add(new GridViewColumn { Header = "发布者", Width = 120, DisplayMemberBinding = new System.Windows.Data.Binding("Publisher") });
            gridView.Columns.Add(new GridViewColumn { Header = "安装量", Width = 80, DisplayMemberBinding = new System.Windows.Data.Binding("InstallCount") });
            gridView.Columns.Add(new GridViewColumn { Header = "评分", Width = 50, DisplayMemberBinding = new System.Windows.Data.Binding("Rating") });
            gridView.Columns.Add(new GridViewColumn { Header = "描述", Width = 250, DisplayMemberBinding = new System.Windows.Data.Binding("Description") });
            _list = new ListView { FontSize = 12, View = gridView }; IdeTheme.Bind(_list, ListView.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedItem is GalleryExtension ext) ExtensionGalleryService.Instance.Install(ext.Id); };
            panel.Children.Add(_list); Content = panel;
            Refresh();
        }

        private void Refresh() { _list.ItemsSource = ExtensionGalleryService.Instance.Search(_search.Text); }
    }

    // ════════════════════════════════════════════════════════════════
    //  319. Merge Conflict Resolver 合并冲突解决器 — 参考: extensions/merge-conflict
    // ════════════════════════════════════════════════════════════════

    public sealed class MergeConflict_Old19
    {
        public int StartLine { get; set; }
        public int SeparatorLine { get; set; }
        public int EndLine { get; set; }
        public string CurrentContent { get; set; }
        public string IncomingContent { get; set; }
    }

    public sealed class MergeConflictResolver
    {
        private static readonly Regex ConflictRegex = new Regex(@"^<{7}.*\n([\s\S]*?)\n={7}\n([\s\S]*?)\n>{7}", RegexOptions.Multiline);

        public static List<MergeConflict_Old19> Detect(string content)
        {
            var conflicts = new List<MergeConflict_Old19>();
            foreach (Match m in ConflictRegex.Matches(content))
                conflicts.Add(new MergeConflict_Old19 { StartLine = GetLine(content, m.Index), SeparatorLine = GetLine(content, m.Index + m.Groups[1].Length + 8), EndLine = GetLine(content, m.Index + m.Length), CurrentContent = m.Groups[1].Value, IncomingContent = m.Groups[2].Value });
            return conflicts;
        }

        public static string AcceptCurrent(string content) => ConflictRegex.Replace(content, m => m.Groups[1].Value);
        public static string AcceptIncoming(string content) => ConflictRegex.Replace(content, m => m.Groups[2].Value);
        public static string AcceptBoth(string content) => ConflictRegex.Replace(content, m => m.Groups[1].Value + "\n" + m.Groups[2].Value);
        private static int GetLine(string text, int offset) { int line = 1; for (int i = 0; i < offset && i < text.Length; i++) if (text[i] == '\n') line++; return line; }
    }

    // ════════════════════════════════════════════════════════════════
    //  320. Language Configuration Service 语言配置服务
    //     参考: extensions/*/language-configuration.json
    // ════════════════════════════════════════════════════════════════

    public sealed class LanguageConfiguration
    {
        public string LanguageId { get; set; }
        public List<string> Comments { get; set; } = new List<string>();
        public List<(char open, char close)> Brackets { get; set; } = new List<(char, char)>();
    }

    public sealed class LanguageConfigurationService
    {
        private static readonly Lazy<LanguageConfigurationService> _instance = new Lazy<LanguageConfigurationService>(() => new LanguageConfigurationService());
        public static LanguageConfigurationService Instance => _instance.Value;
        private readonly Dictionary<string, LanguageConfiguration> _configs = new Dictionary<string, LanguageConfiguration>(StringComparer.OrdinalIgnoreCase);
        private LanguageConfigurationService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _configs["csharp"] = new LanguageConfiguration { LanguageId = "csharp", Comments = new List<string> { "//", "/*", "*/" }, Brackets = new List<(char, char)> { ('(', ')'), ('{', '}'), ('[', ']') } };
            _configs["lisp"] = new LanguageConfiguration { LanguageId = "lisp", Comments = new List<string> { ";", "#|", "|#" }, Brackets = new List<(char, char)> { ('(', ')'), ('[', ']') } };
            _configs["javascript"] = new LanguageConfiguration { LanguageId = "javascript", Comments = new List<string> { "//", "/*", "*/" }, Brackets = new List<(char, char)> { ('(', ')'), ('{', '}'), ('[', ']') } };
            _configs["python"] = new LanguageConfiguration { LanguageId = "python", Comments = new List<string> { "#" }, Brackets = new List<(char, char)> { ('(', ')'), ('{', '}'), ('[', ']') } };
            _configs["json"] = new LanguageConfiguration { LanguageId = "json", Comments = new List<string>(), Brackets = new List<(char, char)> { ('{', '}'), ('[', ']') } };
            _configs["html"] = new LanguageConfiguration { LanguageId = "html", Comments = new List<string> { "<!--", "-->" }, Brackets = new List<(char, char)> { ('<', '>') } };
            _configs["css"] = new LanguageConfiguration { LanguageId = "css", Comments = new List<string> { "/*", "*/" }, Brackets = new List<(char, char)> { ('{', '}') } };
            _configs["xml"] = new LanguageConfiguration { LanguageId = "xml", Comments = new List<string> { "<!--", "-->" }, Brackets = new List<(char, char)> { ('<', '>') } };
            _configs["go"] = new LanguageConfiguration { LanguageId = "go", Comments = new List<string> { "//", "/*", "*/" } };
            _configs["rust"] = new LanguageConfiguration { LanguageId = "rust", Comments = new List<string> { "//", "/*", "*/" }, Brackets = new List<(char, char)> { ('(', ')'), ('{', '}'), ('[', ']') } };
            _configs["java"] = new LanguageConfiguration { LanguageId = "java", Comments = new List<string> { "//", "/*", "*/" }, Brackets = new List<(char, char)> { ('(', ')'), ('{', '}'), ('[', ']') } };
            _configs["sql"] = new LanguageConfiguration { LanguageId = "sql", Comments = new List<string> { "--", "/*", "*/" } };
            _configs["markdown"] = new LanguageConfiguration { LanguageId = "markdown", Comments = new List<string> { "<!--", "-->" } };
            _configs["yaml"] = new LanguageConfiguration { LanguageId = "yaml", Comments = new List<string> { "#" } };
        }

        public LanguageConfiguration Get(string languageId) => _configs.TryGetValue(languageId ?? "", out var c) ? c : new LanguageConfiguration { LanguageId = languageId };
        public void Register(LanguageConfiguration config) { _configs[config.LanguageId] = config; }
        public List<string> GetLanguages() => _configs.Keys.ToList();
        public string GetCommentPrefix(string languageId) { var c = Get(languageId); return c.Comments.FirstOrDefault() ?? "//"; }
    }

    // ════════════════════════════════════════════════════════════════
    //  321. JSON Schema Validator JSON Schema 验证器
    //     参考: extensions/configuration-editing
    // ════════════════════════════════════════════════════════════════

    public sealed class SchemaValidationError
    {
        public int Line { get; set; }
        public string Message { get; set; }
        public string Severity { get; set; } = "error";
    }

    public sealed class JsonSchemaValidator
    {
        private static readonly Lazy<JsonSchemaValidator> _instance = new Lazy<JsonSchemaValidator>(() => new JsonSchemaValidator());
        public static JsonSchemaValidator Instance => _instance.Value;
        private readonly Dictionary<string, string> _schemas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private JsonSchemaValidator() { _schemas["launch.json"] = "debug"; _schemas["tasks.json"] = "tasks"; _schemas["settings.json"] = "settings"; }

        public List<SchemaValidationError> Validate(string jsonContent)
        {
            var errors = new List<SchemaValidationError>();
            int braces = 0; int brackets = 0; bool inString = false; bool escaped = false;
            for (int i = 0; i < jsonContent.Length; i++)
            {
                char c = jsonContent[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\' && inString) { escaped = true; continue; }
                if (c == '"') { inString = !inString; continue; }
                if (inString) continue;
                if (c == '{') braces++; else if (c == '}') braces--; else if (c == '[') brackets++; else if (c == ']') brackets--;
                if (braces < 0) errors.Add(new SchemaValidationError { Line = GetLine(jsonContent, i), Message = "意外的 '}'" });
                if (brackets < 0) errors.Add(new SchemaValidationError { Line = GetLine(jsonContent, i), Message = "意外的 ']'" });
            }
            if (braces > 0) errors.Add(new SchemaValidationError { Line = GetLine(jsonContent, jsonContent.Length), Message = "缺少 '}'" });
            if (brackets > 0) errors.Add(new SchemaValidationError { Line = GetLine(jsonContent, jsonContent.Length), Message = "缺少 ']'" });
            return errors;
        }

        private static int GetLine(string text, int offset) { int line = 1; for (int i = 0; i < offset && i < text.Length; i++) if (text[i] == '\n') line++; return line; }
        public void RegisterSchema(string fileName, string schemaType) { _schemas[fileName] = schemaType; }
    }

    // ════════════════════════════════════════════════════════════════
    //  322. References View 引用视图 — 参考: extensions/references-view
    // ════════════════════════════════════════════════════════════════

    public sealed class ReferenceItem
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string Preview { get; set; }
        public string SymbolName { get; set; }
    }

    public sealed class ReferencesViewPanel : UserControl
    {
        private readonly TreeView _tree;
        private readonly TextBlock _header;
        public Action<string, int, int> OnNavigate { get; set; }

        public ReferencesViewPanel()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            _header = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(_header);
            DockPanel.SetDock(_header, Dock.Top); panel.Children.Add(_header);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) => { if (_tree.SelectedItem is TreeViewItem item && item.Tag is ReferenceItem ri) OnNavigate?.Invoke(ri.FilePath, ri.Line, ri.Column); };
            panel.Children.Add(_tree); Content = panel;
        }

        public void ShowReferences(string symbolName, List<ReferenceItem> references)
        {
            _header.Text = string.Format("{0}: {1} 个引用", symbolName, references.Count);
            _tree.Items.Clear();
            foreach (var g in references.GroupBy(r => r.FilePath))
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(g.Key) + " (" + g.Count() + ")" };
                foreach (var r in g.OrderBy(r => r.Line))
                    fileItem.Items.Add(new TreeViewItem { Header = string.Format("行 {0}: {1}", r.Line, r.Preview?.Trim().Substring(0, Math.Min(60, (r.Preview?.Trim() ?? "").Length))), Tag = r });
                fileItem.IsExpanded = true;
                _tree.Items.Add(fileItem);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  323. Search Result Provider 搜索结果提供器 — 参考: extensions/search-result
    // ════════════════════════════════════════════════════════════════

    public sealed class SearchResultProvider
    {
        private static readonly Lazy<SearchResultProvider> _instance = new Lazy<SearchResultProvider>(() => new SearchResultProvider());
        public static SearchResultProvider Instance => _instance.Value;
        private SearchResultProvider() { }

        public List<SearchResult> SearchInFile(string filePath, string query, SearchOptions options = null)
        {
            var results = new List<SearchResult>();
            if (!File.Exists(filePath)) return results;
            try
            {
                var lines = File.ReadAllLines(filePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    bool match = false;
                    int matchStart = 0, matchLength = 0;
                    if (options?.UseRegex == true) { var m = Regex.Match(lines[i], query, options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase); if (m.Success) { match = true; matchStart = m.Index; matchLength = m.Length; } }
                    else if (options?.WholeWord == true) { var m = Regex.Match(lines[i], @"\b" + Regex.Escape(query) + @"\b", options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase); if (m.Success) { match = true; matchStart = m.Index; matchLength = m.Length; } }
                    else { int idx = lines[i].IndexOf(query, options?.MatchCase == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase); if (idx >= 0) { match = true; matchStart = idx; matchLength = query.Length; } }
                    if (match) results.Add(new SearchResult { File = filePath, Line = i + 1, Column = 0, LineText = lines[i].Trim(), Match = query });
                }
            }
            catch { }
            return results;
        }

        public List<SearchResult> SearchInDirectory(string dir, string query, SearchOptions options = null)
        {
            return SearchService.Instance.Search(query, dir, options);
        }

        public string FormatResults(List<SearchResult> results)
        {
            var sb = new StringBuilder();
            foreach (var g in results.GroupBy(r => r.File))
            {
                sb.AppendLine(Path.GetFileName(g.Key) + " (" + g.Count() + " matches)");
                foreach (var r in g.OrderBy(r => r.Line))
                    sb.AppendLine("  " + r.Line + ": " + r.LineText);
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  324. Simple Browser 简易浏览器 — 参考: extensions/simple-browser
    // ════════════════════════════════════════════════════════════════

    public sealed class SimpleBrowserWindow : Window
    {
        private readonly TextBox _urlInput;
        private readonly Frame _frame;

        public SimpleBrowserWindow(string url = null)
        {
            Title = "简易浏览器"; Width = 900; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnBack = new Button { Content = "←", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnForward = new Button { Content = "→", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnReload = new Button { Content = "⟳", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            _urlInput = new TextBox { FontSize = 12, Padding = new Thickness(4) }; IdeTheme.Bind(_urlInput, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_urlInput);
            _urlInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) Navigate(_urlInput.Text); };
            var btnGo = new Button { Content = "转到", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(4, 0, 0, 0) };
            btnGo.Click += (s, e) => Navigate(_urlInput.Text);
            toolbar.Children.Add(btnBack); toolbar.Children.Add(btnForward); toolbar.Children.Add(btnReload); toolbar.Children.Add(_urlInput); toolbar.Children.Add(btnGo);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _frame = new Frame();
            panel.Children.Add(_frame); Content = panel;
            if (!string.IsNullOrEmpty(url)) { _urlInput.Text = url; Navigate(url); }
        }

        private void Navigate(string url) { if (!url.StartsWith("http")) url = "https://" + url; try { _frame.Navigate(new Uri(url)); } catch (Exception ex) { NotificationService.Instance.Info("无法导航: " + ex.Message); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  325. Tunnel Forwarding 隧道转发 — 参考: extensions/tunnel-forwarding
    // ════════════════════════════════════════════════════════════════

    public sealed class ForwardedPort_Old19
    {
        public int LocalPort { get; set; }
        public int RemotePort { get; set; }
        public string Host { get; set; } = "localhost";
        public string Label { get; set; }
        public bool Running { get; set; }
        public Process Process { get; set; }
    }

    public sealed class TunnelForwardingService
    {
        private static readonly Lazy<TunnelForwardingService> _instance = new Lazy<TunnelForwardingService>(() => new TunnelForwardingService());
        public static TunnelForwardingService Instance => _instance.Value;
        private readonly List<ForwardedPort_Old19> _ports = new List<ForwardedPort_Old19>();
        public Action<ForwardedPort_Old19> OnPortForwarded { get; set; }
        private TunnelForwardingService() { }

        public ForwardedPort_Old19 Forward(int localPort, int remotePort, string host = "localhost")
        {
            var fp = new ForwardedPort_Old19 { LocalPort = localPort, RemotePort = remotePort, Host = host, Running = true, Label = localPort + " → " + host + ":" + remotePort };
            _ports.Add(fp);
            OnPortForwarded?.Invoke(fp);
            NotificationService.Instance.Info("端口转发已创建: " + fp.Label);
            return fp;
        }

        public void StopForwarding(int localPort)
        {
            var fp = _ports.FirstOrDefault(p => p.LocalPort == localPort);
            if (fp != null) { fp.Running = false; fp.Process?.Kill(); _ports.Remove(fp); NotificationService.Instance.Info("端口转发已停止: " + localPort); }
        }

        public List<ForwardedPort_Old19> GetForwardedPorts() => _ports.ToList();
        public void StopAll() { foreach (var fp in _ports.ToList()) StopForwarding(fp.LocalPort); }
    }

    // ════════════════════════════════════════════════════════════════
    //  326. Terminal Suggest 终端建议 — 参考: extensions/terminal-suggest
    // ════════════════════════════════════════════════════════════════

    public sealed class TerminalSuggestion
    {
        public string Label { get; set; }
        public string Description { get; set; }
        public string Type { get; set; } = "command"; // "command" | "file" | "flag"
    }

    public sealed class TerminalSuggestionService
    {
        private static readonly Lazy<TerminalSuggestionService> _instance = new Lazy<TerminalSuggestionService>(() => new TerminalSuggestionService());
        public static TerminalSuggestionService Instance => _instance.Value;
        private readonly List<TerminalSuggestion> _suggestions = new List<TerminalSuggestion>();
        private TerminalSuggestionService()
        {
            _suggestions.Add(new TerminalSuggestion { Label = "git", Description = "版本控制", Type = "command" });
            _suggestions.Add(new TerminalSuggestion { Label = "npm", Description = "Node.js 包管理器", Type = "command" });
            _suggestions.Add(new TerminalSuggestion { Label = "dotnet", Description = ".NET CLI", Type = "command" });
            _suggestions.Add(new TerminalSuggestion { Label = "python", Description = "Python 解释器", Type = "command" });
            _suggestions.Add(new TerminalSuggestion { Label = "cargo", Description = "Rust 包管理器", Type = "command" });
            _suggestions.Add(new TerminalSuggestion { Label = "--help", Description = "显示帮助", Type = "flag" });
            _suggestions.Add(new TerminalSuggestion { Label = "--version", Description = "显示版本", Type = "flag" });
            _suggestions.Add(new TerminalSuggestion { Label = "-l", Description = "长格式输出", Type = "flag" });
        }

        public List<TerminalSuggestion> GetSuggestions(string input)
        {
            if (string.IsNullOrEmpty(input)) return _suggestions.Take(10).ToList();
            var parts = input.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return _suggestions.Where(s => s.Label.StartsWith(input, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
            var last = parts.Last();
            return _suggestions.Where(s => s.Label.StartsWith(last, StringComparison.OrdinalIgnoreCase)).Take(10).ToList();
        }

        public void AddSuggestion(TerminalSuggestion suggestion) { _suggestions.Add(suggestion); }
    }

    // ════════════════════════════════════════════════════════════════
    //  327. Notebook Renderers 笔记本渲染器 — 参考: extensions/notebook-renderers
    // ════════════════════════════════════════════════════════════════

    public sealed class NotebookOutput
    {
        public string OutputType { get; set; } // "display_data" | "execute_result" | "stream" | "error"
        public string MimeType { get; set; } = "text/plain";
        public string Text { get; set; }
        public string HtmlContent { get; set; }
        public string ImageData { get; set; } // base64
    }

    public sealed class NotebookRenderer
    {
        private static readonly Lazy<NotebookRenderer> _instance = new Lazy<NotebookRenderer>(() => new NotebookRenderer());
        public static NotebookRenderer Instance => _instance.Value;
        private NotebookRenderer() { }

        public FrameworkElement Render(NotebookOutput output)
        {
            if (output == null) return new TextBlock { Text = "" };
            switch (output.MimeType)
            {
                case "text/html":
                    return new WebBrowser { Source = null };
                case "image/png":
                case "image/jpeg":
                    try { var img = new Image(); if (!string.IsNullOrEmpty(output.ImageData)) { var bytes = Convert.FromBase64String(output.ImageData); var bitmap = new System.Windows.Media.Imaging.BitmapImage(); bitmap.BeginInit(); bitmap.StreamSource = new System.IO.MemoryStream(bytes); bitmap.EndInit(); img.Source = bitmap; } img.MaxWidth = 600; return img; }
                    catch { return new TextBlock { Text = "[图像渲染失败]" }; }
                case "application/json":
                    var jsonTb = new TextBlock { Text = output.Text ?? "", FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(jsonTb); return jsonTb;
                default:
                    var tb = new TextBlock { Text = output.Text ?? "", FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(tb); return tb;
            }
        }

        public string FormatError(string errorName, string errorValue, string stackTrace)
        {
            return string.Format("❌ {0}: {1}\n\n{2}", errorName, errorValue, stackTrace);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  328. Extension Dependency Resolver 扩展依赖解析器
    //     参考: extensions dependency resolution
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionDependency_Old19
    {
        public string ExtensionId { get; set; }
        public string DependencyId { get; set; }
    }

    public sealed class ExtensionDependencyResolver
    {
        private static readonly Lazy<ExtensionDependencyResolver> _instance = new Lazy<ExtensionDependencyResolver>(() => new ExtensionDependencyResolver());
        public static ExtensionDependencyResolver Instance => _instance.Value;
        private readonly List<ExtensionDependency_Old19> _dependencies = new List<ExtensionDependency_Old19>();
        private ExtensionDependencyResolver() { }

        public void AddDependency(string extensionId, string dependencyId) { _dependencies.Add(new ExtensionDependency_Old19 { ExtensionId = extensionId, DependencyId = dependencyId }); }
        public List<string> GetDependencies(string extensionId) => _dependencies.Where(d => d.ExtensionId == extensionId).Select(d => d.DependencyId).ToList();
        public List<string> GetMissingDependencies(string extensionId)
        {
            var installed = ExtensionHost.Instance.GetExtensions().Select(e => e.Manifest.Publisher + "." + e.Manifest.Name).ToHashSet();
            return GetDependencies(extensionId).Where(d => !installed.Contains(d)).ToList();
        }
        public List<string> ResolveActivationOrder(string extensionId)
        {
            var order = new List<string>(); var visited = new HashSet<string>();
            Resolve(extensionId, order, visited); return order;
        }
        private void Resolve(string extensionId, List<string> order, HashSet<string> visited) { if (visited.Contains(extensionId)) return; visited.Add(extensionId); foreach (var dep in GetDependencies(extensionId)) Resolve(dep, order, visited); order.Add(extensionId); }
    }

    // ════════════════════════════════════════════════════════════════
    //  329. Debug Auto Launch 调试自动启动 — 参考: extensions/debug-auto-launch
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugAutoLaunchService
    {
        private static readonly Lazy<DebugAutoLaunchService> _instance = new Lazy<DebugAutoLaunchService>(() => new DebugAutoLaunchService());
        public static DebugAutoLaunchService Instance => _instance.Value;
        public bool AutoLaunchEnabled { get; set; } = false;
        private DebugAutoLaunchService() { }

        public void Enable() { AutoLaunchEnabled = true; NotificationService.Instance.Info("调试自动启动已启用"); }
        public void Disable() { AutoLaunchEnabled = false; NotificationService.Instance.Info("调试自动启动已禁用"); }

        public void TryAutoLaunch(string filePath)
        {
            if (!AutoLaunchEnabled) return;
            var ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
            string debuggerType = ext == ".cs" || ext == ".dll" || ext == ".exe" ? "coreclr" : ext == ".js" || ext == ".ts" ? "node" : ext == ".py" ? "python" : null;
            if (debuggerType != null) { NotificationService.Instance.Info("自动启动调试器: " + debuggerType); DebugService.Instance.Start(filePath); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  330. Debug Server Ready 调试服务器就绪 — 参考: extensions/debug-server-ready
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugServerReadyDetector
    {
        private static readonly Lazy<DebugServerReadyDetector> _instance = new Lazy<DebugServerReadyDetector>(() => new DebugServerReadyDetector());
        public static DebugServerReadyDetector Instance => _instance.Value;
        private readonly Regex _serverReadyRegex = new Regex(@"(listening|ready|started|running).*?(?<port>\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        public Action<int, string> OnServerReady { get; set; }
        private DebugServerReadyDetector() { }

        public bool CheckOutput(string outputLine)
        {
            var m = _serverReadyRegex.Match(outputLine);
            if (m.Success) { int port = int.Parse(m.Groups["port"].Value); OnServerReady?.Invoke(port, outputLine); NotificationService.Instance.Info("检测到服务器就绪，端口: " + port); return true; }
            return false;
        }

        public void OpenInBrowser(int port) { try { Process.Start(new ProcessStartInfo { FileName = "http://localhost:" + port, UseShellExecute = true }); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  331. Extension API Surface 扩展 API 表面
    //     参考: vscode extension API
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionApi
    {
        public ExtensionManifest_Old19 Manifest { get; set; }
        public Action<string> Log { get; set; }
        public Func<string, string> ReadFile { get; set; }
        public Action<string, string> WriteFile { get; set; }
        public Func<string, bool> FileExists { get; set; }
        public Action<string> ShowInfo { get; set; }
        public Action<string> ShowError { get; set; }
        public Func<string, object> GetConfiguration { get; set; }
        public Action<string, Action> RegisterCommand { get; set; }

        public static ExtensionApi Create(ExtensionManifest_Old19 manifest)
        {
            return new ExtensionApi
            {
                Manifest = manifest,
                Log = (msg) => OutputService.Instance.AppendLine("extension:" + manifest.Name, msg),
                ReadFile = (path) => File.Exists(path) ? File.ReadAllText(path) : null,
                WriteFile = (path, content) => File.WriteAllText(path, content),
                FileExists = (path) => File.Exists(path),
                ShowInfo = (msg) => NotificationService.Instance.Info(msg),
                ShowError = (msg) => NotificationService.Instance.Error(msg),
                GetConfiguration = (key) => PreferencesService.Instance.Get(key),
                RegisterCommand = (cmd, handler) => { /* 注册命令 */ },
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  332. Extension Scanner 扩展扫描器 — 参考: extension scanner
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionScanner
    {
        private static readonly Lazy<ExtensionScanner> _instance = new Lazy<ExtensionScanner>(() => new ExtensionScanner());
        public static ExtensionScanner Instance => _instance.Value;
        private ExtensionScanner() { }

        public List<ExtensionManifest_Old19> Scan(string rootDir)
        {
            var manifests = new List<ExtensionManifest_Old19>();
            if (!Directory.Exists(rootDir)) return manifests;
            foreach (var dir in Directory.GetDirectories(rootDir))
            {
                var packageJson = Path.Combine(dir, "package.json");
                if (File.Exists(packageJson))
                {
                    try
                    {
                        var json = File.ReadAllText(packageJson);
                        var m = new ExtensionManifest_Old19
                        {
                            Name = Regex.Match(json, @"""name""\s*:\s*""([^""]+)""").Groups[1].Value,
                            Publisher = Regex.Match(json, @"""publisher""\s*:\s*""([^""]+)""").Groups[1].Value,
                            Version = Regex.Match(json, @"""version""\s*:\s*""([^""]+)""").Groups[1].Value,
                            DisplayName = Regex.Match(json, @"""displayName""\s*:\s*""([^""]+)""").Groups[1].Value,
                            Description = Regex.Match(json, @"""description""\s*:\s*""([^""]+)""").Groups[1].Value,
                            ExtensionPath = dir
                        };
                        if (string.IsNullOrEmpty(m.DisplayName)) m.DisplayName = m.Name;
                        manifests.Add(m);
                    }
                    catch { }
                }
            }
            return manifests;
        }

        public bool ValidateManifest(ExtensionManifest_Old19 manifest, out List<string> errors)
        {
            errors = new List<string>();
            if (string.IsNullOrEmpty(manifest.Name)) errors.Add("缺少 name");
            if (string.IsNullOrEmpty(manifest.Publisher)) errors.Add("缺少 publisher");
            if (string.IsNullOrEmpty(manifest.Version)) errors.Add("缺少 version");
            return errors.Count == 0;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  333. Configuration Editing 配置编辑助手 — 参考: extensions/configuration-editing
    // ════════════════════════════════════════════════════════════════

    public sealed class SettingsDocumentHelper
    {
        private static readonly Lazy<SettingsDocumentHelper> _instance = new Lazy<SettingsDocumentHelper>(() => new SettingsDocumentHelper());
        public static SettingsDocumentHelper Instance => _instance.Value;
        private SettingsDocumentHelper() { }

        public List<string> GetSettingCompletions(string prefix = "")
        {
            var settings = new List<string>
            {
                "editor.fontSize", "editor.fontFamily", "editor.tabSize", "editor.insertSpaces", "editor.wordWrap",
                "editor.formatOnSave", "editor.formatOnType", "editor.minimap.enabled", "editor.stickyScroll.enabled",
                "editor.bracketPairColorization.enabled", "editor.inlineSuggest.enabled",
                "workbench.colorTheme", "workbench.iconTheme",
                "files.autoSave", "files.exclude",
                "search.useRegex", "search.matchCase",
                "terminal.integrated.shell",
                "telemetry.enabled", "debug.internalConsoleOptions"
            };
            return string.IsNullOrEmpty(prefix) ? settings : settings.Where(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public List<string> GetSettingValueCompletions(string settingKey)
        {
            switch (settingKey)
            {
                case "editor.wordWrap": return new List<string> { "off", "on", "wordWrapColumn", "bounded" };
                case "files.autoSave": return new List<string> { "off", "afterDelay", "onFocusChange", "onWindowChange" };
                case "workbench.colorTheme": return new List<string> { "Dark+", "Light+", "Monokai", "Solarized Dark", "Solarized Light" };
                case "terminal.integrated.shell": return new List<string> { "powershell.exe", "cmd.exe", "bash", "zsh", "wsl.exe" };
                case "debug.internalConsoleOptions": return new List<string> { "neverOpen", "openOnSessionStart", "openOnFirstSessionStart" };
                default: return new List<string> { "true", "false" };
            }
        }

        public string GetSettingDescription(string settingKey)
        {
            var descs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "editor.fontSize", "字体大小" }, { "editor.fontFamily", "字体族" }, { "editor.tabSize", "制表符大小" },
                { "editor.wordWrap", "自动换行" }, { "files.autoSave", "自动保存" }, { "workbench.colorTheme", "颜色主题" }
            };
            return descs.TryGetValue(settingKey, out var d) ? d : "";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  334. IPYNB Notebook Support — 参考: extensions/ipynb
    // ════════════════════════════════════════════════════════════════

    public sealed class NotebookCell_Old19
    {
        public string CellType { get; set; } = "code"; // "code" | "markdown" | "raw"
        public string Source { get; set; }
        public List<NotebookOutput> Outputs { get; set; } = new List<NotebookOutput>();
        public int ExecutionCount { get; set; }
        public string Language { get; set; } = "python";
    }

    public sealed class NotebookDocument_Old19
    {
        public string Kernel { get; set; } = "python3";
        public List<NotebookCell_Old19> Cells { get; set; } = new List<NotebookCell_Old19>();
        public Dictionary<string, object> Metadata { get; set; } = new Dictionary<string, object>();
    }

    public sealed class NotebookService_Old19
    {
        private static readonly Lazy<NotebookService_Old19> _instance = new Lazy<NotebookService_Old19>(() => new NotebookService_Old19());
        public static NotebookService_Old19 Instance => _instance.Value;
        private NotebookService_Old19() { }

        public NotebookDocument_Old19 LoadFromIpynb(string filePath)
        {
            var doc = new NotebookDocument_Old19();
            try { var json = File.ReadAllText(filePath); /* 简单解析 */ doc.Cells.Add(new NotebookCell_Old19 { CellType = "code", Source = "# 加载自 " + Path.GetFileName(filePath), Language = "python" }); }
            catch { }
            return doc;
        }

        public void SaveAsIpynb(NotebookDocument_Old19 doc, string filePath)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("{\"cells\": [");
                for (int i = 0; i < doc.Cells.Count; i++)
                {
                    var cell = doc.Cells[i];
                    sb.AppendLine("  {");
                    sb.AppendLine("    \"cell_type\": \"" + cell.CellType + "\",");
                    sb.AppendLine("    \"source\": [\"" + cell.Source?.Replace("\n", "\",\n      \"") + "\"],");
                    sb.AppendLine("    \"execution_count\": " + cell.ExecutionCount);
                    sb.AppendLine(i < doc.Cells.Count - 1 ? "  }," : "  }");
                }
                sb.AppendLine("], \"metadata\": {\"kernelspec\": {\"name\": \"" + doc.Kernel + "\", \"display_name\": \"" + doc.Kernel + "\"}}}");
                File.WriteAllText(filePath, sb.ToString());
            }
            catch (Exception ex) { NotificationService.Instance.Info("保存笔记本失败: " + ex.Message); }
        }

        public NotebookCell_Old19 ExecuteCell(NotebookCell_Old19 cell)
        {
            cell.ExecutionCount++;
            cell.Outputs.Add(new NotebookOutput { OutputType = "stream", MimeType = "text/plain", Text = "[执行结果 #" + cell.ExecutionCount + "]" });
            return cell;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  335. Language Pack Service 语言包服务 — 参考: extensions/*/language-pack
    // ════════════════════════════════════════════════════════════════

    public sealed class LanguagePack
    {
        public string LocaleId { get; set; }
        public string DisplayName { get; set; }
        public string ExtensionId { get; set; }
        public Dictionary<string, string> Translations { get; set; } = new Dictionary<string, string>();
    }

    public sealed class LanguagePackService
    {
        private static readonly Lazy<LanguagePackService> _instance = new Lazy<LanguagePackService>(() => new LanguagePackService());
        public static LanguagePackService Instance => _instance.Value;
        private readonly List<LanguagePack> _packs = new List<LanguagePack>();
        private LanguagePackService()
        {
            _packs.Add(new LanguagePack { LocaleId = "zh", DisplayName = "中文", Translations = new Dictionary<string, string> { { "File", "文件" }, { "Edit", "编辑" }, { "View", "视图" }, { "Run", "运行" }, { "Terminal", "终端" }, { "Help", "帮助" } } });
            _packs.Add(new LanguagePack { LocaleId = "ja", DisplayName = "日本語", Translations = new Dictionary<string, string> { { "File", "ファイル" }, { "Edit", "編集" }, { "View", "表示" }, { "Run", "実行" }, { "Terminal", "ターミナル" }, { "Help", "ヘルプ" } } });
        }

        public List<LanguagePack> GetPacks() => _packs.ToList();
        public LanguagePack GetPack(string localeId) => _packs.FirstOrDefault(p => p.LocaleId == localeId);
    }

    // ════════════════════════════════════════════════════════════════
    //  336. Extension Editing Helper 扩展编辑助手 — 参考: extensions/extension-editing
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionEditingHelper
    {
        private static readonly Lazy<ExtensionEditingHelper> _instance = new Lazy<ExtensionEditingHelper>(() => new ExtensionEditingHelper());
        public static ExtensionEditingHelper Instance => _instance.Value;
        private ExtensionEditingHelper() { }

        public List<SchemaValidationError> ValidatePackageJson(string json)
        {
            var errors = new List<SchemaValidationError>();
            if (!json.Contains("\"name\"")) errors.Add(new SchemaValidationError { Line = 1, Message = "缺少 name 字段" });
            if (!json.Contains("\"publisher\"")) errors.Add(new SchemaValidationError { Line = 1, Message = "缺少 publisher 字段" });
            if (!json.Contains("\"version\"")) errors.Add(new SchemaValidationError { Line = 1, Message = "缺少 version 字段" });
            if (!json.Contains("\"engines\"")) errors.Add(new SchemaValidationError { Line = 1, Message = "缺少 engines 字段" });
            var jsonErrors = JsonSchemaValidator.Instance.Validate(json);
            errors.AddRange(jsonErrors);
            return errors;
        }

        public string GeneratePackageJsonTemplate(string name, string publisher, string description)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"name\": \"" + name + "\",");
            sb.AppendLine("  \"displayName\": \"" + name + "\",");
            sb.AppendLine("  \"description\": \"" + description + "\",");
            sb.AppendLine("  \"version\": \"0.0.1\",");
            sb.AppendLine("  \"publisher\": \"" + publisher + "\",");
            sb.AppendLine("  \"engines\": { \"vscode\": \"^1.0.0\" },");
            sb.AppendLine("  \"categories\": [\"Other\"],");
            sb.AppendLine("  \"activationEvents\": [\"onCommand:extension.helloWorld\"],");
            sb.AppendLine("  \"main\": \"./out/extension.js\",");
            sb.AppendLine("  \"contributes\": {");
            sb.AppendLine("    \"commands\": [{ \"command\": \"extension.helloWorld\", \"title\": \"Hello World\" }]");
            sb.AppendLine("  },");
            sb.AppendLine("  \"scripts\": { \"vscode:prepublish\": \"npm run compile\" }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  337. Theme Provider 主题提供器 — 参考: extensions/theme-*
    // ════════════════════════════════════════════════════════════════

    public sealed class ThemeDefinition
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; } = "dark"; // "dark" | "light"
        public string Path { get; set; }
        public Dictionary<string, string> Colors { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, object> TokenColors { get; set; } = new Dictionary<string, object>();
    }

    public sealed class ThemeProvider
    {
        private static readonly Lazy<ThemeProvider> _instance = new Lazy<ThemeProvider>(() => new ThemeProvider());
        public static ThemeProvider Instance => _instance.Value;
        private readonly List<ThemeDefinition> _themes = new List<ThemeDefinition>();
        private ThemeProvider()
        {
            _themes.Add(new ThemeDefinition { Id = "dark-plus", Name = "Dark+ (default dark)", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#1e1e1e" }, { "editor.foreground", "#d4d4d4" } } });
            _themes.Add(new ThemeDefinition { Id = "light-plus", Name = "Light+ (default light)", Type = "light", Colors = new Dictionary<string, string> { { "editor.background", "#ffffff" }, { "editor.foreground", "#000000" } } });
            _themes.Add(new ThemeDefinition { Id = "monokai", Name = "Monokai", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#272822" }, { "editor.foreground", "#f8f8f2" } } });
            _themes.Add(new ThemeDefinition { Id = "solarized-dark", Name = "Solarized Dark", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#002b36" }, { "editor.foreground", "#839496" } } });
            _themes.Add(new ThemeDefinition { Id = "abyss", Name = "Abyss", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#000c18" }, { "editor.foreground", "#6688aa" } } });
            _themes.Add(new ThemeDefinition { Id = "kimbie-dark", Name = "Kimbie Dark", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#221a0f" }, { "editor.foreground", "#d6c8a8" } } });
            _themes.Add(new ThemeDefinition { Id = "quietlight", Name = "Quiet Light", Type = "light", Colors = new Dictionary<string, string> { { "editor.background", "#f5f5f5" }, { "editor.foreground", "#333" } } });
            _themes.Add(new ThemeDefinition { Id = "red", Name = "Red", Type = "dark", Colors = new Dictionary<string, string> { { "editor.background", "#390000" }, { "editor.foreground", "#f8f8f8" } } });
        }

        public List<ThemeDefinition> GetThemes() => _themes.ToList();
        public ThemeDefinition GetTheme(string id) => _themes.FirstOrDefault(t => t.Id == id);
        public List<ThemeDefinition> GetDarkThemes() => _themes.Where(t => t.Type == "dark").ToList();
        public List<ThemeDefinition> GetLightThemes() => _themes.Where(t => t.Type == "light").ToList();
        public void RegisterTheme(ThemeDefinition theme) { _themes.Add(theme); }
    }

    // ════════════════════════════════════════════════════════════════
    //  338. GitHub Authentication GitHub 认证 — 参考: extensions/github-authentication
    // ════════════════════════════════════════════════════════════════

    public sealed class GitHubAuthProvider
    {
        private static readonly Lazy<GitHubAuthProvider> _instance = new Lazy<GitHubAuthProvider>(() => new GitHubAuthProvider());
        public static GitHubAuthProvider Instance => _instance.Value;
        public AuthSession CurrentSession { get; private set; }
        public Action OnSessionChanged { get; set; }
        private GitHubAuthProvider() { }

        public void Login(string token)
        {
            CurrentSession = new AuthSession { Id = Guid.NewGuid().ToString("N").Substring(0, 8), ProviderId = "github", AccessToken = token, AccountName = "user", Label = "GitHub" };
            AuthenticationService.Instance.AddSession(CurrentSession);
            OnSessionChanged?.Invoke();
            NotificationService.Instance.Info("GitHub 登录成功");
        }

        public void Logout() { if (CurrentSession != null) { AuthenticationService.Instance.RemoveSession(CurrentSession.Id); CurrentSession = null; OnSessionChanged?.Invoke(); NotificationService.Instance.Info("已退出 GitHub 登录"); } }
        public bool IsAuthenticated => CurrentSession != null;
    }

    // ════════════════════════════════════════════════════════════════
    //  339. Microsoft Authentication 微软认证 — 参考: extensions/microsoft-authentication
    // ════════════════════════════════════════════════════════════════

    public sealed class MicrosoftAuthProvider
    {
        private static readonly Lazy<MicrosoftAuthProvider> _instance = new Lazy<MicrosoftAuthProvider>(() => new MicrosoftAuthProvider());
        public static MicrosoftAuthProvider Instance => _instance.Value;
        public AuthSession CurrentSession { get; private set; }
        public Action OnSessionChanged { get; set; }
        private MicrosoftAuthProvider() { }

        public void Login(string token, string accountName = "user")
        {
            CurrentSession = new AuthSession { Id = Guid.NewGuid().ToString("N").Substring(0, 8), ProviderId = "microsoft", AccessToken = token, AccountName = accountName, Label = "Microsoft" };
            AuthenticationService.Instance.AddSession(CurrentSession);
            OnSessionChanged?.Invoke();
            NotificationService.Instance.Info("Microsoft 登录成功");
        }

        public void Logout() { if (CurrentSession != null) { AuthenticationService.Instance.RemoveSession(CurrentSession.Id); CurrentSession = null; OnSessionChanged?.Invoke(); NotificationService.Instance.Info("已退出 Microsoft 登录"); } }
        public bool IsAuthenticated => CurrentSession != null;
    }

    // ════════════════════════════════════════════════════════════════
    //  340. NPM Service NPM 服务 — 参考: extensions/npm
    // ════════════════════════════════════════════════════════════════

    public sealed class NpmScript
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public bool IsDefault { get; set; }
    }

    public sealed class NpmService
    {
        private static readonly Lazy<NpmService> _instance = new Lazy<NpmService>(() => new NpmService());
        public static NpmService Instance => _instance.Value;
        private NpmService() { }

        public List<NpmScript> ParseScripts(string packageJsonPath)
        {
            var scripts = new List<NpmScript>();
            try
            {
                if (!File.Exists(packageJsonPath)) return scripts;
                var json = File.ReadAllText(packageJsonPath);
                var scriptsMatch = Regex.Match(json, @"""scripts""\s*:\s*\{([^}]+)\}");
                if (scriptsMatch.Success)
                {
                    var scriptPairs = Regex.Matches(scriptsMatch.Groups[1].Value, @"""([^""]+)""\s*:\s*""([^""]+)""");
                    foreach (Match m in scriptPairs) scripts.Add(new NpmScript { Name = m.Groups[1].Value, Command = m.Groups[2].Value, IsDefault = m.Groups[1].Value == "start" || m.Groups[1].Value == "test" });
                }
            }
            catch { }
            return scripts;
        }

        public void RunScript(string scriptName, string workingDir)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = "npm", Arguments = "run " + scriptName, WorkingDirectory = workingDir, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                var p = Process.Start(psi);
                NotificationService.Instance.Info("正在运行 npm 脚本: " + scriptName);
                Task.Run(() => { var output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); OutputService.Instance.AppendLine("npm", output); });
            }
            catch (Exception ex) { NotificationService.Instance.Info("运行 npm 脚本失败: " + ex.Message); }
        }

        public void Install(string workingDir)
        {
            try { var psi = new ProcessStartInfo { FileName = "npm", Arguments = "install", WorkingDirectory = workingDir, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }; var p = Process.Start(psi); NotificationService.Instance.Info("正在执行 npm install"); }
            catch (Exception ex) { NotificationService.Instance.Info("npm install 失败: " + ex.Message); }
        }
    }
}