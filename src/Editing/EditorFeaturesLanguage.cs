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
    //  216. Bulk Edit Service 批量编辑服务 — 参考: workbench/contrib/bulkEdit/
    //  VS Code: apply multiple file edits in a single operation.
    // ════════════════════════════════════════════════════════════════

    public sealed class BulkEditOperation
    {
        public string FilePath { get; set; }
        public EditOperationType Type { get; set; }
        public string OldText { get; set; }
        public string NewText { get; set; }
        public int? Line { get; set; }
        public int? Column { get; set; }
    }

    public enum EditOperationType { Insert, Replace, Delete, CreateFile, DeleteFile, RenameFile }

    /// <summary>批量编辑服务。对应 VS Code 的 BulkEditService。跨文件批量操作。</summary>
    public sealed class BulkEditService
    {
        private static readonly Lazy<BulkEditService> _instance = new Lazy<BulkEditService>(() => new BulkEditService());
        public static BulkEditService Instance => _instance.Value;
        private BulkEditService() { }

        public (int succeeded, int failed, List<string> errors) Apply(List<BulkEditOperation> operations)
        {
            int succeeded = 0, failed = 0;
            var errors = new List<string>();
            foreach (var op in operations)
            {
                try
                {
                    switch (op.Type)
                    {
                        case EditOperationType.Insert:
                            if (File.Exists(op.FilePath)) { var lines = File.ReadAllLines(op.FilePath).ToList(); int idx = op.Line ?? lines.Count; if (idx > lines.Count) idx = lines.Count; lines.Insert(idx, op.NewText ?? ""); File.WriteAllLines(op.FilePath, lines); succeeded++; }
                            else errors.Add("文件不存在: " + op.FilePath);
                            break;
                        case EditOperationType.Replace:
                            if (File.Exists(op.FilePath)) { var content = File.ReadAllText(op.FilePath); content = content.Replace(op.OldText ?? "", op.NewText ?? ""); File.WriteAllText(op.FilePath, content); succeeded++; }
                            else errors.Add("文件不存在: " + op.FilePath);
                            break;
                        case EditOperationType.Delete:
                            if (File.Exists(op.FilePath)) { var content = File.ReadAllText(op.FilePath); content = content.Replace(op.OldText ?? "", ""); File.WriteAllText(op.FilePath, content); succeeded++; }
                            else errors.Add("文件不存在: " + op.FilePath);
                            break;
                        case EditOperationType.CreateFile:
                            Directory.CreateDirectory(Path.GetDirectoryName(op.FilePath) ?? "");
                            File.WriteAllText(op.FilePath, op.NewText ?? ""); succeeded++;
                            break;
                        case EditOperationType.DeleteFile:
                            if (File.Exists(op.FilePath)) { File.Delete(op.FilePath); succeeded++; } else errors.Add("文件不存在: " + op.FilePath);
                            break;
                        case EditOperationType.RenameFile:
                            if (File.Exists(op.FilePath)) { File.Move(op.FilePath, op.NewText); succeeded++; } else errors.Add("文件不存在: " + op.FilePath);
                            break;
                    }
                }
                catch (Exception ex) { failed++; errors.Add(op.FilePath + ": " + ex.Message); }
            }
            NotificationService.Instance.Info(string.Format("批量编辑完成: {0} 成功, {1} 失败", succeeded, failed));
            return (succeeded, failed, errors);
        }

        public BulkEditPreviewWindow Preview(List<BulkEditOperation> operations)
        {
            var win = new BulkEditPreviewWindow(operations);
            return win;
        }
    }

    public sealed class BulkEditPreviewWindow : Window
    {
        private readonly List<BulkEditOperation> _operations;
        public Action<List<BulkEditOperation>> OnApply { get; set; }

        public BulkEditPreviewWindow(List<BulkEditOperation> operations)
        {
            _operations = operations ?? new List<BulkEditOperation>();
            Title = "批量编辑预览"; Width = 800; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);

            var panel = new DockPanel { Margin = new Thickness(8) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnApply = new Button { Content = "应用全部", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 4, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 4, 12, 4) };
            btnApply.Click += (s, e) => { OnApply?.Invoke(_operations); Close(); };
            btnCancel.Click += (s, e) => Close();
            toolbar.Children.Add(btnApply); toolbar.Children.Add(btnCancel);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);

            var tree = new TreeView { FontSize = 12 };
            IdeTheme.Bind(tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            var grouped = _operations.GroupBy(o => o.FilePath);
            foreach (var g in grouped)
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(g.Key) + " (" + g.Count() + " 项)" };
                foreach (var op in g)
                    fileItem.Items.Add(new TreeViewItem { Header = op.Type + ": " + (op.NewText ?? op.OldText ?? "").Substring(0, Math.Min(60, (op.NewText ?? op.OldText ?? "").Length)) });
                fileItem.IsExpanded = true;
                tree.Items.Add(fileItem);
            }
            panel.Children.Add(tree);
            Content = panel;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  217. Format Service 格式化服务 — 参考: editor/contrib/format/
    //  VS Code: format document, format selection, format on type.
    // ════════════════════════════════════════════════════════════════

    public sealed class FormattingEdit
    {
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public string NewText { get; set; }
    }

    /// <summary>格式化服务。对应 VS Code 的 FormatService。</summary>
    public sealed class FormatService
    {
        private static readonly Lazy<FormatService> _instance = new Lazy<FormatService>(() => new FormatService());
        public static FormatService Instance => _instance.Value;
        public bool FormatOnType { get; set; } = true;
        public bool FormatOnSave { get; set; } = true;
        public bool FormatOnPaste { get; set; } = true;
        private FormatService() { }

        public void FormatDocument(TextEditor editor, string language = null)
        {
            if (editor == null) return;
            var doc = editor.Document;
            var sb = new StringBuilder();
            for (int i = 1; i <= doc.LineCount; i++)
            {
                var line = doc.GetLineByNumber(i);
                string text = doc.GetText(line).TrimEnd();
                // 简单缩进规范
                int indent = CountLeading(text);
                sb.AppendLine(text);
            }
            int caret = editor.TextArea.Caret.Offset;
            doc.Text = sb.ToString().TrimEnd('\n');
            editor.TextArea.Caret.Offset = Math.Min(caret, doc.TextLength);
        }

        public void FormatSelection(TextEditor editor)
        {
            if (editor == null) return;
            var sel = editor.TextArea.Selection;
            if (sel.IsEmpty) { FormatDocument(editor); return; }
            var doc = editor.Document;
            foreach (var seg in sel.Segments)
            {
                var line = doc.GetLineByOffset(seg.StartOffset);
                string text = doc.GetText(seg.StartOffset, seg.Length);
                // 简单 trim trailing
                doc.Replace(seg.StartOffset, seg.Length, text.TrimEnd());
            }
        }

        public void FormatOnTypeTrigger(TextEditor editor, char typedChar)
        {
            if (!FormatOnType || editor == null) return;
            if (typedChar == '}' || typedChar == ';')
            {
                var doc = editor.Document;
                int caret = editor.TextArea.Caret.Offset;
                var line = doc.GetLineByOffset(caret);
                string text = doc.GetText(line);
                // 规范化该行缩进
                int leading = CountLeading(text);
                string trimmed = text.Trim();
                doc.Replace(line.Offset, line.Length, new string(' ', leading) + trimmed);
            }
        }

        private static int CountLeading(string s)
        {
            int n = 0;
            foreach (char c in s) { if (c == ' ') n++; else if (c == '\t') n += 4; else break; }
            return n;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  218. Markers Service 标记服务 — 参考: workbench/contrib/markers/
    //  VS Code: problems panel showing errors, warnings, infos.
    // ════════════════════════════════════════════════════════════════

    public sealed class Marker
    {
        public string Resource { get; set; }
        public string Message { get; set; }
        public MarkerSeverity Severity { get; set; } = MarkerSeverity.Info;
        public int Line { get; set; }
        public int Column { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public string Source { get; set; }
        public string Code { get; set; }
        public static Marker FromData(MarkerData d) => new Marker { Resource = d.File, Message = d.Message, Severity = d.Severity, Line = d.Line, Column = d.Column, EndLine = d.EndLine, EndColumn = d.EndColumn, Source = d.Source, Code = d.Code };
    }

    /// <summary>标记面板。对应 VS Code 的 MarkersPanel。</summary>
    public sealed class MarkersPanel : UserControl
    {
        private readonly TreeView _tree;
        private readonly TextBlock _summary;
        public Action<string, int> OnNavigate { get; set; }

        public MarkersPanel()
        {
            var panel = new DockPanel { Margin = new Thickness(4) };
            _summary = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            IdeTheme.Fore(_summary); DockPanel.SetDock(_summary, Dock.Top); panel.Children.Add(_summary);
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnRefresh = new Button { Content = "⟳", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0) };
            var btnClear = new Button { Content = "清除", Padding = new Thickness(4, 1, 4, 1) };
            btnRefresh.Click += (s, e) => Refresh();
            btnClear.Click += (s, e) => { /* MarkerService.Instance.Clear() not available; clear per-file instead */ Refresh(); };
            toolbar.Children.Add(btnRefresh); toolbar.Children.Add(btnClear);
            DockPanel.SetDock(toolbar, Dock.Top); panel.Children.Add(toolbar);
            _tree = new TreeView { FontSize = 12 }; IdeTheme.Bind(_tree, TreeView.BackgroundProperty, IdeTheme.PanelKey);
            _tree.SelectedItemChanged += (s, e) =>
            {
                if (_tree.SelectedItem is TreeViewItem item && item.Tag is MarkerData m)
                    OnNavigate?.Invoke(m.File, m.Line);
            };
            panel.Children.Add(_tree); Content = panel;
            Refresh();
            MarkerService.Instance.OnMarkerAdded = m => Refresh();
            MarkerService.Instance.OnMarkerRemoved = m => Refresh();
        }

        public void Refresh()
        {
            _tree.Items.Clear();
            var markers = MarkerService.Instance.GetMarkers().Select(Marker.FromData).ToList();
            int errors = markers.Count(m => m.Severity == MarkerSeverity.Error);
            int warnings = markers.Count(m => m.Severity == MarkerSeverity.Warning);
            _summary.Text = string.Format("{0} 错误, {1} 警告", errors, warnings);
            foreach (var g in markers.GroupBy(m => m.Resource))
            {
                var fileItem = new TreeViewItem { Header = Path.GetFileName(g.Key) + " (" + g.Count() + ")" };
                foreach (var m in g.OrderBy(m => m.Line))
                {
                    string icon = m.Severity == MarkerSeverity.Error ? "🔴" : m.Severity == MarkerSeverity.Warning ? "🟡" : "🔵";
                    var item = new TreeViewItem { Header = string.Format("{0} 行{1}: {2}", icon, m.Line, m.Message), Tag = m };
                    fileItem.Items.Add(item);
                }
                fileItem.IsExpanded = true;
                _tree.Items.Add(fileItem);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  219. Search Service 搜索服务 — 参考: workbench/contrib/search/
    //  VS Code: full-text search across workspace with regex support.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SearchResult
    public sealed class SearchResult
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Preview { get; set; }
        public int MatchStart { get; set; }
        public int MatchLength { get; set; }
    }
#endif // SearchResult

    /// <summary>工作区搜索服务。对应 VS Code 的 SearchService。</summary>
    public sealed class SearchService
    {
        private static readonly Lazy<SearchService> _instance = new Lazy<SearchService>(() => new SearchService());
        public static SearchService Instance => _instance.Value;
        public Action<int, int, int> OnProgress { get; set; } // (current, total, matches)
        private SearchService() { }

        public List<SearchResult> Search(string query, string workspaceRoot, SearchOptions options = null)
        {
            options = options ?? new SearchOptions();
            var results = new List<SearchResult>();
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(workspaceRoot)) return results;

            string[] exts = options.FileExtensions?.ToArray() ?? new[] { ".cs", ".lisp", ".lsp", ".cl", ".js", ".ts", ".py", ".go", ".rs", ".java", ".xml", ".json", ".md", ".txt", ".html", ".css" };
            var exclude = new HashSet<string>(options.ExcludePatterns ?? new List<string>(), StringComparer.OrdinalIgnoreCase) { "node_modules", ".git", "bin", "obj", "dist" };
            var files = new List<string>();
            try { files = Directory.GetFiles(workspaceRoot, "*.*", SearchOption.AllDirectories).Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant()) && !exclude.Any(e => f.Contains(Path.DirectorySeparatorChar + e + Path.DirectorySeparatorChar))).ToList(); } catch { }

            int total = files.Count;
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    var lines = File.ReadAllLines(files[i]);
                    for (int li = 0; li < lines.Length; li++)
                    {
                        bool match = false;
                        int matchStart = 0, matchLength = 0;
                        if (options.UseRegex) { var m = Regex.Match(lines[li], query, options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase); if (m.Success) { match = true; matchStart = m.Index; matchLength = m.Length; } }
                        else if (options.WholeWord) { var m = Regex.Match(lines[li], @"\b" + Regex.Escape(query) + @"\b", options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase); if (m.Success) { match = true; matchStart = m.Index; matchLength = m.Length; } }
                        else { int idx = lines[li].IndexOf(query, options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase); if (idx >= 0) { match = true; matchStart = idx; matchLength = query.Length; } }
                        if (match) results.Add(new SearchResult { File = files[i], Line = li + 1, LineText = lines[li].Trim(), Match = query });
                    }
                }
                catch { }
                OnProgress?.Invoke(i + 1, total, results.Count);
            }
            return results;
        }
    }

    public sealed class SearchOptions
    {
        public bool MatchCase { get; set; } = false;
        public bool WholeWord { get; set; } = false;
        public bool UseRegex { get; set; } = false;
        public List<string> FileExtensions { get; set; }
        public List<string> ExcludePatterns { get; set; }
    }

    // ════════════════════════════════════════════════════════════════
    //  220. SCM Service 源代码管理 — 参考: workbench/contrib/scm/
    //  VS Code: source control management view.
    // ════════════════════════════════════════════════════════════════

    public sealed class SCMResource
    {
        public string Path { get; set; }
        public string Status { get; set; } // "modified" | "added" | "deleted" | "renamed" | "conflict"
        public string OriginalPath { get; set; }
    }

    public sealed class SCMRepository
    {
        public string Root { get; set; }
        public string Provider { get; set; } = "git";
        public List<SCMResource> Changes { get; set; } = new List<SCMResource>();
        public List<SCMResource> StagedChanges { get; set; } = new List<SCMResource>();
        public string CurrentBranch { get; set; }
        public List<string> Branches { get; set; } = new List<string>();
    }

    /// <summary>SCM 服务。对应 VS Code 的 SCMService。</summary>
    public sealed class SCMService
    {
        private static readonly Lazy<SCMService> _instance = new Lazy<SCMService>(() => new SCMService());
        public static SCMService Instance => _instance.Value;
        private readonly List<SCMRepository> _repositories = new List<SCMRepository>();
        public Action OnDidChange { get; set; }
        private SCMService() { }

        public SCMRepository GetRepository(string root)
        {
            var repo = _repositories.FirstOrDefault(r => r.Root == root);
            if (repo == null) { repo = new SCMRepository { Root = root }; _repositories.Add(repo); }
            return repo;
        }

        public List<SCMRepository> GetRepositories() => _repositories.ToList();

        public void Refresh(string root)
        {
            var repo = GetRepository(root);
            try
            {
                repo.Changes = GetGitStatus(root, false);
                repo.StagedChanges = GetGitStatus(root, true);
                repo.CurrentBranch = GetGitBranch(root);
                repo.Branches = GetGitBranches(root);
                OnDidChange?.Invoke();
            }
            catch { }
        }

        public void Stage(string root, string path)
        {
            try { RunGit(root, "add \"" + path + "\""); NotificationService.Instance.Info("已暂存: " + Path.GetFileName(path)); }
            catch (Exception ex) { NotificationService.Instance.Info("暂存失败: " + ex.Message); }
        }

        public void Unstage(string root, string path)
        {
            try { RunGit(root, "reset HEAD \"" + path + "\""); NotificationService.Instance.Info("已取消暂存: " + Path.GetFileName(path)); }
            catch { }
        }

        public void Commit(string root, string message)
        {
            try { RunGit(root, "commit -m \"" + message.Replace("\"", "\\\"") + "\""); NotificationService.Instance.Info("提交成功: " + message); }
            catch (Exception ex) { NotificationService.Instance.Info("提交失败: " + ex.Message); }
        }

        private static string RunGit(string root, string args)
        {
            var psi = new ProcessStartInfo { FileName = "git", Arguments = args, WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            var p = Process.Start(psi); string output = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return output;
        }

        private static List<SCMResource> GetGitStatus(string root, bool staged)
        {
            var list = new List<SCMResource>();
            var output = RunGit(root, "status --porcelain");
            foreach (var line in output.Split('\n'))
            {
                if (line.Length < 3) continue;
                char x = line[0], y = line[1];
                string path = line.Substring(3).Trim().Trim('"');
                bool isStaged = staged ? x != ' ' && x != '?' : y != ' ' && y != '?';
                if (staged != isStaged) continue;
                string status = (staged ? x : y) == 'M' ? "modified" : (staged ? x : y) == 'A' ? "added" : (staged ? x : y) == 'D' ? "deleted" : (staged ? x : y) == 'R' ? "renamed" : (staged ? x : y) == 'U' ? "conflict" : "modified";
                list.Add(new SCMResource { Path = path, Status = status });
            }
            return list;
        }

        private static string GetGitBranch(string root) { try { return RunGit(root, "rev-parse --abbrev-ref HEAD").Trim(); } catch { return ""; } }
        private static List<string> GetGitBranches(string root) { try { return RunGit(root, "branch --list").Split('\n').Select(b => b.Trim('*', ' ', '\r')).Where(b => !string.IsNullOrEmpty(b)).ToList(); } catch { return new List<string>(); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  221. Tasks Service 任务服务 — 参考: workbench/contrib/tasks/
    //  VS Code: build tasks, test tasks, custom tasks.
    // ════════════════════════════════════════════════════════════════

    public sealed class TaskDefinition
    {
        public string Label { get; set; }
        public string Command { get; set; }
        public string Args { get; set; }
        public string WorkingDirectory { get; set; }
        public string Type { get; set; } = "shell";
        public string ProblemMatcher { get; set; }
        public bool IsBackground { get; set; }
        public string Group { get; set; } = "build";
    }

    /// <summary>任务服务。对应 VS Code 的 TaskService。</summary>
    public sealed class TaskService
    {
        private static readonly Lazy<TaskService> _instance = new Lazy<TaskService>(() => new TaskService());
        public static TaskService Instance => _instance.Value;
        private readonly List<TaskDefinition> _tasks = new List<TaskDefinition>();
        private readonly Dictionary<string, Process> _runningTasks = new Dictionary<string, Process>();
        public Action<string, string> OnOutput { get; set; }
        private TaskService() { }

        public void RegisterTask(TaskDefinition task) { _tasks.Add(task); }
        public List<TaskDefinition> GetTasks() => _tasks.ToList();
        public List<TaskDefinition> GetAllTasks() => _tasks.ToList();
        public List<TaskDefinition> GetTasksByGroup(string group) => _tasks.Where(t => t.Group == group).ToList();
        public void RunTask(TaskDefinition task) { if (task != null) Run(task.Label); }

        public void Run(string label, string workingDir = null)
        {
            var task = _tasks.FirstOrDefault(t => t.Label == label);
            if (task == null) { NotificationService.Instance.Info("任务不存在: " + label); return; }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = task.Command,
                    Arguments = task.Args ?? "",
                    WorkingDirectory = task.WorkingDirectory ?? workingDir ?? Environment.CurrentDirectory,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (s, e) => { if (e.Data != null) OnOutput?.Invoke(label, e.Data + "\n"); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) OnOutput?.Invoke(label, "[ERR] " + e.Data + "\n"); };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                _runningTasks[label] = p;
                p.Exited += (s, e) => { _runningTasks.Remove(label); OnOutput?.Invoke(label, "[任务完成, 退出码: " + p.ExitCode + "]\n"); };
                NotificationService.Instance.Info("任务已启动: " + label);
            }
            catch (Exception ex) { NotificationService.Instance.Info("任务启动失败: " + ex.Message); }
        }

        public void Stop(string label) { if (_runningTasks.TryGetValue(label, out var p)) { try { p.Kill(); } catch { } _runningTasks.Remove(label); } }
        public void StopAll() { foreach (var p in _runningTasks.Values) try { p.Kill(); } catch { } _runningTasks.Clear(); }

        public void LoadFromJson(string jsonPath)
        {
            try
            {
                var json = File.ReadAllText(jsonPath);
                // 简单解析 .vscode/tasks.json
                var matches = Regex.Matches(json, @"""label""\s*:\s*""([^""]+)"".*?""command""\s*:\s*""([^""]+)""", RegexOptions.Singleline);
                foreach (Match m in matches) { _tasks.Add(new TaskDefinition { Label = m.Groups[1].Value, Command = m.Groups[2].Value }); }
            }
            catch { }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  222. Preferences Service 偏好设置 — 参考: workbench/contrib/preferences/
    //  VS Code: settings editor, keybindings, color customizations.
    // ════════════════════════════════════════════════════════════════

    public sealed class Setting
    {
        public string Key { get; set; }
        public object Value { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string Type { get; set; } = "string";
    }

    /// <summary>偏好设置服务。对应 VS Code 的 PreferencesService。</summary>
    public sealed class PreferencesService
    {
        private static readonly Lazy<PreferencesService> _instance = new Lazy<PreferencesService>(() => new PreferencesService());
        public static PreferencesService Instance => _instance.Value;
        private readonly Dictionary<string, object> _settings = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Action<string, object> OnSettingChanged { get; set; }
        private readonly string _settingsFile;
        private PreferencesService()
        {
            _settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FreePressIDE", "settings.json");
            LoadDefaults();
            Load();
        }

        private void LoadDefaults()
        {
            _settings["editor.fontSize"] = 13;
            _settings["editor.fontFamily"] = "Consolas";
            _settings["editor.tabSize"] = 4;
            _settings["editor.insertSpaces"] = true;
            _settings["editor.wordWrap"] = false;
            _settings["editor.formatOnSave"] = true;
            _settings["editor.formatOnType"] = true;
            _settings["editor.minimap.enabled"] = true;
            _settings["editor.bracketPairColorization.enabled"] = true;
            _settings["editor.stickyScroll.enabled"] = true;
            _settings["editor.inlineSuggest.enabled"] = true;
            _settings["workbench.colorTheme"] = "Dark+";
            _settings["workbench.iconTheme"] = "default";
            _settings["files.autoSave"] = "afterDelay";
            _settings["files.exclude"] = new List<string> { "**/.git", "**/node_modules", "**/bin", "**/obj" };
            _settings["search.useRegex"] = false;
            _settings["search.matchCase"] = false;
            _settings["terminal.integrated.shell"] = "powershell.exe";
            _settings["telemetry.enabled"] = true;
        }

        public T Get<T>(string key, T defaultValue = default) { return _settings.TryGetValue(key, out var v) ? (T)Convert.ChangeType(v, typeof(T)) : defaultValue; }
        public object Get(string key) { return _settings.TryGetValue(key, out var v) ? v : null; }
        public void Set(string key, object value) { _settings[key] = value; OnSettingChanged?.Invoke(key, value); Save(); }
        public Dictionary<string, object> GetAll() => new Dictionary<string, object>(_settings);

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile));
                var sb = new StringBuilder("{\n");
                foreach (var kv in _settings) sb.AppendLine("  \"" + kv.Key + "\": " + (kv.Value is string ? "\"" + kv.Value + "\"" : kv.Value is bool ? kv.Value.ToString().ToLower() : kv.Value?.ToString() ?? "null") + ",");
                sb.AppendLine("}");
                File.WriteAllText(_settingsFile, sb.ToString());
            }
            catch { }
        }

        public void Load()
        {
            try { if (File.Exists(_settingsFile)) { var json = File.ReadAllText(_settingsFile); foreach (Match m in Regex.Matches(json, @"""([^""]+)""\s*:\s*(""([^""]*)""|true|false|\d+)")) { string key = m.Groups[1].Value; string val = m.Groups[2].Value; if (val.StartsWith("\"")) _settings[key] = val.Trim('"'); else if (val == "true") _settings[key] = true; else if (val == "false") _settings[key] = false; else if (int.TryParse(val, out int n)) _settings[key] = n; } } }
            catch { }
        }

        public void Reset() { _settings.Clear(); LoadDefaults(); Save(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  223. Comments Service 评论服务 — 参考: workbench/contrib/comments/
    //  VS Code: code comments, review comments, comment threads.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE CommentThread
    public sealed class CommentThread
    {
        public string Resource { get; set; }
        public int Line { get; set; }
        public string Body { get; set; }
        public string Author { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public List<CommentReply> Replies { get; set; } = new List<CommentReply>();
    }
#endif // CommentThread

    public sealed class CommentReply
    {
        public string Body { get; set; }
        public string Author { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    /// <summary>评论服务。对应 VS Code 的 CommentService。</summary>
#if false // DUPLICATE CommentService
    public sealed class CommentService
    {
        private static readonly Lazy<CommentService> _instance = new Lazy<CommentService>(() => new CommentService());
        public static CommentService Instance => _instance.Value;
        private readonly List<CommentThread> _threads = new List<CommentThread>();
        public Action OnChanged { get; set; }
        private CommentService() { }

        public CommentThread AddComment(string resource, int line, string body, string author = "user")
        {
            var thread = new CommentThread { Resource = resource, Line = line, Body = body, Author = author };
            _threads.Add(thread); OnChanged?.Invoke();
            return thread;
        }

        public void Reply(string resource, int line, string body, string author = "user")
        {
            var thread = _threads.FirstOrDefault(t => t.Resource == resource && t.Line == line);
            if (thread != null) { thread.Replies.Add(new CommentReply { Body = body, Author = author }); OnChanged?.Invoke(); }
        }

        public List<CommentThread> GetComments(string resource = null) => resource != null ? _threads.Where(t => t.Resource == resource).ToList() : _threads.ToList();
        public void RemoveThread(string resource, int line) { _threads.RemoveAll(t => t.Resource == resource && t.Line == line); OnChanged?.Invoke(); }
    }
#endif // CommentService

    // ════════════════════════════════════════════════════════════════
    //  224. Inlay Hints 内联提示 — 参考: editor/contrib/inlayHints/
    //  VS Code: inline parameter name hints, type hints.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE InlayHint
    public sealed class InlayHint
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public string Text { get; set; }
        public string Kind { get; set; } = "type"; // "type" | "parameter" | "return"
    }
#endif // InlayHint

    /// <summary>内联提示控制器。对应 VS Code 的 InlayHintsController。</summary>
    public sealed class InlayHintsController
    {
        private readonly TextEditor _editor;
        private readonly List<InlayHint> _hints = new List<InlayHint>();
        public bool Enabled { get; set; } = true;

        public InlayHintsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        public void UpdateHints(List<InlayHint> hints)
        {
            _hints.Clear();
            if (!Enabled) return;
            _hints.AddRange(hints ?? new List<InlayHint>());
        }

        public List<InlayHint> GetHints() => _hints.ToList();

        public void RenderHints(TextView textView, DrawingContext drawingContext)
        {
            if (!Enabled || _hints.Count == 0) return;
            foreach (var hint in _hints)
            {
                var line = _editor.Document.GetLineByNumber(hint.Line);
                if (line == null) continue;
                var vl = textView.GetVisualLine(hint.Line);
                if (vl == null) continue;
                double x = vl.GetVisualPosition(0, VisualYPosition.TextTop).X + (hint.Column * (_editor.FontSize * 0.6));
                double y = vl.VisualTop - textView.ScrollOffset.Y;
                var brush = new SolidColorBrush(Color.FromArgb(120, 100, 100, 100));
                brush.Freeze();
                var ft = new FormattedText(hint.Label ?? "", System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, new Typeface(_editor.FontFamily, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), _editor.FontSize * 0.8, brush, 1.0);
                drawingContext.DrawText(ft, new Point(x, y));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  225. Rename Symbol 重命名符号 — 参考: editor/contrib/rename/
    //  VS Code: rename symbol across all files.
    // ════════════════════════════════════════════════════════════════

    public sealed class RenameService
    {
        private static readonly Lazy<RenameService> _instance = new Lazy<RenameService>(() => new RenameService());
        public static RenameService Instance => _instance.Value;
        private RenameService() { }

        public (int renamed, List<string> files) RenameSymbol(string workspaceRoot, string oldName, string newName, string currentFile = null)
        {
            int count = 0;
            var modifiedFiles = new List<string>();
            var files = new List<string>();
            string[] exts = { ".cs", ".lisp", ".lsp", ".cl", ".js", ".ts", ".py", ".go", ".rs", ".java" };
            if (!string.IsNullOrEmpty(workspaceRoot) && Directory.Exists(workspaceRoot))
                try { files = Directory.GetFiles(workspaceRoot, "*.*", SearchOption.AllDirectories).Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant()) && !f.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "node_modules" + Path.DirectorySeparatorChar)).Take(200).ToList(); } catch { }
            if (!string.IsNullOrEmpty(currentFile) && !files.Contains(currentFile)) files.Insert(0, currentFile);
            foreach (var file in files)
            {
                try { var content = File.ReadAllText(file); var newContent = Regex.Replace(content, @"\b" + Regex.Escape(oldName) + @"\b", newName); if (newContent != content) { File.WriteAllText(file, newContent); count++; modifiedFiles.Add(file); } }
                catch { }
            }
            NotificationService.Instance.Info(string.Format("已重命名 '{0}' → '{1}' ({2} 处, {3} 文件)", oldName, newName, count, modifiedFiles.Count));
            return (count, modifiedFiles);
        }
    }

    public sealed class RenameWindow : Window
    {
        private readonly TextBox _input;
        public Action<string> OnRename { get; set; }

        public RenameWindow(string oldName)
        {
            Title = "重命名符号"; Width = 400; Height = 150;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(16) };
            var label = new TextBlock { Text = "输入新名称:", FontSize = 12, Margin = new Thickness(0, 0, 0, 8) }; IdeTheme.Fore(label); panel.Children.Add(label);
            _input = new TextBox { FontSize = 13, Text = oldName, Padding = new Thickness(4) }; IdeTheme.Bind(_input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_input); panel.Children.Add(_input);
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var btnCancel = new Button { Content = "取消", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 8, 0) };
            var btnOK = new Button { Content = "确定", Padding = new Thickness(12, 2, 12, 2) };
            btnCancel.Click += (s, e) => Close();
            btnOK.Click += (s, e) => { OnRename?.Invoke(_input.Text.Trim()); Close(); };
            btnPanel.Children.Add(btnCancel); btnPanel.Children.Add(btnOK);
            panel.Children.Add(btnPanel);
            Content = panel;
            _input.SelectAll(); _input.Focus();
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { OnRename?.Invoke(_input.Text.Trim()); Close(); } if (e.Key == Key.Escape) Close(); };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  226. Hover Service 悬浮提示 — 参考: editor/contrib/hover/
    //  VS Code: hover tooltip showing documentation, types.
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE HoverInfo
    public sealed class HoverInfo
    {
        public string Text { get; set; }
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
    }
#endif // HoverInfo

    public sealed class HoverController
    {
        private readonly TextEditor _editor;
        private readonly Popup _popup;
        private readonly DispatcherTimer _debounce;
        public Func<string, int, int, HoverInfo> Provider { get; set; }

        public HoverController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _popup = new Popup { Placement = PlacementMode.Mouse, StaysOpen = false, AllowsTransparency = true };
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); TryShow(); };
            editor.TextArea.TextView.MouseMove += (s, e) => { _debounce.Stop(); _debounce.Start(); };
            editor.TextArea.TextView.MouseLeave += (s, e) => { _popup.IsOpen = false; };
        }

        private void TryShow()
        {
            if (Provider == null) return;
            var pos = _editor.TextArea.TextView.GetPosition(Mouse.GetPosition(_editor.TextArea.TextView));
            if (pos == null) return;
            int line = pos.Value.Line; int col = pos.Value.Column;
            var doc = _editor.Document;
            if (line < 1 || line > doc.LineCount) return;
            var docLine = doc.GetLineByNumber(line);
            string text = doc.GetText(docLine);
            var info = Provider(text, line, col);
            if (info == null || string.IsNullOrEmpty(info.Content)) { _popup.IsOpen = false; return; }
            var border = new Border { Padding = new Thickness(8), MaxWidth = 400 };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);
            border.BorderBrush = Brushes.Gray; border.BorderThickness = new Thickness(1);
            var tb = new TextBlock { Text = info.Content, FontSize = 11, TextWrapping = TextWrapping.Wrap, FontFamily = _editor.FontFamily };
            IdeTheme.Fore(tb); border.Child = tb; _popup.Child = border; _popup.IsOpen = true;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  227. Smart Select 智能选择 — 参考: editor/contrib/smartSelect/
    //  VS Code: expand/shrink selection (Shift+Alt+Left/Right).
    // ════════════════════════════════════════════════════════════════

    public sealed class SmartSelectController
    {
        private readonly TextEditor _editor;
        private int _selectionLevel = 0;

        public SmartSelectController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Right && (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == (ModifierKeys.Shift | ModifierKeys.Alt)) { Expand(); e.Handled = true; }
                else if (e.Key == Key.Left && (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == (ModifierKeys.Shift | ModifierKeys.Alt)) { Shrink(); e.Handled = true; }
            };
        }

        public void Expand()
        {
            var doc = _editor.Document;
            var caret = _editor.TextArea.Caret;
            _selectionLevel++;
            if (_selectionLevel == 1) { _editor.TextArea.Selection = Selection.Create(_editor.TextArea, caret.Offset, caret.Offset + 1); }
            else if (_selectionLevel == 2) { var line = doc.GetLineByOffset(caret.Offset); _editor.TextArea.Selection = Selection.Create(_editor.TextArea, line.Offset, line.Offset + line.Length); }
            else if (_selectionLevel == 3)
            {
                var nav = new SymbolNavigator(_editor);
                var symbols = nav.GetSymbols();
                var current = symbols.Where(s => s.Line <= caret.Line).LastOrDefault();
                if (current != null) { var start = doc.GetLineByNumber(current.Line).Offset; int nextLine = symbols.Where(s => s.Line > current.Line).Select(s => s.Line).DefaultIfEmpty(doc.LineCount + 1).Min(); var end = doc.GetLineByNumber(Math.Min(nextLine - 1, doc.LineCount)); _editor.TextArea.Selection = Selection.Create(_editor.TextArea, start, end.Offset + end.Length); }
            }
            else { _editor.SelectAll(); }
        }

        public void Shrink() { _selectionLevel = Math.Max(0, _selectionLevel - 1); if (_selectionLevel == 0) _editor.TextArea.ClearSelection(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  228. Word Operations 词操作 — 参考: editor/contrib/wordOperations/
    //  VS Code: delete word left/right, transpose letters.
    // ════════════════════════════════════════════════════════════════

    public sealed class WordOperationsController
    {
        private readonly TextEditor _editor;
        private static readonly char[] WordDelimiters = { ' ', '\t', '.', ',', ';', ':', '(', ')', '[', ']', '{', '}', '<', '>', '=', '+', '-', '*', '/', '&', '|', '!', '?' };

        public WordOperationsController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                var mods = Keyboard.Modifiers;
                if (e.Key == Key.Back && (mods & ModifierKeys.Control) != 0) { DeleteWordLeft(); e.Handled = true; }
                else if (e.Key == Key.Delete && (mods & ModifierKeys.Control) != 0) { DeleteWordRight(); e.Handled = true; }
            };
        }

        private void DeleteWordLeft()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret;
            while (start > 0 && char.IsWhiteSpace(doc.GetCharAt(start - 1))) start--;
            if (start > 0 && Array.IndexOf(WordDelimiters, doc.GetCharAt(start - 1)) >= 0) start--;
            else while (start > 0 && Array.IndexOf(WordDelimiters, doc.GetCharAt(start - 1)) < 0 && !char.IsWhiteSpace(doc.GetCharAt(start - 1))) start--;
            doc.Remove(start, caret - start);
        }

        private void DeleteWordRight()
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int end = caret;
            while (end < doc.TextLength && char.IsWhiteSpace(doc.GetCharAt(end))) end++;
            if (end < doc.TextLength && Array.IndexOf(WordDelimiters, doc.GetCharAt(end)) >= 0) end++;
            else while (end < doc.TextLength && Array.IndexOf(WordDelimiters, doc.GetCharAt(end)) < 0 && !char.IsWhiteSpace(doc.GetCharAt(end))) end++;
            doc.Remove(caret, end - caret);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  229. Font Zoom 字体缩放 — 参考: editor/contrib/fontZoom/
    // ════════════════════════════════════════════════════════════════

    public sealed class FontZoomController
    {
        private readonly TextEditor _editor;
        public double MinSize { get; set; } = 8;
        public double MaxSize { get; set; } = 32;

        public FontZoomController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.OemPlus && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { ZoomIn(); e.Handled = true; }
                else if (e.Key == Key.OemMinus && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { ZoomOut(); e.Handled = true; }
                else if (e.Key == Key.D0 && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Reset(); e.Handled = true; }
            };
        }

        public void ZoomIn() { _editor.FontSize = Math.Min(MaxSize, _editor.FontSize + 1); }
        public void ZoomOut() { _editor.FontSize = Math.Max(MinSize, _editor.FontSize - 1); }
        public void Reset() { _editor.FontSize = 13; }
    }

    // ════════════════════════════════════════════════════════════════
    //  230. Goto Error 跳转到错误 — 参考: editor/contrib/gotoError/
    //  VS Code: navigate between errors (F8 / Shift+F8).
    // ════════════════════════════════════════════════════════════════

    public sealed class GotoErrorController
    {
        private readonly TextEditor _editor;
        public Action<string, int> OnNavigate { get; set; }

        public GotoErrorController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.F8 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { NextError(); e.Handled = true; }
                else if (e.Key == Key.F8 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0) { PrevError(); e.Handled = true; }
            };
        }

        private void NextError()
        {
            var markers = MarkerService.Instance.GetMarkers().Select(Marker.FromData).Where(m => m.Severity == MarkerSeverity.Error || m.Severity == MarkerSeverity.Warning).OrderBy(m => m.Line).ToList();
            if (markers.Count == 0) return;
            int currentLine = _editor.TextArea.Caret.Line;
            var next = markers.FirstOrDefault(m => m.Line > currentLine) ?? markers[0];
            OnNavigate?.Invoke(next.Resource, next.Line);
        }

        private void PrevError()
        {
            var markers = MarkerService.Instance.GetMarkers().Select(Marker.FromData).Where(m => m.Severity == MarkerSeverity.Error || m.Severity == MarkerSeverity.Warning).OrderByDescending(m => m.Line).ToList();
            if (markers.Count == 0) return;
            int currentLine = _editor.TextArea.Caret.Line;
            var prev = markers.FirstOrDefault(m => m.Line < currentLine) ?? markers[0];
            OnNavigate?.Invoke(prev.Resource, prev.Line);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  231. Document Highlight 文档高亮 — 参考: editor/contrib/wordHighlighter/
    //  VS Code: highlight all occurrences of symbol under cursor.
    // ════════════════════════════════════════════════════════════════

    public sealed class DocumentHighlightRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
                private List<(int start, int end)> _highlights = new List<(int, int)>();
        private string _currentWord = "";

        public DocumentHighlightRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
            editor.TextArea.Caret.PositionChanged += (s, e) => UpdateHighlights();
            editor.Document.TextChanged += (s, e) => UpdateHighlights();
        }

        private void UpdateHighlights()
        {
            _highlights.Clear();
            int caret = _editor.TextArea.Caret.Offset;
            var doc = _editor.Document;
            int start = caret, end = caret;
            while (start > 0 && IsWordChar(doc.GetCharAt(start - 1))) start--;
            while (end < doc.TextLength && IsWordChar(doc.GetCharAt(end))) end++;
            if (start == end) return;
            _currentWord = doc.GetText(start, end - start);
            if (string.IsNullOrEmpty(_currentWord) || _currentWord.Length < 2) return;
            var text = doc.Text;
            int idx = 0;
            while (idx < text.Length)
            {
                int found = text.IndexOf(_currentWord, idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                bool leftOk = found == 0 || !IsWordChar(text[found - 1]);
                bool rightOk = found + _currentWord.Length >= text.Length || !IsWordChar(text[found + _currentWord.Length]);
                if (leftOk && rightOk) _highlights.Add((found, found + _currentWord.Length));
                idx = found + 1;
            }
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_highlights.Count == 0 || !textView.VisualLinesValid) return;
            var brush = new SolidColorBrush(Color.FromArgb(40, 255, 200, 0)); brush.Freeze();
            foreach (var hl in _highlights)
            {
                foreach (var vl in textView.VisualLines)
                {
                    var line = vl.FirstDocumentLine;
                    if (line == null) continue;
                    if (hl.start >= line.Offset && hl.start < line.Offset + line.TotalLength)
                    {
                        var geo = new System.Windows.Media.GeometryGroup();
                        var y = vl.GetVisualPosition(0, VisualYPosition.TextTop);
                        var chars = hl.end - hl.start;
                        geo.Children.Add(new RectangleGeometry(new Rect(y.X, y.Y, chars * (_editor.FontSize * 0.6), vl.Height)));
                        if (geo != null) drawingContext.DrawGeometry(brush, null, geo);
                    }
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  232. Cursor Undo 光标撤销 — 参考: editor/contrib/cursorUndo/
    //  VS Code: undo cursor position (Ctrl+U).
    // ════════════════════════════════════════════════════════════════

    public sealed class CursorUndoController
    {
        private readonly TextEditor _editor;
        private readonly Stack<int> _history = new Stack<int>();
        private const int MaxHistory = 50;

        public CursorUndoController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.Caret.PositionChanged += (s, e) =>
            {
                _history.Push(_editor.TextArea.Caret.Offset);
                if (_history.Count > MaxHistory) { var arr = _history.ToArray(); _history.Clear(); for (int i = arr.Length - 1; i >= 0; i--) _history.Push(arr[i]); }
            };
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.U && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Undo(); e.Handled = true; }
            };
        }

        public void Undo()
        {
            if (_history.Count < 2) return;
            _history.Pop();
            if (_history.Count > 0) { var offset = _history.Peek(); _editor.TextArea.Caret.Offset = offset; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  233. In Place Replace 原地替换 — 参考: editor/contrib/inPlaceReplace/
    //  VS Code: cycle through suggestions in-place.
    // ════════════════════════════════════════════════════════════════

    public sealed class InPlaceReplaceController
    {
        private readonly TextEditor _editor;
        private static readonly Dictionary<string, string[]> Cycles = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "true", new[] { "false", "true" } },
            { "false", new[] { "true", "false" } },
            { "public", new[] { "private", "protected", "internal", "public" } },
            { "private", new[] { "protected", "internal", "public", "private" } },
            { "int", new[] { "long", "short", "byte", "double", "float", "decimal", "int" } },
            { "if", new[] { "while", "for", "switch", "if" } },
            { "var", new[] { "object", "dynamic", "var" } },
            { "get", new[] { "set", "get" } },
        };

        public InPlaceReplaceController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.OemComma && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) { Cycle(false); e.Handled = true; }
                else if (e.Key == Key.OemPeriod && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) { Cycle(true); e.Handled = true; }
            };
        }

        public void ReplaceNext() => Cycle(true);
        public void ReplacePrevious() => Cycle(false);

        private void Cycle(bool forward)
        {
            var doc = _editor.Document;
            int caret = _editor.TextArea.Caret.Offset;
            int start = caret, end = caret;
            while (start > 0 && (char.IsLetterOrDigit(doc.GetCharAt(start - 1)) || doc.GetCharAt(start - 1) == '_')) start--;
            while (end < doc.TextLength && (char.IsLetterOrDigit(doc.GetCharAt(end)) || doc.GetCharAt(end) == '_')) end++;
            if (start == end) return;
            string word = doc.GetText(start, end - start);
            if (Cycles.TryGetValue(word, out var cycle))
            {
                int idx = Array.IndexOf(cycle, word);
                if (idx < 0) return;
                int nextIdx = forward ? (idx + 1) % cycle.Length : (idx - 1 + cycle.Length) % cycle.Length;
                doc.Replace(start, end - start, cycle[nextIdx]);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  234. Insert Final Newline 插入结尾换行 — 参考: editor/contrib/insertFinalNewLine/
    // ════════════════════════════════════════════════════════════════

    public sealed class InsertFinalNewlineService
    {
        public bool Enabled { get; set; } = true;
        public void EnsureFinalNewline(TextEditor editor)
        {
            if (!Enabled || editor == null) return;
            var doc = editor.Document;
            if (doc.TextLength == 0) return;
            char last = doc.GetCharAt(doc.TextLength - 1);
            if (last != '\n') doc.Insert(doc.TextLength, "\n");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  235. Toggle Tab Focus Mode — 参考: editor/contrib/toggleTabFocusMode/
    // ════════════════════════════════════════════════════════════════

    public sealed class TabFocusModeController
    {
        private static readonly Lazy<TabFocusModeController> _instance = new Lazy<TabFocusModeController>(() => new TabFocusModeController());
        public static TabFocusModeController Instance => _instance.Value;
        public bool TabMovesFocus { get; private set; } = false;
        public Action<bool> OnChanged { get; set; }
        private TabFocusModeController() { }
        public void Toggle() { TabMovesFocus = !TabMovesFocus; OnChanged?.Invoke(TabMovesFocus); NotificationService.Instance.Info(TabMovesFocus ? "Tab 键将移动焦点" : "Tab 键将插入制表符"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  236. Long Lines Helper — 参考: editor/contrib/longLinesHelper/
    // ════════════════════════════════════════════════════════════════

    public sealed class LongLinesHelper
    {
        public const int MaxRenderedLineLength = 10000;
        public static string TruncateForRendering(string line) => line.Length <= MaxRenderedLineLength ? line : line.Substring(0, MaxRenderedLineLength) + " ... (行已截断，共 " + line.Length + " 字符)";
        public static bool IsLongLine(string line) => line.Length > MaxRenderedLineLength;
    }

    // ════════════════════════════════════════════════════════════════
    //  237. Unusual Line Terminators — 参考: editor/contrib/unusualLineTerminators/
    // ════════════════════════════════════════════════════════════════

    public sealed class UnusualLineTerminatorsDetector
    {
        public static List<(int offset, char terminator)> Detect(TextEditor editor)
        {
            var result = new List<(int, char)>();
            if (editor == null) return result;
            var doc = editor.Document;
            for (int i = 0; i < doc.TextLength; i++) { char c = doc.GetCharAt(i); if (c == '\u2028' || c == '\u2029') result.Add((i, c)); }
            return result;
        }

        public static void Normalize(TextEditor editor)
        {
            if (editor == null) return;
            var doc = editor.Document;
            var text = doc.Text.Replace("\u2028", "\n").Replace("\u2029", "\n");
            if (text != doc.Text) doc.Text = text;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  238. Anchor Select 锚点选择 — 参考: editor/contrib/anchorSelect/
    // ════════════════════════════════════════════════════════════════

    public sealed class AnchorSelectController
    {
        private readonly TextEditor _editor;
        private int? _anchor = null;

        public AnchorSelectController(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            editor.TextArea.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.K && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift)) { ToggleAnchor(); e.Handled = true; }
            };
        }

        private void ToggleAnchor()
        {
            if (_anchor == null) { _anchor = _editor.TextArea.Caret.Offset; NotificationService.Instance.Info("锚点已设置"); }
            else { int start = Math.Min(_anchor.Value, _editor.TextArea.Caret.Offset); int end = Math.Max(_anchor.Value, _editor.TextArea.Caret.Offset); _editor.TextArea.Selection = Selection.Create(_editor.TextArea, start, end); _anchor = null; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  239. Goto Symbol 跳转到符号 — 参考: editor/contrib/gotoSymbol/
    // ════════════════════════════════════════════════════════════════

    public sealed class GotoSymbolWindow : Window
    {
        private readonly TextBox _search;
        private readonly ListBox _list;
        private readonly List<SymbolInfo> _symbols;
        public Action<int> OnNavigate { get; set; }

        public GotoSymbolWindow(List<SymbolInfo> symbols)
        {
            _symbols = symbols ?? new List<SymbolInfo>();
            Title = "转到符号"; Width = 400; Height = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; IdeTheme.Apply(this);
            var panel = new DockPanel { Margin = new Thickness(4) };
            _search = new TextBox { FontSize = 14, Padding = new Thickness(6) }; IdeTheme.Bind(_search, TextBox.BackgroundProperty, IdeTheme.BackgroundKey); IdeTheme.Fore(_search);
            DockPanel.SetDock(_search, Dock.Top); panel.Children.Add(_search);
            _list = new ListBox { FontSize = 12 }; IdeTheme.Bind(_list, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _list.MouseDoubleClick += (s, e) => { if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _symbols.Count) { OnNavigate?.Invoke(_symbols[_list.SelectedIndex].Line); Close(); } };
            panel.Children.Add(_list); Content = panel;
            _search.TextChanged += (s, e) => Filter();
            _search.KeyDown += (s, e) => { if (e.Key == Key.Enter) { if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _symbols.Count) { OnNavigate?.Invoke(_symbols[_list.SelectedIndex].Line); Close(); } } if (e.Key == Key.Escape) Close(); };
            Filter();
            Loaded += (s, e) => _search.Focus();
        }

        private void Filter()
        {
            string q = _search.Text.Trim().ToLowerInvariant();
            _list.Items.Clear();
            foreach (var sym in _symbols.Where(s => string.IsNullOrEmpty(q) || s.Name.ToLowerInvariant().Contains(q)))
            {
                string icon = sym.Kind == SymbolKind.Function ? "ƒ" : sym.Kind == SymbolKind.Class ? "C" : "v";
                _list.Items.Add(icon + "  " + sym.Name + "  (行 " + sym.Line + ")");
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  240. Unicode Highlighter — 参考: editor/contrib/unicodeHighlighter/
    // ════════════════════════════════════════════════════════════════

    public sealed class UnicodeHighlightRenderer : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        public KnownLayer Layer => KnownLayer.Background;
                public bool Enabled { get; set; } = true;
        private static readonly HashSet<char> InvisibleChars = new HashSet<char> { '\u200B', '\u200C', '\u200D', '\uFEFF', '\u00A0', '\u2028', '\u2029' };

        public UnicodeHighlightRenderer(TextEditor editor) { _editor = editor ?? throw new ArgumentNullException(nameof(editor)); editor.TextArea.TextView.BackgroundRenderers.Add(this); }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!Enabled || !textView.VisualLinesValid) return;
            foreach (var vl in textView.VisualLines)
            {
                var line = vl.FirstDocumentLine;
                if (line == null) continue;
                var text = _editor.Document.GetText(line);
                for (int i = 0; i < text.Length; i++)
                {
                    if (InvisibleChars.Contains(text[i]))
                    {
                        var geo = new System.Windows.Media.GeometryGroup();
                        var y = vl.GetVisualPosition(0, VisualYPosition.TextTop);
                        geo.Children.Add(new RectangleGeometry(new Rect(y.X + i * (_editor.FontSize * 0.6), y.Y, 2, vl.Height)));
                        if (geo != null) { var brush = new SolidColorBrush(Color.FromArgb(80, 255, 0, 0)); brush.Freeze(); drawingContext.DrawGeometry(brush, null, geo); }
                    }
                }
            }
        }
    }
}