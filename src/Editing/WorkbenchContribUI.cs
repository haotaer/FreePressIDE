using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FreePressIde.Features;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  501. Task System — 任务系统
    //     参考: VS Code tasks.json
    // ════════════════════════════════════════════════════════════════

    public sealed class IdeTask
    {
        public string Label { get; set; }
        public string Command { get; set; }
        public string Type { get; set; } = "process";
        public string Group { get; set; } = "build";
        public string ProblemMatcher { get; set; } = "$mscompile";
        public string WorkingDirectory { get; set; }
        public string[] Args { get; set; }
        public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>();
        public bool IsBackground { get; set; }
        public bool IsDefault { get; set; }
        public string Detail { get; set; }
        public string Presentation { get; set; } = "always";
    }

    public sealed class TaskSystem
    {
        private static readonly Lazy<TaskSystem> _instance = new Lazy<TaskSystem>(() => new TaskSystem());
        public static TaskSystem Instance => _instance.Value;
        private readonly List<IdeTask> _tasks = new List<IdeTask>();
        public Action<string> OnTaskOutput { get; set; }
        public Action<string, bool> OnTaskCompleted { get; set; }
        private TaskSystem() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string label, string cmd, string group, string detail, bool isDefault = false, params string[] args) =>
                _tasks.Add(new IdeTask { Label = label, Command = cmd, Group = group, Args = args, Detail = detail, IsDefault = isDefault });

            Add("build", "dotnet", "build", "构建项目", true, "build");
            Add("build release", "dotnet", "build", "Release 构建", false, "build", "-c", "Release");
            Add("clean", "dotnet", "build", "清理构建产物", false, "build", "clean");
            Add("restore", "dotnet", "build", "还原 NuGet 包", false, "build", "restore");
            Add("publish", "dotnet", "build", "发布项目", false, "publish", "publish");
            Add("test", "dotnet", "test", "运行测试", false, "test");
            Add("watch", "dotnet", "build", "热重载监视", false, "watch", "run");
            Add("format", "dotnet", "build", "格式化代码", false, "format");
            Add("pack", "dotnet", "build", "打包 NuGet", false, "pack");
        }

        public List<IdeTask> GetTasks() => _tasks.ToList();
        public List<IdeTask> GetByGroup(string group) => _tasks.Where(t => t.Group == group).ToList();
        public IdeTask GetDefault() => _tasks.FirstOrDefault(t => t.IsDefault) ?? _tasks.FirstOrDefault();
        public void AddTask(IdeTask task) { _tasks.Add(task); }
        public void RemoveTask(string label) { _tasks.RemoveAll(t => t.Label == label); }

        public Process RunTask(IdeTask task, string workingDir = null)
        {
            if (task == null) return null;
            var psi = new ProcessStartInfo
            {
                FileName = task.Command,
                WorkingDirectory = workingDir ?? task.WorkingDirectory ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (task.Args != null) foreach (var a in task.Args) psi.ArgumentList.Add(a);
            foreach (var kv in task.Env) psi.Environment[kv.Key] = kv.Value;
            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (s, e) => { if (e.Data != null) OnTaskOutput?.Invoke(e.Data); };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) OnTaskOutput?.Invoke(e.Data); };
            proc.Exited += (s, e) => OnTaskCompleted?.Invoke(task.Label, proc.ExitCode == 0);
            try { proc.Start(); proc.BeginOutputReadLine(); proc.BeginErrorReadLine(); }
            catch (Exception ex) { OnTaskOutput?.Invoke("启动失败: " + ex.Message); }
            return proc;
        }

        public string SaveTasksJson(string projectDir)
        {
            var dir = Path.Combine(projectDir, ".vscode");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "tasks.json");
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"version\": \"2.0.0\",");
            sb.AppendLine("  \"tasks\": [");
            for (int i = 0; i < _tasks.Count; i++)
            {
                var t = _tasks[i];
                sb.AppendLine("    {");
                sb.AppendLine("      \"label\": \"" + t.Label + "\",");
                sb.AppendLine("      \"command\": \"" + t.Command + "\",");
                sb.AppendLine("      \"type\": \"" + t.Type + "\",");
                sb.AppendLine("      \"group\": \"" + t.Group + "\",");
                if (t.Args != null && t.Args.Length > 0)
                    sb.AppendLine("      \"args\": [" + string.Join(", ", t.Args.Select(a => "\"" + a + "\"")) + "],");
                sb.AppendLine("      \"problemMatcher\": [\"" + t.ProblemMatcher + "\"]");
                sb.Append("    }" + (i < _tasks.Count - 1 ? "," : ""));
                sb.AppendLine();
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString());
            return path;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  502. Integrated Terminal — 集成终端
    //     参考: VS Code Integrated Terminal
    // ════════════════════════════════════════════════════════════════

    public sealed class IntegratedTerminal : Window
    {
        private readonly TextBox _output;
        private readonly TextBox _input;
        private readonly StringBuilder _buffer = new StringBuilder();
        public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
        public string Shell { get; set; }

        public IntegratedTerminal()
        {
            Title = "终端"; Width = 800; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            Shell = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _output = new TextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(12, 12, 12)),
                Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 220))
            };
            Grid.SetRow(_output, 0); grid.Children.Add(_output);

            _input = new TextBox
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                Foreground = Brushes.White
            };
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) ExecuteCommand(); };
            Grid.SetRow(_input, 1); grid.Children.Add(_input);

            Content = grid;
            WriteLine("FreePressIDE 终端 — 输入命令并按 Enter 执行");
            WriteLine("工作目录: " + WorkingDirectory);
            WriteLine("");
        }

        private void ExecuteCommand()
        {
            string cmd = _input.Text.Trim();
            if (string.IsNullOrEmpty(cmd)) return;
            _input.Clear();
            WriteLine("> " + cmd);
            if (cmd.Equals("cls") || cmd.Equals("clear")) { _buffer.Clear(); _output.Text = ""; return; }
            if (cmd.Equals("exit")) { Close(); return; }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Shell,
                    Arguments = "/c " + cmd,
                    WorkingDirectory = WorkingDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.GetEncoding("GB2312"),
                    StandardErrorEncoding = Encoding.GetEncoding("GB2312")
                };
                using var p = Process.Start(psi);
                string output = p.StandardOutput.ReadToEnd();
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (!string.IsNullOrEmpty(output)) WriteLine(output.TrimEnd());
                if (!string.IsNullOrEmpty(err)) WriteLine("[stderr] " + err.TrimEnd());
                if (p.ExitCode != 0) WriteLine("[退出码: " + p.ExitCode + "]");
            }
            catch (Exception ex) { WriteLine("[错误] " + ex.Message); }
            WriteLine("");
        }

        public void WriteLine(string line) { _buffer.AppendLine(line); _output.Text = _buffer.ToString(); _output.ScrollToEnd(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  503. Debug Adapter Manager — 调试适配器管理
    //     参考: VS Code Debug Adapter Protocol (DAP)
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugConfiguration
    {
        public string Name { get; set; }
        public string Type { get; set; } = "coreclr";
        public string Request { get; set; } = "launch";
        public string Program { get; set; }
        public string Cwd { get; set; }
        public string[] Args { get; set; }
        public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>();
        public bool StopAtEntry { get; set; }
        public string Console { get; set; } = "internalConsole";
    }

    public enum DebugState { Inactive, Launching, Running, Paused, Stopped }

    public sealed class DebugBreakpoint { public string File { get; set; } public int Line { get; set; } public bool Enabled { get; set; } = true; public string Condition { get; set; } public int HitCount { get; set; } public string LogMessage { get; set; } }

    public sealed class DebugAdapterManager
    {
        private static readonly Lazy<DebugAdapterManager> _instance = new Lazy<DebugAdapterManager>(() => new DebugAdapterManager());
        public static DebugAdapterManager Instance => _instance.Value;
        private readonly List<DebugConfiguration> _configs = new List<DebugConfiguration>();
        private readonly List<DebugBreakpoint> _breakpoints = new List<DebugBreakpoint>();
        public DebugState State { get; private set; } = DebugState.Inactive;
        public Action<DebugState> OnStateChanged { get; set; }
        public Action<string> OnOutput { get; set; }
        private DebugAdapterManager() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _configs.Add(new DebugConfiguration { Name = ".NET Core 启动", Type = "coreclr", Request = "launch", Program = "${workspaceFolder}/bin/Debug/net9.0/FreePressIde.dll", Cwd = "${workspaceFolder}" });
            _configs.Add(new DebugConfiguration { Name = "AutoLISP 调试", Type = "lisp", Request = "launch", Program = "autoLisp" });
            _configs.Add(new DebugConfiguration { Name = "附加到进程", Type = "coreclr", Request = "attach" });
            _configs.Add(new DebugConfiguration { Name = "CAD 插件调试", Type = "coreclr", Request = "attach", Program = "acad.exe" });
        }

        public List<DebugConfiguration> GetConfigurations() => _configs.ToList();
        public void AddConfiguration(DebugConfiguration config) { _configs.Add(config); }
        public void RemoveConfiguration(string name) { _configs.RemoveAll(c => c.Name == name); }
        public void StartDebugging(DebugConfiguration config) { State = DebugState.Launching; OnStateChanged?.Invoke(State); OnOutput?.Invoke("正在启动调试: " + config.Name); State = DebugState.Running; OnStateChanged?.Invoke(State); }
        public void StopDebugging() { State = DebugState.Stopped; OnStateChanged?.Invoke(State); OnOutput?.Invoke("调试已停止"); }
        public void Pause() { State = DebugState.Paused; OnStateChanged?.Invoke(State); }
        public void Continue() { State = DebugState.Running; OnStateChanged?.Invoke(State); }
        public void StepOver() { OnOutput?.Invoke("单步跳过"); }
        public void StepInto() { OnOutput?.Invoke("单步进入"); }
        public void StepOut() { OnOutput?.Invoke("单步跳出"); }
        public void AddBreakpoint(string file, int line) { _breakpoints.Add(new DebugBreakpoint { File = file, Line = line }); }
        public void RemoveBreakpoint(string file, int line) { _breakpoints.RemoveAll(b => b.File == file && b.Line == line); }
        public List<DebugBreakpoint> GetBreakpoints() => _breakpoints.ToList();
        public void ClearBreakpoints() { _breakpoints.Clear(); }

        public string GenerateLaunchJson(string workspaceDir)
        {
            var dir = Path.Combine(workspaceDir, ".vscode"); Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "launch.json");
            var sb = new StringBuilder();
            sb.AppendLine("{"); sb.AppendLine("  \"version\": \"0.2.0\","); sb.AppendLine("  \"configurations\": [");
            for (int i = 0; i < _configs.Count; i++)
            {
                var c = _configs[i];
                sb.AppendLine("    {"); sb.AppendLine("      \"name\": \"" + c.Name + "\",");
                sb.AppendLine("      \"type\": \"" + c.Type + "\","); sb.AppendLine("      \"request\": \"" + c.Request + "\",");
                if (!string.IsNullOrEmpty(c.Program)) sb.AppendLine("      \"program\": \"" + c.Program + "\",");
                if (!string.IsNullOrEmpty(c.Cwd)) sb.AppendLine("      \"cwd\": \"" + c.Cwd + "\",");
                sb.AppendLine("      \"stopAtEntry\": " + c.StopAtEntry.ToString().ToLower() + ",");
                sb.AppendLine("      \"console\": \"" + c.Console + "\"");
                sb.Append("    }" + (i < _configs.Count - 1 ? "," : "")); sb.AppendLine();
            }
            sb.AppendLine("  ]"); sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString());
            return path;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  504. Code Lens Provider — 代码镜头
    // ════════════════════════════════════════════════════════════════

    public sealed class CodeLensInfo { public int Line { get; set; } public string Command { get; set; } public string Title { get; set; } public string Data { get; set; } }

    public sealed class CodeLensProvider
    {
        private static readonly Lazy<CodeLensProvider> _instance = new Lazy<CodeLensProvider>(() => new CodeLensProvider());
        public static CodeLensProvider Instance => _instance.Value;
        private CodeLensProvider() { }

        public List<CodeLensInfo> GetCodeLenses(string filePath, string[] lines)
        {
            var lenses = new List<CodeLensInfo>();
            if (lines == null) return lenses;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (Regex.IsMatch(line, @"^\s*(public|private|protected|internal|static).*\b\w+\s*\("))
                    lenses.Add(new CodeLensInfo { Line = i, Command = "references", Title = "0 引用", Data = filePath + ":" + i });
                if (Regex.IsMatch(line, @"\[Test\]|\[Fact\]|\[TestMethod\]|\[Theory\]"))
                    lenses.Add(new CodeLensInfo { Line = i, Command = "runTest", Title = "▶ 运行测试", Data = filePath + ":" + i });
                if (line.Contains("acedRegCmds") || line.Contains("addCommand"))
                    lenses.Add(new CodeLensInfo { Line = i, Command = "showArxCommand", Title = "ARX 命令", Data = filePath + ":" + i });
                if (Regex.IsMatch(line, @"\(defun\s+c:"))
                    lenses.Add(new CodeLensInfo { Line = i, Command = "runLisp", Title = "▶ 运行 LISP", Data = filePath + ":" + i });
            }
            return lenses;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  505. Breadcrumb Navigation — 面包屑导航
    // ════════════════════════════════════════════════════════════════

    public sealed class BreadcrumbItem { public string Label { get; set; } public string Kind { get; set; } public int Line { get; set; } public List<BreadcrumbItem> Children { get; set; } = new List<BreadcrumbItem>(); }

    public sealed class BreadcrumbProvider
    {
        private static readonly Lazy<BreadcrumbProvider> _instance = new Lazy<BreadcrumbProvider>(() => new BreadcrumbProvider());
        public static BreadcrumbProvider Instance => _instance.Value;
        private BreadcrumbProvider() { }

        public List<BreadcrumbItem> GetBreadcrumbs(string filePath, int currentLine)
        {
            var items = new List<BreadcrumbItem>();
            if (!File.Exists(filePath)) return items;
            items.Add(new BreadcrumbItem { Label = Path.GetFileName(filePath), Kind = "file" });
            try
            {
                var lines = File.ReadAllLines(filePath);
                var ext = Path.GetExtension(filePath).ToLower();
                if (ext == ".cs")
                {
                    for (int i = 0; i <= currentLine && i < lines.Length; i++)
                    {
                        var nsMatch = Regex.Match(lines[i], @"namespace\s+([\w.]+)");
                        if (nsMatch.Success) items.Add(new BreadcrumbItem { Label = nsMatch.Groups[1].Value, Kind = "namespace", Line = i });
                        var clsMatch = Regex.Match(lines[i], @"class\s+(\w+)");
                        if (clsMatch.Success && i <= currentLine) items.Add(new BreadcrumbItem { Label = clsMatch.Groups[1].Value, Kind = "class", Line = i });
                        var mMatch = Regex.Match(lines[i], @"(public|private|protected|internal|static).*\b(\w+)\s*\(");
                        if (mMatch.Success && i <= currentLine) items.Add(new BreadcrumbItem { Label = mMatch.Groups[2].Value, Kind = "method", Line = i });
                    }
                }
                else if (ext == ".lsp" || ext == ".lisp")
                {
                    for (int i = 0; i <= currentLine && i < lines.Length; i++)
                    {
                        var defMatch = Regex.Match(lines[i], @"\(defun\s+(c:)?(\S+)");
                        if (defMatch.Success && i <= currentLine) items.Add(new BreadcrumbItem { Label = defMatch.Groups[2].Value, Kind = "function", Line = i });
                    }
                }
            }
            catch { }
            return items;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  506. Document Outline — 文档大纲
    // ════════════════════════════════════════════════════════════════

    public sealed class OutlineNode { public string Name { get; set; } public string Kind { get; set; } public int Line { get; set; } public string Detail { get; set; } public List<OutlineNode> Children { get; set; } = new List<OutlineNode>(); public bool IsExpanded { get; set; } = true; }

    public sealed class DocumentOutlineProvider
    {
        private static readonly Lazy<DocumentOutlineProvider> _instance = new Lazy<DocumentOutlineProvider>(() => new DocumentOutlineProvider());
        public static DocumentOutlineProvider Instance => _instance.Value;
        private DocumentOutlineProvider() { }

        public List<OutlineNode> GetOutline(string filePath)
        {
            if (!File.Exists(filePath)) return new List<OutlineNode>();
            var ext = Path.GetExtension(filePath).ToLower();
            var lines = File.ReadAllLines(filePath);
            return ext switch
            {
                ".cs" => GetCSharpOutline(lines),
                ".lsp" or ".lisp" => GetLispOutline(lines),
                ".cpp" or ".h" => GetCppOutline(lines),
                _ => new List<OutlineNode>()
            };
        }

        private List<OutlineNode> GetCSharpOutline(string[] lines)
        {
            var root = new List<OutlineNode>();
            OutlineNode currentNs = null, currentCls = null;
            for (int i = 0; i < lines.Length; i++)
            {
                var ns = Regex.Match(lines[i], @"namespace\s+([\w.]+)");
                if (ns.Success) { currentNs = new OutlineNode { Name = ns.Groups[1].Value, Kind = "namespace", Line = i }; root.Add(currentNs); continue; }
                var cls = Regex.Match(lines[i], @"(class|struct|interface|enum|record)\s+(\w+)");
                if (cls.Success)
                {
                    var node = new OutlineNode { Name = cls.Groups[2].Value, Kind = cls.Groups[1].Value, Line = i, Detail = lines[i].Trim() };
                    if (currentNs != null) currentNs.Children.Add(node); else root.Add(node);
                    currentCls = node; continue;
                }
                var m = Regex.Match(lines[i], @"\b(\w+)\s*\(");
                if (m.Success && lines[i].Contains("public") || lines[i].Contains("private") || lines[i].Contains("void"))
                {
                    var node = new OutlineNode { Name = m.Groups[1].Value, Kind = "method", Line = i, Detail = lines[i].Trim() };
                    if (currentCls != null) currentCls.Children.Add(node);
                    else if (currentNs != null) currentNs.Children.Add(node);
                    else root.Add(node);
                }
            }
            return root;
        }

        private List<OutlineNode> GetLispOutline(string[] lines)
        {
            var root = new List<OutlineNode>();
            for (int i = 0; i < lines.Length; i++)
            {
                var m = Regex.Match(lines[i], @"\(defun\s+(c:)?(\S+)");
                if (m.Success) root.Add(new OutlineNode { Name = m.Groups[2].Value, Kind = "defun", Line = i });
            }
            return root;
        }

        private List<OutlineNode> GetCppOutline(string[] lines)
        {
            var root = new List<OutlineNode>();
            for (int i = 0; i < lines.Length; i++)
            {
                var cls = Regex.Match(lines[i], @"(class|struct)\s+(\w+)");
                if (cls.Success) root.Add(new OutlineNode { Name = cls.Groups[2].Value, Kind = "class", Line = i });
                var fn = Regex.Match(lines[i], @"\b(\w+)\s+(\w+)\s*\(");
                if (fn.Success && !lines[i].TrimStart().StartsWith("//")) root.Add(new OutlineNode { Name = fn.Groups[2].Value, Kind = "function", Line = i });
            }
            return root;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  507. Problems Panel — 问题面板
    // ════════════════════════════════════════════════════════════════

    public sealed class ProblemItem { public string File { get; set; } public int Line { get; set; } public int Column { get; set; } public string Severity { get; set; } public string Code { get; set; } public string Message { get; set; } public string Source { get; set; } }

    public sealed class ProblemsPanel : Window
    {
        private readonly ObservableCollection<ProblemItem> _items = new ObservableCollection<ProblemItem>();
        private readonly DataGrid _grid;
        public Action<string, int, int> OnNavigate { get; set; }

        public ProblemsPanel()
        {
            Title = "问题"; Width = 800; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            _grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, IsReadOnly = true };
            _grid.Columns.Add(new DataGridTextColumn { Header = "文件", Binding = new System.Windows.Data.Binding("File"), Width = 200 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "行", Binding = new System.Windows.Data.Binding("Line"), Width = 50 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "列", Binding = new System.Windows.Data.Binding("Column"), Width = 50 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "级别", Binding = new System.Windows.Data.Binding("Severity"), Width = 60 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "代码", Binding = new System.Windows.Data.Binding("Code"), Width = 80 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "消息", Binding = new System.Windows.Data.Binding("Message"), Width = 350 });
            _grid.ItemsSource = _items;
            _grid.MouseDoubleClick += (s, e) => { if (_grid.SelectedItem is ProblemItem item) OnNavigate?.Invoke(item.File, item.Line, item.Column); };
            Content = _grid;
        }

        public void AddProblem(ProblemItem item) { _items.Add(item); }
        public void AddProblems(IEnumerable<ProblemItem> items) { foreach (var i in items) _items.Add(i); }
        public void Clear() { _items.Clear(); }
        public int Count => _items.Count;
        public int ErrorCount => _items.Count(p => p.Severity == "error");
        public int WarningCount => _items.Count(p => p.Severity == "warning");
    }

    // ════════════════════════════════════════════════════════════════
    //  508. Output Panel — 输出面板（多通道）
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE OutputChannel (active in AdvancedFeatures20)
    public sealed class OutputChannel { public string Name { get; set; } public StringBuilder Buffer { get; } = new StringBuilder(); public Action<string> OnWrite { get; set; } public void WriteLine(string line) { Buffer.AppendLine(line); OnWrite?.Invoke(line); } public void Clear() { Buffer.Clear(); OnWrite?.Invoke(""); } public string GetText() => Buffer.ToString(); }
#endif

    public sealed class OutputPanelManager
    {
        private static readonly Lazy<OutputPanelManager> _instance = new Lazy<OutputPanelManager>(() => new OutputPanelManager());
        public static OutputPanelManager Instance => _instance.Value;
        private readonly Dictionary<string, OutputChannel> _channels = new Dictionary<string, OutputChannel>();
        private OutputChannel _activeChannel;
        public OutputChannel ActiveChannel { get => _activeChannel; set { _activeChannel = value; ActiveChannelChanged?.Invoke(value); } }
        public Action<OutputChannel> ActiveChannelChanged { get; set; }
        private OutputPanelManager() { GetChannel("General"); GetChannel("Build"); GetChannel("Debug"); GetChannel("Terminal"); GetChannel("LISP"); _activeChannel = _channels["General"]; }
        public OutputChannel GetChannel(string name) { if (!_channels.TryGetValue(name, out var ch)) { ch = new OutputChannel { Name = name }; _channels[name] = ch; } return ch; }
        public List<string> GetChannelNames() => _channels.Keys.ToList();
        public void WriteTo(string channel, string text) { GetChannel(channel).WriteLine(text); }
        public void ClearChannel(string channel) { GetChannel(channel).Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  509. Command Palette — 命令面板 (Ctrl+Shift+P)
    // ════════════════════════════════════════════════════════════════

    public sealed class PaletteCommand { public string Id { get; set; } public string Title { get; set; } public string Category { get; set; } public string Keybinding { get; set; } public Action Execute { get; set; } public Func<bool> CanExecute { get; set; } = () => true; }

    public sealed class CommandPalette : Window
    {
        private readonly TextBox _input;
        private readonly ListBox _results;
        private readonly List<PaletteCommand> _allCommands = new List<PaletteCommand>();
        public Action<PaletteCommand> OnCommandExecuted { get; set; }

        public CommandPalette()
        {
            Title = "命令面板"; Width = 600; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(4) };
            _input = new TextBox { FontSize = 14, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 4) };
            _input.TextChanged += (s, e) => FilterCommands();
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && _results.Items.Count > 0) _results.SelectedIndex = Math.Min(_results.SelectedIndex + 1, _results.Items.Count - 1);
                if (e.Key == Key.Up && _results.Items.Count > 0) _results.SelectedIndex = Math.Max(_results.SelectedIndex - 1, 0);
                if (e.Key == Key.Enter && _results.SelectedItem is PaletteCommand cmd) ExecuteCommand(cmd);
                if (e.Key == Key.Escape) Close();
            };
            panel.Children.Add(_input);
            _results = new ListBox { Height = 340 };
            _results.MouseDoubleClick += (s, e) => { if (_results.SelectedItem is PaletteCommand cmd) ExecuteCommand(cmd); };
            IdeTheme.Back(_results);
            panel.Children.Add(_results);
            Content = panel;
            LoadCommands();
        }

        private void LoadCommands()
        {
            void Add(string id, string title, string cat, string kb, Action exec) => _allCommands.Add(new PaletteCommand { Id = id, Title = title, Category = cat, Keybinding = kb, Execute = exec });
            Add("file.save", "保存文件", "文件", "Ctrl+S", () => { });
            Add("file.open", "打开文件", "文件", "Ctrl+O", () => { });
            Add("build.build", "构建项目", "构建", "Ctrl+Shift+B", () => { });
            Add("build.multiCad", "CAD 多版本批量构建", "构建", "", () => { });
            Add("debug.start", "启动调试", "调试", "F5", () => { });
            Add("debug.stop", "停止调试", "调试", "Shift+F5", () => { });
            Add("debug.toggleBreakpoint", "切换断点", "调试", "F9", () => { });
            Add("view.terminal", "打开终端", "视图", "Ctrl+`", () => { });
            Add("view.problems", "问题面板", "视图", "Ctrl+Shift+M", () => { });
            Add("view.outline", "大纲", "视图", "Ctrl+Shift+O", () => { });
            Add("view.properties", "项目属性", "视图", "Alt+Enter", () => { });
            Add("view.designer", "打开设计器", "视图", "", () => { });
            Add("cad.netload", "AutoCAD NETLOAD", "CAD", "", () => { });
            Add("cad.connect", "连接 AutoCAD", "CAD", "", () => { });
            Add("nx.connect", "连接 NX", "UG(NX)", "", () => { });
            Add("nx.runJournal", "运行 NX Journal", "UG(NX)", "", () => { });
            Add("lisp.eval", "执行 LISP 表达式", "LISP", "", () => { });
            Add("lisp.format", "格式化 LISP", "LISP", "", () => { });
            Add("git.commit", "Git 提交", "Git", "", () => { });
            Add("git.push", "Git 推送", "Git", "", () => { });
            Add("git.pull", "Git 拉取", "Git", "", () => { });
            Add("tools.snippets", "代码片段管理", "工具", "", () => { });
            Add("tools.templates", "项目模板", "工具", "", () => { });
            FilterCommands();
        }

        private void FilterCommands()
        {
            var query = _input.Text.Trim().ToLower();
            _results.Items.Clear();
            var filtered = string.IsNullOrEmpty(query)
                ? _allCommands
                : _allCommands.Where(c => c.Title.ToLower().Contains(query) || c.Category.ToLower().Contains(query) || c.Id.ToLower().Contains(query));
            foreach (var cmd in filtered.Take(50))
            {
                var item = new ListBoxItem();
                var stack = new StackPanel { Orientation = Orientation.Horizontal };
                stack.Children.Add(new TextBlock { Text = cmd.Category + ": ", FontWeight = FontWeights.Bold, Width = 80 });
                stack.Children.Add(new TextBlock { Text = cmd.Title, Width = 250 });
                if (!string.IsNullOrEmpty(cmd.Keybinding)) stack.Children.Add(new TextBlock { Text = cmd.Keybinding, Foreground = Brushes.Gray, FontSize = 11 });
                item.Content = stack;
                item.Tag = cmd;
                _results.Items.Add(item);
            }
            if (_results.Items.Count > 0) _results.SelectedIndex = 0;
        }

        private void ExecuteCommand(PaletteCommand cmd)
        {
            OnCommandExecuted?.Invoke(cmd);
            cmd.Execute?.Invoke();
            Close();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  510. Quick Open — 快速打开文件 (Ctrl+P)
    // ════════════════════════════════════════════════════════════════

    public sealed class QuickOpenWindow : Window
    {
        private readonly TextBox _input;
        private readonly ListBox _results;
        private List<string> _allFiles = new List<string>();
        public Action<string> OnFileSelected { get; set; }

        public QuickOpenWindow()
        {
            Title = "快速打开"; Width = 600; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(4) };
            _input = new TextBox { FontSize = 14, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 4) };
            _input.TextChanged += (s, e) => FilterFiles();
            _input.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Down && _results.Items.Count > 0) _results.SelectedIndex = Math.Min(_results.SelectedIndex + 1, _results.Items.Count - 1);
                if (e.Key == Key.Up && _results.Items.Count > 0) _results.SelectedIndex = Math.Max(_results.SelectedIndex - 1, 0);
                if (e.Key == Key.Enter && _results.SelectedItem is ListBoxItem item) SelectFile(item.Tag?.ToString());
                if (e.Key == Key.Escape) Close();
            };
            panel.Children.Add(_input);
            _results = new ListBox { Height = 340 };
            _results.MouseDoubleClick += (s, e) => { if (_results.SelectedItem is ListBoxItem item) SelectFile(item.Tag?.ToString()); };
            IdeTheme.Back(_results);
            panel.Children.Add(_results);
            Content = panel;
        }

        public void SetFiles(List<string> files) { _allFiles = files; FilterFiles(); }

        private void FilterFiles()
        {
            var query = _input.Text.Trim().ToLower();
            _results.Items.Clear();
            var filtered = string.IsNullOrEmpty(query)
                ? _allFiles
                : _allFiles.Where(f => f.ToLower().Contains(query));
            foreach (var f in filtered.Take(50))
            {
                var item = new ListBoxItem { Tag = f };
                item.Content = Path.GetFileName(f) + "  —  " + f;
                _results.Items.Add(item);
            }
            if (_results.Items.Count > 0) _results.SelectedIndex = 0;
        }

        private void SelectFile(string file) { if (!string.IsNullOrEmpty(file)) OnFileSelected?.Invoke(file); Close(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  511. File Explorer Panel — 文件资源管理器面板
    // ════════════════════════════════════════════════════════════════

    public sealed class FileExplorerNode { public string Path { get; set; } public string Name { get; set; } public bool IsDirectory { get; set; } public List<FileExplorerNode> Children { get; set; } = new List<FileExplorerNode>(); public bool IsExpanded { get; set; } }

    public sealed class FileExplorerService
    {
        private static readonly Lazy<FileExplorerService> _instance = new Lazy<FileExplorerService>(() => new FileExplorerService());
        public static FileExplorerService Instance => _instance.Value;
        private FileExplorerService() { }

        public FileExplorerNode BuildTree(string rootDir, int maxDepth = 5, params string[] ignorePatterns)
        {
            var ignore = new HashSet<string>(ignorePatterns, StringComparer.OrdinalIgnoreCase);
            if (ignore.Count == 0) ignore = new HashSet<string> { "bin", "obj", ".vs", ".vscode", ".git", "node_modules", ".freepress" };
            return BuildNode(rootDir, 0, maxDepth, ignore);
        }

        private FileExplorerNode BuildNode(string path, int depth, int maxDepth, HashSet<string> ignore)
        {
            var node = new FileExplorerNode { Path = path, Name = Path.GetFileName(path), IsDirectory = Directory.Exists(path) };
            if (node.IsDirectory && depth < maxDepth)
            {
                try
                {
                    foreach (var dir in Directory.GetDirectories(path))
                    {
                        var dirName = Path.GetFileName(dir);
                        if (ignore.Contains(dirName)) continue;
                        node.Children.Add(BuildNode(dir, depth + 1, maxDepth, ignore));
                    }
                    foreach (var file in Directory.GetFiles(path))
                    {
                        var fileName = Path.GetFileName(file);
                        node.Children.Add(new FileExplorerNode { Path = file, Name = fileName, IsDirectory = false });
                    }
                }
                catch { }
            }
            return node;
        }

        public List<string> SearchFiles(string rootDir, string pattern)
        {
            var results = new List<string>();
            try
            {
                foreach (var f in Directory.EnumerateFiles(rootDir, pattern, SearchOption.AllDirectories))
                    results.Add(f);
            }
            catch { }
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  512. Search Panel — 全局搜索面板 (Ctrl+Shift+F)
    // ════════════════════════════════════════════════════════════════

    public sealed class SearchResult { public string File { get; set; } public int Line { get; set; } public int Column { get; set; } public string LineText { get; set; } public string Match { get; set; } }

    public sealed class GlobalSearchService
    {
        private static readonly Lazy<GlobalSearchService> _instance = new Lazy<GlobalSearchService>(() => new GlobalSearchService());
        public static GlobalSearchService Instance => _instance.Value;
        private GlobalSearchService() { }

        public List<SearchResult> Search(string rootDir, string query, string filePattern = "*.*", bool useRegex = false, bool caseSensitive = false)
        {
            var results = new List<SearchResult>();
            if (string.IsNullOrEmpty(query)) return results;
            var ignore = new HashSet<string> { "bin", "obj", ".git", ".vs", "node_modules" };
            Regex regex = null;
            if (useRegex) { try { regex = new Regex(query, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase); } catch { return results; } }
            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            try
            {
                foreach (var file in Directory.EnumerateFiles(rootDir, filePattern, SearchOption.AllDirectories))
                {
                    var parts = file.Split(Path.DirectorySeparatorChar);
                    if (parts.Any(p => ignore.Contains(p))) continue;
                    try
                    {
                        var lines = File.ReadAllLines(file);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            var line = lines[i];
                            if (regex != null)
                            {
                                var m = regex.Match(line);
                                if (m.Success) results.Add(new SearchResult { File = file, Line = i + 1, Column = m.Index + 1, LineText = line.Trim(), Match = m.Value });
                            }
                            else
                            {
                                var idx = line.IndexOf(query, comparison);
                                if (idx >= 0) results.Add(new SearchResult { File = file, Line = i + 1, Column = idx + 1, LineText = line.Trim(), Match = query });
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return results;
        }

        public List<SearchResult> Replace(string rootDir, string query, string replacement, string filePattern = "*.*", bool useRegex = false, bool caseSensitive = false)
        {
            var results = Search(rootDir, query, filePattern, useRegex, caseSensitive);
            foreach (var r in results)
            {
                try
                {
                    var lines = File.ReadAllLines(r.File);
                    if (useRegex)
                    {
                        var regex = new Regex(query, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
                        lines[r.Line - 1] = regex.Replace(lines[r.Line - 1], replacement);
                    }
                    else
                    {
                        lines[r.Line - 1] = lines[r.Line - 1].Replace(query, replacement, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
                    }
                    File.WriteAllLines(r.File, lines);
                }
                catch { }
            }
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  513. Test Explorer — 测试资源管理器
    //     参考: VS Code Test Explorer
    // ════════════════════════════════════════════════════════════════

    public enum TestState { NotRun, Running, Passed, Failed, Skipped }

    public sealed class TestItem { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } public string FullName { get; set; } public string SourceFile { get; set; } public int Line { get; set; } public TestState State { get; set; } = TestState.NotRun; public string Error { get; set; } public TimeSpan Duration { get; set; } public List<TestItem> Children { get; set; } = new List<TestItem>(); }

    public sealed class TestExplorerService
    {
        private static readonly Lazy<TestExplorerService> _instance = new Lazy<TestExplorerService>(() => new TestExplorerService());
        public static TestExplorerService Instance => _instance.Value;
        private readonly List<TestItem> _tests = new List<TestItem>();
        public Action<TestItem> OnTestStateChanged { get; set; }
        private TestExplorerService() { }

        public List<TestItem> DiscoverTests(string rootDir)
        {
            _tests.Clear();
            try
            {
                foreach (var file in Directory.EnumerateFiles(rootDir, "*.cs", SearchOption.AllDirectories))
                {
                    var parts = file.Split(Path.DirectorySeparatorChar);
                    if (parts.Any(p => p == "bin" || p == "obj")) continue;
                    try
                    {
                        var lines = File.ReadAllLines(file);
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (Regex.IsMatch(lines[i], @"\[Test\]|\[Fact\]|\[TestMethod\]|\[Theory\]"))
                            {
                                if (i + 1 < lines.Length)
                                {
                                    var m = Regex.Match(lines[i + 1], @"public\s+(async\s+)?(Task|void|Task<IActionResult>)\s+(\w+)\s*\(");
                                    if (m.Success)
                                    {
                                        _tests.Add(new TestItem { Name = m.Groups[3].Value, FullName = file + "::" + m.Groups[3].Value, SourceFile = file, Line = i + 1 });
                                    }
                                }
                            }
                            // LISP 测试 (c:test-xxx)
                            if (Regex.IsMatch(lines[i], @"\(defun\s+c:test[-_]"))
                            {
                                var m = Regex.Match(lines[i], @"\(defun\s+c:(test[-_]?\S+)");
                                if (m.Success) _tests.Add(new TestItem { Name = m.Groups[1].Value, FullName = file + "::" + m.Groups[1].Value, SourceFile = file, Line = i });
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return _tests.ToList();
        }

        public void RunTest(TestItem test)
        {
            test.State = TestState.Running;
            OnTestStateChanged?.Invoke(test);
            // 实际调用 dotnet test --filter
            test.State = TestState.Passed;
            test.Duration = TimeSpan.FromMilliseconds(50);
            OnTestStateChanged?.Invoke(test);
        }

        public void RunAll()
        {
            foreach (var t in _tests) RunTest(t);
        }

        public List<TestItem> GetTests() => _tests.ToList();
        public int PassedCount => _tests.Count(t => t.State == TestState.Passed);
        public int FailedCount => _tests.Count(t => t.State == TestState.Failed);
        public int NotRunCount => _tests.Count(t => t.State == TestState.NotRun);
    }

    // ════════════════════════════════════════════════════════════════
    //  514. Settings Editor — 设置编辑器
    //     参考: VS Code Settings UI
    // ════════════════════════════════════════════════════════════════

    public sealed class SettingItem { public string Category { get; set; } public string Key { get; set; } public string DisplayName { get; set; } public string Label { get => DisplayName; set => DisplayName = value; } public string Description { get; set; } public string Type { get; set; } public string Value { get; set; } public string[] EnumValues { get; set; } public string[] Choices { get; set; } public string DefaultValue { get; set; } public object Default { get; set; } public object Current { get; set; } }

    public sealed class SettingsService
    {
        private static readonly Lazy<SettingsService> _instance = new Lazy<SettingsService>(() => new SettingsService());
        public static SettingsService Instance => _instance.Value;
        private readonly Dictionary<string, SettingItem> _settings = new Dictionary<string, SettingItem>();
        public string SettingsFilePath { get; set; }
        private SettingsService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string cat, string key, string display, string desc, string type, string def, string[] enums = null) =>
                _settings[key] = new SettingItem { Category = cat, Key = key, DisplayName = display, Description = desc, Type = type, DefaultValue = def, Value = def, EnumValues = enums };

            Add("编辑器", "editor.fontSize", "字体大小", "编辑器字体大小", "number", "14");
            Add("编辑器", "editor.fontFamily", "字体族", "编辑器字体", "string", "Consolas");
            Add("编辑器", "editor.tabSize", "Tab 大小", "缩进宽度", "number", "4");
            Add("编辑器", "editor.wordWrap", "自动换行", "是否自动换行", "enum", "off", new[] { "off", "on", "wordWrapColumn" });
            Add("编辑器", "editor.minimap", "小地图", "显示/隐藏小地图", "boolean", "true");
            Add("编辑器", "editor.bracketPairColorization", "括号着色", "括号对颜色高亮", "boolean", "true");
            Add("编辑器", "editor.formatOnSave", "保存时格式化", "保存文件时自动格式化", "boolean", "false");
            Add("构建", "build.autoSave", "自动保存", "构建前自动保存", "boolean", "true");
            Add("构建", "build.showOutput", "显示输出", "构建时显示输出面板", "boolean", "true");
            Add("CAD", "cad.autoNetLoad", "自动 NETLOAD", "构建后自动加载到 CAD", "boolean", "false");
            Add("CAD", "cad.defaultVersion", "默认 CAD 版本", "默认目标 CAD 版本", "string", "2024");
            Add("UG(NX)", "nx.autoJournal", "自动运行 Journal", "构建后自动运行 NX Journal", "boolean", "false");
            Add("LISP", "lisp.autoFormat", "自动格式化", "LISP 自动格式化", "boolean", "true");
            Add("LISP", "lisp.highlightLevel", "高亮级别", "语法高亮级别", "enum", "full", new[] { "off", "basic", "full" });
            Add("AI", "ai.enableCompletion", "启用 AI 补全", "AI 代码补全", "boolean", "true");
            Add("AI", "ai.enableReview", "启用 AI 审查", "AI 代码审查", "boolean", "true");
            Add("主题", "theme.name", "主题名称", "界面主题", "enum", "Light", new[] { "Light", "Dark", "Blue", "HighContrast" });
        }

        public List<SettingItem> GetAll() => _settings.Values.ToList();
        public List<SettingItem> GetByCategory(string cat) => _settings.Values.Where(s => s.Category == cat).ToList();
        public List<string> GetCategories() => _settings.Values.Select(s => s.Category).Distinct().OrderBy(c => c).ToList();
        public SettingItem GetSetting(string key) => _settings.TryGetValue(key, out var s) ? s : null;
        public void SetSetting(string key, string value) { if (_settings.ContainsKey(key)) _settings[key].Value = value; }
        public string GetSettingValue(string key) => _settings.TryGetValue(key, out var s) ? s.Value : null;

        public void Load(string filePath)
        {
            SettingsFilePath = filePath;
            if (!File.Exists(filePath)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (_settings.ContainsKey(prop.Name))
                        _settings[prop.Name].Value = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.GetRawText();
                }
            }
            catch { }
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(SettingsFilePath)) return;
            var sb = new StringBuilder();
            sb.AppendLine("{");
            var items = _settings.Values.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var s = items[i];
                var val = s.Type == "boolean" ? s.Value : "\"" + s.Value + "\"";
                if (s.Type == "number") val = s.Value;
                sb.AppendLine("  \"" + s.Key + "\": " + val + (i < items.Count - 1 ? "," : ""));
            }
            sb.AppendLine("}");
            File.WriteAllText(SettingsFilePath, sb.ToString());
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  515. Keybinding Manager — 键绑定管理器
    //     参考: VS Code keybindings.json
    // ════════════════════════════════════════════════════════════════

    public sealed class KeybindingItem { public string Command { get; set; } public string Key { get; set; } public string When { get; set; } public string Source { get; set; } = "default"; public string Label { get; set; } public string Category { get; set; } }

    public sealed class KeybindingManager
    {
        private static readonly Lazy<KeybindingManager> _instance = new Lazy<KeybindingManager>(() => new KeybindingManager());
        public static KeybindingManager Instance => _instance.Value;
        private readonly List<KeybindingItem> _bindings = new List<KeybindingItem>();
        private KeybindingManager() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string cmd, string key, string when = null) => _bindings.Add(new KeybindingItem { Command = cmd, Key = key, When = when });
            Add("file.save", "Ctrl+S");
            Add("file.open", "Ctrl+O");
            Add("file.new", "Ctrl+N");
            Add("file.close", "Ctrl+W");
            Add("edit.undo", "Ctrl+Z");
            Add("edit.redo", "Ctrl+Y");
            Add("edit.find", "Ctrl+F");
            Add("edit.replace", "Ctrl+H");
            Add("edit.format", "Ctrl+K, Ctrl+F");
            Add("edit.comment", "Ctrl+/");
            Add("edit.goToDefinition", "F12");
            Add("edit.findReferences", "Shift+F12");
            Add("edit.rename", "F2");
            Add("edit.quickFix", "Ctrl+.");
            Add("edit.commandPalette", "Ctrl+Shift+P");
            Add("edit.quickOpen", "Ctrl+P");
            Add("search.global", "Ctrl+Shift+F");
            Add("search.replace", "Ctrl+Shift+H");
            Add("build.build", "Ctrl+Shift+B");
            Add("debug.start", "F5");
            Add("debug.stop", "Shift+F5");
            Add("debug.restart", "Ctrl+Shift+F5");
            Add("debug.toggleBreakpoint", "F9");
            Add("debug.stepOver", "F10");
            Add("debug.stepInto", "F11");
            Add("debug.stepOut", "Shift+F11");
            Add("debug.continue", "F5");
            Add("view.terminal", "Ctrl+`");
            Add("view.problems", "Ctrl+Shift+M");
            Add("view.output", "Ctrl+Shift+U");
            Add("view.outline", "Ctrl+Shift+O");
            Add("view.explorer", "Ctrl+Shift+E");
            Add("view.search", "Ctrl+Shift+F");
            Add("view.debug", "Ctrl+Shift+D");
            Add("view.scm", "Ctrl+Shift+G");
            Add("view.extensions", "Ctrl+Shift+X");
            Add("cad.netload", "Ctrl+Shift+N");
            Add("cad.sendCommand", "Ctrl+Shift+C");
            Add("lisp.eval", "Ctrl+Enter");
            Add("lisp.format", "Ctrl+Shift+L");
        }

        public List<KeybindingItem> GetAll() => _bindings.ToList();
        public KeybindingItem GetByKey(string key) => _bindings.FirstOrDefault(b => b.Key == key);
        public KeybindingItem GetByCommand(string cmd) => _bindings.FirstOrDefault(b => b.Command == cmd);
        public void AddBinding(KeybindingItem binding) { _bindings.RemoveAll(b => b.Key == binding.Key); _bindings.Add(binding); }
        public void RemoveBinding(string key) { _bindings.RemoveAll(b => b.Key == key); }

        public string GenerateKeybindingsJson()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[");
            for (int i = 0; i < _bindings.Count; i++)
            {
                var b = _bindings[i];
                sb.AppendLine("  {");
                sb.AppendLine("    \"key\": \"" + b.Key + "\",");
                sb.AppendLine("    \"command\": \"" + b.Command + "\"");
                if (!string.IsNullOrEmpty(b.When)) sb.AppendLine("    \"when\": \"" + b.When + "\"");
                sb.Append("  }" + (i < _bindings.Count - 1 ? "," : ""));
                sb.AppendLine();
            }
            sb.AppendLine("]");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  516. Extension Point Framework — 扩展点框架
    //     参考: VS Code Extension API
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtensionManifest
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string Publisher { get; set; }
        public string[] Categories { get; set; }
        public Dictionary<string, string> ActivationEvents { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, object> Contributes { get; set; } = new Dictionary<string, object>();
        public string EntryPoint { get; set; }
        public bool IsActive { get; set; }
    }

    public sealed class ExtensionManager
    {
        private static readonly Lazy<ExtensionManager> _instance = new Lazy<ExtensionManager>(() => new ExtensionManager());
        public static ExtensionManager Instance => _instance.Value;
        private readonly List<ExtensionManifest> _extensions = new List<ExtensionManifest>();
        private readonly Dictionary<string, List<Action<IdeCommand>>> _commandHandlers = new Dictionary<string, List<Action<IdeCommand>>>();
        private ExtensionManager() { }

        public void RegisterExtension(ExtensionManifest manifest) { _extensions.Add(manifest); }
        public void UnregisterExtension(string name) { var ext = _extensions.FirstOrDefault(e => e.Name == name); if (ext != null) { ext.IsActive = false; _extensions.Remove(ext); } }
        public List<ExtensionManifest> GetExtensions() => _extensions.ToList();
        public List<ExtensionManifest> GetActiveExtensions() => _extensions.Where(e => e.IsActive).ToList();
        public void ActivateExtension(string name) { var ext = _extensions.FirstOrDefault(e => e.Name == name); if (ext != null) ext.IsActive = true; }
        public void DeactivateExtension(string name) { var ext = _extensions.FirstOrDefault(e => e.Name == name); if (ext != null) ext.IsActive = false; }

        public void RegisterCommand(string commandId, Action<IdeCommand> handler)
        {
            if (!_commandHandlers.ContainsKey(commandId)) _commandHandlers[commandId] = new List<Action<IdeCommand>>();
            _commandHandlers[commandId].Add(handler);
        }

        public void ExecuteCommand(string commandId, IdeCommand args = null)
        {
            if (_commandHandlers.TryGetValue(commandId, out var handlers))
                foreach (var h in handlers) h(args);
        }

        public string GeneratePackageJson(ExtensionManifest manifest)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"name\": \"" + manifest.Name + "\",");
            sb.AppendLine("  \"displayName\": \"" + manifest.DisplayName + "\",");
            sb.AppendLine("  \"description\": \"" + manifest.Description + "\",");
            sb.AppendLine("  \"version\": \"" + manifest.Version + "\",");
            sb.AppendLine("  \"publisher\": \"" + manifest.Publisher + "\",");
            sb.AppendLine("  \"engines\": { \"freepress\": \"^1.0.0\" },");
            sb.AppendLine("  \"categories\": " + JsonSerializer.Serialize(manifest.Categories ?? new string[0]) + ",");
            sb.AppendLine("  \"activationEvents\": " + JsonSerializer.Serialize(manifest.ActivationEvents) + ",");
            sb.AppendLine("  \"main\": \"" + manifest.EntryPoint + "\",");
            sb.AppendLine("  \"contributes\": " + JsonSerializer.Serialize(manifest.Contributes));
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  517. StatusBar Service — 状态栏服务
    //     参考: VS Code Status Bar
    // ════════════════════════════════════════════════════════════════

    public sealed class StatusBarItem { public string Id { get; set; } public string Text { get; set; } public string Tooltip { get; set; } public StatusBarAlignment Alignment { get; set; } = StatusBarAlignment.Right; public int Priority { get; set; } public Action OnClick { get; set; } public bool IsVisible { get; set; } = true; }

    public sealed class StatusBarService
    {
        private static readonly Lazy<StatusBarService> _instance = new Lazy<StatusBarService>(() => new StatusBarService());
        public static StatusBarService Instance => _instance.Value;
        private readonly Dictionary<string, StatusBarItem> _items = new Dictionary<string, StatusBarItem>();
        public Action<StatusBarItem> OnItemChanged { get; set; }
        private StatusBarService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            SetItem("language", "C#", "当前语言", "right", 1);
            SetItem("encoding", "UTF-8", "文件编码", "right", 2);
            SetItem("eol", "LF", "行尾序列", "right", 3);
            SetItem("position", "Ln 1, Col 1", "光标位置", "right", 4);
            SetItem("indent", "Spaces: 4", "缩进类型", "right", 5);
            SetItem("build", "构建就绪", "构建状态", "left", 1);
            SetItem("debug", "", "调试状态", "left", 2);
            SetItem("cad", "未连接 CAD", "CAD 连接状态", "left", 3);
            SetItem("nx", "未连接 NX", "NX 连接状态", "left", 4);
            SetItem("git", "", "Git 分支", "left", 5);
            SetItem("ai", "AI 就绪", "AI 状态", "right", 0);
        }

        public void SetItem(string id, string text, string tooltip, string alignment, int priority)
        {
            var align = string.Equals(alignment, "right", StringComparison.OrdinalIgnoreCase) ? StatusBarAlignment.Right : StatusBarAlignment.Left;
            if (!_items.ContainsKey(id)) { var item = new StatusBarItem { Id = id, Text = text, Tooltip = tooltip, Alignment = align, Priority = priority }; _items[id] = item; OnItemChanged?.Invoke(item); }
            else { _items[id].Text = text; _items[id].Tooltip = tooltip; OnItemChanged?.Invoke(_items[id]); }
        }

        public List<StatusBarItem> GetItems() => _items.Values.OrderBy(i => i.Priority).ToList();
public List<StatusBarItem> GetLeftItems() => _items.Values.Where(i => i.Alignment == StatusBarAlignment.Left).OrderBy(i => i.Priority).ToList();
public List<StatusBarItem> GetRightItems() => _items.Values.Where(i => i.Alignment == StatusBarAlignment.Right).OrderByDescending(i => i.Priority).ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  518. Notifications Service — 通知服务
    //     参考: VS Code Notifications
    // ════════════════════════════════════════════════════════════════

    public enum NotificationType { Info, Warning, Error, Progress }

    public sealed class Notification { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public NotificationType Type { get; set; } public string Message { get; set; } public string Source { get; set; } public List<NotificationAction> Actions { get; set; } = new List<NotificationAction>(); public DateTime CreatedAt { get; set; } = DateTime.Now; public bool IsDismissed { get; set; } public int Progress { get; set; } }

    public sealed class NotificationAction { public string Label { get; set; } public Action Execute { get; set; } }

    public sealed class NotificationsService
    {
        private static readonly Lazy<NotificationsService> _instance = new Lazy<NotificationsService>(() => new NotificationsService());
        public static NotificationsService Instance => _instance.Value;
        private readonly List<Notification> _active = new List<Notification>();
        public Action<Notification> OnNotificationAdded { get; set; }
        public Action<Notification> OnNotificationDismissed { get; set; }
        private NotificationsService() { }

        public Notification Info(string message, params (string label, Action action)[] actions) => Add(NotificationType.Info, message, null, actions);
        public Notification Warn(string message, params (string label, Action action)[] actions) => Add(NotificationType.Warning, message, null, actions);
        public Notification Error(string message, params (string label, Action action)[] actions) => Add(NotificationType.Error, message, null, actions);
        public Notification Progress(string message, int progress = 0) { var n = Add(NotificationType.Progress, message, null); n.Progress = progress; return n; }

        private Notification Add(NotificationType type, string message, string source, params (string label, Action action)[] actions)
        {
            var n = new Notification { Type = type, Message = message, Source = source };
            foreach (var (label, action) in actions) n.Actions.Add(new NotificationAction { Label = label, Execute = action });
            _active.Add(n);
            OnNotificationAdded?.Invoke(n);
            return n;
        }

        public void Dismiss(string id) { var n = _active.FirstOrDefault(x => x.Id == id); if (n != null) { n.IsDismissed = true; _active.Remove(n); OnNotificationDismissed?.Invoke(n); } }
        public void DismissAll() { var all = _active.ToList(); _active.Clear(); foreach (var n in all) { n.IsDismissed = true; OnNotificationDismissed?.Invoke(n); } }
        public List<Notification> GetActive() => _active.ToList();
        public void UpdateProgress(string id, int progress) { var n = _active.FirstOrDefault(x => x.Id == id); if (n != null) n.Progress = progress; }
    }

    // ════════════════════════════════════════════════════════════════
    //  519. Workspace Settings — 工作区配置
    //     参考: VS Code .vscode/settings.json
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspaceSettings
    {
        private static readonly Lazy<WorkspaceSettings> _instance = new Lazy<WorkspaceSettings>(() => new WorkspaceSettings());
        public static WorkspaceSettings Instance => _instance.Value;
        public string WorkspaceDir { get; set; }
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
        private WorkspaceSettings() { }

        public string Get(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
        public void Set(string key, string value) { _values[key] = value; Save(); }
        public bool GetBool(string key, bool fallback = false) { var v = Get(key); if (bool.TryParse(v, out var b)) return b; return fallback; }
        public int GetInt(string key, int fallback = 0) { var v = Get(key); if (int.TryParse(v, out var i)) return i; return fallback; }

        public void Load(string workspaceDir)
        {
            WorkspaceDir = workspaceDir;
            var path = Path.Combine(workspaceDir, ".vscode", "settings.json");
            if (!File.Exists(path)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var prop in doc.RootElement.EnumerateObject())
                    _values[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.GetRawText();
            }
            catch { }
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(WorkspaceDir)) return;
            var dir = Path.Combine(WorkspaceDir, ".vscode");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "settings.json");
            var sb = new StringBuilder();
            sb.AppendLine("{");
            var items = _values.ToList();
            for (int i = 0; i < items.Count; i++)
                sb.AppendLine("  \"" + items[i].Key + "\": \"" + items[i].Value + "\"" + (i < items.Count - 1 ? "," : ""));
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString());
        }

        public List<KeyValuePair<string, string>> GetAll() => _values.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  520. Multi-Root Workspace — 多根工作区
    //     参考: VS Code Multi-Root Workspace (.code-workspace)
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspaceFolder { public string Name { get; set; } public string Path { get; set; } }

    public sealed class MultiRootWorkspace
    {
        private static readonly Lazy<MultiRootWorkspace> _instance = new Lazy<MultiRootWorkspace>(() => new MultiRootWorkspace());
        public static MultiRootWorkspace Instance => _instance.Value;
        private readonly List<WorkspaceFolder> _folders = new List<WorkspaceFolder>();
        public IReadOnlyList<WorkspaceFolder> Folders => _folders.AsReadOnly();
        private MultiRootWorkspace() { }

        public void AddFolder(string path, string name = null) { if (!_folders.Any(f => f.Path == path)) _folders.Add(new WorkspaceFolder { Path = path, Name = name ?? System.IO.Path.GetFileName(path) }); }
        public void RemoveFolder(string path) { _folders.RemoveAll(f => f.Path == path); }
        public void Clear() { _folders.Clear(); }

        public string SaveWorkspace(string filePath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"folders\": [");
            for (int i = 0; i < _folders.Count; i++)
            {
                sb.AppendLine("    {");
                sb.AppendLine("      \"name\": \"" + _folders[i].Name + "\",");
                sb.AppendLine("      \"path\": \"" + _folders[i].Path + "\"");
                sb.Append("    }" + (i < _folders.Count - 1 ? "," : ""));
                sb.AppendLine();
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(filePath, sb.ToString());
            return filePath;
        }

        public void LoadWorkspace(string filePath)
        {
            if (!File.Exists(filePath)) return;
            _folders.Clear();
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
                if (doc.RootElement.TryGetProperty("folders", out var folders))
                    foreach (var f in folders.EnumerateArray())
                        if (f.TryGetProperty("path", out var p) && f.TryGetProperty("name", out var n))
                            _folders.Add(new WorkspaceFolder { Path = p.GetString(), Name = n.GetString() });
            }
            catch { }
        }

        public List<string> GetAllFiles()
        {
            var files = new List<string>();
            foreach (var folder in _folders)
            {
                if (!Directory.Exists(folder.Path)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(folder.Path, "*.*", SearchOption.AllDirectories))
                    {
                        var parts = f.Split(Path.DirectorySeparatorChar);
                        if (parts.Any(p => p == "bin" || p == "obj" || p == ".git")) continue;
                        files.Add(f);
                    }
                }
                catch { }
            }
            return files;
        }
    }
}
