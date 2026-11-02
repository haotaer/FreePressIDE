﻿﻿﻿using System;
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
    //  341. Problem Pattern 问题模式 — 参考: tasks/common/problemMatcher.ts
    // ════════════════════════════════════════════════════════════════

    public enum MarkerSeverity { Hint = 1, Info = 2, Warning = 4, Error = 8 }

    public sealed class ProblemPattern
    {
        public Regex RegExp { get; set; }
        public int FileGroup { get; set; } = 1;
        public int LineGroup { get; set; } = 2;
        public int ColumnGroup { get; set; } = 3;
        public int EndLineGroup { get; set; } = -1;
        public int EndColumnGroup { get; set; } = -1;
        public int SeverityGroup { get; set; } = -1;
        public int CodeGroup { get; set; } = -1;
        public int MessageGroup { get; set; } = 4;
        public bool Loop { get; set; } = false;
        public string Name { get; set; }
    }

    public static class ProblemPatternRegistry
    {
        private static readonly Dictionary<string, ProblemPattern[]> _patterns = new Dictionary<string, ProblemPattern[]>(StringComparer.OrdinalIgnoreCase);

        static ProblemPatternRegistry()
        {
            // $msCompile — C# 编译器输出
            _patterns["msCompile"] = new[]
            {
                new ProblemPattern { Name = "msCompile", RegExp = new Regex(@"^(.*?)\((\d+),(\d+)\):\s*(error|warning|info)\s+(\w+):\s*(.*)$", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, ColumnGroup = 3, SeverityGroup = 4, CodeGroup = 5, MessageGroup = 6 },
            };
            // $tsc — TypeScript 编译器
            _patterns["tsc"] = new[]
            {
                new ProblemPattern { Name = "tsc", RegExp = new Regex(@"^(.*?)\((\d+),(\d+)\):\s*(error|warning)\s+(\w+):\s*(.*)$", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, ColumnGroup = 3, SeverityGroup = 4, CodeGroup = 5, MessageGroup = 6 },
            };
            // $gcc — GCC 编译器
            _patterns["gcc"] = new[]
            {
                new ProblemPattern { Name = "gcc", RegExp = new Regex(@"^(.*?):(\d+):(\d+):\s*(error|warning):\s*(.*)$", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, ColumnGroup = 3, SeverityGroup = 4, MessageGroup = 5 },
            };
            // $go — Go 编译器
            _patterns["go"] = new[]
            {
                new ProblemPattern { Name = "go", RegExp = new Regex(@"^(.*?):(\d+):(\d+):\s*(.*)$", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, ColumnGroup = 3, MessageGroup = 4 },
            };
            // $less — Less 编译器
            _patterns["less"] = new[]
            {
                new ProblemPattern { Name = "less", RegExp = new Regex(@"^(.*)\sin\s(.*?)\s.*?\((\d+),\s*(\d+)\)", RegexOptions.Compiled), MessageGroup = 1, FileGroup = 2, LineGroup = 3, ColumnGroup = 4 },
            };
            // $python — Python 追踪
            _patterns["python"] = new[]
            {
                new ProblemPattern { Name = "python", RegExp = new Regex(@"^\s*File\s+""([^""]+)"",\s*line\s+(\d+).*", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, Loop = true },
            };
        }

        public static ProblemPattern[] Get(string name) => _patterns.TryGetValue(name, out var p) ? p : null;
        public static void Register(string name, ProblemPattern[] patterns) { _patterns[name] = patterns; }
        public static List<string> GetNames() => _patterns.Keys.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  342. Problem Matcher 问题匹配器 — 参考: tasks/common/problemMatcher.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ProblemMatcher
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public string Owner { get; set; } = "external";
        public string Source { get; set; }
        public ProblemPattern[] Patterns { get; set; }
        public bool ApplyTo { get; set; } = false;
        public string FileLocation { get; set; } = "autodetect";
        public string WatchedTaskBeginsRegExp { get; set; }
        public string WatchedTaskEndsRegExp { get; set; }

        public ProblemMatcher(string name, ProblemPattern[] patterns) { Name = name; Label = name; Patterns = patterns; }
        public ProblemMatcher() { }
    }

    public static class ProblemMatcherRegistry
    {
        private static readonly Dictionary<string, ProblemMatcher> _matchers = new Dictionary<string, ProblemMatcher>(StringComparer.OrdinalIgnoreCase);

        static ProblemMatcherRegistry()
        {
            _matchers["msCompile"] = new ProblemMatcher("msCompile", ProblemPatternRegistry.Get("msCompile")) { Owner = "csharp", Source = "C# Compiler" };
            _matchers["tsc"] = new ProblemMatcher("tsc", ProblemPatternRegistry.Get("tsc")) { Owner = "typescript", Source = "TypeScript Compiler" };
            _matchers["gcc"] = new ProblemMatcher("gcc", ProblemPatternRegistry.Get("gcc")) { Owner = "cpp", Source = "GCC" };
            _matchers["go"] = new ProblemMatcher("go", ProblemPatternRegistry.Get("go")) { Owner = "go", Source = "Go Compiler" };
        }

        public static ProblemMatcher Get(string name) => _matchers.TryGetValue(name, out var m) ? m : null;
        public static void Register(ProblemMatcher matcher) { _matchers[matcher.Name] = matcher; }
        public static List<string> GetNames() => _matchers.Keys.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  343. Problem Collector 问题收集器 — 参考: tasks/common/problemCollectors.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class MarkerData
    {
        public string File { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public MarkerSeverity Severity { get; set; } = MarkerSeverity.Error;
        public string Code { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class ProblemCollector
    {
        private readonly ProblemMatcher _matcher;
        private readonly List<MarkerData> _markers = new List<MarkerData>();
        public Action<MarkerData> OnMarkerAdded { get; set; }
        public Action<MarkerData> OnMarkerRemoved { get; set; }

        public ProblemCollector(ProblemMatcher matcher) { _matcher = matcher; }

        public List<MarkerData> GetMarkers() => _markers.ToList();

        public void ProcessLine(string line)
        {
            if (_matcher?.Patterns == null) return;
            foreach (var pattern in _matcher.Patterns)
            {
                var m = pattern.RegExp.Match(line);
                if (m.Success)
                {
                    var marker = new MarkerData
                    {
                        File = m.Groups[pattern.FileGroup].Value,
                        Line = int.TryParse(m.Groups[pattern.LineGroup].Value, out int l) ? l : 0,
                        Column = int.TryParse(m.Groups[pattern.ColumnGroup].Value, out int c) ? c : 0,
                        Message = m.Groups[pattern.MessageGroup].Value,
                        Source = _matcher.Source,
                    };
                    if (pattern.EndLineGroup > 0 && int.TryParse(m.Groups[pattern.EndLineGroup].Value, out int el)) marker.EndLine = el;
                    if (pattern.EndColumnGroup > 0 && int.TryParse(m.Groups[pattern.EndColumnGroup].Value, out int ec)) marker.EndColumn = ec;
                    if (pattern.SeverityGroup > 0) { var sev = m.Groups[pattern.SeverityGroup].Value; marker.Severity = sev.Contains("error") ? MarkerSeverity.Error : sev.Contains("warning") ? MarkerSeverity.Warning : MarkerSeverity.Info; }
                    if (pattern.CodeGroup > 0) marker.Code = m.Groups[pattern.CodeGroup].Value;
                    _markers.Add(marker);
                    OnMarkerAdded?.Invoke(marker);
                    return;
                }
            }
        }

        public void Clear() { var old = _markers.ToList(); _markers.Clear(); foreach (var m in old) OnMarkerRemoved?.Invoke(m); }
        public int Count(MarkerSeverity severity) => _markers.Count(m => m.Severity == severity);
        public bool HasErrors => Count(MarkerSeverity.Error) > 0;
    }

    // ════════════════════════════════════════════════════════════════
    //  344. Diagnostic Collection 诊断集合 — 参考: platform/markers/common/markers
    // ════════════════════════════════════════════════════════════════

    public sealed class Diagnostic
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        /// <summary>StartLine 别名，对应 VS Code 的 Diagnostic.range.start.line。</summary>
        public int StartLine { get => Line; set => Line = value; }
        /// <summary>StartColumn 别名。</summary>
        public int StartColumn { get => Column; set => Column = value; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public MarkerSeverity Severity { get; set; } = MarkerSeverity.Warning;
        public string Code { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public List<DiagnosticTag> Tags { get; set; } = new List<DiagnosticTag>();
        public List<CodeAction> RelatedActions { get; set; } = new List<CodeAction>();
    }

    public enum DiagnosticTag { Unnecessary, Deprecated }

#if false // DUPLICATE CodeAction
    public sealed class CodeAction
    {
        public string Title { get; set; }
        public string Command { get; set; }
        public Action Execute { get; set; }
        public bool IsPreferred { get; set; }
    }
#endif // CodeAction

    /// <summary>诊断集合。对应 VS Code 的 DiagnosticCollection。</summary>
    public sealed class DiagnosticCollection
    {
        private static readonly Lazy<DiagnosticCollection> _instance = new Lazy<DiagnosticCollection>(() => new DiagnosticCollection("default"));
        /// <summary>全局默认实例。</summary>
        public static DiagnosticCollection Instance => _instance.Value;
        public string Name { get; set; }
        private readonly Dictionary<string, List<Diagnostic>> _diagnostics = new Dictionary<string, List<Diagnostic>>(StringComparer.OrdinalIgnoreCase);
        public Action<string> OnDidChange { get; set; }

        public DiagnosticCollection(string name) { Name = name; }

        public void Set(string uri, List<Diagnostic> diagnostics)
        {
            _diagnostics[uri] = diagnostics ?? new List<Diagnostic>();
            OnDidChange?.Invoke(uri);
        }

        public void Add(string uri, Diagnostic diagnostic)
        {
            if (!_diagnostics.ContainsKey(uri)) _diagnostics[uri] = new List<Diagnostic>();
            _diagnostics[uri].Add(diagnostic);
            OnDidChange?.Invoke(uri);
        }

        public List<Diagnostic> Get(string uri)
        {
            return _diagnostics.TryGetValue(uri, out var list) ? list : new List<Diagnostic>();
        }

        public List<Diagnostic> GetAll()
        {
            return _diagnostics.Values.SelectMany(d => d).ToList();
        }

        public void Delete(string uri)
        {
            _diagnostics.Remove(uri);
            OnDidChange?.Invoke(uri);
        }

        public void Clear()
        {
            var keys = _diagnostics.Keys.ToList();
            _diagnostics.Clear();
            foreach (var key in keys) OnDidChange?.Invoke(key);
        }

        public bool Has(string uri) => _diagnostics.ContainsKey(uri) && _diagnostics[uri].Count > 0;
    }

    // ════════════════════════════════════════════════════════════════
    //  345. Marker Service 标记服务 — 参考: platform/markers/common/markers
    // ════════════════════════════════════════════════════════════════

    /// <summary>标记服务。对应 VS Code 的 IMarkerService。</summary>
    public sealed class MarkerService
    {
        private static readonly Lazy<MarkerService> _instance = new Lazy<MarkerService>(() => new MarkerService());
        public static MarkerService Instance => _instance.Value;
        private readonly Dictionary<string, DiagnosticCollection> _collections = new Dictionary<string, DiagnosticCollection>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MarkerData> _allMarkers = new List<MarkerData>();
        public Action<MarkerData> OnMarkerAdded { get; set; }
        public Action<MarkerData> OnMarkerRemoved { get; set; }
        private MarkerService() { }

        public DiagnosticCollection CreateCollection(string name)
        {
            var collection = new DiagnosticCollection(name);
            _collections[name] = collection;
            collection.OnDidChange = uri =>
            {
                _allMarkers.RemoveAll(m => m.File == uri);
                var diags = collection.Get(uri);
                foreach (var d in diags) _allMarkers.Add(new MarkerData { File = d.FilePath, Line = d.Line, Column = d.Column, Severity = d.Severity, Message = d.Message, Source = d.Source, Code = d.Code });
            };
            return collection;
        }

        public List<MarkerData> GetMarkers() => _allMarkers.ToList();
        public List<MarkerData> GetMarkers(string filePath) => _allMarkers.Where(m => string.Equals(m.File, filePath, StringComparison.OrdinalIgnoreCase)).ToList();
        public int GetErrorCount() => _allMarkers.Count(m => m.Severity == MarkerSeverity.Error);
        public int GetWarningCount() => _allMarkers.Count(m => m.Severity == MarkerSeverity.Warning);
        public DiagnosticCollection GetCollection(string name) => _collections.TryGetValue(name, out var c) ? c : null;
    }

    // ════════════════════════════════════════════════════════════════
    //  346. Problem Panel 问题面板 — 参考: workbench/contrib/markers
    // ════════════════════════════════════════════════════════════════

    /// <summary>问题面板。对应 VS Code 的 ProblemsView。</summary>
    public sealed class ProblemPanel : UserControl
    {
        private readonly TreeView _tree;
        private readonly TextBlock _statusBar;
        public Action<string, int, int> OnNavigate { get; set; }

        public ProblemPanel()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnErrors = new Button { Content = "❌", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnWarnings = new Button { Content = "⚠", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnInfo = new Button { Content = "ℹ", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnRefresh = new Button { Content = "刷新", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnClear = new Button { Content = "清除", Padding = new Thickness(4, 1, 4, 1) };
            btnRefresh.Click += (s, e) => Refresh();
            btnClear.Click += (s, e) => MarkerService.Instance.GetMarkers().Clear(); Refresh();
            toolbar.Children.Add(btnErrors); toolbar.Children.Add(btnWarnings); toolbar.Children.Add(btnInfo); toolbar.Children.Add(btnRefresh); toolbar.Children.Add(btnClear);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _statusBar = new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 0, 4) }; IdeTheme.Fore(_statusBar);
            DockPanel.SetDock(_statusBar, Dock.Top); panel.Children.Add(_statusBar);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) =>
            {
                if (_tree.SelectedItem is TreeViewItem item && item.Tag is MarkerData m) OnNavigate?.Invoke(m.File, m.Line, m.Column);
            };
            panel.Children.Add(_tree); Content = panel;
            Refresh();
        }

        public void Refresh()
        {
            _tree.Items.Clear();
            var markers = MarkerService.Instance.GetMarkers();
            int errors = markers.Count(m => m.Severity == MarkerSeverity.Error);
            int warnings = markers.Count(m => m.Severity == MarkerSeverity.Warning);
            int infos = markers.Count(m => m.Severity == MarkerSeverity.Info);
            _statusBar.Text = string.Format("❌ {0} 个错误  ⚠ {1} 个警告  ℹ {2} 条信息", errors, warnings, infos);

            foreach (var g in markers.GroupBy(m => m.File).OrderByDescending(g => g.Any(m => m.Severity == MarkerSeverity.Error)))
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(g.Key) + " (" + g.Count() + ")" };
                foreach (var m in g.OrderBy(m => m.Severity == MarkerSeverity.Error ? 0 : m.Severity == MarkerSeverity.Warning ? 1 : 2).ThenBy(m => m.Line))
                {
                    string icon = m.Severity == MarkerSeverity.Error ? "❌" : m.Severity == MarkerSeverity.Warning ? "⚠" : "ℹ";
                    var markerItem = new TreeViewItem { Header = string.Format("{0} 行 {1}:{2}  {3}", icon, m.Line, m.Column, m.Message), Tag = m };
                    fileItem.Items.Add(markerItem);
                }
                fileItem.IsExpanded = true;
                _tree.Items.Add(fileItem);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  347. Error Formatter 错误格式化器 — 参考: base/common/errors.ts
    // ════════════════════════════════════════════════════════════════

    public static class ErrorFormatter
    {
        public static string Format(Exception ex, bool includeStackTrace = true)
        {
            if (ex == null) return "";
            var sb = new StringBuilder();
            sb.AppendLine(ex.GetType().Name + ": " + ex.Message);
            if (ex.InnerException != null) sb.AppendLine("  → " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
            if (includeStackTrace) sb.AppendLine("\n" + ex.StackTrace);
            return sb.ToString();
        }

        public static string FormatShort(Exception ex)
        {
            if (ex == null) return "";
            var sb = new StringBuilder();
            sb.Append(ex.GetType().Name + ": " + ex.Message);
            if (ex.InnerException != null) sb.Append(" → " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
            return sb.ToString();
        }

        public static string FormatAggregate(AggregateException ex)
        {
            if (ex == null) return "";
            var sb = new StringBuilder();
            sb.AppendLine("AggregateException: " + ex.Message);
            foreach (var inner in ex.InnerExceptions) sb.AppendLine("  - " + FormatShort(inner));
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  348. Stack Trace Parser 堆栈解析器 — 参考: base/common/errors.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class StackFrameInfo
    {
        public string Function { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public bool IsNative { get; set; }
    }

    public static class StackTraceParser
    {
        private static readonly Regex CSharpFrame = new Regex(@"^\s*at\s+(.+?)\s+in\s+(.+):(\d+)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex CSharpFrameNoFile = new Regex(@"^\s*at\s+(.+?)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex JsFrame = new Regex(@"^\s*at\s+(.+?)\s+\((.+):(\d+):(\d+)\)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex PythonFrame = new Regex(@"^\s*File\s+""([^""]+)"",\s*line\s+(\d+),\s*in\s+(.+)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

        public static List<StackFrameInfo> Parse(string stackTrace)
        {
            var frames = new List<StackFrameInfo>();
            if (string.IsNullOrEmpty(stackTrace)) return frames;

            foreach (Match m in CSharpFrame.Matches(stackTrace))
                frames.Add(new StackFrameInfo { Function = m.Groups[1].Value, FilePath = m.Groups[2].Value, Line = int.Parse(m.Groups[3].Value) });

            foreach (Match m in JsFrame.Matches(stackTrace))
                frames.Add(new StackFrameInfo { Function = m.Groups[1].Value, FilePath = m.Groups[2].Value, Line = int.Parse(m.Groups[3].Value), Column = int.Parse(m.Groups[4].Value) });

            foreach (Match m in PythonFrame.Matches(stackTrace))
                frames.Add(new StackFrameInfo { Function = m.Groups[3].Value, FilePath = m.Groups[1].Value, Line = int.Parse(m.Groups[2].Value) });

            if (frames.Count == 0)
                foreach (Match m in CSharpFrameNoFile.Matches(stackTrace))
                    frames.Add(new StackFrameInfo { Function = m.Groups[1].Value });

            return frames;
        }

        public static string GetFirstExternalFrame(string stackTrace)
        {
            var frames = Parse(stackTrace);
            return frames.FirstOrDefault(f => !string.IsNullOrEmpty(f.FilePath) && !f.FilePath.Contains("System.") && !f.FilePath.Contains("mscorlib"))?.FilePath;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  349. Error Handler Service 错误处理服务 — 参考: base/common/errors.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ErrorHandlerService
    {
        private static readonly Lazy<ErrorHandlerService> _instance = new Lazy<ErrorHandlerService>(() => new ErrorHandlerService());
        public static ErrorHandlerService Instance => _instance.Value;
        public Action<Exception> OnUnexpectedError { get; set; }
        public Action<Exception> OnError { get; set; }
        public Action<string> OnInfo { get; set; }
        private readonly List<ErrorRecord> _history = new List<ErrorRecord>();
        public int MaxHistory { get; set; } = 100;
        private ErrorHandlerService() { }

        public void Handle(Exception ex, string context = null)
        {
            var record = new ErrorRecord { Exception = ex, Context = context, Timestamp = DateTime.Now };
            lock (_history) { _history.Add(record); while (_history.Count > MaxHistory) _history.RemoveAt(0); }
            OnUnexpectedError?.Invoke(ex);
            OnError?.Invoke(ex);
            OutputService.Instance.AppendLine("error", "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + ErrorFormatter.Format(ex, false) + (context != null ? " (" + context + ")" : ""));
        }

        public void HandleNonFatal(Exception ex, string context = null)
        {
            OutputService.Instance.AppendLine("warning", "Non-fatal: " + ErrorFormatter.FormatShort(ex) + (context != null ? " (" + context + ")" : ""));
        }

        public List<ErrorRecord> GetHistory() { lock (_history) return _history.ToList(); }
        public void ClearHistory() { lock (_history) _history.Clear(); }
    }

    public sealed class ErrorRecord { public Exception Exception { get; set; } public string Context { get; set; } public DateTime Timestamp { get; set; } }

    // ════════════════════════════════════════════════════════════════
    //  350. Crash Reporter 崩溃报告器 — 参考: platform/crashReporter
    // ════════════════════════════════════════════════════════════════

    public sealed class CrashReport
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string CrashReason { get; set; }
        public string StackTrace { get; set; }
        public Dictionary<string, string> SystemInfo { get; set; } = new Dictionary<string, string>();
        public string SessionId { get; set; }
    }

    public sealed class CrashReporter
    {
        private static readonly Lazy<CrashReporter> _instance = new Lazy<CrashReporter>(() => new CrashReporter());
        public static CrashReporter Instance => _instance.Value;
        private readonly string _crashDir;
        private bool _enabled = true;
        private CrashReporter() { _crashDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "crashes"); try { Directory.CreateDirectory(_crashDir); } catch { } }

        public void Enable() { _enabled = true; }
        public void Disable() { _enabled = false; }

        public void Report(Exception ex, Dictionary<string, string> extraInfo = null)
        {
            if (!_enabled) return;
            try
            {
                var report = new CrashReport
                {
                    CrashReason = ex.GetType().Name + ": " + ex.Message,
                    StackTrace = ex.StackTrace ?? "",
                    SessionId = Guid.NewGuid().ToString("N").Substring(0, 8),
                    SystemInfo = new Dictionary<string, string> { { "OS", Environment.OSVersion.ToString() }, { "CLR", Environment.Version.ToString() }, { "MachineName", Environment.MachineName } }
                };
                if (extraInfo != null) foreach (var kv in extraInfo) report.SystemInfo[kv.Key] = kv.Value;
                var reportPath = Path.Combine(_crashDir, "crash_" + report.Timestamp.ToString("yyyyMMdd_HHmmss") + ".txt");
                var sb = new StringBuilder();
                sb.AppendLine("Crash Report"); sb.AppendLine("============"); sb.AppendLine("Timestamp: " + report.Timestamp); sb.AppendLine("Session: " + report.SessionId);
                sb.AppendLine("Reason: " + report.CrashReason); sb.AppendLine();
                sb.AppendLine("System Info:"); foreach (var kv in report.SystemInfo) sb.AppendLine("  " + kv.Key + ": " + kv.Value);
                sb.AppendLine(); sb.AppendLine("Stack Trace:"); sb.AppendLine(report.StackTrace);
                File.WriteAllText(reportPath, sb.ToString());
                NotificationService.Instance.Info("崩溃报告已保存: " + Path.GetFileName(reportPath));
            }
            catch { }
        }

        public List<string> GetCrashReports() { try { return Directory.GetFiles(_crashDir, "*.txt").Select(Path.GetFileName).ToList(); } catch { return new List<string>(); } }
        public string LoadCrashReport(string fileName) { try { return File.ReadAllText(Path.Combine(_crashDir, fileName)); } catch { return ""; } }
        public void ClearReports() { try { foreach (var f in Directory.GetFiles(_crashDir, "*.txt")) File.Delete(f); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  351. Error Boundary 错误边界 — 参考: React error boundaries concept
    // ════════════════════════════════════════════════════════════════

    public sealed class ErrorBoundary
    {
        public string ComponentName { get; set; }
        public Action<Exception> OnError { get; set; }
        public Func<Exception, bool> ShouldRetry { get; set; }
        public int MaxRetries { get; set; } = 3;
        private int _retryCount = 0;

        public ErrorBoundary(string componentName) { ComponentName = componentName; }

        public T Execute<T>(Func<T> action)
        {
            try { return action(); }
            catch (Exception ex)
            {
                OnError?.Invoke(ex);
                ErrorHandlerService.Instance.Handle(ex, ComponentName);
                if (ShouldRetry != null && ShouldRetry(ex) && _retryCount < MaxRetries)
                {
                    _retryCount++;
                    return Execute(action);
                }
                throw;
            }
        }

        public void Execute(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                OnError?.Invoke(ex);
                ErrorHandlerService.Instance.Handle(ex, ComponentName);
                if (ShouldRetry != null && ShouldRetry(ex) && _retryCount < MaxRetries) { _retryCount++; Execute(action); }
                else throw;
            }
        }

        public void Reset() { _retryCount = 0; }
    }

    // ════════════════════════════════════════════════════════════════
    //  352. Recovery Service 恢复服务 — 参考: workbench services recovery
    // ════════════════════════════════════════════════════════════════

    public sealed class RecoveryState
    {
        public string Id { get; set; }
        public string Description { get; set; }
        public Dictionary<string, object> Data { get; set; } = new Dictionary<string, object>();
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class RecoveryService
    {
        private static readonly Lazy<RecoveryService> _instance = new Lazy<RecoveryService>(() => new RecoveryService());
        public static RecoveryService Instance => _instance.Value;
        private readonly Dictionary<string, RecoveryState> _states = new Dictionary<string, RecoveryState>();
        private readonly string _recoveryDir;
        private RecoveryService() { _recoveryDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "recovery"); try { Directory.CreateDirectory(_recoveryDir); } catch { } }

        public void SaveState(string id, string description, Dictionary<string, object> data)
        {
            var state = new RecoveryState { Id = id, Description = description, Data = data ?? new Dictionary<string, object>() };
            _states[id] = state;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("Id: " + state.Id); sb.AppendLine("Description: " + state.Description); sb.AppendLine("Timestamp: " + state.Timestamp);
                sb.AppendLine("Data:"); foreach (var kv in state.Data) sb.AppendLine("  " + kv.Key + ": " + kv.Value);
                File.WriteAllText(Path.Combine(_recoveryDir, id + ".recovery"), sb.ToString());
            }
            catch { }
        }

        public RecoveryState LoadState(string id)
        {
            if (_states.TryGetValue(id, out var state)) return state;
            try { var path = Path.Combine(_recoveryDir, id + ".recovery"); if (File.Exists(path)) return new RecoveryState { Id = id, Description = File.ReadAllText(path) }; } catch { }
            return null;
        }

        public List<string> GetSavedStateIds() { try { return Directory.GetFiles(_recoveryDir, "*.recovery").Select(f => Path.GetFileNameWithoutExtension(f)).ToList(); } catch { return new List<string>(); } }
        public void ClearState(string id) { _states.Remove(id); try { var path = Path.Combine(_recoveryDir, id + ".recovery"); if (File.Exists(path)) File.Delete(path); } catch { } }
        public void ClearAllStates() { _states.Clear(); try { foreach (var f in Directory.GetFiles(_recoveryDir, "*.recovery")) File.Delete(f); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  353. Safe Mode 安全模式 — 参考: workbench safe mode
    // ════════════════════════════════════════════════════════════════

    public sealed class SafeModeService
    {
        private static readonly Lazy<SafeModeService> _instance = new Lazy<SafeModeService>(() => new SafeModeService());
        public static SafeModeService Instance => _instance.Value;
        public bool IsSafeMode { get; private set; } = false;
        public Action<bool> OnSafeModeChanged { get; set; }
        private SafeModeService() { }

        public void EnterSafeMode()
        {
            IsSafeMode = true;
            ExtensionService.Instance.DisableAll();
            NotificationService.Instance.Info("已进入安全模式 — 所有扩展已禁用");
            OnSafeModeChanged?.Invoke(true);
        }

        public void ExitSafeMode()
        {
            IsSafeMode = false;
            ExtensionService.Instance.EnableAll();
            NotificationService.Instance.Info("已退出安全模式");
            OnSafeModeChanged?.Invoke(false);
        }

        public void RestartInSafeMode()
        {
            NotificationService.Instance.Info("请重启应用程序并在启动参数中添加 --safe-mode");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  354. Error Overlay 错误覆盖层 — 参考: editor error overlay
    // ════════════════════════════════════════════════════════════════

    public sealed class ErrorOverlay : Window
    {
        public ErrorOverlay(Exception ex) : this(ErrorFormatter.Format(ex), "运行时错误") { }
        public ErrorOverlay(string message, string title = "错误")
        {
            Title = title; Width = 500; Height = 350;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(12) };
            var header = new TextBlock { Text = "❌ " + title, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(220, 80, 80)), Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 8) };
            var msgText = new TextBlock { Text = message, FontSize = 12, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap }; IdeTheme.Fore(msgText);
            scroll.Content = msgText; panel.Children.Add(scroll);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnCopy = new Button { Content = "复制", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
            var btnClose = new Button { Content = "关闭", Padding = new Thickness(12, 2, 12, 2) };
            btnCopy.Click += (s, e) => { try { Clipboard.SetText(message); NotificationService.Instance.Info("已复制错误信息"); } catch { } };
            btnClose.Click += (s, e) => Close();
            btnPanel.Children.Add(btnCopy); btnPanel.Children.Add(btnClose);
            DockPanel.SetDock(btnPanel, Dock.Bottom); panel.Children.Add(btnPanel);
            Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  355. Quick Fix Service 快速修复服务 — 参考: editor/contrib/codeAction
    // ════════════════════════════════════════════════════════════════

    public sealed class QuickFixService
    {
        private static readonly Lazy<QuickFixService> _instance = new Lazy<QuickFixService>(() => new QuickFixService());
        public static QuickFixService Instance => _instance.Value;
        private readonly List<CodeAction> _actions = new List<CodeAction>();
        private QuickFixService() { }

        public void RegisterAction(string title, Action execute, bool isPreferred = false)
        {
            _actions.Add(new CodeAction { Title = title, Execute = execute, IsPreferred = isPreferred });
        }

        public List<CodeAction> GetActions(Diagnostic diagnostic)
        {
            if (diagnostic == null) return _actions.ToList();
            var result = new List<CodeAction>();
            if (diagnostic.Severity == MarkerSeverity.Error && diagnostic.Message.Contains(";"))
                result.Add(new CodeAction { Title = "添加缺失的分号", IsPreferred = true, Execute = () => NotificationService.Instance.Info("自动修复: 添加分号") });
            if (diagnostic.Message.Contains("未定义") || diagnostic.Message.Contains("not defined"))
                result.Add(new CodeAction { Title = "导入缺失的引用", Execute = () => NotificationService.Instance.Info("自动修复: 添加引用") });
            if (diagnostic.Message.Contains("已弃用") || diagnostic.Message.Contains("deprecated"))
                result.Add(new CodeAction { Title = "替换为推荐 API", Execute = () => NotificationService.Instance.Info("自动修复: 替换 API") });
            result.AddRange(diagnostic.RelatedActions);
            result.AddRange(_actions);
            return result;
        }

        public void ExecuteAction(CodeAction action)
        {
            try { action?.Execute?.Invoke(); NotificationService.Instance.Info("已执行: " + action?.Title); }
            catch (Exception ex) { ErrorHandlerService.Instance.Handle(ex, "QuickFix:" + action?.Title); }
        }
    }

    /// <summary>快速修复窗口。</summary>
    public sealed class QuickFixWindow : Window
    {
        private readonly ListBox _list;
        public CodeAction Selected { get; private set; }

        public QuickFixWindow(List<CodeAction> actions)
        {
            Title = "快速修复"; Width = 350; Height = 250;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(8) };
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            foreach (var a in actions) { var item = new ListBoxItem { Content = (a.IsPreferred ? "★ " : "  ") + a.Title, Tag = a }; _list.Items.Add(item); }
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedIndex >= 0) { Selected = actions[_list.SelectedIndex]; Close(); } };
            panel.Children.Add(_list);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2) };
            btnCancel.Click += (s, e) => Close();
            btnPanel.Children.Add(btnCancel); panel.Children.Add(btnPanel);
            Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  356. Error Suppression Service 错误抑制服务 — 参考: editor suppress diagnostics
    // ════════════════════════════════════════════════════════════════

    public sealed class SuppressRule
    {
        public string Code { get; set; }
        public string FilePath { get; set; }
        public int? Line { get; set; }
        public string Reason { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public sealed class ErrorSuppressService
    {
        private static readonly Lazy<ErrorSuppressService> _instance = new Lazy<ErrorSuppressService>(() => new ErrorSuppressService());
        public static ErrorSuppressService Instance => _instance.Value;
        private readonly List<SuppressRule> _rules = new List<SuppressRule>();
        private ErrorSuppressService() { }

        public void Suppress(string code, string filePath = null, int? line = null, string reason = null)
        {
            _rules.Add(new SuppressRule { Code = code, FilePath = filePath, Line = line, Reason = reason });
            NotificationService.Instance.Info("已抑制诊断: " + code);
        }

        public void Unsuppress(string code, string filePath = null)
        {
            _rules.RemoveAll(r => r.Code == code && (filePath == null || r.FilePath == filePath));
        }

        public bool IsSuppressed(Diagnostic diagnostic)
        {
            return _rules.Any(r =>
                (string.IsNullOrEmpty(r.Code) || r.Code == diagnostic.Code) &&
                (string.IsNullOrEmpty(r.FilePath) || r.FilePath == diagnostic.FilePath) &&
                (r.Line == null || r.Line == diagnostic.Line));
        }

        public List<SuppressRule> GetRules() => _rules.ToList();
        public void ClearAll() { _rules.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  357. Error Telemetry 错误遥测 — 参考: platform/telemetry
    // ════════════════════════════════════════════════════════════════

    public sealed class ErrorTelemetryService
    {
        private static readonly Lazy<ErrorTelemetryService> _instance = new Lazy<ErrorTelemetryService>(() => new ErrorTelemetryService());
        public static ErrorTelemetryService Instance => _instance.Value;
        public bool Enabled { get; set; } = true;
        private readonly List<ErrorTelemetryEvent> _events = new List<ErrorTelemetryEvent>();
        public Action<ErrorTelemetryEvent> OnEvent { get; set; }
        private ErrorTelemetryService() { ErrorHandlerService.Instance.OnUnexpectedError += TrackError; }

        private void TrackError(Exception ex)
        {
            if (!Enabled) return;
            var evt = new ErrorTelemetryEvent
            {
                ErrorType = ex.GetType().Name,
                Message = ex.Message?.Substring(0, Math.Min(200, (ex.Message?.Length ?? 0))),
                StackHash = ComputeHash(ex.StackTrace ?? ""),
                Timestamp = DateTime.Now
            };
            lock (_events) _events.Add(evt);
            OnEvent?.Invoke(evt);
        }

        public void TrackCustomEvent(string name, Dictionary<string, string> properties = null)
        {
            if (!Enabled) return;
            var evt = new ErrorTelemetryEvent { ErrorType = name, Properties = properties ?? new Dictionary<string, string>(), Timestamp = DateTime.Now };
            lock (_events) _events.Add(evt);
            OnEvent?.Invoke(evt);
        }

        public List<ErrorTelemetryEvent> GetEvents() { lock (_events) return _events.ToList(); }
        public void ClearEvents() { lock (_events) _events.Clear(); }

        private static string ComputeHash(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            unchecked { int hash = 5381; foreach (char c in input) hash = (hash * 33) ^ c; return hash.ToString("X8"); }
        }
    }

    public sealed class ErrorTelemetryEvent
    {
        public string ErrorType { get; set; }
        public string Message { get; set; }
        public string StackHash { get; set; }
        public DateTime Timestamp { get; set; }
        public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();
    }

    // ════════════════════════════════════════════════════════════════
    //  358. Error Logger 错误日志器 — 参考: platform/log
    // ════════════════════════════════════════════════════════════════

    public enum LogLevel { Trace, Debug, Info, Warning, Error, Critical, Off }

    public sealed class ErrorLogger
    {
        private static readonly Lazy<ErrorLogger> _instance = new Lazy<ErrorLogger>(() => new ErrorLogger());
        public static ErrorLogger Instance => _instance.Value;
        public LogLevel MinLevel { get; set; } = LogLevel.Info;
        private readonly string _logDir;
        private readonly object _lock = new object();
        private ErrorLogger() { _logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "logs"); try { Directory.CreateDirectory(_logDir); } catch { } }

        public void Log(LogLevel level, string message, Exception ex = null)
        {
            if (level < MinLevel) return;
            lock (_lock)
            {
                try
                {
                    var logFile = Path.Combine(_logDir, "error_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    var entry = string.Format("[{0}] [{1}] {2}", DateTime.Now.ToString("HH:mm:ss.fff"), level.ToString().ToUpper(), message);
                    if (ex != null) entry += "\n" + ErrorFormatter.Format(ex, true);
                    File.AppendAllText(logFile, entry + "\n");
                }
                catch { }
            }
        }

        public void Trace(string message) => Log(LogLevel.Trace, message);
        public void Debug(string message) => Log(LogLevel.Debug, message);
        public void Info(string message) => Log(LogLevel.Info, message);
        public void Warn(string message, Exception ex = null) => Log(LogLevel.Warning, message, ex);
        public void Error(string message, Exception ex = null) => Log(LogLevel.Error, message, ex);
        public void Critical(string message, Exception ex = null) => Log(LogLevel.Critical, message, ex);

        public List<string> GetRecentLogs(int lines = 100)
        {
            try
            {
                var logFile = Path.Combine(_logDir, "error_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                if (!File.Exists(logFile)) return new List<string>();
                return File.ReadAllLines(logFile).TakeLast(lines).ToList();
            }
            catch { return new List<string>(); } 
        }

        public void ClearLogs() { try { foreach (var f in Directory.GetFiles(_logDir, "*.log")) File.Delete(f); } catch { } }
    }

    // ════════════════════════════════════════════════════════════════
    //  359. Output Service 输出服务 — 参考: workbench/contrib/output
    // ════════════════════════════════════════════════════════════════

    public sealed class OutputChannel
    {
        public string Name { get; set; }
        public StringBuilder Buffer { get; } = new StringBuilder();
        public Action<string> OnAppended { get; set; }
        public Action<string> OnWrite { get; set; }
        public OutputChannel(string name) { Name = name; }
        public OutputChannel() { }
        public void Append(string text) { Buffer.Append(text); OnAppended?.Invoke(text); OnWrite?.Invoke(text); }
        public void AppendLine(string text) { Append(text + "\n"); }
        public void WriteLine(string line) { Buffer.AppendLine(line); OnAppended?.Invoke(line); OnWrite?.Invoke(line); }
        public string GetContent() { return Buffer.ToString(); }
        public string GetText() { return Buffer.ToString(); }
        public void Clear() { Buffer.Clear(); OnAppended?.Invoke(""); OnWrite?.Invoke(""); }
    }

    public sealed class OutputService
    {
        private static readonly Lazy<OutputService> _instance = new Lazy<OutputService>(() => new OutputService());
        public static OutputService Instance => _instance.Value;
        private readonly Dictionary<string, OutputChannel> _channels = new Dictionary<string, OutputChannel>(StringComparer.OrdinalIgnoreCase);
        public Action<string, string> OnChannelOutput { get; set; } // (channelName, text)
        private OutputService() { CreateChannel("default"); CreateChannel("error"); CreateChannel("debug"); }

        public OutputChannel CreateChannel(string name)
        {
            if (_channels.ContainsKey(name)) return _channels[name];
            var ch = new OutputChannel(name);
            ch.OnAppended = (text) => OnChannelOutput?.Invoke(name, text);
            _channels[name] = ch;
            return ch;
        }

        public void AppendLine(string channelName, string text)
        {
            if (!_channels.TryGetValue(channelName, out var ch)) ch = CreateChannel(channelName);
            ch.AppendLine(text);
        }

        public void Append(string channelName, string text)
        {
            if (!_channels.TryGetValue(channelName, out var ch)) ch = CreateChannel(channelName);
            ch.Append(text);
        }

        public string GetContent(string channelName) { return _channels.TryGetValue(channelName, out var ch) ? ch.GetContent() : ""; }
        public void Clear(string channelName) { if (_channels.TryGetValue(channelName, out var ch)) ch.Clear(); }
        public List<string> GetChannelNames() => _channels.Keys.ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  360. Error List Window 错误列表窗口 — 参考: workbench/contrib/markers
    // ════════════════════════════════════════════════════════════════

    public sealed class ErrorListWindow : Window
    {
        private readonly ListView _list;
        private readonly TextBlock _status;
        public Action<string, int, int> OnNavigate { get; set; }

        public ErrorListWindow()
        {
            Title = "错误列表"; Width = 700; Height = 450;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnRefresh = new Button { Content = "刷新", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            var btnClear = new Button { Content = "清除", Padding = new Thickness(8, 2, 8, 2) };
            btnRefresh.Click += (s, e) => Refresh();
            btnClear.Click += (s, e) => NotificationService.Instance.Info("清除错误");
            toolbar.Children.Add(btnRefresh); toolbar.Children.Add(btnClear);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _status = new TextBlock { FontSize = 11, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(_status);
            DockPanel.SetDock(_status, Dock.Top); panel.Children.Add(_status);
            var gridView = new GridView();
            gridView.Columns.Add(new GridViewColumn { Header = "严重性", Width = 60, DisplayMemberBinding = new System.Windows.Data.Binding("Severity") });
            gridView.Columns.Add(new GridViewColumn { Header = "文件", Width = 150, DisplayMemberBinding = new System.Windows.Data.Binding("File") });
            gridView.Columns.Add(new GridViewColumn { Header = "行", Width = 40, DisplayMemberBinding = new System.Windows.Data.Binding("Line") });
            gridView.Columns.Add(new GridViewColumn { Header = "描述", Width = 300, DisplayMemberBinding = new System.Windows.Data.Binding("Message") });
            _list = new ListView { FontSize = 12, View = gridView }; IdeTheme.Bind(_list, ListView.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedItem is MarkerData m) OnNavigate?.Invoke(m.File, m.Line, m.Column); };
            panel.Children.Add(_list); Content = panel;
            Refresh();
        }

        private void Refresh()
        {
            var markers = MarkerService.Instance.GetMarkers();
            _list.ItemsSource = markers;
            int errors = markers.Count(m => m.Severity == MarkerSeverity.Error);
            int warnings = markers.Count(m => m.Severity == MarkerSeverity.Warning);
            _status.Text = string.Format("共 {0} 条: {1} 个错误, {2} 个警告", markers.Count, errors, warnings);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  361. Diagnostic Tag Renderer 诊断标签渲染器 — 参考: editor squiggly decorations
    // ════════════════════════════════════════════════════════════════

    public sealed class DiagnosticTagRenderer
    {
        public static Color GetSeverityColor(MarkerSeverity severity)
        {
            switch (severity)
            {
                case MarkerSeverity.Error: return Color.FromRgb(255, 80, 80);
                case MarkerSeverity.Warning: return Color.FromRgb(220, 180, 20);
                case MarkerSeverity.Info: return Color.FromRgb(80, 180, 255);
                default: return Color.FromRgb(150, 150, 150);
            }
        }

        public static string GetSeverityIcon(MarkerSeverity severity)
        {
            switch (severity)
            {
                case MarkerSeverity.Error: return "❌";
                case MarkerSeverity.Warning: return "⚠";
                case MarkerSeverity.Info: return "ℹ";
                default: return "•";
            }
        }

        public static string FormatSquigglyText(string text, MarkerSeverity severity)
        {
            var color = severity == MarkerSeverity.Error ? "red" : severity == MarkerSeverity.Warning ? "orange" : "blue";
            return string.Format("[{0}] {1}", color, text);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  362. Uncaught Exception Handler 未捕获异常处理器 — 参考: base/common/errors
    // ════════════════════════════════════════════════════════════════

    public sealed class UncaughtExceptionHandler
    {
        private static readonly Lazy<UncaughtExceptionHandler> _instance = new Lazy<UncaughtExceptionHandler>(() => new UncaughtExceptionHandler());
        public static UncaughtExceptionHandler Instance => _instance.Value;
        public bool Installed { get; private set; } = false;
        public Action<Exception> OnUncaughtException { get; set; }
        private UncaughtExceptionHandler() { }

        public void Install()
        {
            if (Installed) return;
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                if (ex != null)
                {
                    ErrorHandlerService.Instance.Handle(ex, "AppDomain.UnhandledException");
                    CrashReporter.Instance.Report(ex);
                    OnUncaughtException?.Invoke(ex);
                    var overlay = new ErrorOverlay(ex) { Title = "未捕获的异常" };
                    overlay.ShowDialog();
                }
            };
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                ErrorHandlerService.Instance.Handle(e.Exception, "TaskScheduler.UnobservedTaskException");
                e.SetObserved();
            };
            Installed = true;
            NotificationService.Instance.Info("未捕获异常处理器已安装");
        }

        public void Uninstall()
        {
            Installed = false;
            NotificationService.Instance.Info("未捕获异常处理器已卸载");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  363. Diagnostic Filter Service 诊断过滤服务 — 参考: markers filter
    // ════════════════════════════════════════════════════════════════

    public sealed class DiagnosticFilterOptions
    {
        public bool ShowErrors { get; set; } = true;
        public bool ShowWarnings { get; set; } = true;
        public bool ShowInfo { get; set; } = true;
        public bool ShowHints { get; set; } = true;
        public string FilePattern { get; set; }
        public string TextPattern { get; set; }
        public string SourceFilter { get; set; }
    }

    public sealed class DiagnosticFilterService
    {
        private static readonly Lazy<DiagnosticFilterService> _instance = new Lazy<DiagnosticFilterService>(() => new DiagnosticFilterService());
        public static DiagnosticFilterService Instance => _instance.Value;
        public DiagnosticFilterOptions CurrentFilter { get; set; } = new DiagnosticFilterOptions();
        private DiagnosticFilterService() { }

        public List<MarkerData> ApplyFilter(List<MarkerData> markers)
        {
            var filter = CurrentFilter;
            return markers.Where(m =>
            {
                if (m.Severity == MarkerSeverity.Error && !filter.ShowErrors) return false;
                if (m.Severity == MarkerSeverity.Warning && !filter.ShowWarnings) return false;
                if (m.Severity == MarkerSeverity.Info && !filter.ShowInfo) return false;
                if (!string.IsNullOrEmpty(filter.FilePattern) && !Path.GetFileName(m.File).Contains(filter.FilePattern)) return false;
                if (!string.IsNullOrEmpty(filter.TextPattern) && !m.Message.Contains(filter.TextPattern)) return false;
                if (!string.IsNullOrEmpty(filter.SourceFilter) && !string.Equals(m.Source, filter.SourceFilter, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  364. Task Problem Monitor 任务问题监控 — 参考: tasks/browser/taskProblemMonitor
    // ════════════════════════════════════════════════════════════════

    public sealed class TaskProblemMonitor
    {
        private static readonly Lazy<TaskProblemMonitor> _instance = new Lazy<TaskProblemMonitor>(() => new TaskProblemMonitor());
        public static TaskProblemMonitor Instance => _instance.Value;
        private readonly Dictionary<string, ProblemCollector> _collectors = new Dictionary<string, ProblemCollector>();
        public Action<string, MarkerData> OnProblemDetected { get; set; }
        private TaskProblemMonitor() { }

        public void StartMonitoring(string taskId, ProblemMatcher matcher)
        {
            var collector = new ProblemCollector(matcher);
            collector.OnMarkerAdded = (marker) => { MarkerService.Instance.GetMarkers(); OnProblemDetected?.Invoke(taskId, marker); };
            _collectors[taskId] = collector;
        }

        public void ProcessOutput(string taskId, string outputLine)
        {
            if (_collectors.TryGetValue(taskId, out var collector)) collector.ProcessLine(outputLine);
        }

        public void StopMonitoring(string taskId) { _collectors.Remove(taskId); }
        public List<MarkerData> GetProblems(string taskId) { return _collectors.TryGetValue(taskId, out var c) ? c.GetMarkers() : new List<MarkerData>(); }
        public void ClearProblems(string taskId) { if (_collectors.TryGetValue(taskId, out var c)) c.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  365. Code Action Provider 代码操作提供器 — 参考: editor/contrib/codeAction
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CodeActionProvider
    public sealed class CodeActionProvider
    {
        private static readonly Lazy<CodeActionProvider> _instance = new Lazy<CodeActionProvider>(() => new CodeActionProvider());
        public static CodeActionProvider Instance => _instance.Value;
        private readonly List<Func<Diagnostic, List<CodeAction>>> _providers = new List<Func<Diagnostic, List<CodeAction>>>();
        private CodeActionProvider() { }

        public void RegisterProvider(Func<Diagnostic, List<CodeAction>> provider) { _providers.Add(provider); }

        public List<CodeAction> GetActions(Diagnostic diagnostic)
        {
            var actions = new List<CodeAction>();
            foreach (var provider in _providers)
            {
                try { var providerActions = provider(diagnostic); if (providerActions != null) actions.AddRange(providerActions); }
                catch (Exception ex) { ErrorHandlerService.Instance.HandleNonFatal(ex, "CodeActionProvider"); }
            }
            return actions;
        }

        public List<CodeAction> GetActionsForLine(string filePath, int line)
        {
            var diagnostics = MarkerService.Instance.GetMarkers(filePath).Where(m => m.Line == line).Select(m => new Diagnostic { FilePath = m.File, Line = m.Line, Column = m.Column, Severity = m.Severity, Message = m.Message, Source = m.Source, Code = m.Code }).ToList();
            var actions = new List<CodeAction>();
            foreach (var d in diagnostics) actions.AddRange(GetActions(d));
            return actions;
        }
    }
#endif // CodeActionProvider
}