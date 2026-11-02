using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/terminal/common/capabilities/capabilities.ts
    //  参考: src/vs/platform/terminal/common/xterm/shellIntegrationAddon.ts
    //  参考: src/vs/workbench/contrib/terminal/browser/terminalEscapeSequences.ts
    //
    //  Terminal Enhancement: Shell Integration + Capability Store +
    //  Enhanced Link Provider + Process Manager + Persistent History
    // ════════════════════════════════════════════════════════════════

    /// <summary>终端能力枚举。对应 VS Code 的 TerminalCapability。</summary>
    public enum TerminalCapability
    {
        CwdDetection,
        NaiveCwdDetection,
        CommandDetection,
        PartialCommandDetection,
        BufferMarkDetection,
        ShellEnvDetection,
        PromptTypeDetection
    }

    public sealed class TerminalCapabilityChangeEvent : EventArgs
    {
        public TerminalCapability Capability { get; set; }
        public string TerminalId { get; set; }
        public bool Added { get; set; }
    }

    /// <summary>终端能力存储。对应 VS Code 的 ITerminalCapabilityStore。</summary>
    public sealed class TerminalCapabilityStore
    {
        private readonly HashSet<TerminalCapability> _caps = new HashSet<TerminalCapability>();
        public event EventHandler<TerminalCapabilityChangeEvent> OnCapabilityChanged;
        public IEnumerable<TerminalCapability> Capabilities { get { lock (_caps) { return _caps.ToList(); } } }
        public bool Has(TerminalCapability cap) { lock (_caps) { return _caps.Contains(cap); } }
        public void Add(TerminalCapability cap, string terminalId = null)
        {
            bool added;
            lock (_caps) { added = _caps.Add(cap); }
            if (added) OnCapabilityChanged?.Invoke(this, new TerminalCapabilityChangeEvent { Capability = cap, TerminalId = terminalId, Added = true });
        }
        public void Remove(TerminalCapability cap, string terminalId = null)
        {
            bool removed;
            lock (_caps) { removed = _caps.Remove(cap); }
            if (removed) OnCapabilityChanged?.Invoke(this, new TerminalCapabilityChangeEvent { Capability = cap, TerminalId = terminalId, Added = false });
        }
    }

    // ── Shell Integration OSC 序列解析 ──

    public static class ShellIntegrationOscPs
    {
        public const int FinalTerm = 133;
        public const int VSCode = 633;
        public const int ITerm = 1337;
        public const int SetCwd = 7;
        public const int SetWindowsFriendlyCwd = 9;
    }

    public enum ShellIntegrationSequenceType
    {
        PromptStart, CommandStart, CommandExecuted, CommandFinished, CommandLine,
        ContinuationStart, ContinuationEnd, RightPromptStart, RightPromptEnd,
        SetCwd, SetWindowsCwd, Unknown
    }

    public sealed class ShellIntegrationEvent
    {
        public ShellIntegrationSequenceType Type { get; set; }
        public string Cwd { get; set; }
        public int? ExitCode { get; set; }
        public string CommandLine { get; set; }
        public int BufferLine { get; set; }
    }

    /// <summary>Shell Integration 序列解析器。对应 VS Code 的 ShellIntegrationAddon。</summary>
    public sealed class ShellIntegrationParser
    {
        private static readonly Regex OscRegex = new Regex(
            @"\x1b\](\d+);([^\x07\x1b]*)(?:\x07|\x1b\\)", RegexOptions.Compiled);
        private readonly List<ShellIntegrationEvent> _events = new List<ShellIntegrationEvent>();
        private string _currentCwd = "";
        private string _pendingCommand = "";
        private int _currentLine;

        public IReadOnlyList<ShellIntegrationEvent> Events => _events;
        public string CurrentCwd => _currentCwd;
        public string PendingCommand => _pendingCommand;
        public event Action<ShellIntegrationEvent> OnEvent;

        public void ProcessChunk(string data)
        {
            if (string.IsNullOrEmpty(data)) return;
            var lines = data.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) _currentLine++;
                foreach (Match m in OscRegex.Matches(lines[i]))
                {
                    int ps = int.Parse(m.Groups[1].Value);
                    string pt = m.Groups[2].Value;
                    var evt = ParseOsc(ps, pt, _currentLine);
                    if (evt != null) { _events.Add(evt); UpdateState(evt); OnEvent?.Invoke(evt); }
                }
            }
        }

        private ShellIntegrationEvent ParseOsc(int ps, string pt, int bufferLine)
        {
            var evt = new ShellIntegrationEvent { BufferLine = bufferLine };
            switch (ps)
            {
                case ShellIntegrationOscPs.FinalTerm:
                case ShellIntegrationOscPs.VSCode:
                    if (pt.Length == 0) return null;
                    switch (pt[0])
                    {
                        case 'A': evt.Type = ShellIntegrationSequenceType.PromptStart; break;
                        case 'B': evt.Type = ShellIntegrationSequenceType.CommandStart; break;
                        case 'C': evt.Type = ShellIntegrationSequenceType.CommandExecuted; break;
                        case 'D':
                            evt.Type = ShellIntegrationSequenceType.CommandFinished;
                            if (pt.Length > 1 && pt[1] == ';' && int.TryParse(pt.Substring(2), out int ec))
                                evt.ExitCode = ec;
                            break;
                        case 'E': evt.Type = ShellIntegrationSequenceType.CommandLine; evt.CommandLine = pt.Length > 1 ? pt.Substring(1) : ""; break;
                        case 'F': evt.Type = ShellIntegrationSequenceType.ContinuationStart; break;
                        case 'G': evt.Type = ShellIntegrationSequenceType.ContinuationEnd; break;
                        case 'H': evt.Type = ShellIntegrationSequenceType.RightPromptStart; break;
                        case 'I': evt.Type = ShellIntegrationSequenceType.RightPromptEnd; break;
                        default: evt.Type = ShellIntegrationSequenceType.Unknown; break;
                    }
                    break;
                case ShellIntegrationOscPs.SetCwd: evt.Type = ShellIntegrationSequenceType.SetCwd; evt.Cwd = pt; break;
                case ShellIntegrationOscPs.SetWindowsFriendlyCwd:
                    evt.Type = ShellIntegrationSequenceType.SetWindowsCwd;
                    evt.Cwd = pt.StartsWith("file://") ? new Uri(pt).LocalPath : pt;
                    break;
                default: return null;
            }
            return evt;
        }

        private void UpdateState(ShellIntegrationEvent evt)
        {
            switch (evt.Type)
            {
                case ShellIntegrationSequenceType.CommandStart: _pendingCommand = ""; break;
                case ShellIntegrationSequenceType.CommandLine: _pendingCommand = evt.CommandLine; break;
                case ShellIntegrationSequenceType.CommandFinished:
                    if (evt.ExitCode.HasValue)
                        ShellIntegrationService.Instance.RecordCommand(_currentCwd, _pendingCommand, evt.ExitCode.Value);
                    _pendingCommand = ""; break;
                case ShellIntegrationSequenceType.SetCwd:
                case ShellIntegrationSequenceType.SetWindowsCwd:
                    _currentCwd = evt.Cwd ?? _currentCwd; break;
            }
        }

        public static string GetPromptDecorationScript(string shellType)
        {
            return shellType?.ToLower() switch
            {
                "bash" or "git bash" => @"__vsc_prompt_command() { local exit_code=$?; PS1=""\[\x1b]633;A\x07\]""$PS1""\[\x1b]633;B\x07\]""\[\x1b]633;C\x07\]""; }; PROMPT_COMMAND=__vsc_prompt_command",
                "powershell" or "pwsh" => "$esc=[char]27; function prompt { $exit=$LASTEXITCODE; \"$esc]633;A$esc\" + (& $function:prompt) + \"$esc]633;B$esc\" + \"$esc]633;C$esc\"; $LASTEXITCODE=$exit; \" \" + $esc + \"]633;D;\" + $exit + $esc + \"\" }",
                "zsh" => "__vsc_zsh_prompt() { builtin print -rP \"\\x1b]633;A\\x07\"$PROMPT\"\\x1b]633;B\\x07\"\"; }; precmd_functions=(__vsc_zsh_prompt $precmd_functions)",
                _ => ""
            };
        }
    }

    // ── Shell Integration Service (增强版) ──

    public sealed class ShellIntegrationServiceEnhanced
    {
        private static readonly Lazy<ShellIntegrationServiceEnhanced> _instance = new Lazy<ShellIntegrationServiceEnhanced>(() => new ShellIntegrationServiceEnhanced());
        public static ShellIntegrationServiceEnhanced Instance => _instance.Value;
        private readonly Dictionary<string, ShellIntegrationParser> _parsers = new Dictionary<string, ShellIntegrationParser>();
        private readonly Dictionary<string, string> _terminalCwds = new Dictionary<string, string>();
        private readonly List<TerminalCommandRecord> _commandHistory = new List<TerminalCommandRecord>();
        private readonly int _maxHistory = 1000;

        public event Action<string, string> OnCwdChanged;
        public event Action<TerminalCommandRecord> OnCommandFinished;

        private ShellIntegrationServiceEnhanced() { }

        public ShellIntegrationParser GetOrCreateParser(string terminalId)
        {
            if (!_parsers.TryGetValue(terminalId, out var parser))
            {
                parser = new ShellIntegrationParser();
                parser.OnEvent += evt => HandleEvent(terminalId, evt);
                _parsers[terminalId] = parser;
            }
            return parser;
        }

        private void HandleEvent(string terminalId, ShellIntegrationEvent evt)
        {
            switch (evt.Type)
            {
                case ShellIntegrationSequenceType.SetCwd:
                case ShellIntegrationSequenceType.SetWindowsCwd:
                    if (!string.IsNullOrEmpty(evt.Cwd)) { _terminalCwds[terminalId] = evt.Cwd; OnCwdChanged?.Invoke(terminalId, evt.Cwd); }
                    break;
                case ShellIntegrationSequenceType.CommandFinished:
                    var rec = new TerminalCommandRecord
                    {
                        TerminalId = terminalId,
                        Cwd = _terminalCwds.TryGetValue(terminalId, out var cwd) ? cwd : "",
                        Command = evt.CommandLine ?? "",
                        ExitCode = evt.ExitCode ?? 0,
                        Timestamp = DateTime.Now,
                        BufferLine = evt.BufferLine
                    };
                    _commandHistory.Add(rec);
                    if (_commandHistory.Count > _maxHistory) _commandHistory.RemoveAt(0);
                    OnCommandFinished?.Invoke(rec);
                    break;
            }
        }

        public string GetCwd(string terminalId) => _terminalCwds.TryGetValue(terminalId, out var c) ? c : null;
        public IReadOnlyList<TerminalCommandRecord> GetCommandHistory(string terminalId = null) =>
            string.IsNullOrEmpty(terminalId) ? _commandHistory.ToList() : _commandHistory.Where(c => c.TerminalId == terminalId).ToList();
        public IReadOnlyList<TerminalCommandRecord> SearchHistory(string query) =>
            _commandHistory.Where(c => c.Command.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        public void ClearHistory(string terminalId = null)
        {
            if (string.IsNullOrEmpty(terminalId)) _commandHistory.Clear();
            else _commandHistory.RemoveAll(c => c.TerminalId == terminalId);
        }
    }

    public sealed class TerminalCommandRecord
    {
        public string TerminalId { get; set; }
        public string Command { get; set; }
        public string Cwd { get; set; }
        public int ExitCode { get; set; }
        public DateTime Timestamp { get; set; }
        public int BufferLine { get; set; }
        public bool HadError => ExitCode != 0;
        public override string ToString() => $"[{Timestamp:HH:mm:ss}] {Command} (exit {ExitCode})";
    }

    // ── Enhanced Terminal Link Provider ──

    public enum TerminalLinkKind { Url, FilePath, FilePathWithLine, FilePathWithLineCol, LocalFile, SearchResult }

    public sealed class EnhancedTerminalLink
    {
        public int StartLine { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
        public string Url { get; set; }
        public string Tooltip { get; set; }
        public TerminalLinkKind Kind { get; set; }
        public string FilePath { get; set; }
        public int? LineNumber { get; set; }
        public int? ColumnNumber { get; set; }
    }

    /// <summary>增强终端链接提供者。支持 URL/文件路径/编译器输出格式。</summary>
    public sealed class EnhancedTerminalLinkProvider
    {
        private static readonly Lazy<EnhancedTerminalLinkProvider> _instance = new Lazy<EnhancedTerminalLinkProvider>(() => new EnhancedTerminalLinkProvider());
        public static EnhancedTerminalLinkProvider Instance => _instance.Value;

        private static readonly Regex UrlRegex = new Regex(@"(https?://[^\s<>\""]+|ftp://[^\s<>\""]+|mailto:[^\s<>\""]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex FileWithLineColRegex = new Regex(@"(([A-Za-z]:[\\/]|[\\/]|[A-Za-z][\w\-\.]*[\\/])[^\s:<>\""]*?\.\w+)\((\d+)(?:,(\d+))?\)", RegexOptions.Compiled);
        private static readonly Regex FilePathLineRegex = new Regex(@"(([A-Za-z]:[\\/]|[\\/])[^\s:<>\""]+):(\d+)(?::(\d+))?", RegexOptions.Compiled);
        private static readonly Regex CompilerErrorRegex = new Regex(@"((?:error|warning)\s+\w+\s*:\s*.+?\s+at\s+)([^\s]+)\s+line\s+(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public event Action<EnhancedTerminalLink> OnLinkActivated;
        private EnhancedTerminalLinkProvider() { }

        public List<EnhancedTerminalLink> FindLinks(string[] lines)
        {
            var links = new List<EnhancedTerminalLink>();
            if (lines == null) return links;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                foreach (Match m in UrlRegex.Matches(line))
                    links.Add(new EnhancedTerminalLink { StartLine = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = m.Value, Tooltip = "打开: " + m.Value, Kind = TerminalLinkKind.Url });
                foreach (Match m in FileWithLineColRegex.Matches(line))
                {
                    var path = m.Groups[1].Value;
                    if (!IsValidPath(path)) continue;
                    links.Add(new EnhancedTerminalLink { StartLine = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = path, Tooltip = $"打开: {path} 行 {m.Groups[3].Value}", Kind = TerminalLinkKind.FilePathWithLine, FilePath = path, LineNumber = int.Parse(m.Groups[3].Value), ColumnNumber = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : (int?)null });
                }
                foreach (Match m in FilePathLineRegex.Matches(line))
                {
                    var path = m.Groups[1].Value;
                    if (!IsValidPath(path)) continue;
                    if (links.Any(l => l.StartLine == i && l.StartColumn == m.Index)) continue;
                    links.Add(new EnhancedTerminalLink { StartLine = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = path, Tooltip = $"打开: {path} 行 {m.Groups[3].Value}", Kind = TerminalLinkKind.FilePathWithLine, FilePath = path, LineNumber = int.Parse(m.Groups[3].Value), ColumnNumber = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : (int?)null });
                }
                foreach (Match m in CompilerErrorRegex.Matches(line))
                {
                    var path = m.Groups[2].Value;
                    if (!IsValidPath(path)) continue;
                    links.Add(new EnhancedTerminalLink { StartLine = i, StartColumn = m.Index, EndColumn = m.Index + m.Length, Url = path, Tooltip = $"跳转: {path} 行 {m.Groups[3].Value}", Kind = TerminalLinkKind.SearchResult, FilePath = path, LineNumber = int.Parse(m.Groups[3].Value) });
                }
            }
            return links;
        }

        private static bool IsValidPath(string path) => !string.IsNullOrEmpty(path) && (path.Contains(".") || path.Contains("\\") || path.Contains("/"));

        public void ActivateLink(EnhancedTerminalLink link)
        {
            if (link == null) return;
            switch (link.Kind)
            {
                case TerminalLinkKind.Url:
                    Process.Start(new ProcessStartInfo(link.Url) { UseShellExecute = true });
                    break;
                case TerminalLinkKind.FilePathWithLine:
                case TerminalLinkKind.FilePath:
                case TerminalLinkKind.SearchResult:
                    if (!string.IsNullOrEmpty(link.FilePath) && File.Exists(link.FilePath))
                        OnLinkActivated?.Invoke(link);
                    break;
            }
        }
    }

    // ── Terminal Process Manager ──

    public enum TerminalProcessState { Uninitialized, Launching, Running, Exited }

    public sealed class TerminalProcessInfo
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string TerminalId { get; set; }
        public Process Process { get; set; }
        public TerminalProcessState State { get; set; } = TerminalProcessState.Uninitialized;
        public TerminalProfile Profile { get; set; }
        public string Cwd { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime? ExitTime { get; set; }
        public int? ExitCode { get; set; }
        public Dictionary<string, string> EnvironmentOverrides { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>终端进程管理器。对应 VS Code 的 TerminalProcessManager。</summary>
    public sealed class TerminalProcessManager
    {
        private static readonly Lazy<TerminalProcessManager> _instance = new Lazy<TerminalProcessManager>(() => new TerminalProcessManager());
        public static TerminalProcessManager Instance => _instance.Value;
        private readonly Dictionary<string, TerminalProcessInfo> _processes = new Dictionary<string, TerminalProcessInfo>();
        private readonly object _lock = new object();

        public event Action<TerminalProcessInfo> OnProcessStarted;
        public event Action<TerminalProcessInfo> OnProcessExited;
        public event Action<string, string> OnOutput;
        public event Action<string, string> OnErrorOutput;

        private TerminalProcessManager() { }

        public TerminalProcessInfo StartProcess(TerminalProfile profile, string cwd = null, Dictionary<string, string> envOverrides = null)
        {
            if (profile == null || string.IsNullOrEmpty(profile.ShellPath))
                throw new ArgumentException("终端配置无效");

            var terminalId = Guid.NewGuid().ToString("N");
            var psi = new ProcessStartInfo
            {
                FileName = profile.ShellPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                WorkingDirectory = cwd ?? profile.Cwd ?? Environment.CurrentDirectory
            };
            if (profile.Args != null) foreach (var arg in profile.Args) psi.ArgumentList.Add(arg);
            if (envOverrides != null) foreach (var kvp in envOverrides) psi.Environment[kvp.Key] = kvp.Value;
            foreach (var kvp in EnvironmentVariableCollection.Instance.GetAppliedVars()) psi.Environment[kvp.Key] = kvp.Value;

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var info = new TerminalProcessInfo { TerminalId = terminalId, Process = proc, Profile = profile, Cwd = psi.WorkingDirectory, StartTime = DateTime.Now, State = TerminalProcessState.Launching, EnvironmentOverrides = envOverrides };

            proc.OutputDataReceived += (s, e) => { if (e.Data != null) { ShellIntegrationServiceEnhanced.Instance.GetOrCreateParser(terminalId)?.ProcessChunk(e.Data + "\n"); OnOutput?.Invoke(terminalId, e.Data + "\n"); } };
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) OnErrorOutput?.Invoke(terminalId, e.Data + "\n"); };
            proc.Exited += (s, e) => { info.State = TerminalProcessState.Exited; info.ExitTime = DateTime.Now; info.ExitCode = proc.ExitCode; OnProcessExited?.Invoke(info); };

            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            info.State = TerminalProcessState.Running;
            lock (_lock) { _processes[terminalId] = info; }
            OnProcessStarted?.Invoke(info);
            return info;
        }

        public void WriteInput(string terminalId, string text)
        {
            lock (_lock) { if (_processes.TryGetValue(terminalId, out var info) && info.Process != null && !info.Process.HasExited) { info.Process.StandardInput.Write(text); info.Process.StandardInput.Flush(); } }
        }

        public void SendCtrlC(string terminalId) => WriteInput(terminalId, "\x03");

        public void KillProcess(string terminalId)
        {
            lock (_lock)
            {
                if (_processes.TryGetValue(terminalId, out var info) && info.Process != null && !info.Process.HasExited)
                { try { info.Process.Kill(entireProcessTree: true); } catch { } info.State = TerminalProcessState.Exited; }
            }
        }

        public List<TerminalProcessInfo> GetActiveProcesses() { lock (_lock) { return _processes.Values.Where(p => p.State == TerminalProcessState.Running).ToList(); } }
        public TerminalProcessInfo GetProcess(string terminalId) { lock (_lock) { return _processes.TryGetValue(terminalId, out var p) ? p : null; } }

        public void CleanupExited()
        {
            lock (_lock)
            {
                var exited = _processes.Where(p => p.Value.State == TerminalProcessState.Exited).Select(p => p.Key).ToList();
                foreach (var id in exited) { try { _processes[id].Process?.Dispose(); } catch { } _processes.Remove(id); }
            }
        }
    }

    // ── Persistent Terminal History ──

    public sealed class TerminalHistoryService
    {
        private static readonly Lazy<TerminalHistoryService> _instance = new Lazy<TerminalHistoryService>(() => new TerminalHistoryService());
        public static TerminalHistoryService Instance => _instance.Value;
        private readonly string _historyFile;
        private readonly List<TerminalCommandRecord> _history = new List<TerminalCommandRecord>();
        private readonly int _maxEntries = 5000;
        private readonly object _lock = new object();

        private TerminalHistoryService()
        {
            _historyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "terminal-history.json");
            Load();
        }

        public void Add(TerminalCommandRecord record) { lock (_lock) { _history.Add(record); if (_history.Count > _maxEntries) _history.RemoveRange(0, _history.Count - _maxEntries); } Save(); }
        public IReadOnlyList<TerminalCommandRecord> GetRecent(int count = 50) { lock (_lock) { return _history.Skip(Math.Max(0, _history.Count - count)).ToList(); } }
        public IReadOnlyList<TerminalCommandRecord> Search(string query, int maxResults = 100) { lock (_lock) { return _history.Where(c => c.Command.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).TakeLast(maxResults).ToList(); } }
        public IReadOnlyList<(string Command, int Count)> GetFrequentCommands(int top = 20) { lock (_lock) { return _history.GroupBy(c => c.Command).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(top).ToList(); } }
        public void Clear() { lock (_lock) { _history.Clear(); } Save(); }

        private void Load()
        {
            try
            {
                if (!File.Exists(_historyFile)) return;
                using var doc = JsonDocument.Parse(File.ReadAllText(_historyFile));
                if (doc.RootElement.TryGetProperty("commands", out var arr))
                    lock (_lock)
                        foreach (var item in arr.EnumerateArray())
                            _history.Add(new TerminalCommandRecord
                            {
                                Command = item.TryGetProperty("command", out var cmd) ? cmd.GetString() : "",
                                Cwd = item.TryGetProperty("cwd", out var cwd) ? cwd.GetString() : "",
                                ExitCode = item.TryGetProperty("exitCode", out var ec) ? ec.GetInt32() : 0,
                                Timestamp = item.TryGetProperty("timestamp", out var ts) ? ts.GetDateTime() : DateTime.MinValue,
                                TerminalId = item.TryGetProperty("terminalId", out var tid) ? tid.GetString() : ""
                            });
            }
            catch { }
        }

        private void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_historyFile);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.Append("{\"commands\":[");
                lock (_lock)
                    for (int i = 0; i < _history.Count; i++)
                    {
                        if (i > 0) sb.Append(",");
                        var c = _history[i];
                        sb.Append($"{{\"command\":{JsonSerializer.Serialize(c.Command)},\"cwd\":{JsonSerializer.Serialize(c.Cwd ?? "")},\"exitCode\":{c.ExitCode},\"timestamp\":\"{c.Timestamp:O}\",\"terminalId\":{JsonSerializer.Serialize(c.TerminalId ?? "")}}}");
                    }
                sb.Append("]}");
                File.WriteAllText(_historyFile, sb.ToString());
            }
            catch { }
        }
    }

    // ── Terminal Reveal & Focus Service ──

    /// <summary>终端面板管理服务。对应 VS Code 的 ITerminalService。</summary>
    public sealed class TerminalPanelService
    {
        private static readonly Lazy<TerminalPanelService> _instance = new Lazy<TerminalPanelService>(() => new TerminalPanelService());
        public static TerminalPanelService Instance => _instance.Value;
        private readonly List<string> _terminalIds = new List<string>();
        private string _activeId;

        public event Action<string> OnTerminalCreated;
        public event Action<string> OnTerminalDisposed;
        public event Action<string> OnActiveChanged;

        public IReadOnlyList<string> Terminals => _terminalIds.ToList();
        public string ActiveTerminalId => _activeId;

        public string CreateTerminal(string name = null)
        {
            var id = Guid.NewGuid().ToString("N");
            _terminalIds.Add(id);
            _activeId = id;
            OnTerminalCreated?.Invoke(id);
            OnActiveChanged?.Invoke(id);
            return id;
        }

        public void DisposeTerminal(string id)
        {
            _terminalIds.Remove(id);
            OnTerminalDisposed?.Invoke(id);
            if (_activeId == id) { _activeId = _terminalIds.LastOrDefault(); OnActiveChanged?.Invoke(_activeId); }
        }

        public void SetActive(string id) { if (_terminalIds.Contains(id)) { _activeId = id; OnActiveChanged?.Invoke(id); } }
    }
}
