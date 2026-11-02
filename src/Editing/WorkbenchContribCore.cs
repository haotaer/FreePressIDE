﻿using System;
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
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  27. Timeline 时间线视图 — 参考: src/vs/workbench/contrib/timeline/
    //  整合 Git History + Local History，按时间排序展示文件编辑历史。
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE TimelineEntry
    public sealed class TimelineEntry
    {
        public DateTime Timestamp { get; set; }
        public string Source { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string FilePath { get; set; }
        public string SnapshotPath { get; set; }
        public string GitHash { get; set; }
    }
#endif // TimelineEntry

#if false // DUPLICATE TimelineWindow
    public sealed class TimelineWindow : Window
    {
        private readonly string _filePath;
        private readonly string _repoRoot;
        private ListBox _timelineList;
        private TextEditor _preview;
        private List<TimelineEntry> _entries = new List<TimelineEntry>();

        public TimelineWindow(string filePath)
        {
            _filePath = filePath;
            _repoRoot = Features.GitService.FindRepository(filePath);

            Title = "时间线 - " + Path.GetFileName(filePath);
            Width = 1000;
            Height = 650;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            LoadTimeline();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var header = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(header, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(header, Dock.Top);

            var headerText = new TextBlock
            {
                Text = "时间线: " + _filePath + (_repoRoot != null ? "  (Git: " + Path.GetFileName(_repoRoot) + ")" : "  (无 Git)"),
                FontSize = 12
            };
            IdeTheme.ForeDim(headerText);
            header.Child = headerText;
            root.Children.Add(header);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _timelineList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_timelineList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _timelineList.SelectionChanged += (s, e) =>
            {
                int idx = _timelineList.SelectedIndex;
                if (idx >= 0 && idx < _entries.Count)
                    ShowPreview(_entries[idx]);
            };
            Grid.SetColumn(_timelineList, 0);
            grid.Children.Add(_timelineList);

            _preview = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                ShowLineNumbers = true,
                IsReadOnly = true
            };
            IdeTheme.Bind(_preview, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetColumn(_preview, 1);
            grid.Children.Add(_preview);

            root.Children.Add(grid);

            var bottomBar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(bottomBar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(bottomBar, Dock.Bottom);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var restoreBtn = new Button { Content = "恢复此版本", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 4, 0) };
            restoreBtn.Click += (s, e) =>
            {
                int idx = _timelineList.SelectedIndex;
                if (idx >= 0 && idx < _entries.Count)
                {
                    string content = GetEntryContent(_entries[idx]);
                    if (content != null)
                    {
                        OnRestore?.Invoke(content);
                        NotificationService.Instance.Info("已恢复到 " + _entries[idx].Label);
                        Close();
                    }
                }
            };
            btnPanel.Children.Add(restoreBtn);

            var compareBtn = new Button { Content = "与当前对比", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 4, 0) };
            compareBtn.Click += (s, e) =>
            {
                int idx = _timelineList.SelectedIndex;
                if (idx >= 0 && idx < _entries.Count)
                {
                    string content = GetEntryContent(_entries[idx]);
                    if (content != null)
                    {
                        string current = File.Exists(_filePath) ? File.ReadAllText(_filePath) : "";
                        ShowDiff(current, content, _entries[idx].Label);
                    }
                }
            };
            btnPanel.Children.Add(compareBtn);

            var closeBtn = new Button { Content = "关闭", Padding = new Thickness(12, 2, 12, 2) };
            closeBtn.Click += (s, e) => Close();
            btnPanel.Children.Add(closeBtn);

            bottomBar.Child = btnPanel;
            root.Children.Add(bottomBar);

            Content = root;
        }

        private void LoadTimeline()
        {
            _entries.Clear();

            if (_repoRoot != null)
            {
                string relative = Ai.IdeTools.RelPath(_repoRoot, _filePath);
                var commits = Features.GitService.FileHistory(_repoRoot, relative, 50);
                foreach (var commit in commits)
                {
                    _entries.Add(new TimelineEntry
                    {
                        Timestamp = ParseGitDate(commit.Date),
                        Source = "git",
                        Label = "Git: " + commit.Subject,
                        Description = commit.Author + " - " + commit.Hash.Substring(0, Math.Min(7, commit.Hash.Length)),
                        GitHash = commit.Hash,
                        FilePath = _filePath
                    });
                }
            }

            var localHistory = new LocalHistoryService().GetHistory(_filePath);
            foreach (var snapshot in localHistory)
            {
                _entries.Add(new TimelineEntry
                {
                    Timestamp = snapshot.Timestamp,
                    Source = "local",
                    Label = "本地快照 (" + snapshot.LineCount + " 行)",
                    Description = snapshot.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
                    SnapshotPath = snapshot.SnapshotPath,
                    FilePath = _filePath
                });
            }

            _entries = _entries.OrderByDescending(e => e.Timestamp).ToList();

            _timelineList.Items.Clear();
            foreach (var entry in _entries)
            {
                string icon = entry.Source == "git" ? "[Git]" : entry.Source == "local" ? "[Local]" : "[Save]";
                _timelineList.Items.Add(icon + " " + entry.Timestamp.ToString("MM-dd HH:mm") + "  " + entry.Label);
            }

            if (_entries.Count > 0) _timelineList.SelectedIndex = 0;
        }

        private DateTime ParseGitDate(string dateStr)
        {
            DateTime dt;
            return DateTime.TryParse(dateStr, out dt) ? dt : DateTime.Now;
        }

        private void ShowPreview(TimelineEntry entry)
        {
            _preview.Text = GetEntryContent(entry) ?? "(无法加载内容)";
        }

        private string GetEntryContent(TimelineEntry entry)
        {
            try
            {
                if (entry.Source == "local" && !string.IsNullOrEmpty(entry.SnapshotPath))
                    return File.ReadAllText(entry.SnapshotPath);
                if (entry.Source == "git" && _repoRoot != null && !string.IsNullOrEmpty(entry.GitHash))
                {
                    string relative = Ai.IdeTools.RelPath(_repoRoot, _filePath);
                    var result = Features.GitService.Exec("show " + entry.GitHash + ":" + relative, _repoRoot);
                    return result?.Ok == true ? result.StdOut : null;
                }
            }
            catch { }
            return null;
        }

        private void ShowDiff(string current, string old, string label)
        {
            var currentLines = current.Split('\n');
            var oldLines = old.Split('\n');
            var sb = new StringBuilder();
            sb.AppendLine("=== 对比: " + label + " ===");
            sb.AppendLine("--- 当前 (" + currentLines.Length + " 行)");
            sb.AppendLine("+++ 历史 (" + oldLines.Length + " 行)");
            sb.AppendLine();

            int maxLines = Math.Max(currentLines.Length, oldLines.Length);
            for (int i = 0; i < maxLines; i++)
            {
                string cur = i < currentLines.Length ? currentLines[i] : "";
                string oldL = i < oldLines.Length ? oldLines[i] : "";
                if (cur == oldL) continue;
                if (i < currentLines.Length) sb.AppendLine("- " + cur);
                if (i < oldLines.Length) sb.AppendLine("+ " + oldL);
            }

            _preview.Text = sb.ToString();
        }

        public event Action<string> OnRestore;
    }
#endif // TimelineWindow

    // ════════════════════════════════════════════════════════════════════
    //  28. Emmet 缩写展开 — 参考: src/vs/workbench/contrib/emmet/
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE EmmetExpander
    public sealed class EmmetExpander
    {
        public static string Expand(string abbreviation, string indent = "")
        {
            if (string.IsNullOrEmpty(abbreviation)) return abbreviation;
            try { return ExpandNode(abbreviation, indent); }
            catch { return abbreviation; }
        }

        private static string ExpandNode(string abbr, string indent)
        {
            var sb = new StringBuilder();
            int i = 0;
            ExpandGroup(abbr, ref i, sb, indent, 0);
            return sb.ToString();
        }

        private static void ExpandGroup(string abbr, ref int i, StringBuilder sb, string indent, int depth)
        {
            string currentIndent = indent + new string(' ', depth * 2);

            while (i < abbr.Length)
            {
                char c = abbr[i];

                if (c == '>') { i++; continue; }
                if (c == '+') { i++; continue; }
                if (c == ')') { i++; return; }

                if (c == '(') { i++; ExpandGroup(abbr, ref i, sb, indent, depth); continue; }

                string tag = "div";
                string id = null;
                var classes = new List<string>();
                int? repeat = null;

                if (char.IsLetter(c))
                {
                    int start = i;
                    while (i < abbr.Length && (char.IsLetterOrDigit(abbr[i]) || abbr[i] == '-')) i++;
                    tag = abbr.Substring(start, i - start);
                }

                while (i < abbr.Length && (abbr[i] == '.' || abbr[i] == '#'))
                {
                    char prefix = abbr[i]; i++;
                    int start = i;
                    while (i < abbr.Length && (char.IsLetterOrDigit(abbr[i]) || abbr[i] == '-' || abbr[i] == '_')) i++;
                    string val = abbr.Substring(start, i - start);
                    if (prefix == '#') id = val;
                    else classes.Add(val);
                }

                if (i < abbr.Length && abbr[i] == '*')
                {
                    i++;
                    int start = i;
                    while (i < abbr.Length && char.IsDigit(abbr[i])) i++;
                    repeat = int.Parse(abbr.Substring(start, i - start));
                }

                string text = null;
                if (i < abbr.Length && abbr[i] == '{')
                {
                    i++;
                    int start = i;
                    while (i < abbr.Length && abbr[i] != '}') i++;
                    text = abbr.Substring(start, i - start);
                    if (i < abbr.Length) i++;
                }

                int count = repeat ?? 1;
                for (int r = 0; r < count; r++)
                {
                    string idAttr = "";
                    if (id != null)
                    {
                        string displayId = id.Replace("$", (r + 1).ToString());
                        idAttr = " id=\"" + displayId + "\"";
                    }
                    string classAttr = classes.Count > 0 ? " class=\"" + string.Join(" ", classes) + "\"" : "";
                    string content = (text ?? "").Replace("$", (r + 1).ToString());

                    sb.AppendLine(currentIndent + "<" + tag + idAttr + classAttr + ">");
                    if (!string.IsNullOrEmpty(content))
                        sb.AppendLine(currentIndent + "  " + content);
                    sb.AppendLine(currentIndent + "</" + tag + ">");
                }
            }
        }

        public static string GetAbbreviationBeforeCaret(TextEditor editor)
        {
            if (editor?.Document == null) return null;
            int offset = editor.TextArea.Caret.Offset;
            int start = offset;
            while (start > 0)
            {
                char c = editor.Document.GetCharAt(start - 1);
                if (char.IsWhiteSpace(c) || c == '<' || c == '>') break;
                start--;
            }
            if (start >= offset) return null;
            string abbr = editor.Document.GetText(start, offset - start);
            if (abbr.Any(c => char.IsLetter(c) || c == '.' || c == '#' || c == '*'))
                return abbr;
            return null;
        }
    }
#endif // EmmetExpander

    // ════════════════════════════════════════════════════════════════════
    //  29. Output 面板 — 参考: src/vs/workbench/contrib/output/
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE OutputChannel
    public sealed class OutputChannel
    {
        public string Name { get; set; }
        public StringBuilder Buffer { get; } = new StringBuilder();
        public event Action<string> OnAppend;

        public void Append(string text) { Buffer.Append(text); OnAppend?.Invoke(text); }
        public void AppendLine(string text) { Buffer.AppendLine(text); OnAppend?.Invoke(text + "\n"); }
        public void Clear() { Buffer.Clear(); OnAppend?.Invoke(null); }
        public string GetText() => Buffer.ToString();
    }
#endif // OutputChannel

#if false // DUPLICATE OutputService
    public sealed class OutputService
    {
        private static OutputService _instance;
        public static OutputService Instance => _instance ?? (_instance = new OutputService());

        private readonly Dictionary<string, OutputChannel> _channels =
            new Dictionary<string, OutputChannel>(StringComparer.OrdinalIgnoreCase);

        public OutputChannel CreateChannel(string name)
        {
            if (!_channels.TryGetValue(name, out var channel))
            {
                channel = new OutputChannel { Name = name };
                _channels[name] = channel;
            }
            return channel;
        }

        public OutputChannel GetChannel(string name)
        {
            _channels.TryGetValue(name, out var channel);
            return channel;
        }

        public List<string> GetChannelNames() => _channels.Keys.ToList();

        public void AppendToChannel(string name, string text) => CreateChannel(name).AppendLine(text);
    }
#endif // OutputService

    // ════════════════════════════════════════════════════════════════════
    //  30. Markdown 预览 — 参考: src/vs/workbench/contrib/markdown/
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE MarkdownPreviewWindow
    public sealed class MarkdownPreviewWindow : Window
    {
        public MarkdownPreviewWindow(string markdown)
        {
            Title = "Markdown 预览";
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var scrollViewer = new ScrollViewer { Padding = new Thickness(16) };
            IdeTheme.Bind(scrollViewer, ScrollViewer.BackgroundProperty, IdeTheme.BackgroundKey);

            var panel = new StackPanel();
            RenderMarkdown(markdown, panel);
            scrollViewer.Content = panel;
            Content = scrollViewer;
        }

        private void RenderMarkdown(string md, StackPanel panel)
        {
            if (string.IsNullOrEmpty(md)) return;

            var lines = md.Split('\n');
            bool inCodeBlock = false;
            var codeBlock = new StringBuilder();

            foreach (var rawLine in lines)
            {
                string line = rawLine.TrimEnd('\r', '\n');

                if (line.TrimStart().StartsWith("```"))
                {
                    if (inCodeBlock)
                    {
                        var code = new TextBlock
                        {
                            Text = codeBlock.ToString(),
                            FontFamily = new FontFamily("Consolas"),
                            FontSize = 12,
                            TextWrapping = TextWrapping.Wrap,
                            Padding = new Thickness(8),
                            Margin = new Thickness(0, 4, 0, 4)
                        };
                        IdeTheme.Bind(code, TextBlock.BackgroundProperty, IdeTheme.PanelKey);
                        IdeTheme.ForeDim(code);
                        panel.Children.Add(code);
                        codeBlock.Clear();
                        inCodeBlock = false;
                    }
                    else
                    {
                        inCodeBlock = true;
                    }
                    continue;
                }

                if (inCodeBlock) { codeBlock.AppendLine(line); continue; }

                if (string.IsNullOrWhiteSpace(line))
                {
                    panel.Children.Add(new Border { Height = 8 });
                    continue;
                }

                if (line.StartsWith("### "))
                {
                    var tb = new TextBlock { Text = line.Substring(4), FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };
                    IdeTheme.Fore(tb);
                    panel.Children.Add(tb);
                }
                else if (line.StartsWith("## "))
                {
                    var tb = new TextBlock { Text = line.Substring(3), FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 4) };
                    IdeTheme.Fore(tb);
                    panel.Children.Add(tb);
                }
                else if (line.StartsWith("# "))
                {
                    var tb = new TextBlock { Text = line.Substring(2), FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 6) };
                    IdeTheme.Fore(tb);
                    panel.Children.Add(tb);
                }
                else if (line.StartsWith("- ") || line.StartsWith("* "))
                {
                    var tb = new TextBlock { Text = "- " + line.Substring(2), FontSize = 12, Margin = new Thickness(12, 2, 0, 2), TextWrapping = TextWrapping.Wrap };
                    IdeTheme.Fore(tb);
                    panel.Children.Add(tb);
                }
                else
                {
                    var tb = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
                    IdeTheme.Fore(tb);

                    var parts = Regex.Split(line, @"(\*\*[^*]+\*\*|\*[^*]+\*)");
                    foreach (var part in parts)
                    {
                        if (part.StartsWith("**") && part.EndsWith("**"))
                            tb.Inlines.Add(new System.Windows.Documents.Run(part.Substring(2, part.Length - 4)) { FontWeight = FontWeights.Bold });
                        else if (part.StartsWith("*") && part.EndsWith("*"))
                            tb.Inlines.Add(new System.Windows.Documents.Run(part.Substring(1, part.Length - 2)) { FontStyle = FontStyles.Italic });
                        else if (!string.IsNullOrEmpty(part))
                            tb.Inlines.Add(new System.Windows.Documents.Run(part));
                    }
                    panel.Children.Add(tb);
                }
            }
        }
    }
#endif // MarkdownPreviewWindow

    // ════════════════════════════════════════════════════════════════════
    //  31. Getting Started 欢迎页 — 参考: src/vs/workbench/contrib/welcomeGettingStarted/
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE GettingStartedWindow
    public sealed class GettingStartedWindow : Window
    {
        public GettingStartedWindow()
        {
            Title = "开始使用 FreePressIDE";
            Width = 700;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            var scrollViewer = new ScrollViewer { Padding = new Thickness(24) };
            IdeTheme.Bind(scrollViewer, ScrollViewer.BackgroundProperty, IdeTheme.BackgroundKey);

            var panel = new StackPanel();

            var title = new TextBlock
            {
                Text = "FreePressIDE",
                FontSize = 28,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            IdeTheme.Fore(title);
            panel.Children.Add(title);

            var subtitle = new TextBlock
            {
                Text = "AutoLISP/C# 集成开发环境 - 基于 VS Code 架构",
                FontSize = 14,
                Opacity = 0.7,
                Margin = new Thickness(0, 0, 0, 24)
            };
            IdeTheme.ForeDim(subtitle);
            panel.Children.Add(subtitle);

            AddSection(panel, "开始");
            AddAction(panel, "新建文件", "创建一个新文件开始编写", "Ctrl+N");
            AddAction(panel, "打开文件", "打开一个已有文件", "Ctrl+O");
            AddAction(panel, "打开项目", "打开一个项目文件夹", "Ctrl+K Ctrl+O");

            AddSection(panel, "最近");
            AddAction(panel, "查看最近文件", "快速打开最近编辑过的文件", "Ctrl+P");

            AddSection(panel, "学习");
            AddAction(panel, "用户指南", "查看 IDE 使用指南", "F1");
            AddAction(panel, "快捷键参考", "查看所有快捷键", "Ctrl+K Ctrl+S");
            AddAction(panel, "主题设置", "切换深色/浅色主题", "Ctrl+,");

            AddSection(panel, "高级");
            AddAction(panel, "源代码管理", "Git Stage/Commit/Push/Pull", "Ctrl+Alt+G");
            AddAction(panel, "时间线", "查看文件编辑历史", "Ctrl+Alt+L");
            AddAction(panel, "调用层次", "查看函数调用关系", "Ctrl+Alt+H");

            scrollViewer.Content = panel;
            Content = scrollViewer;
        }

        private void AddSection(StackPanel panel, string title)
        {
            var tb = new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 16, 0, 8)
            };
            IdeTheme.Fore(tb);
            panel.Children.Add(tb);
        }

        private void AddAction(StackPanel panel, string title, string desc, string shortcut)
        {
            var border = new Border
            {
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand
            };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.PanelKey);

            var dock = new DockPanel();
            var keyBlock = new TextBlock
            {
                Text = shortcut,
                FontSize = 11,
                Opacity = 0.6,
                VerticalAlignment = VerticalAlignment.Center
            };
            IdeTheme.ForeDim(keyBlock);
            DockPanel.SetDock(keyBlock, Dock.Right);
            dock.Children.Add(keyBlock);

            var textPanel = new StackPanel();
            var titleBlock = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold };
            IdeTheme.Fore(titleBlock);
            textPanel.Children.Add(titleBlock);

            var descBlock = new TextBlock { Text = desc, FontSize = 11, Opacity = 0.6 };
            IdeTheme.ForeDim(descBlock);
            textPanel.Children.Add(descBlock);

            dock.Children.Add(textPanel);
            border.Child = dock;

            border.MouseEnter += (s, e) => border.Opacity = 0.8;
            border.MouseLeave += (s, e) => border.Opacity = 1.0;

            panel.Children.Add(border);
        }
    }
#endif // GettingStartedWindow

    // ════════════════════════════════════════════════════════════════════
    //  32. Status Bar Items 注册 — 参考: src/vs/platform/statusbar/
    // ════════════════════════════════════════════════════════════════════

    public enum StatusBarAlignment { Left, Right }

#if false // DUPLICATE StatusBarItem
    public sealed class StatusBarItem
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Tooltip { get; set; }
        public StatusBarAlignment Alignment { get; set; } = StatusBarAlignment.Left;
        public int Priority { get; set; } = 0;
        public Action OnClick { get; set; }
        public bool Visible { get; set; } = true;
    }
#endif // StatusBarItem

    public sealed class StatusbarService
    {
        private static StatusbarService _instance;
        public static StatusbarService Instance => _instance ?? (_instance = new StatusbarService());

        private readonly List<StatusBarItem> _items = new List<StatusBarItem>();
        public event Action Changed;

        public void AddItem(StatusBarItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            _items.RemoveAll(x => x.Id == item.Id);
            _items.Add(item);
            _items.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            Changed?.Invoke();
        }

        public void RemoveItem(string id)
        {
            _items.RemoveAll(x => x.Id == id);
            Changed?.Invoke();
        }

        public List<StatusBarItem> GetItems(StatusBarAlignment alignment)
        {
            return _items.Where(x => x.IsVisible && x.Alignment == alignment).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  33. Progress 进度指示 — 参考: src/vs/platform/progress/
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE ProgressIndicator
    public sealed class ProgressIndicator
    {
        private readonly ProgressBar _bar;
        private readonly TextBlock _label;
        private readonly Window _window;

        public static ProgressIndicator Show(string title)
        {
            var win = new Window
            {
                Title = title,
                Width = 400,
                Height = 120,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };
            IdeTheme.Apply(win);

            var panel = new StackPanel { Margin = new Thickness(16) };
            var label = new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Fore(label);
            panel.Children.Add(label);

            var bar = new ProgressBar { Height = 20, Minimum = 0, Maximum = 100, Value = 0 };
            IdeTheme.Bind(bar, ProgressBar.ForegroundProperty, IdeTheme.AccentKey);
            panel.Children.Add(bar);

            win.Content = panel;
            win.Show();

            return new ProgressIndicator(win, bar, label);
        }

        private ProgressIndicator(Window window, ProgressBar bar, TextBlock label)
        {
            _window = window;
            _bar = bar;
            _label = label;
        }

        public void Report(double percent, string message = null)
        {
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                _bar.Value = Math.Min(100, Math.Max(0, percent));
                if (message != null) _label.Text = message;
            }));
        }

        public void Done(string message = "完成")
        {
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                _bar.Value = 100;
                _label.Text = message;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                timer.Tick += (s, e) => { timer.Stop(); _window.Close(); };
                timer.Start();
            }));
        }

        public void Close()
        {
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() => _window.Close()));
        }
    }
#endif // ProgressIndicator

    // ════════════════════════════════════════════════════════════════════
    //  34. Comment Thread 代码评论 — 参考: src/vs/workbench/contrib/comments/
    // ════════════════════════════════════════════════════════════════════

    public sealed class CodeComment
    {
        public int Line { get; set; }
        public string Author { get; set; }
        public string Body { get; set; }
        public DateTime Timestamp { get; set; }
    }

#if false // DUPLICATE CommentThread
    public sealed class CommentThread
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public List<CodeComment> Comments { get; } = new List<CodeComment>();
    }
#endif // CommentThread

#if false // DUPLICATE CommentService
    public sealed class CommentService
    {
        private static CommentService _instance;
        public static CommentService Instance => _instance ?? (_instance = new CommentService());

        private readonly Dictionary<string, List<CommentThread>> _threads =
            new Dictionary<string, List<CommentThread>>(StringComparer.OrdinalIgnoreCase);

        public void AddComment(string filePath, int line, string author, string body)
        {
            if (!_threads.TryGetValue(filePath, out var list))
            {
                list = new List<CommentThread>();
                _threads[filePath] = list;
            }

            var thread = list.FirstOrDefault(t => t.Line == line);
            if (thread == null)
            {
                thread = new CommentThread { FilePath = filePath, Line = line };
                list.Add(thread);
            }

            thread.Comments.Add(new CodeComment
            {
                Line = line,
                Author = author,
                Body = body,
                Timestamp = DateTime.Now
            });
        }

        public List<CommentThread> GetThreads(string filePath)
        {
            _threads.TryGetValue(filePath, out var list);
            return list ?? new List<CommentThread>();
        }
    }
#endif // CommentService

    // ════════════════════════════════════════════════════════════════════
    //  35. Snippet 管理 UI — 参考: src/vs/workbench/contrib/snippets/
    // ════════════════════════════════════════════════════════════════════

    public sealed class SnippetManagerWindow : Window
    {
        private ListBox _snippetList;
        private TextBox _prefixBox;
        private TextBox _descriptionBox;
        private TextBox _bodyBox;
        private TextBox _scopeBox;

        public SnippetManagerWindow()
        {
            Title = "代码片段管理";
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            LoadSnippets();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var addBtn = new Button { Content = "+ 新建", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            addBtn.Click += (s, e) => AddNew();
            bar.Children.Add(addBtn);

            var deleteBtn = new Button { Content = "x 删除", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            deleteBtn.Click += (s, e) => DeleteSelected();
            bar.Children.Add(deleteBtn);

            var saveBtn = new Button { Content = "保存", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            saveBtn.Click += (s, e) => SaveSelected();
            bar.Children.Add(saveBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _snippetList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_snippetList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _snippetList.SelectionChanged += (s, e) => ShowSelected();
            Grid.SetColumn(_snippetList, 0);
            grid.Children.Add(_snippetList);

            var editPanel = new StackPanel { Margin = new Thickness(8) };

            editPanel.Children.Add(new TextBlock { Text = "前缀", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _prefixBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_prefixBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_prefixBox);

            editPanel.Children.Add(new TextBlock { Text = "描述", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _descriptionBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_descriptionBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_descriptionBox);

            editPanel.Children.Add(new TextBlock { Text = "语言范围 (逗号分隔，空=全部)", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _scopeBox = new TextBox { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Bind(_scopeBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_scopeBox);

            editPanel.Children.Add(new TextBlock { Text = "片段体 ($1/$2 Tab Stop, $0 终点)", FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
            _bodyBox = new TextBox
            {
                FontSize = 12,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                Height = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            IdeTheme.Bind(_bodyBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            editPanel.Children.Add(_bodyBox);

            Grid.SetColumn(editPanel, 1);
            grid.Children.Add(editPanel);

            root.Children.Add(grid);
            Content = root;
        }

        private void LoadSnippets()
        {
            _snippetList.Items.Clear();
            foreach (var s in SnippetController.BuiltInSnippets)
                _snippetList.Items.Add(s.Prefix + " - " + s.Description);
        }

        private void ShowSelected()
        {
            int idx = _snippetList.SelectedIndex;
            if (idx < 0 || idx >= SnippetController.BuiltInSnippets.Count) return;
            var s = SnippetController.BuiltInSnippets[idx];
            _prefixBox.Text = s.Prefix;
            _descriptionBox.Text = s.Description;
            _scopeBox.Text = s.Scope ?? "";
            _bodyBox.Text = s.Body;
        }

        private void AddNew()
        {
            _prefixBox.Text = "";
            _descriptionBox.Text = "";
            _scopeBox.Text = "";
            _bodyBox.Text = "";
            _prefixBox.Focus();
        }

        private void DeleteSelected()
        {
            int idx = _snippetList.SelectedIndex;
            if (idx < 0 || idx >= SnippetController.BuiltInSnippets.Count) return;
            SnippetController.BuiltInSnippets.RemoveAt(idx);
            LoadSnippets();
        }

        private void SaveSelected()
        {
            if (string.IsNullOrEmpty(_prefixBox.Text)) return;
            var snippet = new SnippetDefinition
            {
                Prefix = _prefixBox.Text,
                Description = _descriptionBox.Text,
                Scope = _scopeBox.Text,
                Body = _bodyBox.Text
            };

            int idx = _snippetList.SelectedIndex;
            if (idx >= 0 && idx < SnippetController.BuiltInSnippets.Count)
                SnippetController.BuiltInSnippets[idx] = snippet;
            else
                SnippetController.BuiltInSnippets.Add(snippet);

            LoadSnippets();
            NotificationService.Instance.Info("代码片段已保存");
        }
    }
}
