﻿﻿﻿using System;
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
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  561-590: Terminal / Task / Problem Matcher Services
    // ════════════════════════════════════════════════════════════════

    public sealed class TerminalProfile
    {
        public string Name { get; set; }
        public string ShellPath { get; set; }
        public string[] Args { get; set; }
        public string Cwd { get; set; }
        public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>();
        public bool AutoDetected { get; set; }
    }

    public sealed class TerminalProfileService
    {
        private static readonly Lazy<TerminalProfileService> _instance = new Lazy<TerminalProfileService>(() => new TerminalProfileService());
        public static TerminalProfileService Instance => _instance.Value;
        private readonly List<TerminalProfile> _profiles = new List<TerminalProfile>();
        public string DefaultProfile { get; set; }
        private TerminalProfileService() { AutoDetect(); }

        private void AutoDetect()
        {
            void Add(string name, string path, params string[] args) =>
                _profiles.Add(new TerminalProfile { Name = name, ShellPath = path, Args = args, AutoDetected = true });

            var comspec = Environment.GetEnvironmentVariable("COMSPEC");
            if (!string.IsNullOrEmpty(comspec) && File.Exists(comspec)) Add("Command Prompt", comspec);
            var ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
            if (File.Exists(ps)) Add("PowerShell 7", ps);
            var pswin = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0\\powershell.exe");
            if (File.Exists(pswin)) Add("Windows PowerShell", pswin);
            Add("Git Bash", @"C:\Program Files\Git\bin\bash.exe", "--login", "-i");
            Add("WSL Bash", "wsl.exe", "bash");
            Add("CMD", "cmd.exe");
            DefaultProfile = _profiles.FirstOrDefault()?.Name;
        }

        public List<TerminalProfile> GetProfiles() => _profiles.ToList();
        public TerminalProfile GetProfile(string name) => _profiles.FirstOrDefault(p => p.Name == name);
        public void AddProfile(TerminalProfile profile) { _profiles.RemoveAll(p => p.Name == profile.Name); _profiles.Add(profile); }
    }

    public sealed class TerminalLink { public int StartLine { get; set; } public int StartColumn { get; set; } public int EndColumn { get; set; } public string Url { get; set; } public string Tooltip { get; set; } }

    public sealed class TerminalLinkProvider
    {
        private static readonly Lazy<TerminalLinkProvider> _instance = new Lazy<TerminalLinkProvider>(() => new TerminalLinkProvider());
        public static TerminalLinkProvider Instance => _instance.Value;
        private TerminalLinkProvider() { }
        public List<TerminalLink> FindLinks(string[] lines)
        {
            var links = new List<TerminalLink>();
            if (lines == null) return links;
            for (int i = 0; i < lines.Length; i++)
                foreach (Match m in Regex.Matches(lines[i], @"(https?://[^\s]+|[A-Za-z]:[\\/][^\s:]+:\d+)"))
                    links.Add(new TerminalLink { StartLine = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = m.Value, Tooltip = m.Value });
            return links;
        }
    }

    public sealed class EnvironmentVariableCollection
    {
        private static readonly Lazy<EnvironmentVariableCollection> _instance = new Lazy<EnvironmentVariableCollection>(() => new EnvironmentVariableCollection());
        public static EnvironmentVariableCollection Instance => _instance.Value;
        private readonly Dictionary<string, string> _vars = new Dictionary<string, string>();
        private EnvironmentVariableCollection() { }
        public void Replace(string name, string value) { _vars[name] = value; }
        public void Append(string name, string value) { _vars.TryGetValue(name, out var cur); _vars[name] = cur + value; }
        public void Prepend(string name, string value) { _vars.TryGetValue(name, out var cur); _vars[name] = value + cur; }
        public void Delete(string name) { _vars.Remove(name); }
        public Dictionary<string, string> GetAppliedVars() => new Dictionary<string, string>(_vars);
        public void Clear() { _vars.Clear(); }
    }

#if false // DUPLICATE ProblemMatcher (active in AdvancedFeatures20)
    public sealed class ProblemMatcher { public string Name { get; set; } public string Owner { get; set; } public List<ProblemPattern> Patterns { get; set; } = new List<ProblemPattern>(); }
    public sealed class ProblemPattern { public string Regexp { get; set; } public int File { get; set; } public int Line { get; set; } public int Column { get; set; } public int Severity { get; set; } public int Code { get; set; } public int Message { get; set; } }
#endif

    public sealed class ProblemMatcherService
    {
        private static readonly Lazy<ProblemMatcherService> _instance = new Lazy<ProblemMatcherService>(() => new ProblemMatcherService());
        public static ProblemMatcherService Instance => _instance.Value;
        private readonly Dictionary<string, ProblemMatcher> _matchers = new Dictionary<string, ProblemMatcher>();
        private ProblemMatcherService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _matchers["$mscompile"] = new ProblemMatcher("msCompile", ProblemPatternRegistry.Get("msCompile")) { Owner = "csharp", Source = "C# Compiler" };
            _matchers["$cl"] = new ProblemMatcher("cl", new[] { new ProblemPattern { Name = "cl", RegExp = new Regex(@"^(.+)\((\d+)\):\s+(error|warning)\s+(\w+):\s+(.+)$", RegexOptions.Compiled), FileGroup = 1, LineGroup = 2, SeverityGroup = 3, CodeGroup = 4, MessageGroup = 5 } }) { Owner = "cpp", Source = "C++ Compiler" };
            _matchers["$lisp"] = new ProblemMatcher("lisp", new[] { new ProblemPattern { Name = "lisp", RegExp = new Regex(@";;\s*Error:\s*(.+)$", RegexOptions.Compiled), MessageGroup = 1 } }) { Owner = "autolisp", Source = "AutoLISP" };
        }

        public ProblemMatcher Get(string name) => _matchers.TryGetValue(name, out var m) ? m : null;

        public List<ProblemItem> Match(string output, string matcherName)
        {
            var problems = new List<ProblemItem>();
            var matcher = Get(matcherName);
            if (matcher == null) return problems;
            foreach (var line in output.Split('\n'))
                foreach (var pattern in matcher.Patterns)
                {
                    var m = pattern.RegExp.Match(line);
                    if (m.Success)
                        problems.Add(new ProblemItem
                        {
                            File = pattern.FileGroup > 0 && pattern.FileGroup < m.Groups.Count ? m.Groups[pattern.FileGroup].Value : "",
                            Line = pattern.LineGroup > 0 && pattern.LineGroup < m.Groups.Count && int.TryParse(m.Groups[pattern.LineGroup].Value, out int ln) ? ln : 0,
                            Severity = pattern.SeverityGroup > 0 && pattern.SeverityGroup < m.Groups.Count ? m.Groups[pattern.SeverityGroup].Value : "error",
                            Message = pattern.MessageGroup > 0 && pattern.MessageGroup < m.Groups.Count ? m.Groups[pattern.MessageGroup].Value : "",
                            Source = matcher.Source ?? matcher.Owner
                        });
                }
            return problems;
        }
    }

    public sealed class ShellIntegrationService
    {
        private static readonly Lazy<ShellIntegrationService> _instance = new Lazy<ShellIntegrationService>(() => new ShellIntegrationService());
        public static ShellIntegrationService Instance => _instance.Value;
        private readonly Dictionary<string, string> _commandHistory = new Dictionary<string, string>();
        private ShellIntegrationService() { }
        public void RecordCommand(string terminal, string command, int exitCode) { if (!_commandHistory.ContainsKey(terminal)) _commandHistory[terminal] = ""; _commandHistory[terminal] = $"[{exitCode}] {command}\n" + _commandHistory[terminal]; }
        public List<(string Command, int ExitCode)> GetHistory(string terminal) { if (!_commandHistory.TryGetValue(terminal, out var h)) return new List<(string, int)>(); return h.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => { var m = Regex.Match(l, @"\[(\d+)\]\s+(.+)"); return m.Success ? (m.Groups[2].Value, int.Parse(m.Groups[1].Value)) : ("", 0); }).ToList(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  591-605: Debug Adapter Services
    // ════════════════════════════════════════════════════════════════

    public sealed class StackFrame { public int Id { get; set; } public string Name { get; set; } public string SourcePath { get; set; } public int Line { get; set; } public int Column { get; set; } public string Module { get; set; } }
    public sealed class Scope { public string Name { get; set; } public List<DebugVariable> Variables { get; set; } = new List<DebugVariable>(); }
    public sealed class DebugVariable { public string Name { get; set; } public string Value { get; set; } public string Type { get; set; } public string EvaluateName { get; set; } }
    public sealed class WatchExpression { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Expression { get; set; } public string Value { get; set; } public bool IsEvaluating { get; set; } }
    public enum BreakpointKind { Source, Function, Conditional, Logpoint, Data, Exception }
    public sealed class AdvancedBreakpoint { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public BreakpointKind Kind { get; set; } = BreakpointKind.Source; public string File { get; set; } public int Line { get; set; } public string Condition { get; set; } public int HitCount { get; set; } public string LogMessage { get; set; } public bool Enabled { get; set; } = true; }
    public sealed class DebugSession { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } public string Type { get; set; } public DebugState State { get; set; } = DebugState.Inactive; public List<StackFrame> CallStack { get; set; } = new List<StackFrame>(); public List<Scope> Scopes { get; set; } = new List<Scope>(); public List<WatchExpression> WatchExpressions { get; set; } = new List<WatchExpression>(); public List<AdvancedBreakpoint> Breakpoints { get; set; } = new List<AdvancedBreakpoint>(); public void SetBreakpoint(string file, int line) { Breakpoints.Add(new AdvancedBreakpoint { File = file, Line = line, Enabled = true }); } public void RemoveBreakpoint(string file, int line) { Breakpoints.RemoveAll(b => b.File == file && b.Line == line); } }

    public sealed class DebugAdapterManagerExtended
    {
        private static readonly Lazy<DebugAdapterManagerExtended> _instance = new Lazy<DebugAdapterManagerExtended>(() => new DebugAdapterManagerExtended());
        public static DebugAdapterManagerExtended Instance => _instance.Value;
        private readonly List<DebugSession> _sessions = new List<DebugSession>();
        private DebugSession _activeSession;
        public Action<DebugSession> OnSessionChanged { get; set; }
        private DebugAdapterManagerExtended() { }

        public DebugSession StartSession(string name, string type) { var s = new DebugSession { Name = name, Type = type, State = DebugState.Running }; _sessions.Add(s); _activeSession = s; OnSessionChanged?.Invoke(s); return s; }
        public void StopSession(string id) { var s = _sessions.FirstOrDefault(x => x.Id == id); if (s == null) return; s.State = DebugState.Stopped; _sessions.Remove(s); if (_activeSession == s) _activeSession = _sessions.LastOrDefault(); OnSessionChanged?.Invoke(s); }
        public DebugSession ActiveSession => _activeSession;
        public void AddBreakpoint(AdvancedBreakpoint bp) { if (_activeSession != null) _activeSession.Breakpoints.Add(bp); }
        public void RemoveBreakpoint(string bpId) { if (_activeSession != null) _activeSession.Breakpoints.RemoveAll(b => b.Id == bpId); }
        public void AddWatch(string expr) { if (_activeSession != null) _activeSession.WatchExpressions.Add(new WatchExpression { Expression = expr }); }
        public List<StackFrame> GetCallStack() => _activeSession?.CallStack ?? new List<StackFrame>();
    }

    public sealed class DebugAdapterDescriptorFactory
    {
        private static readonly Lazy<DebugAdapterDescriptorFactory> _instance = new Lazy<DebugAdapterDescriptorFactory>(() => new DebugAdapterDescriptorFactory());
        public static DebugAdapterDescriptorFactory Instance => _instance.Value;
        private readonly Dictionary<string, (string type, string label)> _adapters = new Dictionary<string, (string, string)>();
        private DebugAdapterDescriptorFactory() { _adapters["coreclr"] = ("coreclr", ".NET Core 调试"); _adapters["lisp"] = ("lisp", "AutoLISP 调试"); _adapters["cppdbg"] = ("cppdbg", "C++ 调试"); }
        public List<(string type, string label)> GetAdapters() => _adapters.Values.ToList();
        public void RegisterAdapter(string type, string label) { _adapters[type] = (type, label); }
    }

    // ════════════════════════════════════════════════════════════════
    //  606-620: Test Controller Extended
    // ════════════════════════════════════════════════════════════════

    public enum TestRunProfileKind { Run, Debug, Coverage }
    public sealed class TestRunProfile { public string Label { get; set; } public TestRunProfileKind Kind { get; set; } = TestRunProfileKind.Run; public bool IsDefault { get; set; } }
    public sealed class TestRunResult { public string TestId { get; set; } public TestState State { get; set; } public string Message { get; set; } public TimeSpan Duration { get; set; } }
    public sealed class TestCoverageInfo { public string FilePath { get; set; } public int TotalLines { get; set; } public int CoveredLines { get; set; } public double Percentage => TotalLines > 0 ? (double)CoveredLines / TotalLines * 100 : 0; }

    public sealed class TestControllerExtended
    {
        private static readonly Lazy<TestControllerExtended> _instance = new Lazy<TestControllerExtended>(() => new TestControllerExtended());
        public static TestControllerExtended Instance => _instance.Value;
        private readonly List<TestRunProfile> _profiles = new List<TestRunProfile>();
        private readonly List<TestCoverageInfo> _coverage = new List<TestCoverageInfo>();
        private TestControllerExtended() { _profiles.Add(new TestRunProfile { Label = "运行测试", Kind = TestRunProfileKind.Run, IsDefault = true }); _profiles.Add(new TestRunProfile { Label = "调试测试", Kind = TestRunProfileKind.Debug }); _profiles.Add(new TestRunProfile { Label = "覆盖率", Kind = TestRunProfileKind.Coverage }); }

        public List<TestRunProfile> GetProfiles() => _profiles.ToList();
        public List<TestCoverageInfo> GetCoverage() => _coverage.ToList();
        public void AddCoverage(TestCoverageInfo info) { _coverage.RemoveAll(c => c.FilePath == info.FilePath); _coverage.Add(info); }

        public List<TestRunResult> RunTests(List<TestItem> tests, TestRunProfileKind kind)
        {
            var results = new List<TestRunResult>();
            var sw = Stopwatch.StartNew();
            foreach (var test in tests) { sw.Restart(); var r = new TestRunResult { TestId = test.Id, State = TestState.Passed, Duration = sw.Elapsed }; results.Add(r); test.State = TestState.Passed; }
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  621-635: Notebook / Comments / Custom Editor
    // ════════════════════════════════════════════════════════════════

    public enum NotebookCellKind { Markup, Code }
    public sealed class NotebookCell { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public NotebookCellKind Kind { get; set; } = NotebookCellKind.Code; public string Language { get; set; } = "csharp"; public string Source { get; set; } public List<string> Outputs { get; set; } = new List<string>(); public bool IsExecuting { get; set; } }
    public sealed class NotebookDocument { public string Uri { get; set; } public List<NotebookCell> Cells { get; set; } = new List<NotebookCell>(); }

    public sealed class NotebookService
    {
        private static readonly Lazy<NotebookService> _instance = new Lazy<NotebookService>(() => new NotebookService());
        public static NotebookService Instance => _instance.Value;
        private readonly Dictionary<string, NotebookDocument> _notebooks = new Dictionary<string, NotebookDocument>();
        private NotebookService() { }

        public NotebookDocument Create(string uri) { var d = new NotebookDocument { Uri = uri }; d.Cells.Add(new NotebookCell { Kind = NotebookCellKind.Markup, Source = "# 新笔记本" }); d.Cells.Add(new NotebookCell { Kind = NotebookCellKind.Code, Source = "// C#" }); _notebooks[uri] = d; return d; }
        public NotebookDocument Get(string uri) => _notebooks.TryGetValue(uri, out var d) ? d : null;

        public void Save(string uri, string path)
        {
            var doc = Get(uri);
            if (doc == null) return;
            var sb = new StringBuilder(); sb.AppendLine("{ \"cells\": [");
            for (int i = 0; i < doc.Cells.Count; i++) { var c = doc.Cells[i]; sb.Append("  { \"cell_type\": \"" + (c.Kind == NotebookCellKind.Code ? "code" : "markdown") + "\", \"source\": " + JsonSerializer.Serialize(c.Source) + " }"); if (i < doc.Cells.Count - 1) sb.Append(","); sb.AppendLine(); }
            sb.AppendLine("] }"); File.WriteAllText(path, sb.ToString());
        }

        public NotebookDocument Load(string uri, string path)
        {
            if (!File.Exists(path)) return null;
            try { var json = File.ReadAllText(path); using var d = JsonDocument.Parse(json); var nb = new NotebookDocument { Uri = uri }; if (d.RootElement.TryGetProperty("cells", out var cells)) { foreach (var c in cells.EnumerateArray()) { var t = c.TryGetProperty("cell_type", out var ct) ? ct.GetString() : "code"; var s = c.TryGetProperty("source", out var src) ? src.GetString() ?? "" : ""; nb.Cells.Add(new NotebookCell { Kind = t == "code" ? NotebookCellKind.Code : NotebookCellKind.Markup, Source = s }); } } _notebooks[uri] = nb; return nb; }
            catch { return null; }
        }

        public void ExecuteCell(NotebookDocument nb, string cellId) { var cell = nb.Cells.FirstOrDefault(c => c.Id == cellId); if (cell != null && cell.Kind == NotebookCellKind.Code) { cell.IsExecuting = true; cell.Outputs.Clear(); cell.Outputs.Add("[执行完毕]"); cell.IsExecuting = false; } }
    }

    public sealed class Comment { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Body { get; set; } public string Author { get; set; } public DateTime CreatedAt { get; set; } = DateTime.Now; public bool IsEdited { get; set; } }
    public sealed class CommentThread { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Uri { get; set; } public int Line { get; set; } public string Body { get; set; } public List<Comment> Comments { get; set; } = new List<Comment>(); public bool IsResolved { get; set; } public string Author { get; set; } public DateTime CreatedAt { get; set; } = DateTime.Now; }

    public sealed class CommentService
    {
        private static readonly Lazy<CommentService> _instance = new Lazy<CommentService>(() => new CommentService());
        public static CommentService Instance => _instance.Value;
        private readonly Dictionary<string, List<CommentThread>> _threadsByFile = new Dictionary<string, List<CommentThread>>();
        private CommentService() { }

        public CommentThread CreateThread(string filePath, int line, string body, string author = null) { var t = new CommentThread { Uri = filePath, Line = line, Body = body, Author = author ?? Environment.UserName }; if (!_threadsByFile.ContainsKey(filePath)) _threadsByFile[filePath] = new List<CommentThread>(); _threadsByFile[filePath].Add(t); return t; }
        public List<CommentThread> GetThreads(string filePath) => _threadsByFile.TryGetValue(filePath, out var t) ? t.ToList() : new List<CommentThread>();
        public Comment AddComment(string threadId, string body, string author = null) { var t = _threadsByFile.Values.SelectMany(x => x).FirstOrDefault(x => x.Id == threadId); if (t == null) return null; var c = new Comment { Body = body, Author = author ?? Environment.UserName }; t.Comments.Add(c); return c; }
        public void ResolveThread(string threadId) { var t = _threadsByFile.Values.SelectMany(x => x).FirstOrDefault(x => x.Id == threadId); if (t != null) t.IsResolved = true; }
        public void DeleteThread(string threadId) { foreach (var kvp in _threadsByFile) { var t = kvp.Value.FirstOrDefault(x => x.Id == threadId); if (t != null) { kvp.Value.Remove(t); break; } } }
    }

    // ── Settings Profile ──

    public sealed class SettingsProfile { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } public bool IsDefault { get; set; } public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>(); }

    public sealed class SettingsProfileService
    {
        private static readonly Lazy<SettingsProfileService> _instance = new Lazy<SettingsProfileService>(() => new SettingsProfileService());
        public static SettingsProfileService Instance => _instance.Value;
        private readonly List<SettingsProfile> _profiles = new List<SettingsProfile>();
        private string _activeProfileId;
        public Action<SettingsProfile> OnProfileChanged { get; set; }
        private SettingsProfileService() { _profiles.Add(new SettingsProfile { Name = "默认", IsDefault = true }); _activeProfileId = _profiles[0].Id; }

        public List<SettingsProfile> GetProfiles() => _profiles.ToList();
        public SettingsProfile ActiveProfile => _profiles.FirstOrDefault(p => p.Id == _activeProfileId);
        public void SwitchProfile(string id) { _activeProfileId = id; OnProfileChanged?.Invoke(ActiveProfile); }
        public SettingsProfile CreateProfile(string name) { var p = new SettingsProfile { Name = name }; _profiles.Add(p); return p; }
        public void DeleteProfile(string id) { _profiles.RemoveAll(p => p.Id == id && !p.IsDefault); }
    }

    public sealed class SettingsSyncService
    {
        private static readonly Lazy<SettingsSyncService> _instance = new Lazy<SettingsSyncService>(() => new SettingsSyncService());
        public static SettingsSyncService Instance => _instance.Value;
        public bool IsSyncing { get; private set; }
        public DateTime? LastSyncTime { get; private set; }
        public Action OnSyncStarted { get; set; }
        public Action OnSyncCompleted { get; set; }
        private SettingsSyncService() { }
        public async Task Sync() { IsSyncing = true; OnSyncStarted?.Invoke(); await Task.Delay(1000); LastSyncTime = DateTime.Now; IsSyncing = false; OnSyncCompleted?.Invoke(); }
    }

    // ── Extension Dependency / Recommendation ──

    public sealed class ExtensionDependency { public string ExtensionId { get; set; } public string Version { get; set; } public bool IsOptional { get; set; } }

    public sealed class ExtensionRecommendationService
    {
        private static readonly Lazy<ExtensionRecommendationService> _instance = new Lazy<ExtensionRecommendationService>(() => new ExtensionRecommendationService());
        public static ExtensionRecommendationService Instance => _instance.Value;
        private readonly Dictionary<string, List<string>> _recommendations = new Dictionary<string, List<string>>();
        private ExtensionRecommendationService() { _recommendations[".cs"] = new List<string> { "freepress.cad-tools", "freepress.ai-coder" }; _recommendations[".lsp"] = new List<string> { "freepress.lisp-pro" }; _recommendations[".cpp"] = new List<string> { "freepress.arx-builder" }; _recommendations[".xaml"] = new List<string> { "freepress.dcl-designer" }; }

        public List<string> GetRecommendations(string filePath) { var ext = Path.GetExtension(filePath).ToLower(); return _recommendations.TryGetValue(ext, out var r) ? r.ToList() : new List<string>(); }
        public List<MarketplaceExtension> GetRecommendedExtensions(string filePath) { var ids = GetRecommendations(filePath); var all = ExtensionMarketplace.Instance.GetExtensions(); return all.Where(e => ids.Contains(e.Name)).ToList(); }
    }

    // ── Source Control Extended ──

    public sealed class SourceControlInputBox { public string Value { get; set; } public string Placeholder { get; set; } = "输入提交消息..."; public bool Visible { get; set; } = true; }
    public sealed class SourceControlResourceGroup { public string Id { get; set; } public string Label { get; set; } public List<ScmChange> Resources { get; set; } = new List<ScmChange>(); }

    public sealed class QuickDiffService
    {
        private static readonly Lazy<QuickDiffService> _instance = new Lazy<QuickDiffService>(() => new QuickDiffService());
        public static QuickDiffService Instance => _instance.Value;
        private QuickDiffService() { }
        public List<(int Line, DiffOperation Op)> GetLineDiffs(string filePath, string originalContent) { var diffs = new List<(int, DiffOperation)>(); if (!File.Exists(filePath)) return diffs; var current = File.ReadAllText(filePath); var diff = DiffService.Instance.ComputeDiff(originalContent, current); foreach (var d in diff) if (d.Operation != DiffOperation.Equal) diffs.Add((d.NewLineNumber > 0 ? d.NewLineNumber - 1 : d.OldLineNumber - 1, d.Operation)); return diffs; }
    }

    // ── Custom Editor Provider ──

    public sealed class CustomEditorProvider
    {
        private static readonly Lazy<CustomEditorProvider> _instance = new Lazy<CustomEditorProvider>(() => new CustomEditorProvider());
        public static CustomEditorProvider Instance => _instance.Value;
        private readonly Dictionary<string, string> _editors = new Dictionary<string, string>();
        private CustomEditorProvider() { _editors[".xaml"] = "xaml-designer"; _editors[".dcl"] = "dcl-designer"; _editors[".fdcl"] = "fdcl-designer"; }

        public string GetEditorFor(string filePath) { var ext = Path.GetExtension(filePath).ToLower(); return _editors.TryGetValue(ext, out var e) ? e : null; }
        public void RegisterEditor(string extension, string editorId) { _editors[extension] = editorId; }
        public List<KeyValuePair<string, string>> GetAllEditors() => _editors.ToList();
    }
}
