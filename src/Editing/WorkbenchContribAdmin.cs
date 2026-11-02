﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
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
    //  166. Testing Service 测试服务 — 参考: workbench/contrib/testing/
    // ════════════════════════════════════════════════════════════════

    public sealed class TestResult
    {
        public string Name { get; set; }
        public string Status { get; set; } = "pending";
        public string Message { get; set; }
        public TimeSpan Duration { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
    }

    public sealed class TestingService
    {
        private static readonly Lazy<TestingService> _instance = new Lazy<TestingService>(() => new TestingService());
        public static TestingService Instance => _instance.Value;
        private readonly List<TestResult> _results = new List<TestResult>();
        public Action OnResultsChanged { get; set; }
        private TestingService() { }

        public async void RunTests(string workspaceRoot, string testCommand = null)
        {
            _results.Clear(); OnResultsChanged?.Invoke();
            string cmd = testCommand;
            if (string.IsNullOrEmpty(cmd))
            {
                if (File.Exists(Path.Combine(workspaceRoot, "package.json"))) cmd = "npm test";
                else if (Directory.GetFiles(workspaceRoot, "*.csproj").Length > 0) cmd = "dotnet test";
                else if (File.Exists(Path.Combine(workspaceRoot, "Makefile"))) cmd = "make test";
            }
            if (string.IsNullOrEmpty(cmd)) { NotificationService.Instance.Info("未找到测试配置"); return; }
            var result = new TestResult { Name = "Test Run", Status = "pending" };
            _results.Add(result); OnResultsChanged?.Invoke();
            await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo { FileName = "cmd.exe", Arguments = "/c " + cmd, WorkingDirectory = workspaceRoot, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                    var p = Process.Start(psi);
                    string output = p.StandardOutput.ReadToEnd(); string error = p.StandardError.ReadToEnd();
                    p.WaitForExit(30000);
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        result.Duration = TimeSpan.FromMilliseconds(1000);
                        result.Status = p.HasExited && p.ExitCode == 0 ? "passed" : "failed";
                        result.Message = output + "\n" + error;
                        OnResultsChanged?.Invoke();
                        OutputService.Instance.CreateChannel("测试").WriteLine(result.Message);
                    });
                }
                catch (Exception ex) { Application.Current?.Dispatcher.Invoke(() => { result.Status = "failed"; result.Message = ex.Message; OnResultsChanged?.Invoke(); }); }
            });
        }

        public List<TestResult> GetResults() => _results.ToList();
        public int Passed => _results.Count(r => r.Status == "passed");
        public int Failed => _results.Count(r => r.Status == "failed");
    }

    public sealed class TestingWindow : Window
    {
        private readonly TreeView _tree;
        public TestingWindow(string repoRoot = null)
        {
            Title = "测试"; Width = 600; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnRun = new Button { Content = "▶ 运行测试", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            toolbar.Children.Add(btnRun);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            panel.Children.Add(_tree); Content = panel;
            TestingService.Instance.OnResultsChanged = Refresh;
            btnRun.Click += (s, e) => { var ws = (Owner as dynamic)?.WorkspaceRoot; if (ws != null) TestingService.Instance.RunTests(ws); };
            Refresh();
        }
        private void Refresh()
        {
            _tree.Items.Clear();
            foreach (var r in TestingService.Instance.GetResults())
            {
                string icon = r.Status == "passed" ? "✅" : r.Status == "failed" ? "❌" : "⏳";
                _tree.Items.Add(new TreeViewItem { Header = icon + " " + r.Name + " (" + r.Duration.TotalMilliseconds + "ms)" });
            }
            Title = "测试 — " + TestingService.Instance.Passed + " 通过, " + TestingService.Instance.Failed + " 失败";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  167. Extensions Gallery 扩展商店 — 参考: workbench/contrib/extensions/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE ExtensionInfo
    public sealed class ExtensionInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Description { get; set; }
        public string Version { get; set; }
        public string Category { get; set; }
        public bool Installed { get; set; }
        public int Downloads { get; set; }
        public double Rating { get; set; }
    }
#endif // ExtensionInfo

    public sealed class ExtensionsGalleryWindow : Window
    {
        private readonly ListBox _list;
        private readonly TextBox _searchBox;
        private readonly List<ExtensionInfo> _allExtensions = new List<ExtensionInfo>();
        public Action<ExtensionInfo> OnInstall { get; set; }
        public Action<ExtensionInfo> OnUninstall { get; set; }

        public ExtensionsGalleryWindow()
        {
            Title = "扩展"; Width = 700; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            LoadBuiltinExtensions();
            var panel = new DockPanel { Margin = new Thickness(8) };
            _searchBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_searchBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_searchBox);
            DockPanel.SetDock(_searchBox, Dock.Top); panel.Children.Add(_searchBox);
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) => { int idx = _list.SelectedIndex; if (idx >= 0 && idx < _allExtensions.Count) ToggleInstall(_allExtensions[idx]); };
            panel.Children.Add(_list); Content = panel;
            _searchBox.TextChanged += (s, e) => Filter();
            Filter();
        }

        private void LoadBuiltinExtensions()
        {
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "lisp-pack", DisplayName = "Lisp Pack", Publisher = "FreePress", Description = "LISP 开发增强包", Version = "1.0.0", Categories = new List<string> { "语言" } }, State = ExtensionState.Installed });
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "git-enhance", DisplayName = "Git Enhancement", Publisher = "FreePress", Description = "Git 操作增强", Version = "2.1.0", Categories = new List<string> { "SCM" } }, State = ExtensionState.Installed });
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "csharp-pro", DisplayName = "C# Pro Tools", Publisher = "FreePress", Description = "C# 高级开发工具", Version = "3.0.0", Categories = new List<string> { "语言" } } });
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "theme-dark", DisplayName = "Dark+ Theme", Publisher = "FreePress", Description = "深色主题", Version = "1.2.0", Categories = new List<string> { "主题" } } });
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "debug-plus", DisplayName = "Debug Plus", Publisher = "FreePress", Description = "高级调试器", Version = "1.5.0", Categories = new List<string> { "调试" } } });
            _allExtensions.Add(new ExtensionInfo { Manifest = new ExtensionManifest_Old19 { Name = "ai-assist", DisplayName = "AI Assistant", Publisher = "FreePress", Description = "AI 辅助编码", Version = "0.9.0", Categories = new List<string> { "AI" } } });
        }

        private void Filter()
        {
            string q = _searchBox.Text.Trim().ToLowerInvariant();
            _list.Items.Clear();
            foreach (var e in _allExtensions.Where(e => string.IsNullOrEmpty(q) || (e.Manifest?.DisplayName ?? "").ToLowerInvariant().Contains(q) || (e.Manifest?.Description ?? "").ToLowerInvariant().Contains(q)))
            {
                string status = e.State == ExtensionState.Installed || e.State == ExtensionState.Activated ? "✓ 已安装" : "⬇ 安装";
                _list.Items.Add(string.Format("[{0}] {1} v{2} — {3}  ({4})", status, e.Manifest?.DisplayName ?? "", e.Manifest?.Version ?? "", e.Manifest?.Description ?? "", e.Manifest?.Categories != null && e.Manifest.Categories.Count > 0 ? string.Join(", ", e.Manifest.Categories) : ""));
            }
        }

        private void ToggleInstall(ExtensionInfo ext)
        {
            bool wasInstalled = ext.State == ExtensionState.Installed || ext.State == ExtensionState.Activated;
            ext.State = wasInstalled ? ExtensionState.Uninstalled : ExtensionState.Installed;
            if (!wasInstalled) OnInstall?.Invoke(ext); else OnUninstall?.Invoke(ext);
            NotificationService.Instance.Info(!wasInstalled ? "已安装: " + (ext.Manifest?.DisplayName ?? "") : "已卸载: " + (ext.Manifest?.DisplayName ?? ""));
            Filter();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  168. Terminal Service Enhanced 终端服务增强 — 参考: workbench/contrib/terminal/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE TerminalProfile
    public sealed class TerminalProfile
    {
        public string Name { get; set; }
        public string Shell { get; set; }
        public bool IsDefault { get; set; }
    }
#endif // TerminalProfile

    public sealed class TerminalServiceEnhanced
    {
        private static readonly Lazy<TerminalServiceEnhanced> _instance = new Lazy<TerminalServiceEnhanced>(() => new TerminalServiceEnhanced());
        public static TerminalServiceEnhanced Instance => _instance.Value;
        private readonly List<TerminalProfile> _profiles = new List<TerminalProfile>();
        private readonly List<Process> _activeTerminals = new List<Process>();
        public Action<string> OnOutput { get; set; }

        private TerminalServiceEnhanced()
        {
            _profiles.Add(new TerminalProfile { Name = "PowerShell", ShellPath = "powershell.exe", AutoDetected = true });
            _profiles.Add(new TerminalProfile { Name = "CMD", ShellPath = "cmd.exe", AutoDetected = true });
            _profiles.Add(new TerminalProfile { Name = "Git Bash", ShellPath = "git-bash.exe", AutoDetected = true });
            _profiles.Add(new TerminalProfile { Name = "WSL", ShellPath = "wsl.exe", AutoDetected = true });
        }

        public List<TerminalProfile> GetProfiles() => _profiles.ToList();
        public TerminalProfile GetDefault() => _profiles.FirstOrDefault() ?? new TerminalProfile { Name = "CMD", ShellPath = "cmd.exe" };

        public void Execute(string command, string workingDir = null)
        {
            var profile = GetDefault();
            try
            {
                var psi = new ProcessStartInfo { FileName = profile.ShellPath, Arguments = "/c " + command, WorkingDirectory = workingDir ?? Environment.CurrentDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (s, e) => { if (e.Data != null) OnOutput?.Invoke(e.Data + "\n"); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) OnOutput?.Invoke("[ERR] " + e.Data + "\n"); };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                _activeTerminals.Add(p);
                p.Exited += (s, e) => { _activeTerminals.Remove(p); OnOutput?.Invoke("[进程退出，代码: " + p.ExitCode + "]\n"); };
            }
            catch (Exception ex) { OnOutput?.Invoke("[错误: " + ex.Message + "]\n"); }
        }

        public void KillAll() { foreach (var p in _activeTerminals) try { p.Kill(); } catch { } _activeTerminals.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  169. External Terminal 外部终端 — 参考: workbench/contrib/externalTerminal/
    // ════════════════════════════════════════════════════════════════

    public sealed class ExternalTerminalService
    {
        private static readonly Lazy<ExternalTerminalService> _instance = new Lazy<ExternalTerminalService>(() => new ExternalTerminalService());
        public static ExternalTerminalService Instance => _instance.Value;
        private ExternalTerminalService() { }

        public void Open(string workingDir = null)
        {
            try { Process.Start(new ProcessStartInfo { FileName = "cmd.exe", WorkingDirectory = workingDir ?? Environment.CurrentDirectory, UseShellExecute = true }); }
            catch { try { Process.Start("cmd.exe", workingDir != null ? "/k cd /d " + workingDir : ""); } catch { } }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  170. Webview Panel — 参考: workbench/contrib/webviewPanel/
    // ════════════════════════════════════════════════════════════════

    public sealed class WebviewPanelWindow : Window
    {
        public WebviewPanelWindow(string title, string htmlContent)
        {
            Title = title ?? "Webview"; Width = 900; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            try { var wb = new System.Windows.Controls.WebBrowser(); wb.NavigateToString(htmlContent ?? "<html><body><h1>Webview</h1></body></html>"); Content = wb; }
            catch { Content = new TextBlock { Text = "无法创建 Webview", Margin = new Thickness(16) }; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  171. Custom Editor — 参考: workbench/contrib/customEditor/
    // ════════════════════════════════════════════════════════════════

    public sealed class CustomEditorInfo
    {
        public string Id { get; set; }
        public string ViewType { get; set; }
        public string DisplayName { get; set; }
        public string[] FileExtensions { get; set; }
        public Func<string, UIElement> CreateEditor { get; set; }
    }

    public sealed class CustomEditorService
    {
        private static readonly Lazy<CustomEditorService> _instance = new Lazy<CustomEditorService>(() => new CustomEditorService());
        public static CustomEditorService Instance => _instance.Value;
        private readonly List<CustomEditorInfo> _editors = new List<CustomEditorInfo>();
        private CustomEditorService() { }
        public void Register(CustomEditorInfo info) { _editors.Add(info); }
        public CustomEditorInfo FindForFile(string filePath) { var ext = Path.GetExtension(filePath).ToLowerInvariant(); return _editors.FirstOrDefault(e => e.FileExtensions != null && e.FileExtensions.Contains(ext)); }
        public UIElement CreateEditor(string filePath) { var info = FindForFile(filePath); return info?.CreateEditor?.Invoke(filePath); }
        public List<CustomEditorInfo> GetAll() => _editors.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  172. Notebook Editor — 参考: workbench/contrib/notebook/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE NotebookCell
    public sealed class NotebookCell
    {
        public string CellType { get; set; } = "code";
        public string Source { get; set; }
        public string Output { get; set; }
        public string Language { get; set; } = "python";
    }
#endif // NotebookCell

    public sealed class NotebookEditorWindow : Window
    {
        private readonly StackPanel _cellsPanel;
        private readonly List<NotebookCell> _cells = new List<NotebookCell>();
        public Func<string, string, string> CellEvaluator { get; set; }

        public NotebookEditorWindow(string title = "笔记本")
        {
            Title = title; Width = 800; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var scrollViewer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var mainPanel = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnAddCode = new Button { Content = "+ 代码", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnAddMd = new Button { Content = "+ 文本", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnRunAll = new Button { Content = "▶ 全部运行", Padding = new Thickness(8, 2, 8, 2) };
            toolbar.Children.Add(btnAddCode); toolbar.Children.Add(btnAddMd); toolbar.Children.Add(btnRunAll);
            DockPanel.SetDock(toolbar, Dock.Top); mainPanel.Children.Add(toolbar);
            _cellsPanel = new StackPanel();
            mainPanel.Children.Add(_cellsPanel);
            scrollViewer.Content = mainPanel; Content = scrollViewer;
            btnAddCode.Click += (s, e) => AddCell("code");
            btnAddMd.Click += (s, e) => AddCell("markdown");
            btnRunAll.Click += (s, e) => RunAll();
        }

        private void AddCell(string type)
        {
            var cell = new NotebookCell { Kind = type == "code" ? NotebookCellKind.Code : NotebookCellKind.Markup, Source = "" };
            _cells.Add(cell);
            var border = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(4), BorderThickness = new Thickness(1) };
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);
            var sp = new StackPanel();
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var label = new TextBlock { Text = type == "code" ? "代码" : "文本", FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 0, 8, 0) };
            IdeTheme.ForeDim(label); header.Children.Add(label);
            if (type == "code") { var runBtn = new Button { Content = "▶", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) }; var delBtn = new Button { Content = "✕", Padding = new Thickness(4, 1, 4, 1) }; header.Children.Add(runBtn); header.Children.Add(delBtn); runBtn.Click += (s, e) => RunCell(cell); delBtn.Click += (s, e) => { _cells.Remove(cell); _cellsPanel.Children.Remove(border); }; }
            sp.Children.Add(header);
            var editor = new TextEditor { FontFamily = new FontFamily("Consolas"), FontSize = 12, MinHeight = 40, Padding = new Thickness(4) };
            IdeTheme.Bind(editor, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            editor.Document.TextChanged += (s, e) => cell.Source = editor.Document.Text;
            sp.Children.Add(editor);
            if (type == "code") { var output = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap }; IdeTheme.ForeDim(output); sp.Children.Add(output); cell.Outputs = new List<string>(); }
            border.Child = sp; _cellsPanel.Children.Add(border);
        }

        private void RunCell(NotebookCell cell) { if (cell.Kind != NotebookCellKind.Code || string.IsNullOrEmpty(cell.Source)) return; try { var result = CellEvaluator?.Invoke(cell.Source, cell.Language) ?? "(无结果)"; cell.Outputs = new List<string> { result }; } catch (Exception ex) { cell.Outputs = new List<string> { "错误: " + ex.Message }; } RefreshOutputs(); }
        private void RunAll() { foreach (var c in _cells) RunCell(c); }
        private void RefreshOutputs()
        {
            int idx = 0;
            foreach (var child in _cellsPanel.Children.OfType<Border>())
            {
                if (idx < _cells.Count && _cells[idx].Kind == NotebookCellKind.Code) { var sp = child.Child as StackPanel; if (sp != null && sp.Children.Count >= 3) { var output = sp.Children[2] as TextBlock; if (output != null) output.Text = "→ " + (_cells[idx].Outputs != null && _cells[idx].Outputs.Count > 0 ? _cells[idx].Outputs[0] : ""); } }
                idx++;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  173. Language Detection — 参考: workbench/contrib/languageDetection/
    // ════════════════════════════════════════════════════════════════

    public sealed class LanguageDetector
    {
        private static readonly Dictionary<string, (string lang, double score)> Patterns = new Dictionary<string, (string, double)>
        {
            { @"^\s*\(\s*defun\s+", ("lisp", 0.95) },
            { @"^\s*\(\s*defvar\s+", ("lisp", 0.9) },
            { @"^\s*using\s+System", ("csharp", 0.9) },
            { @"^\s*namespace\s+\w+", ("csharp", 0.85) },
            { @"^\s*import\s+", ("python", 0.8) },
            { @"^\s*def\s+\w+\(", ("python", 0.9) },
            { @"^\s*package\s+\w+", ("go", 0.8) },
            { @"^\s*func\s+\w+\(", ("go", 0.9) },
            { @"^\s*fn\s+\w+\(", ("rust", 0.9) },
            { @"^\s*<!DOCTYPE\s+html", ("html", 0.95) },
            { @"^\s*<\?xml", ("xml", 0.95) },
        };

        public static string Detect(string content, string fileExtension = null)
        {
            if (!string.IsNullOrEmpty(fileExtension))
            {
                switch (fileExtension.ToLowerInvariant())
                {
                    case ".lisp": case ".lsp": case ".cl": case ".el": return "lisp";
                    case ".cs": return "csharp";
                    case ".py": return "python";
                    case ".js": return "javascript";
                    case ".ts": return "typescript";
                    case ".go": return "go";
                    case ".rs": return "rust";
                    case ".java": return "java";
                    case ".html": return "html";
                    case ".xml": return "xml";
                    case ".json": return "json";
                    case ".css": return "css";
                    case ".md": return "markdown";
                }
            }
            if (string.IsNullOrEmpty(content)) return "plaintext";
            var lines = content.Split('\n');
            var scores = new Dictionary<string, double>();
            foreach (var line in lines.Take(50)) foreach (var kv in Patterns) if (Regex.IsMatch(line, kv.Key, RegexOptions.Multiline)) scores[kv.Value.lang] = scores.GetValueOrDefault(kv.Value.lang) + kv.Value.score;
            return scores.Count > 0 ? scores.OrderByDescending(kv => kv.Value).First().Key : "plaintext";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  174. External URI Opener — 参考: workbench/contrib/externalUriOpener/
    // ════════════════════════════════════════════════════════════════

    public sealed class ExternalUriOpener
    {
        public static void Open(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch { try { Process.Start("cmd.exe", "/c start " + uri); } catch { } }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  175. Splash Screen — 参考: workbench/contrib/splash/
    // ════════════════════════════════════════════════════════════════

    public sealed class SplashScreenWindow : Window
    {
        public SplashScreenWindow()
        {
            Width = 500; Height = 300; WindowStyle = WindowStyle.None; AllowsTransparency = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromArgb(240, 30, 30, 30));
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var title = new TextBlock { Text = "FreePress IDE", FontSize = 32, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
            var subtitle = new TextBlock { Text = "加载中...", FontSize = 14, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(title); panel.Children.Add(subtitle);
            Content = panel;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => { timer.Stop(); Close(); };
            timer.Start();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  176. Share Service — 参考: workbench/contrib/share/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE ShareService
    public sealed class ShareService
    {
        private static readonly Lazy<ShareService> _instance = new Lazy<ShareService>(() => new ShareService());
        public static ShareService Instance => _instance.Value;
        private ShareService() { }

        public void ShareToClipboard(string content) { try { Clipboard.SetText(content); NotificationService.Instance.Info("已复制到剪贴板"); } catch { } }
        public void ShareAsFile(string content, string suggestedName = "snippet.txt") { var dlg = new Microsoft.Win32.SaveFileDialog { FileName = suggestedName, Filter = "所有文件|*.*" }; if (dlg.ShowDialog() == true) { try { File.WriteAllText(dlg.FileName, content); NotificationService.Instance.Info("已保存: " + dlg.FileName); } catch { } } }
        public void ShareToEmail(string subject, string body) { try { Process.Start("mailto:?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body)); } catch { } }
    }
#endif // ShareService

    // ════════════════════════════════════════════════════════════════
    //  177. Survey Service — 参考: workbench/contrib/surveys/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SurveyService
    public sealed class SurveyService
    {
        private static readonly Lazy<SurveyService> _instance = new Lazy<SurveyService>(() => new SurveyService());
        public static SurveyService Instance => _instance.Value;
        public bool Enabled { get; set; } = true;
        public DateTime? LastShown { get; private set; }
        private SurveyService() { }
        public bool ShouldShowSurvey() { if (!Enabled) return false; if (LastShown.HasValue && (DateTime.Now - LastShown.Value).TotalDays < 30) return false; return true; }
        public void ShowSurvey(Window owner) { if (!ShouldShowSurvey()) return; LastShown = DateTime.Now; var result = MessageBox.Show(owner, "我们正在收集用户反馈，以改进 FreePress IDE。\n是否愿意完成一个简短调查？", "用户调查", MessageBoxButton.YesNo, MessageBoxImage.Question); if (result == MessageBoxResult.Yes) ExternalUriOpener.Open("https://forms.example.com/freepress-ide-survey"); TelemetryService.Instance.TrackEvent("survey.shown"); }
    }
#endif // SurveyService

    // ════════════════════════════════════════════════════════════════
    //  178. Tags Service — 参考: workbench/contrib/tags/
    // ════════════════════════════════════════════════════════════════

    public sealed class Tag
    {
        public string Name { get; set; }
        public string Color { get; set; } = "#4A9EFF";
        public List<string> Files { get; set; } = new List<string>();
    }

    public sealed class TagsService
    {
        private static readonly Lazy<TagsService> _instance = new Lazy<TagsService>(() => new TagsService());
        public static TagsService Instance => _instance.Value;
        private readonly Dictionary<string, Tag> _tags = new Dictionary<string, Tag>(StringComparer.OrdinalIgnoreCase);
        public Action OnChanged { get; set; }
        private TagsService() { }
        public void AddTag(string name, string color = null) { if (!_tags.ContainsKey(name)) { _tags[name] = new Tag { Name = name, Color = color ?? "#4A9EFF" }; OnChanged?.Invoke(); } }
        public void TagFile(string tagName, string filePath) { AddTag(tagName); _tags[tagName].Files.Add(filePath); OnChanged?.Invoke(); }
        public void RemoveTag(string name) { _tags.Remove(name); OnChanged?.Invoke(); }
        public List<Tag> GetAll() => _tags.Values.ToList();
        public List<Tag> GetTagsForFile(string filePath) => _tags.Values.Where(t => t.Files.Contains(filePath)).ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  179. Relauncher — 参考: workbench/contrib/relauncher/
    // ════════════════════════════════════════════════════════════════

    public sealed class Relauncher
    {
        private static readonly Lazy<Relauncher> _instance = new Lazy<Relauncher>(() => new Relauncher());
        public static Relauncher Instance => _instance.Value;
        public bool RestartRequested { get; private set; }
        private Relauncher() { }
        public void RequestRestart(string reason = null) { RestartRequested = true; NotificationService.Instance.Info("需要重启" + (reason != null ? ": " + reason : "")); }
        public void Restart() { try { Process.Start(Application.ResourceAssembly.Location); Application.Current?.Shutdown(); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  180. Update Service — 参考: workbench/contrib/update/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE UpdateService
    public sealed class UpdateService
    {
        private static readonly Lazy<UpdateService> _instance = new Lazy<UpdateService>(() => new UpdateService());
        public static UpdateService Instance => _instance.Value;
        public string CurrentVersion { get; } = "1.0.0";
        public string LatestVersion { get; private set; }
        public bool UpdateAvailable { get; private set; }
        public Action OnUpdateAvailable { get; set; }
        private UpdateService() { }

        public async void CheckForUpdates()
        {
            await Task.Run(() =>
            {
                try
                {
                    // 模拟检查更新
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        LatestVersion = "1.0.0";
                        UpdateAvailable = false;
                        OnUpdateAvailable?.Invoke();
                    });
                }
                catch { }
            });
        }

        public void ShowUpdateDialog(Window owner)
        {
            var result = MessageBox.Show(owner, "FreePress IDE " + (LatestVersion ?? CurrentVersion) + " 已发布。\n是否立即更新？", "可用更新", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (result == MessageBoxResult.Yes) ExternalUriOpener.Open("https://freepress-ide.example.com/download");
        }
    }
#endif // UpdateService

    // ════════════════════════════════════════════════════════════════
    //  181. Logs Service — 参考: workbench/contrib/logs/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE LogsService
    public sealed class LogsService
    {
        private static readonly Lazy<LogsService> _instance = new Lazy<LogsService>(() => new LogsService());
        public static LogsService Instance => _instance.Value;
        private readonly Dictionary<string, StringBuilder> _logs = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
        public Action<string, string> OnLog { get; set; }
        private LogsService() { _logs["main"] = new StringBuilder(); _logs["editor"] = new StringBuilder(); _logs["extension"] = new StringBuilder(); }

        public void Log(string channel, string message)
        {
            if (!_logs.ContainsKey(channel)) _logs[channel] = new StringBuilder();
            _logs[channel].AppendLine("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message);
            OnLog?.Invoke(channel, message);
        }

        public string GetLogs(string channel = "main") => _logs.TryGetValue(channel, out var sb) ? sb.ToString() : "";
        public List<string> GetChannels() => _logs.Keys.ToList();
        public void Clear(string channel = null) { if (channel != null) { if (_logs.ContainsKey(channel)) _logs[channel].Clear(); } else foreach (var sb in _logs.Values) sb.Clear(); }
    }
#endif // LogsService

    // ════════════════════════════════════════════════════════════════
    //  182. Localization 本地化 — 参考: workbench/contrib/localization/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE LocalizationService
    public sealed class LocalizationService
    {
        private static readonly Lazy<LocalizationService> _instance = new Lazy<LocalizationService>(() => new LocalizationService());
        public static LocalizationService Instance => _instance.Value;
        public string CurrentLanguage { get; private set; } = "zh-CN";
        private readonly Dictionary<string, Dictionary<string, string>> _translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private LocalizationService()
        {
            _translations["zh-CN"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "file", "文件" }, { "edit", "编辑" }, { "view", "视图" }, { "window", "窗口" }, { "help", "帮助" },
                { "open", "打开" }, { "save", "保存" }, { "close", "关闭" }, { "undo", "撤销" }, { "redo", "重做" },
                { "copy", "复制" }, { "cut", "剪切" }, { "paste", "粘贴" }, { "find", "查找" }, { "replace", "替换" },
                { "run", "运行" }, { "debug", "调试" }, { "build", "构建" }, { "test", "测试" },
                { "settings", "设置" }, { "extensions", "扩展" }, { "terminal", "终端" }, { "output", "输出" },
            };
            _translations["en-US"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "file", "File" }, { "edit", "Edit" }, { "view", "View" }, { "window", "Window" }, { "help", "Help" },
                { "open", "Open" }, { "save", "Save" }, { "close", "Close" }, { "undo", "Undo" }, { "redo", "Redo" },
            };
        }

        public void SetLanguage(string lang) { CurrentLanguage = lang; }
        public string T(string key) { if (_translations.TryGetValue(CurrentLanguage, out var dict) && dict.TryGetValue(key, out var val)) return val; return key; }
        public List<string> GetAvailableLanguages() => _translations.Keys.ToList();
    }
#endif // LocalizationService

    // ════════════════════════════════════════════════════════════════
    //  183. Emergency Alert 紧急告警 — 参考: workbench/contrib/emergencyAlert/
    // ════════════════════════════════════════════════════════════════

    public sealed class EmergencyAlertService
    {
        private static readonly Lazy<EmergencyAlertService> _instance = new Lazy<EmergencyAlertService>(() => new EmergencyAlertService());
        public static EmergencyAlertService Instance => _instance.Value;
        private EmergencyAlertService() { }

        public void ShowAlert(Window owner, string title, string message, string severity = "warning")
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                var win = new Window { Title = "⚠ " + title, Width = 450, Height = 250, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner, Topmost = true };
                IdeTheme.Apply(win);
                var panel = new StackPanel { Margin = new Thickness(16) };
                var icon = severity == "critical" ? "🔴" : severity == "warning" ? "🟡" : "🔵";
                var titleTb = new TextBlock { Text = icon + " " + title, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
                IdeTheme.Fore(titleTb); panel.Children.Add(titleTb);
                var msgTb = new TextBlock { Text = message, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
                IdeTheme.Fore(msgTb); panel.Children.Add(msgTb);
                var btn = new Button { Content = "确定", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
                btn.Click += (s, e) => win.Close();
                panel.Children.Add(btn);
                win.Content = panel;
                win.ShowDialog();
            });
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  184. Metered Connection 计量连接 — 参考: workbench/contrib/meteredConnection/
    // ════════════════════════════════════════════════════════════════

    public sealed class MeteredConnectionService
    {
        private static readonly Lazy<MeteredConnectionService> _instance = new Lazy<MeteredConnectionService>(() => new MeteredConnectionService());
        public static MeteredConnectionService Instance => _instance.Value;
        public bool IsMetered { get; set; } = false;
        public bool AutoDownloadOnWifi { get; set; } = true;
        private MeteredConnectionService() { }

        public bool ShouldDownload() => !IsMetered || !AutoDownloadOnWifi ? !IsMetered : true;
        public void NotifyMetered() { if (IsMetered) NotificationService.Instance.Info("当前使用计量网络连接，已暂停自动下载"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  185. Policy Export 策略导出 — 参考: workbench/contrib/policyExport/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE PolicyService
    public sealed class PolicyService
    {
        private static readonly Lazy<PolicyService> _instance = new Lazy<PolicyService>(() => new PolicyService());
        public static PolicyService Instance => _instance.Value;
        private readonly Dictionary<string, object> _policies = new Dictionary<string, object>();
        private PolicyService() { }
        public void SetPolicy(string name, object value) { _policies[name] = value; }
        public T GetPolicy<T>(string name) { return _policies.TryGetValue(name, out var v) ? (T)v : default; }
        public Dictionary<string, object> GetAllPolicies() => new Dictionary<string, object>(_policies);
        public string ExportToJson() { var sb = new StringBuilder("{\n"); foreach (var kv in _policies) sb.AppendLine("  \"" + kv.Key + "\": \"" + kv.Value + "\","); sb.AppendLine("}"); return sb.ToString(); }
    }
#endif // PolicyService

    // ════════════════════════════════════════════════════════════════
    //  186. Scroll Locking 滚动锁定 — 参考: workbench/contrib/scrollLocking/
    // ════════════════════════════════════════════════════════════════

    public sealed class ScrollLockService
    {
        private static readonly Lazy<ScrollLockService> _instance = new Lazy<ScrollLockService>(() => new ScrollLockService());
        public static ScrollLockService Instance => _instance.Value;
        public bool IsLocked { get; private set; }
        public Action<bool> OnLockChanged { get; set; }
        private ScrollLockService() { }
        public void Toggle() { IsLocked = !IsLocked; OnLockChanged?.Invoke(IsLocked); }
        public void Lock() { IsLocked = true; OnLockChanged?.Invoke(true); }
        public void Unlock() { IsLocked = false; OnLockChanged?.Invoke(false); }
    }

    // ════════════════════════════════════════════════════════════════
    //  187. Image Carousel 图片轮播 — 参考: workbench/contrib/imageCarousel/
    // ════════════════════════════════════════════════════════════════

    public sealed class ImageCarouselWindow : Window
    {
        private readonly List<string> _imagePaths;
        private int _currentIndex = 0;
        private readonly Image _image;
        private readonly DispatcherTimer _timer;

        public ImageCarouselWindow(List<string> imagePaths, double intervalSeconds = 5)
        {
            _imagePaths = imagePaths ?? new List<string>();
            Title = "图片轮播"; Width = 800; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            _image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            var btnPrev = new Button { Content = "◀", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 4, 0) };
            var btnNext = new Button { Content = "▶", Padding = new Thickness(12, 4, 12, 4) };
            btnPrev.Click += (s, e) => Prev(); btnNext.Click += (s, e) => Next();
            toolbar.Children.Add(btnPrev); toolbar.Children.Add(btnNext);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            panel.Children.Add(_image);
            Content = panel;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(intervalSeconds) };
            _timer.Tick += (s, e) => Next();
            if (_imagePaths.Count > 0) { ShowImage(0); _timer.Start(); }
            Closed += (s, e) => _timer.Stop();
        }

        private void ShowImage(int index) { if (_imagePaths.Count == 0) return; _currentIndex = (index + _imagePaths.Count) % _imagePaths.Count; try { var bmp = new System.Windows.Media.Imaging.BitmapImage(); bmp.BeginInit(); bmp.UriSource = new Uri(_imagePaths[_currentIndex]); bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bmp.EndInit(); _image.Source = bmp; } catch { } }
        private void Next() { ShowImage(_currentIndex + 1); }
        private void Prev() { ShowImage(_currentIndex - 1); }
    }

    // ════════════════════════════════════════════════════════════════
    //  188. Onboarding 引导 — 参考: workbench/contrib/onboarding/
    // ════════════════════════════════════════════════════════════════

    public sealed class OnboardingWindow : Window
    {
        public Action OnComplete { get; set; }
        private int _step = 0;
        private readonly TextBlock _title;
        private readonly TextBlock _content;
        private readonly Button _btnNext;
        private readonly Button _btnSkip;

        private readonly (string title, string content)[] _steps = new[]
        {
            ("欢迎使用 FreePress IDE", "本引导将帮助你快速上手 IDE 的核心功能。\n\n你可以随时跳过此引导。"),
            ("编辑器基础", "Ctrl+N 新建文件，Ctrl+O 打开文件，Ctrl+S 保存。\n\nCtrl+F 查找，Ctrl+H 替换，Ctrl+G 跳转行。"),
            ("代码智能", "Ctrl+Space 触发代码补全。\nF12 转到定义，Shift+F12 查找引用。\nCtrl+. 代码操作（快速修复）。"),
            ("Git 集成", "内置 Git 管理器支持暂存、提交、历史查看。\n\n点击状态栏的 Git 图标打开管理器。"),
            ("扩展与主题", "在扩展面板（Ctrl+Shift+X）安装扩展。\n在设置中自定义主题和快捷键。"),
            ("开始编码", "引导完成！你现在可以开始使用 IDE 了。\n\n按 Ctrl+Shift+P 打开命令面板查看所有命令。"),
        };

        public OnboardingWindow()
        {
            Title = "FreePress IDE 引导"; Width = 500; Height = 350;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(24) };
            _title = new TextBlock { FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 16) };
            IdeTheme.Fore(_title); DockPanel.SetDock(_title, Dock.Top); panel.Children.Add(_title);
            _content = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
            IdeTheme.Fore(_content); panel.Children.Add(_content);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _btnSkip = new Button { Content = "跳过", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            _btnNext = new Button { Content = "下一步 →", Padding = new Thickness(12, 4, 12, 4) };
            _btnSkip.Click += (s, e) => { OnComplete?.Invoke(); Close(); };
            _btnNext.Click += (s, e) => { _step++; if (_step >= _steps.Length) { OnComplete?.Invoke(); Close(); } else ShowStep(); };
            btnPanel.Children.Add(_btnSkip); btnPanel.Children.Add(_btnNext);
            DockPanel.SetDock(btnPanel, Dock.Bottom); panel.Children.Add(btnPanel);
            Content = panel;
            ShowStep();
        }

        private void ShowStep() { _title.Text = _steps[_step].title; _content.Text = _steps[_step].content; if (_step == _steps.Length - 1) _btnNext.Content = "完成 ✓"; }
    }

    // ════════════════════════════════════════════════════════════════
    //  189. Welcome Walkthrough 欢迎引导 — 参考: workbench/contrib/welcomeWalkthrough/
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE WalkthroughStep
    public sealed class WalkthroughStep
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string MediaPath { get; set; }
        public Action OnActivate { get; set; }
    }
#endif // WalkthroughStep

    public sealed class WalkthroughWindow : Window
    {
        private readonly List<WalkthroughStep> _steps;
        private int _current = 0;
        private readonly TextBlock _titleLb;
        private readonly TextBlock _descLb;
        private readonly ListBox _stepList;
        private readonly Button _btnPrev;
        private readonly Button _btnNext;

        public WalkthroughWindow(List<WalkthroughStep> steps)
        {
            _steps = steps ?? new List<WalkthroughStep>();
            Title = "功能引导"; Width = 700; Height = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _stepList = new ListBox { FontSize = 12 }; IdeTheme.Bind(_stepList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _stepList.SelectionChanged += (s, e) => { if (_stepList.SelectedIndex >= 0 && _stepList.SelectedIndex < _steps.Count) { _current = _stepList.SelectedIndex; ShowCurrent(); } };
            Grid.SetColumn(_stepList, 0); grid.Children.Add(_stepList);

            var rightPanel = new DockPanel { Margin = new Thickness(16) };
            _titleLb = new TextBlock { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
            IdeTheme.Fore(_titleLb); DockPanel.SetDock(_titleLb, Dock.Top); rightPanel.Children.Add(_titleLb);
            _descLb = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
            IdeTheme.Fore(_descLb); rightPanel.Children.Add(_descLb);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            _btnPrev = new Button { Content = "← 上一步", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 8, 0) };
            _btnNext = new Button { Content = "下一步 →", Padding = new Thickness(8, 2, 8, 2) };
            _btnPrev.Click += (s, e) => { if (_current > 0) { _current--; ShowCurrent(); } };
            _btnNext.Click += (s, e) => { if (_current < _steps.Count - 1) { _current++; ShowCurrent(); } else Close(); };
            btnPanel.Children.Add(_btnPrev); btnPanel.Children.Add(_btnNext);
            DockPanel.SetDock(btnPanel, Dock.Bottom); rightPanel.Children.Add(btnPanel);
            Grid.SetColumn(rightPanel, 1); grid.Children.Add(rightPanel);

            Content = grid;
            foreach (var step in _steps) _stepList.Items.Add(step.Title);
            if (_steps.Count > 0) { _stepList.SelectedIndex = 0; ShowCurrent(); }
        }

        private void ShowCurrent()
        {
            if (_current < 0 || _current >= _steps.Count) return;
            _titleLb.Text = _steps[_current].Title;
            _descLb.Text = _steps[_current].Description;
            _steps[_current].OnActivate?.Invoke();
            _stepList.SelectedIndex = _current;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  190. Canvas Service 画布服务 — 参考: workbench/contrib/canvases/
    // ════════════════════════════════════════════════════════════════

    public sealed class CanvasWindow : Window
    {
        private readonly InkCanvas _canvas;
        private readonly ComboBox _colorCombo;
        private readonly ComboBox _sizeCombo;

        public CanvasWindow()
        {
            Title = "画布"; Width = 900; Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            _colorCombo = new ComboBox { Width = 80, Margin = new Thickness(0, 0, 4, 0) };
            _colorCombo.Items.Add("黑色"); _colorCombo.Items.Add("红色"); _colorCombo.Items.Add("蓝色"); _colorCombo.Items.Add("绿色");
            _colorCombo.SelectedIndex = 0;
            _sizeCombo = new ComboBox { Width = 60, Margin = new Thickness(0, 0, 4, 0) };
            _sizeCombo.Items.Add("1"); _sizeCombo.Items.Add("2"); _sizeCombo.Items.Add("5"); _sizeCombo.Items.Add("10");
            _sizeCombo.SelectedIndex = 1;
            var btnClear = new Button { Content = "清除", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnSave = new Button { Content = "保存", Padding = new Thickness(8, 2, 8, 2) };
            toolbar.Children.Add(_colorCombo); toolbar.Children.Add(_sizeCombo); toolbar.Children.Add(btnClear); toolbar.Children.Add(btnSave);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);

            _canvas = new InkCanvas { Background = Brushes.White };
            panel.Children.Add(_canvas);
            Content = panel;

            _colorCombo.SelectionChanged += (s, e) => UpdatePen();
            _sizeCombo.SelectionChanged += (s, e) => UpdatePen();
            btnClear.Click += (s, e) => _canvas.Strokes.Clear();
            btnSave.Click += (s, e) => SaveCanvas();
            UpdatePen();
        }

        private void UpdatePen()
        {
            var color = _colorCombo.SelectedIndex == 0 ? Colors.Black : _colorCombo.SelectedIndex == 1 ? Colors.Red : _colorCombo.SelectedIndex == 2 ? Colors.Blue : Colors.Green;
            int size = int.Parse((_sizeCombo.SelectedItem ?? "2").ToString());
            _canvas.DefaultDrawingAttributes = new System.Windows.Ink.DrawingAttributes { Color = color, Width = size * 2, Height = size * 2 };
        }

        private void SaveCanvas()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PNG|*.png", FileName = "canvas.png" };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)_canvas.ActualWidth, (int)_canvas.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(_canvas);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(dlg.FileName)) encoder.Save(fs);
                    NotificationService.Instance.Info("画布已保存: " + dlg.FileName);
                }
                catch (Exception ex) { NotificationService.Instance.Info("保存失败: " + ex.Message); }
            }
        }
    }
}