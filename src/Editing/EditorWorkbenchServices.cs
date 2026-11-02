using System;
using System.Collections.Generic;
using System.Data;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  696. Editor Tabs Manager — 编辑器标签页管理
    //     参考: VS Code Tab Groups / Editor Tabs
    // ════════════════════════════════════════════════════════════════

    public enum TabKind { Text, Diff, Notebook, Webview, Custom, Preview }

    public sealed class EditorTabInfo
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string FilePath { get; set; }
        public string Title { get; set; }
        public TabKind Kind { get; set; } = TabKind.Text;
        public bool IsPinned { get; set; }
        public bool IsPreview { get; set; }
        public bool IsDirty { get; set; }
        public bool IsActive { get; set; }
        public string Icon { get; set; }
        public string LanguageId { get; set; }
        public string AdditionalResources { get; set; }
        public DateTime LastAccessed { get; set; } = DateTime.Now;
    }

    public sealed class TabGroup
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Label { get; set; }
        public List<EditorTabInfo> Tabs { get; set; } = new List<EditorTabInfo>();
        public string ActiveTabId { get; set; }
        public int ViewColumn { get; set; }
        public Orientation LayoutOrientation { get; set; } = Orientation.Horizontal;
    }

    public sealed class EditorTabsManager
    {
        private static readonly Lazy<EditorTabsManager> _instance = new Lazy<EditorTabsManager>(() => new EditorTabsManager());
        public static EditorTabsManager Instance => _instance.Value;
        private readonly List<TabGroup> _groups = new List<TabGroup>();
        private int _maxGroups = 4;
        public Action<TabGroup> OnGroupAdded { get; set; }
        public Action<TabGroup> OnGroupRemoved { get; set; }
        public Action<EditorTabInfo> OnTabActivated { get; set; }
        public Action<EditorTabInfo> OnTabClosed { get; set; }

        private EditorTabsManager()
        {
            _groups.Add(new TabGroup { Label = "主组", ViewColumn = 1 });
        }

        public List<TabGroup> GetGroups() => _groups.ToList();
        public TabGroup GetGroup(string groupId) => _groups.FirstOrDefault(g => g.Id == groupId);
        public TabGroup GetActiveGroup() => _groups.FirstOrDefault(g => g.Tabs.Any(t => t.Id == g.ActiveTabId)) ?? _groups.FirstOrDefault();

        public TabGroup CreateGroup(int viewColumn)
        {
            if (_groups.Count >= _maxGroups) return null;
            var g = new TabGroup { Label = $"组 {viewColumn}", ViewColumn = viewColumn };
            _groups.Add(g);
            OnGroupAdded?.Invoke(g);
            return g;
        }

        public void CloseGroup(string groupId)
        {
            var g = GetGroup(groupId);
            if (g == null || _groups.Count <= 1) return;
            _groups.Remove(g);
            OnGroupRemoved?.Invoke(g);
        }

        public EditorTabInfo OpenTab(string filePath, TabKind kind = TabKind.Text, bool isPreview = false)
        {
            var group = GetActiveGroup() ?? CreateGroup(1);
            var existing = group.Tabs.FirstOrDefault(t => t.FilePath == filePath);
            if (existing != null)
            {
                ActivateTab(existing.Id);
                return existing;
            }
            var tab = new EditorTabInfo
            {
                FilePath = filePath,
                Title = Path.GetFileName(filePath),
                Kind = kind,
                IsPreview = isPreview,
                LanguageId = GetLanguageId(filePath),
                LastAccessed = DateTime.Now
            };
            group.Tabs.Add(tab);
            ActivateTab(tab.Id);
            return tab;
        }

        public void CloseTab(string tabId)
        {
            foreach (var g in _groups)
            {
                var tab = g.Tabs.FirstOrDefault(t => t.Id == tabId);
                if (tab != null)
                {
                    g.Tabs.Remove(tab);
                    OnTabClosed?.Invoke(tab);
                    if (g.ActiveTabId == tabId)
                    {
                        g.ActiveTabId = g.Tabs.LastOrDefault()?.Id;
                        if (g.Tabs.Count > 0) ActivateTab(g.Tabs.Last().Id);
                    }
                    return;
                }
            }
        }

        public void ActivateTab(string tabId)
        {
            foreach (var g in _groups)
            {
                var tab = g.Tabs.FirstOrDefault(t => t.Id == tabId);
                if (tab != null)
                {
                    foreach (var t in g.Tabs) t.IsActive = false;
                    tab.IsActive = true;
                    tab.LastAccessed = DateTime.Now;
                    g.ActiveTabId = tabId;
                    OnTabActivated?.Invoke(tab);
                    return;
                }
            }
        }

        public void PinTab(string tabId, bool pinned)
        {
            foreach (var g in _groups)
            {
                var tab = g.Tabs.FirstOrDefault(t => t.Id == tabId);
                if (tab != null) { tab.IsPinned = pinned; return; }
            }
        }

        public void MarkDirty(string tabId, bool dirty)
        {
            foreach (var g in _groups)
            {
                var tab = g.Tabs.FirstOrDefault(t => t.Id == tabId);
                if (tab != null) { tab.IsDirty = dirty; return; }
            }
        }

        public List<EditorTabInfo> GetAllTabs() => _groups.SelectMany(g => g.Tabs).ToList();
        public List<EditorTabInfo> GetDirtyTabs() => GetAllTabs().Where(t => t.IsDirty).ToList();

        public void MoveTab(string tabId, string targetGroupId, int insertIndex = -1)
        {
            EditorTabInfo tab = null;
            TabGroup sourceGroup = null;
            foreach (var g in _groups)
            {
                var found = g.Tabs.FirstOrDefault(t => t.Id == tabId);
                if (found != null) { tab = found; sourceGroup = g; break; }
            }
            if (tab == null) return;
            var target = GetGroup(targetGroupId);
            if (target == null) return;
            sourceGroup.Tabs.Remove(tab);
            if (insertIndex < 0 || insertIndex >= target.Tabs.Count)
                target.Tabs.Add(tab);
            else
                target.Tabs.Insert(insertIndex, tab);
        }

        private string GetLanguageId(string filePath)
        {
            var ext = Path.GetExtension(filePath).ToLower();
            return ext switch
            {
                ".cs" => "csharp",
                ".cpp" or ".h" or ".hpp" => "cpp",
                ".lsp" or ".lisp" => "lisp",
                ".xaml" => "xaml",
                ".dcl" => "dcl",
                ".fdcl" => "fdcl",
                ".json" => "json",
                ".xml" => "xml",
                ".md" => "markdown",
                _ => "plaintext"
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  697. Panel Layout Service — 面板布局管理
    //     参考: VS Code Panel Layout (Bottom/Side/Panel/Auxiliary)
    // ════════════════════════════════════════════════════════════════

    public enum PanelArea { Bottom, SideBar, Auxiliary, Editor, StatusBar, ActivityBar }

    public sealed class PanelDescriptor
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; }
        public PanelArea Area { get; set; }
        public bool IsVisible { get; set; } = true;
        public bool IsCollapsed { get; set; }
        public double Size { get; set; } = 300;
        public int Order { get; set; }
        public string Icon { get; set; }
        public Func<UIElement> ContentFactory { get; set; }
    }

    public sealed class PanelLayoutService
    {
        private static readonly Lazy<PanelLayoutService> _instance = new Lazy<PanelLayoutService>(() => new PanelLayoutService());
        public static PanelLayoutService Instance => _instance.Value;
        private readonly List<PanelDescriptor> _panels = new List<PanelDescriptor>();
        public Action<PanelDescriptor> OnPanelToggled { get; set; }
        public Action<PanelArea, double> OnPanelResized { get; set; }

        private PanelLayoutService()
        {
            _panels.Add(new PanelDescriptor { Id = "explorer", Title = "资源管理器", Area = PanelArea.SideBar, Order = 0, Size = 280, Icon = "📁" });
            _panels.Add(new PanelDescriptor { Id = "search", Title = "搜索", Area = PanelArea.SideBar, Order = 1, Size = 280, Icon = "🔍" });
            _panels.Add(new PanelDescriptor { Id = "scm", Title = "源代码管理", Area = PanelArea.SideBar, Order = 2, Size = 280, Icon = "📂" });
            _panels.Add(new PanelDescriptor { Id = "debug", Title = "调试", Area = PanelArea.SideBar, Order = 3, Size = 280, Icon = "🐛" });
            _panels.Add(new PanelDescriptor { Id = "extensions", Title = "扩展", Area = PanelArea.SideBar, Order = 4, Size = 280, Icon = "🧩" });
            _panels.Add(new PanelDescriptor { Id = "terminal", Title = "终端", Area = PanelArea.Bottom, Order = 0, Size = 200, Icon = "💻" });
            _panels.Add(new PanelDescriptor { Id = "problems", Title = "问题", Area = PanelArea.Bottom, Order = 1, Size = 200, Icon = "⚠️" });
            _panels.Add(new PanelDescriptor { Id = "output", Title = "输出", Area = PanelArea.Bottom, Order = 2, Size = 200, Icon = "📊" });
            _panels.Add(new PanelDescriptor { Id = "debugConsole", Title = "调试控制台", Area = PanelArea.Bottom, Order = 3, Size = 200, Icon = "🔧" });
            _panels.Add(new PanelDescriptor { Id = "testExplorer", Title = "测试", Area = PanelArea.Bottom, Order = 4, Size = 200, Icon = "✅" });
        }

        public List<PanelDescriptor> GetPanels() => _panels.ToList();
        public List<PanelDescriptor> GetPanelsByArea(PanelArea area) => _panels.Where(p => p.Area == area).OrderBy(p => p.Order).ToList();
        public PanelDescriptor GetPanel(string id) => _panels.FirstOrDefault(p => p.Id == id);
        public void TogglePanel(string id) { var p = GetPanel(id); if (p != null) { p.IsVisible = !p.IsVisible; OnPanelToggled?.Invoke(p); } }
        public void ToggleCollapse(string id) { var p = GetPanel(id); if (p != null) { p.IsCollapsed = !p.IsCollapsed; OnPanelToggled?.Invoke(p); } }
        public void Resize(PanelArea area, double size) { OnPanelResized?.Invoke(area, size); }
        public void RegisterPanel(PanelDescriptor panel) { _panels.RemoveAll(p => p.Id == panel.Id); _panels.Add(panel); }
    }

    // ════════════════════════════════════════════════════════════════
    //  698. Port Auto-Forwarding Service — 端口自动转发
    //     参考: VS Code Auto Forward Ports
    // ════════════════════════════════════════════════════════════════

    public sealed class ForwardedPort
    {
        public int LocalPort { get; set; }
        public int RemotePort { get; set; }
        public string Protocol { get; set; } = "http";
        public string Label { get; set; }
        public bool IsAutoForwarded { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public bool IsActive { get; set; } = true;
    }

    public sealed class PortAutoForwardingService
    {
        private static readonly Lazy<PortAutoForwardingService> _instance = new Lazy<PortAutoForwardingService>(() => new PortAutoForwardingService());
        public static PortAutoForwardingService Instance => _instance.Value;
        private readonly List<ForwardedPort> _forwardedPorts = new List<ForwardedPort>();
        private readonly HashSet<int> _monitoredPorts = new HashSet<int>();
        private readonly Dictionary<int, string> _processPortMap = new Dictionary<int, string>();
        public Action<ForwardedPort> OnPortForwarded { get; set; }
        public Action<int> OnPortClosed { get; set; }
        private bool _autoForward = true;

        public bool AutoForwardEnabled
        {
            get => _autoForward;
            set => _autoForward = value;
        }

        public List<ForwardedPort> GetForwardedPorts() => _forwardedPorts.ToList();

        public ForwardedPort Forward(int localPort, int remotePort = 0, string protocol = "http", string label = null)
        {
            if (remotePort <= 0) remotePort = localPort;
            var existing = _forwardedPorts.FirstOrDefault(p => p.LocalPort == localPort);
            if (existing != null) return existing;
            var fp = new ForwardedPort
            {
                LocalPort = localPort,
                RemotePort = remotePort,
                Protocol = protocol,
                Label = label ?? $"端口 {localPort}",
                IsAutoForwarded = _autoForward,
                IsActive = true
            };
            _forwardedPorts.Add(fp);
            OnPortForwarded?.Invoke(fp);
            return fp;
        }

        public void StopForwarding(int localPort)
        {
            var fp = _forwardedPorts.FirstOrDefault(p => p.LocalPort == localPort);
            if (fp != null)
            {
                fp.IsActive = false;
                _forwardedPorts.Remove(fp);
                OnPortClosed?.Invoke(localPort);
            }
        }

        public void MonitorProcess(int processId, int port)
        {
            _processPortMap[port] = processId.ToString();
            _monitoredPorts.Add(port);
        }

        public string GetUrl(ForwardedPort port)
        {
            var host = "localhost";
            return $"{port.Protocol}://{host}:{port.LocalPort}";
        }

        public List<int> DetectListeningPorts()
        {
            var ports = new List<int>();
            try
            {
                var properties = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties();
                var listeners = properties.GetActiveTcpListeners();
                foreach (var ep in listeners)
                {
                    if (ep.Port > 0 && !_forwardedPorts.Any(p => p.LocalPort == ep.Port))
                    {
                        ports.Add(ep.Port);
                    }
                }
            }
            catch { }
            return ports;
        }

        public void AutoForwardDetectedPorts()
        {
            if (!_autoForward) return;
            foreach (var port in DetectListeningPorts())
            {
                if (port >= 1024 && port <= 65535)
                {
                    Forward(port);
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  699. Snippet Variables & Suggestions — 代码片段变量与建议
    //     参考: VS Code Snippet Variables / Snippet Suggestions
    // ════════════════════════════════════════════════════════════════

    public enum SnippetScope { Global, Language, Project }

    public sealed class SnippetVariable
    {
        public string Name { get; set; }
        public Func<string> Resolver { get; set; }
    }

    public sealed class SnippetEntry
    {
        public string Prefix { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }
        public SnippetScope Scope { get; set; } = SnippetScope.Global;
        public string LanguageId { get; set; }
    }

    public sealed class SnippetVariableService
    {
        private static readonly Lazy<SnippetVariableService> _instance = new Lazy<SnippetVariableService>(() => new SnippetVariableService());
        public static SnippetVariableService Instance => _instance.Value;
        private readonly Dictionary<string, SnippetVariable> _variables = new Dictionary<string, SnippetVariable>();

        private SnippetVariableService()
        {
            Register("CURRENT_YEAR", () => DateTime.Now.Year.ToString());
            Register("CURRENT_MONTH", () => DateTime.Now.Month.ToString("D2"));
            Register("CURRENT_DATE", () => DateTime.Now.Day.ToString("D2"));
            Register("CURRENT_HOUR", () => DateTime.Now.Hour.ToString("D2"));
            Register("CURRENT_MINUTE", () => DateTime.Now.Minute.ToString("D2"));
            Register("CURRENT_SECOND", () => DateTime.Now.Second.ToString("D2"));
            Register("CURRENT_DAY_NAME", () => DateTime.Now.DayOfWeek.ToString());
            Register("CURRENT_FILE", () => EditorTabsManager.Instance.GetActiveGroup()?.Tabs.FirstOrDefault(t => t.IsActive)?.FilePath ?? "");
            Register("CURRENT_FILE_NAME", () =>
            {
                var path = EditorTabsManager.Instance.GetActiveGroup()?.Tabs.FirstOrDefault(t => t.IsActive)?.FilePath ?? "";
                return Path.GetFileName(path);
            });
            Register("CURRENT_FILE_BASENAME", () =>
            {
                var path = EditorTabsManager.Instance.GetActiveGroup()?.Tabs.FirstOrDefault(t => t.IsActive)?.FilePath ?? "";
                return Path.GetFileNameWithoutExtension(path);
            });
            Register("CURRENT_DIRECTORY", () =>
            {
                var path = EditorTabsManager.Instance.GetActiveGroup()?.Tabs.FirstOrDefault(t => t.IsActive)?.FilePath ?? "";
                return Path.GetDirectoryName(path) ?? "";
            });
            Register("CLIPBOARD", () => Clipboard.ContainsText() ? Clipboard.GetText() : "");
            Register("WORKSPACE_NAME", () => "FreePressIDE");
            Register("RANDOM", () => new Random().Next(0, 999999).ToString("D6"));
            Register("UUID", () => Guid.NewGuid().ToString());
        }

        public void Register(string name, Func<string> resolver)
        {
            _variables[name] = new SnippetVariable { Name = name, Resolver = resolver };
        }

        public string Resolve(string name)
        {
            return _variables.TryGetValue(name, out var v) ? v.Resolver() : "";
        }

        public string ResolveSnippet(string body)
        {
            if (string.IsNullOrEmpty(body)) return body;
            var result = body;
            foreach (var kvp in _variables)
                result = result.Replace("${" + kvp.Key + "}", kvp.Value.Resolver());
            return result;
        }

        public List<string> GetVariableNames() => _variables.Keys.ToList();
    }

    public sealed class SnippetSuggestionProvider
    {
        private static readonly Lazy<SnippetSuggestionProvider> _instance = new Lazy<SnippetSuggestionProvider>(() => new SnippetSuggestionProvider());
        public static SnippetSuggestionProvider Instance => _instance.Value;
        private readonly List<SnippetEntry> _snippets = new List<SnippetEntry>();

        private SnippetSuggestionProvider()
        {
            Add("cw", "Console.WriteLine($1);", "Console.WriteLine", SnippetScope.Language, "csharp");
            Add("prop", "public ${1:type} ${2:Name} { get; set; }", "属性", SnippetScope.Language, "csharp");
            Add("ctor", "public ${1:ClassName}(${2:params})\n{\n\t$0\n}", "构造函数", SnippetScope.Language, "csharp");
            Add("try", "try\n{\n\t$0\n}\ncatch (Exception ex)\n{\n\tthrow;\n}", "try-catch", SnippetScope.Language, "csharp");
            Add("if", "if ($1)\n{\n\t$0\n}", "if 语句", SnippetScope.Language, "csharp");
            Add("for", "for (int i = 0; i < $1; i++)\n{\n\t$0\n}", "for 循环", SnippetScope.Language, "csharp");
            Add("foreach", "foreach (var item in $1)\n{\n\t$0\n}", "foreach 循环", SnippetScope.Language, "csharp");
            Add("class", "public class ${1:ClassName}\n{\n\t$0\n}", "类", SnippetScope.Language, "csharp");
            Add("interface", "public interface I${1:Name}\n{\n\t$0\n}", "接口", SnippetScope.Language, "csharp");
            Add("using", "using ${1:Namespace};", "using", SnippetScope.Language, "csharp");

            Add("defun", "(defun c:${1:name} ()\n\t$0\n)", "定义命令", SnippetScope.Language, "lisp");
            Add("setq", "(setq ${1:var} ${2:val})", "设置变量", SnippetScope.Language, "lisp");
            Add("if-l", "(if ${1:cond}\n\t(${2:then})\n\t(${3:else})\n)", "if 条件", SnippetScope.Language, "lisp");
            Add("princ", "(princ \"${1:text}\")", "输出文本", SnippetScope.Language, "lisp");
            Add("while-l", "(while ${1:cond}\n\t$0\n)", "while 循环", SnippetScope.Language, "lisp");

            Add("inc", "#include \"${1:header}.h\"", "#include", SnippetScope.Language, "cpp");
            Add("main", "int main(int argc, char* argv[])\n{\n\t$0\n\treturn 0;\n}", "main 函数", SnippetScope.Language, "cpp");
            Add("class-cpp", "class ${1:Name}\n{\npublic:\n\t$0\n};", "C++ 类", SnippetScope.Language, "cpp");

            Add("grid", "<Grid>\n\t$0\n</Grid>", "Grid", SnippetScope.Language, "xaml");
            Add("button", "<Button Content=\"${1:OK}\" Click=\"${2:OnClick}\"/>", "Button", SnippetScope.Language, "xaml");
            Add("stack", "<StackPanel Orientation=\"${1:Vertical}\">\n\t$0\n</StackPanel>", "StackPanel", SnippetScope.Language, "xaml");
        }

        public void Add(string prefix, string body, string desc, SnippetScope scope, string langId)
        {
            _snippets.Add(new SnippetEntry { Prefix = prefix, Body = body, Description = desc, Scope = scope, LanguageId = langId });
        }

        public List<SnippetEntry> GetSnippets(string languageId = null)
        {
            if (string.IsNullOrEmpty(languageId))
                return _snippets.Where(s => s.Scope == SnippetScope.Global).ToList();
            return _snippets.Where(s => s.Scope == SnippetScope.Global || s.LanguageId == languageId).ToList();
        }

        public List<SnippetEntry> GetSuggestions(string prefix, string languageId)
        {
            return GetSnippets(languageId).Where(s => s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public string Expand(SnippetEntry snippet)
        {
            var body = SnippetVariableService.Instance.ResolveSnippet(snippet.Body);
            body = Regex.Replace(body, @"\$\{(\d+):([^}]*)\}", m => m.Groups[2].Value);
            body = Regex.Replace(body, @"\$\{(\d+)\}", "");
            body = body.Replace("$0", "");
            return body;
        }

        public void LoadFromFile(string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var prefix = prop.Name;
                    var body = prop.Value.TryGetProperty("body", out var b) ? b.GetString() : "";
                    var desc = prop.Value.TryGetProperty("description", out var d) ? d.GetString() : "";
                    var scope = prop.Value.TryGetProperty("scope", out var s) ? s.GetString() : "csharp";
                    Add(prefix, body ?? "", desc ?? "", SnippetScope.Project, scope ?? "csharp");
                }
            }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  700. Goto Symbol / Goto Line / Peek Definition
    //     参考: VS Code Goto Symbol Provider / Peek Definition
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SymbolInfo (active in AdvancedFeatures28)
    public sealed class SymbolInfo
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string ContainerName { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public string FilePath { get; set; }
        public string Detail { get; set; }
    }
#endif

    public sealed class GotoSymbolService
    {
        private static readonly Lazy<GotoSymbolService> _instance = new Lazy<GotoSymbolService>(() => new GotoSymbolService());
        public static GotoSymbolService Instance => _instance.Value;
        private readonly Dictionary<string, List<SymbolInfo>> _fileSymbols = new Dictionary<string, List<SymbolInfo>>();
        private readonly List<SymbolInfo> _workspaceSymbols = new List<SymbolInfo>();

        private GotoSymbolService() { }

        public void IndexFile(string filePath, string content)
        {
            var symbols = new List<SymbolInfo>();
            var ext = Path.GetExtension(filePath).ToLower();

            if (ext == ".cs")
            {
                foreach (Match m in Regex.Matches(content, @"\b(public|private|protected|internal)?\s*(class|interface|struct|enum|delegate)\s+(\w+)"))
                    symbols.Add(new SymbolInfo { Name = m.Groups[3].Value, Kind = MapKindString(m.Groups[2].Value), FilePath = filePath });
                foreach (Match m in Regex.Matches(content, @"\b(public|private|protected|internal)?\s*(static\s+)?(async\s+)?(void|int|string|bool|double|float|Task)\s+(\w+)\s*\("))
                    symbols.Add(new SymbolInfo { Name = m.Groups[5].Value, Kind = SymbolKind.Method, FilePath = filePath });
                foreach (Match m in Regex.Matches(content, @"\b(public|private|protected|internal)?\s+(static\s+)?(readonly\s+)?(\w+)\s+(\w+)\s*[;=]"))
                    symbols.Add(new SymbolInfo { Name = m.Groups[5].Value, Kind = SymbolKind.Property, FilePath = filePath });
            }
            else if (ext == ".lsp" || ext == ".lisp")
            {
                foreach (Match m in Regex.Matches(content, @"\(\s*defun\s+c:(\w+)"))
                    symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Function, FilePath = filePath });
                foreach (Match m in Regex.Matches(content, @"\(\s*defun\s+(\w+)\s*\("))
                    symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Function, FilePath = filePath });
            }
            else if (ext == ".cpp" || ext == ".h" || ext == ".hpp")
            {
                foreach (Match m in Regex.Matches(content, @"\bclass\s+(\w+)"))
                    symbols.Add(new SymbolInfo { Name = m.Groups[1].Value, Kind = SymbolKind.Class, FilePath = filePath });
                foreach (Match m in Regex.Matches(content, @"\b(void|int|string|bool|double|float|HRESULT)\s+(\w+)\s*\("))
                    symbols.Add(new SymbolInfo { Name = m.Groups[2].Value, Kind = SymbolKind.Function, FilePath = filePath });
            }

            for (int i = 0; i < symbols.Count; i++)
            {
                var lineIdx = content.IndexOf(symbols[i].Name);
                symbols[i].Line = lineIdx >= 0 ? content.Substring(0, lineIdx).Split('\n').Length - 1 : 0;
                symbols[i].Column = 0;
            }

            _fileSymbols[filePath] = symbols;
            _workspaceSymbols.RemoveAll(s => s.FilePath == filePath);
            _workspaceSymbols.AddRange(symbols);
        }

        public List<SymbolInfo> GetDocumentSymbols(string filePath) =>
            _fileSymbols.TryGetValue(filePath, out var s) ? s : new List<SymbolInfo>();

        public List<SymbolInfo> SearchWorkspaceSymbols(string query) =>
            _workspaceSymbols.Where(s => s.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                              .OrderBy(s => s.Name)
                              .Take(50)
                              .ToList();

        public SymbolInfo GotoSymbol(string filePath, string symbolName)
        {
            var symbols = GetDocumentSymbols(filePath);
            return symbols.FirstOrDefault(s => s.Name.Equals(symbolName, StringComparison.OrdinalIgnoreCase));
        }

        private static SymbolKind MapKindString(string kind)
        {
            return kind?.ToLowerInvariant() switch
            {
                "class" => SymbolKind.Class,
                "interface" => SymbolKind.Interface,
                "struct" => SymbolKind.Struct,
                "enum" => SymbolKind.Enum,
                "delegate" => SymbolKind.Method,
                _ => SymbolKind.Class
            };
        }
    }

    public sealed class GotoLineService
    {
        private static readonly Lazy<GotoLineService> _instance = new Lazy<GotoLineService>(() => new GotoLineService());
        public static GotoLineService Instance => _instance.Value;
        private GotoLineService() { }

        public (int Line, int Column) ParseGotoInput(string input, int maxLine)
        {
            if (string.IsNullOrEmpty(input)) return (0, 0);
            var parts = input.Split(new[] { ':', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return (0, 0);
            int line = 1, col = 1;
            if (int.TryParse(parts[0], out int l)) line = l;
            if (parts.Length > 1 && int.TryParse(parts[1], out int c)) col = c;
            line = Math.Max(1, Math.Min(line, maxLine));
            col = Math.Max(1, col);
            return (line - 1, col - 1);
        }

        public (string FilePath, int Line, int Column) ParseFileGoto(string input)
        {
            var match = Regex.Match(input, @"^(.+?):(\d+)(?::(\d+))?$");
            if (!match.Success) return (null, 0, 0);
            var path = match.Groups[1].Value;
            int line = int.Parse(match.Groups[2].Value);
            int col = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 1;
            return (path, line - 1, col - 1);
        }
    }

    public sealed class PeekDefinitionResult
    {
        public string FilePath { get; set; }
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public string Content { get; set; }
        public string SymbolName { get; set; }
        public string SymbolKind { get; set; }
    }

    public sealed class PeekDefinitionService
    {
        private static readonly Lazy<PeekDefinitionService> _instance = new Lazy<PeekDefinitionService>(() => new PeekDefinitionService());
        public static PeekDefinitionService Instance => _instance.Value;
        private PeekDefinitionService() { }

        public PeekDefinitionResult Peek(string filePath, string word, int line, int column)
        {
            if (string.IsNullOrEmpty(word)) return null;
            var symbols = GotoSymbolService.Instance.GetDocumentSymbols(filePath);
            var target = symbols.FirstOrDefault(s => s.Name.Equals(word, StringComparison.OrdinalIgnoreCase));
            if (target != null)
            {
                if (!File.Exists(filePath)) return null;
                var lines = File.ReadAllLines(filePath);
                int start = Math.Max(0, target.Line - 2);
                int end = Math.Min(lines.Length - 1, target.Line + 10);
                var content = string.Join("\n", lines.Skip(start).Take(end - start + 1));
                return new PeekDefinitionResult
                {
                    FilePath = filePath,
                    StartLine = start,
                    EndLine = end,
                    Content = content,
                    SymbolName = target.Name,
                    SymbolKind = target.Kind.ToString()
                };
            }

            var wsSymbol = GotoSymbolService.Instance.SearchWorkspaceSymbols(word).FirstOrDefault();
            if (wsSymbol != null && File.Exists(wsSymbol.FilePath))
            {
                var lines = File.ReadAllLines(wsSymbol.FilePath);
                int start = Math.Max(0, wsSymbol.Line - 2);
                int end = Math.Min(lines.Length - 1, wsSymbol.Line + 10);
                var content = string.Join("\n", lines.Skip(start).Take(end - start + 1));
                return new PeekDefinitionResult
                {
                    FilePath = wsSymbol.FilePath,
                    StartLine = start,
                    EndLine = end,
                    Content = content,
                    SymbolName = wsSymbol.Name,
                    SymbolKind = wsSymbol.Kind.ToString()
                };
            }
            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  701. Find Widget / Replace Widget / Find in Selection
    //     参考: VS Code Find Widget / Multi-cursor Find & Replace
    // ════════════════════════════════════════════════════════════════

    public sealed class FindOptions
    {
        public bool MatchCase { get; set; }
        public bool MatchWholeWord { get; set; }
        public bool UseRegex { get; set; }
        public bool FindInSelection { get; set; }
        public bool PreserveCase { get; set; }
    }

    public sealed class FindResult
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public int Length { get; set; }
        public string Preview { get; set; }
        public string FilePath { get; set; }
    }

    public sealed class FindWidgetService
    {
        private static readonly Lazy<FindWidgetService> _instance = new Lazy<FindWidgetService>(() => new FindWidgetService());
        public static FindWidgetService Instance => _instance.Value;
        public string LastSearchPattern { get; private set; }
        public string LastReplacePattern { get; private set; }
        public FindOptions Options { get; set; } = new FindOptions();
        private FindWidgetService() { }

        private List<(int Start, int Length)> DoMatch(string text, string pattern, FindOptions options)
        {
            var results = new List<(int, int)>();
            if (string.IsNullOrEmpty(pattern)) return results;
            try
            {
                if (options.UseRegex)
                {
                    var flags = options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                    foreach (Match m in Regex.Matches(text, pattern, flags))
                        results.Add((m.Index, m.Length));
                }
                else
                {
                    var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    int idx = 0;
                    while (idx < text.Length)
                    {
                        int pos = text.IndexOf(pattern, idx, comparison);
                        if (pos < 0) break;
                        if (options.MatchWholeWord)
                        {
                            bool leftOk = pos == 0 || !char.IsLetterOrDigit(text[pos - 1]);
                            bool rightOk = pos + pattern.Length >= text.Length || !char.IsLetterOrDigit(text[pos + pattern.Length]);
                            if (leftOk && rightOk)
                                results.Add((pos, pattern.Length));
                        }
                        else
                        {
                            results.Add((pos, pattern.Length));
                        }
                        idx = pos + 1;
                    }
                }
            }
            catch { }
            return results;
        }

        public List<FindResult> FindInText(string content, string pattern, FindOptions options = null)
        {
            var results = new List<FindResult>();
            if (string.IsNullOrEmpty(pattern)) return results;
            options ??= Options;
            LastSearchPattern = pattern;

            var lines = content.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var matches = DoMatch(line, pattern, options);
                foreach (var (start, length) in matches)
                {
                    results.Add(new FindResult
                    {
                        Line = i,
                        Column = start,
                        Length = length,
                        Preview = line.Trim()
                    });
                }
            }
            return results;
        }

        public List<FindResult> FindInFile(string filePath, string pattern, FindOptions options = null)
        {
            if (!File.Exists(filePath)) return new List<FindResult>();
            var content = File.ReadAllText(filePath);
            var results = FindInText(content, pattern, options);
            foreach (var r in results) r.FilePath = filePath;
            return results;
        }

        public List<FindResult> FindInSelection(string content, string pattern, int selStart, int selEnd, FindOptions options = null)
        {
            if (selEnd <= selStart) return new List<FindResult>();
            var selected = content.Substring(selStart, selEnd - selStart);
            var results = FindInText(selected, pattern, options);
            var prefix = content.Substring(0, selStart);
            var lineOffset = prefix.Split('\n').Length - 1;
            foreach (var r in results) r.Line += lineOffset;
            return results;
        }

        public string ReplaceAll(string content, string pattern, string replacement, FindOptions options = null)
        {
            if (string.IsNullOrEmpty(pattern)) return content;
            options ??= Options;
            LastReplacePattern = replacement;

            if (options.UseRegex)
            {
                try
                {
                    var flags = options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                    return Regex.Replace(content, pattern, replacement.Replace("$", "$$").Replace("$$", "$"), flags);
                }
                catch { return content; }
            }

            var matches = FindInText(content, pattern, options);
            if (matches.Count == 0) return content;

            var sb = new StringBuilder();
            int lastEnd = 0;
            foreach (var m in matches)
            {
                var absPos = GetAbsolutePosition(content, m.Line, m.Column);
                sb.Append(content.Substring(lastEnd, absPos - lastEnd));
                sb.Append(replacement);
                lastEnd = absPos + m.Length;
            }
            sb.Append(content.Substring(lastEnd));
            return sb.ToString();
        }

        private int GetAbsolutePosition(string content, int line, int column)
        {
            int pos = 0;
            for (int i = 0; i < line && pos < content.Length; i++)
            {
                pos = content.IndexOf('\n', pos) + 1;
                if (pos <= 0) break;
            }
            return pos + column;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  702. Diff Editor / Merge Editor / Inline Diff
    //     参考: VS Code Diff Editor / Merge Editor / Inline Diff
    // ════════════════════════════════════════════════════════════════

    public sealed class DiffEditorModel
    {
        public string LeftContent { get; set; }
        public string RightContent { get; set; }
        public string LeftTitle { get; set; }
        public string RightTitle { get; set; }
        public List<DiffHunk> Hunks { get; set; } = new List<DiffHunk>();
    }

    public sealed class DiffHunk
    {
        public int LeftStartLine { get; set; }
        public int LeftEndLine { get; set; }
        public int RightStartLine { get; set; }
        public int RightEndLine { get; set; }
        public DiffOperation Operation { get; set; }
        public List<string> LeftLines { get; set; } = new List<string>();
        public List<string> RightLines { get; set; } = new List<string>();
    }

    public sealed class DiffEditorService
    {
        private static readonly Lazy<DiffEditorService> _instance = new Lazy<DiffEditorService>(() => new DiffEditorService());
        public static DiffEditorService Instance => _instance.Value;
        private DiffEditorService() { }

        public DiffEditorModel CreateDiff(string leftContent, string rightContent, string leftTitle = "原始", string rightTitle = "修改后")
        {
            var model = new DiffEditorModel
            {
                LeftContent = leftContent ?? "",
                RightContent = rightContent ?? "",
                LeftTitle = leftTitle,
                RightTitle = rightTitle
            };

            var leftLines = (leftContent ?? "").Split('\n');
            var rightLines = (rightContent ?? "").Split('\n');

            var lcs = ComputeLCS(leftLines, rightLines);
            int li = 0, ri = 0;
            foreach (var (lIdx, rIdx, line) in lcs)
            {
                while (li < lIdx)
                {
                    model.Hunks.Add(new DiffHunk
                    {
                        LeftStartLine = li, LeftEndLine = li,
                        RightStartLine = Math.Min(ri, rightLines.Length - 1),
                        RightEndLine = Math.Min(ri, rightLines.Length - 1),
                        Operation = DiffOperation.Delete,
                        LeftLines = new List<string> { leftLines[li] }
                    });
                    li++;
                }
                while (ri < rIdx)
                {
                    model.Hunks.Add(new DiffHunk
                    {
                        LeftStartLine = Math.Min(li, leftLines.Length - 1),
                        LeftEndLine = Math.Min(li, leftLines.Length - 1),
                        RightStartLine = ri, RightEndLine = ri,
                        Operation = DiffOperation.Insert,
                        RightLines = new List<string> { rightLines[ri] }
                    });
                    ri++;
                }
                li = lIdx + 1;
                ri = rIdx + 1;
            }
            while (li < leftLines.Length)
            {
                model.Hunks.Add(new DiffHunk
                {
                    LeftStartLine = li, LeftEndLine = li,
                    RightStartLine = Math.Min(ri, rightLines.Length - 1),
                    RightEndLine = Math.Min(ri, rightLines.Length - 1),
                    Operation = DiffOperation.Delete,
                    LeftLines = new List<string> { leftLines[li] }
                });
                li++;
            }
            while (ri < rightLines.Length)
            {
                model.Hunks.Add(new DiffHunk
                {
                    LeftStartLine = Math.Min(li, leftLines.Length - 1),
                    LeftEndLine = Math.Min(li, leftLines.Length - 1),
                    RightStartLine = ri, RightEndLine = ri,
                    Operation = DiffOperation.Insert,
                    RightLines = new List<string> { rightLines[ri] }
                });
                ri++;
            }
            return model;
        }

        private List<(int LeftIdx, int RightIdx, string Line)> ComputeLCS(string[] left, string[] right)
        {
            var table = new int[left.Length + 1, right.Length + 1];
            for (int i = 1; i <= left.Length; i++)
                for (int j = 1; j <= right.Length; j++)
                    table[i, j] = left[i - 1] == right[j - 1]
                        ? table[i - 1, j - 1] + 1
                        : Math.Max(table[i - 1, j], table[i, j - 1]);

            var result = new List<(int, int, string)>();
            int li = left.Length, ri = right.Length;
            while (li > 0 && ri > 0)
            {
                if (left[li - 1] == right[ri - 1])
                {
                    result.Add((li - 1, ri - 1, left[li - 1]));
                    li--; ri--;
                }
                else if (table[li - 1, ri] >= table[li, ri - 1])
                    li--;
                else
                    ri--;
            }
            result.Reverse();
            return result;
        }

        public string GenerateInlineDiff(DiffEditorModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"--- {model.LeftTitle}");
            sb.AppendLine($"+++ {model.RightTitle}");
            foreach (var hunk in model.Hunks)
            {
                foreach (var line in hunk.LeftLines)
                    sb.AppendLine("- " + line);
                foreach (var line in hunk.RightLines)
                    sb.AppendLine("+ " + line);
            }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  703. Merge Editor — 三方合并编辑器
    //     参考: VS Code 3-Way Merge Editor
    // ════════════════════════════════════════════════════════════════

    public sealed class MergeConflict
    {
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public string BaseContent { get; set; }
        public string IncomingContent { get; set; }
        public string CurrentContent { get; set; }
        public string LeftContent { get => CurrentContent; set => CurrentContent = value; }
        public string RightContent { get => IncomingContent; set => IncomingContent = value; }
        public MergeResolution Resolution { get; set; } = MergeResolution.Unresolved;
    }

    public enum MergeResolution { Unresolved, AcceptCurrent, AcceptIncoming, AcceptBoth, AcceptBase, Custom }

    public sealed class MergeEditorService
    {
        private static readonly Lazy<MergeEditorService> _instance = new Lazy<MergeEditorService>(() => new MergeEditorService());
        public static MergeEditorService Instance => _instance.Value;
        private MergeEditorService() { }

        public List<MergeConflict> DetectConflicts(string content)
        {
            var conflicts = new List<MergeConflict>();
            var lines = content.Split('\n');
            int i = 0;
            while (i < lines.Length)
            {
                if (lines[i].StartsWith("<<<<<<<"))
                {
                    var conflict = new MergeConflict { StartLine = i };
                    var baseLines = new List<string>();
                    var incomingLines = new List<string>();
                    var currentLines = new List<string>();
                    int state = 0; // 0=current, 1=base, 2=incoming
                    i++;
                    while (i < lines.Length && !lines[i].StartsWith(">>>>>>>"))
                    {
                        if (lines[i].StartsWith("|||||||")) { state = 1; i++; continue; }
                        if (lines[i].StartsWith("=======")) { state = 2; i++; continue; }
                        if (state == 0) currentLines.Add(lines[i]);
                        else if (state == 1) baseLines.Add(lines[i]);
                        else incomingLines.Add(lines[i]);
                        i++;
                    }
                    conflict.EndLine = i;
                    conflict.CurrentContent = string.Join("\n", currentLines);
                    conflict.BaseContent = string.Join("\n", baseLines);
                    conflict.IncomingContent = string.Join("\n", incomingLines);
                    conflicts.Add(conflict);
                }
                i++;
            }
            return conflicts;
        }

        public string ResolveConflict(MergeConflict conflict, MergeResolution resolution)
        {
            conflict.Resolution = resolution;
            return resolution switch
            {
                MergeResolution.AcceptCurrent => conflict.CurrentContent,
                MergeResolution.AcceptIncoming => conflict.IncomingContent,
                MergeResolution.AcceptBoth => conflict.CurrentContent + "\n" + conflict.IncomingContent,
                MergeResolution.AcceptBase => conflict.BaseContent,
                _ => conflict.CurrentContent
            };
        }

        public string ResolveAll(string content)
        {
            var conflicts = DetectConflicts(content);
            foreach (var c in conflicts)
            {
                var resolved = ResolveConflict(c, MergeResolution.AcceptCurrent);
                content = ReplaceConflictBlock(content, c, resolved);
            }
            return content;
        }

        private string ReplaceConflictBlock(string content, MergeConflict conflict, string replacement)
        {
            var lines = content.Split('\n');
            var before = string.Join("\n", lines.Take(conflict.StartLine));
            var after = string.Join("\n", lines.Skip(conflict.EndLine + 1));
            return string.Join("\n", new[] { before, replacement, after }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  704. Gutter Decorations / Overview Ruler — 装饰条与缩略标尺
    //     参考: VS Code Gutter Decorations / Overview Ruler
    // ════════════════════════════════════════════════════════════════

    public enum GutterDecorationType { Error, Warning, Info, Breakpoint, Bookmark, Folding, GitChange }

    public sealed class GutterDecoration
    {
        public int Line { get; set; }
        public GutterDecorationType Type { get; set; }
        public string Tooltip { get; set; }
        public string Color { get; set; }
    }

    public sealed class OverviewRulerEntry
    {
        public int Line { get; set; }
        public double Position { get; set; }
        public string Color { get; set; }
        public string Tooltip { get; set; }
    }

    public sealed class GutterDecorationService
    {
        private static readonly Lazy<GutterDecorationService> _instance = new Lazy<GutterDecorationService>(() => new GutterDecorationService());
        public static GutterDecorationService Instance => _instance.Value;
        private readonly Dictionary<string, List<GutterDecoration>> _decorations = new Dictionary<string, List<GutterDecoration>>();

        private GutterDecorationService() { }

        public void SetDecorations(string filePath, List<GutterDecoration> decorations)
        {
            _decorations[filePath] = decorations ?? new List<GutterDecoration>();
        }

        public List<GutterDecoration> GetDecorations(string filePath)
        {
            return _decorations.TryGetValue(filePath, out var d) ? d : new List<GutterDecoration>();
        }

        public void AddDecoration(string filePath, GutterDecoration decoration)
        {
            if (!_decorations.ContainsKey(filePath))
                _decorations[filePath] = new List<GutterDecoration>();
            _decorations[filePath].Add(decoration);
        }

        public void ClearFile(string filePath)
        {
            _decorations.Remove(filePath);
        }

        public List<OverviewRulerEntry> GetOverviewRulerEntries(string filePath, int totalLines)
        {
            var decorations = GetDecorations(filePath);
            var entries = new List<OverviewRulerEntry>();
            foreach (var d in decorations)
            {
                entries.Add(new OverviewRulerEntry
                {
                    Line = d.Line,
                    Position = totalLines > 0 ? (double)d.Line / totalLines : 0,
                    Color = GetColorForType(d.Type),
                    Tooltip = d.Tooltip
                });
            }
            return entries;
        }

        private string GetColorForType(GutterDecorationType type)
        {
            return type switch
            {
                GutterDecorationType.Error => "#F48771",
                GutterDecorationType.Warning => "#CCA700",
                GutterDecorationType.Info => "#75BEFF",
                GutterDecorationType.Breakpoint => "#E51400",
                GutterDecorationType.Bookmark => "#00BCF2",
                GutterDecorationType.GitChange => "#81B88B",
                _ => "#888888"
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  705. Debug Console / REPL Service — 调试控制台与REPL
    //     参考: VS Code Debug Console / REPL
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugConsoleEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Expression { get; set; }
        public string Result { get; set; }
        public string Error { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public DebugConsoleEntryKind Kind { get; set; } = DebugConsoleEntryKind.Expression;
    }

    public enum DebugConsoleEntryKind { Expression, Log, Error, Warning, Info }

    public sealed class DebugConsoleService
    {
        private static readonly Lazy<DebugConsoleService> _instance = new Lazy<DebugConsoleService>(() => new DebugConsoleService());
        public static DebugConsoleService Instance => _instance.Value;
        private readonly List<DebugConsoleEntry> _entries = new List<DebugConsoleEntry>();
        private readonly List<string> _history = new List<string>();
        private int _historyIndex = -1;
        public Action<DebugConsoleEntry> OnEntryAdded { get; set; }
        private DebugConsoleService() { }

        public List<DebugConsoleEntry> GetEntries() => _entries.ToList();

        public DebugConsoleEntry Evaluate(string expression)
        {
            var entry = new DebugConsoleEntry
            {
                Expression = expression,
                Kind = DebugConsoleEntryKind.Expression
            };
            _history.Add(expression);
            _historyIndex = _history.Count;

            try
            {
                entry.Result = EvaluateExpression(expression);
            }
            catch (Exception ex)
            {
                entry.Error = ex.Message;
                entry.Kind = DebugConsoleEntryKind.Error;
            }

            _entries.Add(entry);
            OnEntryAdded?.Invoke(entry);
            return entry;
        }

        public void Log(string message, DebugConsoleEntryKind kind = DebugConsoleEntryKind.Log)
        {
            var entry = new DebugConsoleEntry
            {
                Expression = message,
                Result = message,
                Kind = kind
            };
            _entries.Add(entry);
            OnEntryAdded?.Invoke(entry);
        }

        public void Clear()
        {
            _entries.Clear();
        }

        public string GetHistoryPrevious()
        {
            if (_history.Count == 0) return null;
            _historyIndex = Math.Max(0, _historyIndex - 1);
            return _historyIndex < _history.Count ? _history[_historyIndex] : null;
        }

        public string GetHistoryNext()
        {
            if (_history.Count == 0) return null;
            _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
            return _historyIndex < _history.Count ? _history[_historyIndex] : null;
        }

        private string EvaluateExpression(string expr)
        {
            if (string.IsNullOrEmpty(expr)) return "";
            expr = expr.Trim();

            if (expr.StartsWith("?") || expr.StartsWith(">"))
                expr = expr.Substring(1).Trim();

            var session = DebugAdapterManagerExtended.Instance.ActiveSession;
            if (session != null)
            {
                var variable = session.Scopes
                    .SelectMany(s => s.Variables)
                    .FirstOrDefault(v => v.Name.Equals(expr, StringComparison.OrdinalIgnoreCase));
                if (variable != null)
                    return $"{variable.Name} = {variable.Value} ({variable.Type})";

                var watch = session.WatchExpressions.FirstOrDefault(w => w.Expression == expr);
                if (watch != null)
                    return $"{watch.Expression} = {watch.Value}";
            }

            if (expr.Contains("+") || expr.Contains("-") || expr.Contains("*") || expr.Contains("/"))
            {
                try
                {
                    var dt = new DataTable();
                    var result = dt.Compute(expr, "");
                    return result?.ToString() ?? "null";
                }
                catch { }
            }

            return $"无法在当前上下文中计算: {expr}";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  706. Debug Hover / DataTip — 调试悬停提示
    //     参考: VS Code Debug Hover Provider / DataTip
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugHoverInfo
    {
        public string Expression { get; set; }
        public string Value { get; set; }
        public string Type { get; set; }
        public List<DebugVariable> Children { get; set; } = new List<DebugVariable>();
        public string FormattedDisplay { get; set; }
    }

    public sealed class DebugHoverService
    {
        private static readonly Lazy<DebugHoverService> _instance = new Lazy<DebugHoverService>(() => new DebugHoverService());
        public static DebugHoverService Instance => _instance.Value;
        private DebugHoverService() { }

        public DebugHoverInfo GetHover(string word, int line, int column)
        {
            var session = DebugAdapterManagerExtended.Instance.ActiveSession;
            if (session == null || session.State != DebugState.Running) return null;

            var variable = session.Scopes
                .SelectMany(s => s.Variables)
                .FirstOrDefault(v => v.Name.Equals(word, StringComparison.OrdinalIgnoreCase));

            if (variable != null)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"**{variable.Name}** = `{variable.Value}`");
                if (!string.IsNullOrEmpty(variable.Type))
                    sb.AppendLine($"类型: `{variable.Type}`");
                if (!string.IsNullOrEmpty(variable.EvaluateName))
                    sb.AppendLine($"求值名: `{variable.EvaluateName}`");

                return new DebugHoverInfo
                {
                    Expression = variable.Name,
                    Value = variable.Value,
                    Type = variable.Type,
                    FormattedDisplay = sb.ToString()
                };
            }

            var watch = session.WatchExpressions.FirstOrDefault(w => w.Expression.Contains(word));
            if (watch != null)
            {
                return new DebugHoverInfo
                {
                    Expression = watch.Expression,
                    Value = watch.Value,
                    FormattedDisplay = $"**{watch.Expression}** = `{watch.Value}`"
                };
            }

            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  707. Step Into Targets — 逐语句步入目标
    //     参考: VS Code Step Into Targets
    // ════════════════════════════════════════════════════════════════

    public sealed class StepTarget
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Icon { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
    }

    public sealed class StepIntoTargetService
    {
        private static readonly Lazy<StepIntoTargetService> _instance = new Lazy<StepIntoTargetService>(() => new StepIntoTargetService());
        public static StepIntoTargetService Instance => _instance.Value;
        private StepIntoTargetService() { }

        public List<StepTarget> GetStepTargets(string filePath, int line, string lineContent)
        {
            var targets = new List<StepTarget>();
            if (string.IsNullOrEmpty(lineContent)) return targets;

            var methodPattern = @"(\w+)\s*\(";
            foreach (Match m in Regex.Matches(lineContent, methodPattern))
            {
                targets.Add(new StepTarget
                {
                    Id = $"{filePath}:{line}:{m.Index}",
                    Label = m.Groups[1].Value + "(...)",
                    Line = line,
                    Column = m.Index,
                    EndLine = line,
                    EndColumn = m.Index + m.Length
                });
            }
            return targets;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  708. Git Blame Service — Git 责任归属
    //     参考: VS Code GitLens Blame / Git Blame
    // ════════════════════════════════════════════════════════════════

    public sealed class BlameInfo
    {
        public string Commit { get; set; }
        public string Author { get; set; }
        public string AuthorMail { get; set; }
        public DateTime AuthorTime { get; set; }
        public string AuthorTz { get; set; }
        public string Committer { get; set; }
        public DateTime CommitterTime { get; set; }
        public string Summary { get; set; }
        public int Line { get; set; }
        public string SourceLine { get; set; }
    }

    public sealed class GitBlameService
    {
        private static readonly Lazy<GitBlameService> _instance = new Lazy<GitBlameService>(() => new GitBlameService());
        public static GitBlameService Instance => _instance.Value;
        private GitBlameService() { }

        public List<BlameInfo> Blame(string filePath)
        {
            var results = new List<BlameInfo>();
            if (!File.Exists(filePath)) return results;

            var dir = Path.GetDirectoryName(filePath);
            while (dir != null && !Directory.Exists(Path.Combine(dir, ".git")))
                dir = Path.GetDirectoryName(dir);
            if (dir == null) return results;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = $"blame --line-porcelain \"{filePath}\"",
                    WorkingDirectory = dir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return results;
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(5000);

                BlameInfo current = null;
                var lines = output.Split('\n');
                int lineNum = 0;
                foreach (var line in lines)
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    if (line.StartsWith("author "))
                    {
                        if (current != null) results.Add(current);
                        current = new BlameInfo { Author = line.Substring(7).Trim() };
                    }
                    else if (current != null)
                    {
                        if (line.StartsWith("author-mail ")) current.AuthorMail = line.Substring(12).Trim();
                        else if (line.StartsWith("author-time ") && long.TryParse(line.Substring(12).Trim(), out long at))
                            current.AuthorTime = DateTimeOffset.FromUnixTimeSeconds(at).DateTime;
                        else if (line.StartsWith("author-tz ")) current.AuthorTz = line.Substring(10).Trim();
                        else if (line.StartsWith("committer ")) current.Committer = line.Substring(10).Trim();
                        else if (line.StartsWith("committer-time ") && long.TryParse(line.Substring(15).Trim(), out long ct))
                            current.CommitterTime = DateTimeOffset.FromUnixTimeSeconds(ct).DateTime;
                        else if (line.StartsWith("summary ")) current.Summary = line.Substring(8).Trim();
                        else if (line.StartsWith("\t"))
                        {
                            current.SourceLine = line.Substring(1);
                            current.Line = lineNum++;
                        }
                    }
                }
                if (current != null) results.Add(current);
            }
            catch { }
            return results;
        }

        public BlameInfo BlameLine(string filePath, int line)
        {
            var all = Blame(filePath);
            return all.Count > line ? all[line] : null;
        }

        public string FormatBlameTooltip(BlameInfo info)
        {
            if (info == null) return "";
            var sb = new StringBuilder();
            sb.AppendLine($"👤 {info.Author}");
            sb.AppendLine($"📅 {info.AuthorTime:yyyy-MM-dd HH:mm}");
            if (!string.IsNullOrEmpty(info.Summary))
                sb.AppendLine($"📝 {info.Summary}");
            if (!string.IsNullOrEmpty(info.Commit))
                sb.AppendLine($"🔗 {info.Commit.Substring(0, Math.Min(8, info.Commit.Length))}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  709. Commit Graph Service — 提交图视图
    //     参考: VS Code GitGraph / Commit Graph
    // ════════════════════════════════════════════════════════════════

    public sealed class CommitNode
    {
        public string Hash { get; set; }
        public string ShortHash { get; set; }
        public string Author { get; set; }
        public DateTime Date { get; set; }
        public string Message { get; set; }
        public List<string> Parents { get; set; } = new List<string>();
        public List<string> Branches { get; set; } = new List<string>();
        public List<string> Tags { get; set; } = new List<string>();
        public int GraphLane { get; set; }
        public List<int> ParentLanes { get; set; } = new List<int>();
    }

    public sealed class CommitGraphService
    {
        private static readonly Lazy<CommitGraphService> _instance = new Lazy<CommitGraphService>(() => new CommitGraphService());
        public static CommitGraphService Instance => _instance.Value;
        private CommitGraphService() { }

        public List<CommitNode> GetCommitGraph(string repoPath, int maxCount = 100)
        {
            var commits = new List<CommitNode>();
            if (!Directory.Exists(Path.Combine(repoPath, ".git"))) return commits;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = $"log --pretty=format:\"%H|%h|%an|%ad|%s|%p|%D\" --date=iso -{maxCount}",
                    WorkingDirectory = repoPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return commits;
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(5000);

                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split('|');
                    if (parts.Length < 6) continue;
                    var node = new CommitNode
                    {
                        Hash = parts[0],
                        ShortHash = parts[1],
                        Author = parts[2],
                        Date = DateTime.TryParse(parts[3], out var d) ? d : DateTime.Now,
                        Message = parts[4],
                        Parents = parts[5].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList()
                    };
                    if (parts.Length > 6 && !string.IsNullOrEmpty(parts[6]))
                    {
                        var refs = parts[6].Split(new[] { ", ", " (" }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (var r in refs)
                        {
                            var refTrim = r.Trim().Trim(')').Trim();
                            if (refTrim.StartsWith("tag: "))
                                node.Tags.Add(refTrim.Substring(5));
                            else if (!string.IsNullOrEmpty(refTrim))
                                node.Branches.Add(refTrim);
                        }
                    }
                    commits.Add(node);
                }

                AssignLanes(commits);
            }
            catch { }
            return commits;
        }

        private void AssignLanes(List<CommitNode> commits)
        {
            var activeLanes = new Dictionary<string, int>();
            int nextLane = 0;
            foreach (var commit in commits)
            {
                int lane;
                if (activeLanes.TryGetValue(commit.Hash, out lane))
                {
                    activeLanes.Remove(commit.Hash);
                }
                else
                {
                    lane = nextLane++;
                }
                commit.GraphLane = lane;

                for (int i = commit.Parents.Count - 1; i >= 0; i--)
                {
                    var parent = commit.Parents[i];
                    if (!activeLanes.ContainsKey(parent))
                    {
                        if (i == 0 && activeLanes.Count == 0)
                            activeLanes[parent] = lane;
                        else
                            activeLanes[parent] = nextLane++;
                    }
                    commit.ParentLanes.Add(activeLanes[parent]);
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  710. Remote Repository / Clone Dialog — 远程仓库与克隆
    //     参考: VS Code Git Clone / Remote Repository
    // ════════════════════════════════════════════════════════════════

    public sealed class RemoteRepository
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Type { get; set; } = "fetch";
        public bool IsDefault { get; set; }
    }

    public sealed class CloneDialogService
    {
        private static readonly Lazy<CloneDialogService> _instance = new Lazy<CloneDialogService>(() => new CloneDialogService());
        public static CloneDialogService Instance => _instance.Value;
        public Action<string, string> OnCloneStarted { get; set; }
        public Action<bool, string> OnCloneCompleted { get; set; }
        private CloneDialogService() { }

        public List<RemoteRepository> GetRemotes(string repoPath)
        {
            var remotes = new List<RemoteRepository>();
            if (!Directory.Exists(Path.Combine(repoPath, ".git"))) return remotes;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "remote -v",
                    WorkingDirectory = repoPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return remotes;
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(3000);

                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3)
                    {
                        if (!remotes.Any(r => r.Name == parts[0]))
                            remotes.Add(new RemoteRepository { Name = parts[0], Url = parts[1], Type = parts[2].Trim('(', ')') });
                    }
                }
            }
            catch { }
            return remotes;
        }

        public async Task CloneAsync(string url, string targetPath)
        {
            OnCloneStarted?.Invoke(url, targetPath);
            var success = false;
            string error = "";
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = $"clone \"{url}\" \"{targetPath}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    await Task.Run(() => proc.WaitForExit());
                    success = proc.ExitCode == 0;
                    if (!success)
                        error = proc.StandardError.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            OnCloneCompleted?.Invoke(success, error);
        }

        public bool ValidateUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            return url.StartsWith("https://") || url.StartsWith("http://") || url.StartsWith("git@") || url.StartsWith("ssh://");
        }

        public string SuggestFolderName(string url)
        {
            if (string.IsNullOrEmpty(url)) return "repo";
            var name = url.TrimEnd('/').Split('/').LastOrDefault() ?? "repo";
            if (name.EndsWith(".git"))
                name = name.Substring(0, name.Length - 4);
            return name;
        }
    }
}
