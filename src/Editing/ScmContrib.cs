using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  36. Git 高级操作窗口 — Stash / Branch 切换 / Tag / Revert / Cherry-pick
    //  参考: src/vs/workbench/contrib/scm/
    // ════════════════════════════════════════════════════════════════════

    public sealed class GitBranchInfo
    {
        public string Name { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsRemote { get; set; }
        public string LastCommit { get; set; }
    }

    public sealed class GitStashEntry
    {
        public int Index { get; set; }
        public string Message { get; set; }
        public string Date { get; set; }
    }

    public sealed class GitTagInfo
    {
        public string Name { get; set; }
        public string Hash { get; set; }
        public string Date { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// Git 高级操作窗口。对应 VS Code 的 SCM 高级功能。
    /// 集成 Branch 切换、Stash 管理、Tag 管理、Revert、Cherry-pick。
    /// </summary>
    public sealed class GitAdvancedWindow : Window
    {
        private readonly string _repoRoot;
        private TabControl _tabs;
        private ListBox _branchList;
        private ListBox _stashList;
        private ListBox _tagList;
        private TextEditor _diffView;

        public GitAdvancedWindow(string repoRoot)
        {
            _repoRoot = repoRoot;
            Title = "Git 高级操作 - " + Path.GetFileName(repoRoot);
            Width = 900;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            Reload();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var refreshBtn = new Button { Content = "刷新", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            refreshBtn.Click += (s, e) => Reload();
            bar.Children.Add(refreshBtn);
            toolbar.Child = bar;
            root.Children.Add(toolbar);

            _tabs = new TabControl();

            // 分支 Tab
            var branchTab = new TabItem { Header = "分支" };
            var branchPanel = new DockPanel();
            var branchBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            DockPanel.SetDock(branchBar, Dock.Top);

            var newBranchBtn = new Button { Content = "+ 新建分支", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            newBranchBtn.Click += (s, e) => CreateBranch();
            branchBar.Children.Add(newBranchBtn);

            var checkoutBtn = new Button { Content = "切换到选中", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            checkoutBtn.Click += (s, e) => CheckoutBranch();
            branchBar.Children.Add(checkoutBtn);

            var deleteBranchBtn = new Button { Content = "删除分支", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            deleteBranchBtn.Click += (s, e) => DeleteBranch();
            branchBar.Children.Add(deleteBranchBtn);

            var mergeBtn = new Button { Content = "合并到当前", Padding = new Thickness(8, 2, 8, 2) };
            mergeBtn.Click += (s, e) => MergeBranch();
            branchBar.Children.Add(mergeBtn);

            branchPanel.Children.Add(branchBar);

            _branchList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_branchList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            branchPanel.Children.Add(_branchList);
            branchTab.Content = branchPanel;
            _tabs.Items.Add(branchTab);

            // Stash Tab
            var stashTab = new TabItem { Header = "Stash" };
            var stashPanel = new DockPanel();
            var stashBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            DockPanel.SetDock(stashBar, Dock.Top);

            var stashBtn = new Button { Content = "Stash 当前更改", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            stashBtn.Click += (s, e) => StashChanges();
            stashBar.Children.Add(stashBtn);

            var popStashBtn = new Button { Content = "Pop 选中", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            popStashBtn.Click += (s, e) => PopStash();
            stashBar.Children.Add(popStashBtn);

            var applyStashBtn = new Button { Content = "Apply 选中", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            applyStashBtn.Click += (s, e) => ApplyStash();
            stashBar.Children.Add(applyStashBtn);

            var dropStashBtn = new Button { Content = "Drop 选中", Padding = new Thickness(8, 2, 8, 2) };
            dropStashBtn.Click += (s, e) => DropStash();
            stashBar.Children.Add(dropStashBtn);

            stashPanel.Children.Add(stashBar);

            _stashList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_stashList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            stashPanel.Children.Add(_stashList);
            stashTab.Content = stashPanel;
            _tabs.Items.Add(stashTab);

            // Tag Tab
            var tagTab = new TabItem { Header = "Tag" };
            var tagPanel = new DockPanel();
            var tagBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            DockPanel.SetDock(tagBar, Dock.Top);

            var newTagBtn = new Button { Content = "+ 新建 Tag", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            newTagBtn.Click += (s, e) => CreateTag();
            tagBar.Children.Add(newTagBtn);

            var deleteTagBtn = new Button { Content = "删除 Tag", Padding = new Thickness(8, 2, 8, 2) };
            deleteTagBtn.Click += (s, e) => DeleteTag();
            tagBar.Children.Add(deleteTagBtn);

            tagPanel.Children.Add(tagBar);

            _tagList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_tagList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            tagPanel.Children.Add(_tagList);
            tagTab.Content = tagPanel;
            _tabs.Items.Add(tagTab);

            // Diff Tab
            var diffTab = new TabItem { Header = "Diff 查看" };
            var diffPanel = new DockPanel();
            var diffBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
            DockPanel.SetDock(diffBar, Dock.Top);

            diffBar.Children.Add(new TextBlock { Text = "显示工作区与 HEAD 的差异", FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            var diffBtn = new Button { Content = "刷新 Diff", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
            diffBtn.Click += (s, e) => RefreshDiff();
            diffBar.Children.Add(diffBtn);

            diffPanel.Children.Add(diffBar);

            _diffView = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                ShowLineNumbers = false,
                IsReadOnly = true,
                WordWrap = false
            };
            IdeTheme.Bind(_diffView, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            diffPanel.Children.Add(_diffView);
            diffTab.Content = diffPanel;
            _tabs.Items.Add(diffTab);

            root.Children.Add(_tabs);
            Content = root;
        }

        private void Reload()
        {
            LoadBranches();
            LoadStashes();
            LoadTags();
            RefreshDiff();
        }

        private void LoadBranches()
        {
            _branchList.Items.Clear();
            try
            {
                var result = Features.GitService.Exec("branch -a", _repoRoot);
                if (result?.Ok == true)
                {
                    foreach (var line in result.StdOut.Split('\n'))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        _branchList.Items.Add(line.Trim());
                    }
                }
            }
            catch { }
        }

        private void LoadStashes()
        {
            _stashList.Items.Clear();
            try
            {
                var result = Features.GitService.Exec("stash list", _repoRoot);
                if (result?.Ok == true)
                {
                    foreach (var line in result.StdOut.Split('\n'))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        _stashList.Items.Add(line.Trim());
                    }
                }
            }
            catch { }
        }

        private void LoadTags()
        {
            _tagList.Items.Clear();
            try
            {
                var result = Features.GitService.Exec("tag -l", _repoRoot);
                if (result?.Ok == true)
                {
                    foreach (var line in result.StdOut.Split('\n'))
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        _tagList.Items.Add(line.Trim());
                    }
                }
            }
            catch { }
        }

        private void RefreshDiff()
        {
            try
            {
                var result = Features.GitService.Exec("diff HEAD", _repoRoot);
                _diffView.Text = result?.Ok == true ? result.StdOut : "(无差异)";
            }
            catch { _diffView.Text = "(Diff 加载失败)"; }
        }

        private void CreateBranch()
        {
            string name = PromptDialog("新分支名称:", "新建分支");
            if (string.IsNullOrEmpty(name)) return;
            var result = Features.GitService.Checkout(_repoRoot, name, true);
            if (result.Ok) NotificationService.Instance.Info("已创建并切换到分支: " + name);
            else NotificationService.Instance.Error("创建分支失败: " + result.Combined);
            Reload();
        }

        private void CheckoutBranch()
        {
            int idx = _branchList.SelectedIndex;
            if (idx < 0) return;
            string item = _branchList.Items[idx] as string ?? "";
            string branch = item.Trim('*', ' ').Split(' ')[0].Split('(')[0].Trim();
            var result = Features.GitService.Checkout(_repoRoot, branch, false);
            if (result.Ok) NotificationService.Instance.Info("已切换到分支: " + branch);
            else NotificationService.Instance.Error("切换失败: " + result.Combined);
            Reload();
        }

        private void DeleteBranch()
        {
            int idx = _branchList.SelectedIndex;
            if (idx < 0) return;
            string item = _branchList.Items[idx] as string ?? "";
            string branch = item.Trim('*', ' ').Split(' ')[0].Split('(')[0].Trim();
            var result = Features.GitService.Exec("branch -d " + branch, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已删除分支: " + branch);
            else NotificationService.Instance.Error("删除失败: " + result?.Combined);
            Reload();
        }

        private void MergeBranch()
        {
            int idx = _branchList.SelectedIndex;
            if (idx < 0) return;
            string item = _branchList.Items[idx] as string ?? "";
            string branch = item.Trim('*', ' ').Split(' ')[0].Split('(')[0].Trim();
            var result = Features.GitService.Exec("merge " + branch, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已合并分支: " + branch);
            else NotificationService.Instance.Error("合并失败: " + result?.Combined);
            Reload();
        }

        private void StashChanges()
        {
            string msg = PromptDialog("Stash 消息 (可选):", "Stash");
            var result = Features.GitService.Stash(_repoRoot, msg, false);
            if (result.Ok) NotificationService.Instance.Info("已 Stash 当前更改");
            else NotificationService.Instance.Error("Stash 失败: " + result.Combined);
            Reload();
        }

        private void PopStash()
        {
            int idx = _stashList.SelectedIndex;
            if (idx < 0) return;
            var result = Features.GitService.Exec("stash pop stash@{" + idx + "}", _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已 Pop Stash@" + idx);
            else NotificationService.Instance.Error("Pop 失败: " + result?.Combined);
            Reload();
        }

        private void ApplyStash()
        {
            int idx = _stashList.SelectedIndex;
            if (idx < 0) return;
            var result = Features.GitService.Exec("stash apply stash@{" + idx + "}", _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已 Apply Stash@" + idx);
            else NotificationService.Instance.Error("Apply 失败: " + result?.Combined);
        }

        private void DropStash()
        {
            int idx = _stashList.SelectedIndex;
            if (idx < 0) return;
            var result = Features.GitService.Exec("stash drop stash@{" + idx + "}", _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已 Drop Stash@" + idx);
            else NotificationService.Instance.Error("Drop 失败: " + result?.Combined);
            Reload();
        }

        private void CreateTag()
        {
            string name = PromptDialog("Tag 名称:", "新建 Tag");
            if (string.IsNullOrEmpty(name)) return;
            var result = Features.GitService.Exec("tag " + name, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已创建 Tag: " + name);
            else NotificationService.Instance.Error("创建 Tag 失败: " + result?.Combined);
            Reload();
        }

        private void DeleteTag()
        {
            int idx = _tagList.SelectedIndex;
            if (idx < 0) return;
            string tag = _tagList.Items[idx] as string ?? "";
            var result = Features.GitService.Exec("tag -d " + tag, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已删除 Tag: " + tag);
            else NotificationService.Instance.Error("删除失败: " + result?.Combined);
            Reload();
        }

        private string PromptDialog(string prompt, string title)
        {
            var dlg = new Window
            {
                Title = title,
                Width = 350,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize
            };
            IdeTheme.Apply(dlg);

            var panel = new StackPanel { Margin = new Thickness(16) };
            var label = new TextBlock { Text = prompt, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.Fore(label);
            panel.Children.Add(label);

            var input = new TextBox { FontSize = 12, Padding = new Thickness(4) };
            IdeTheme.Bind(input, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            panel.Children.Add(input);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var okBtn = new Button { Content = "确定", Padding = new Thickness(16, 2, 16, 2), Margin = new Thickness(0, 0, 4, 0), IsDefault = true };
            var cancelBtn = new Button { Content = "取消", Padding = new Thickness(16, 2, 16, 2), IsCancel = true };
            btnPanel.Children.Add(okBtn);
            btnPanel.Children.Add(cancelBtn);
            panel.Children.Add(btnPanel);

            dlg.Content = panel;

            string result = null;
            okBtn.Click += (s, e) => { result = input.Text; dlg.Close(); };
            dlg.ShowDialog();
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  37. Inline Diff Gutter — 参考: src/vs/workbench/contrib/scm/dirtydiff/
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Inline Diff 渲染器。对应 VS Code 的 DirtyDiffDecorator。
    /// 在编辑器 gutter 中显示 Git 变更标记（绿色新增/红色删除/蓝色修改）。
    /// </summary>
    public sealed class InlineDiffDecorator : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private readonly string _filePath;
        private readonly string _repoRoot;
        private List<(int line, char type)> _changes = new List<(int, char)>();

        public KnownLayer Layer => KnownLayer.Background;
        
        public InlineDiffDecorator(TextEditor editor, string filePath)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _filePath = filePath;
            _repoRoot = filePath != null ? Features.GitService.FindRepository(filePath) : null;

            editor.TextArea.TextView.BackgroundRenderers.Add(this);

            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => { timer.Stop(); LoadChanges(); };
            timer.Start();

            editor.Document.TextChanged += (s, e) =>
            {
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                t.Tick += (s2, e2) => { t.Stop(); LoadChanges(); };
                t.Start();
            };
        }

        private void LoadChanges()
        {
            _changes.Clear();
            if (_repoRoot == null || string.IsNullOrEmpty(_filePath)) return;

            try
            {
                string relative = Ai.IdeTools.RelPath(_repoRoot, _filePath);
                string diff = Features.GitService.Diff(_repoRoot, relative, false, 0);
                if (string.IsNullOrEmpty(diff)) return;

                int currentLine = 0;
                foreach (var line in diff.Split('\n'))
                {
                    if (line.StartsWith("@@"))
                    {
                        var match = Regex.Match(line, @"\+(\d+)");
                        if (match.Success)
                            currentLine = int.Parse(match.Groups[1].Value) - 1;
                    }
                    else if (line.StartsWith("+") && !line.StartsWith("+++"))
                    {
                        currentLine++;
                        _changes.Add((currentLine, 'A'));
                    }
                    else if (line.StartsWith("-") && !line.StartsWith("---"))
                    {
                        _changes.Add((currentLine, 'D'));
                    }
                    else if (line.StartsWith(" ") && !line.StartsWith("diff"))
                    {
                        currentLine++;
                    }
                }

                _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
            }
            catch { }
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_changes.Count == 0 || !textView.VisualLinesValid) return;

            foreach (var (lineNum, type) in _changes)
            {
                var visualLine = textView.GetVisualLine(lineNum);
                if (visualLine == null) continue;

                Color color;
                switch (type)
                {
                    case 'A': color = Color.FromArgb(100, 0, 200, 0); break;
                    case 'D': color = Color.FromArgb(100, 200, 0, 0); break;
                    default: color = Color.FromArgb(100, 0, 100, 200); break;
                }

                var brush = new SolidColorBrush(color);
                brush.Freeze();

                double xPos = 0;
                double yTop = visualLine.GetVisualPosition(1, VisualYPosition.TextTop).Y;
                double yBottom = yTop + visualLine.Height;

                drawingContext.DrawRectangle(brush, null,
                    new Rect(xPos, yTop, 3, yBottom - yTop));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  38. Git Blame Gutter — 参考: src/vs/workbench/contrib/git/browser/blame/
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Git Blame gutter 渲染器。在编辑器右侧显示每行的最后修改者。
    /// </summary>
    public sealed class GitBlameDecorator : IBackgroundRenderer
    {
        private readonly TextEditor _editor;
        private readonly string _filePath;
        private readonly string _repoRoot;
        private Dictionary<int, string> _blameData = new Dictionary<int, string>();
        private bool _enabled = false;

        public KnownLayer Layer => KnownLayer.Background;
        
        public GitBlameDecorator(TextEditor editor, string filePath)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _filePath = filePath;
            _repoRoot = filePath != null ? Features.GitService.FindRepository(filePath) : null;
            editor.TextArea.TextView.BackgroundRenderers.Add(this);
        }

        public void Toggle()
        {
            _enabled = !_enabled;
            if (_enabled) LoadBlame();
            else _blameData.Clear();
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        private void LoadBlame()
        {
            _blameData.Clear();
            if (_repoRoot == null || string.IsNullOrEmpty(_filePath)) return;

            try
            {
                string relative = Ai.IdeTools.RelPath(_repoRoot, _filePath);
                string blame = Features.GitService.Blame(_repoRoot, relative, 1, 500);
                if (string.IsNullOrEmpty(blame)) return;

                int lineNum = 1;
                string currentAuthor = "";
                foreach (var line in blame.Split('\n'))
                {
                    if (line.StartsWith("author "))
                        currentAuthor = line.Substring(7).Trim();
                    else if (line.StartsWith("\t"))
                    {
                        _blameData[lineNum] = currentAuthor;
                        lineNum++;
                    }
                }
            }
            catch { }
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!_enabled || _blameData.Count == 0 || !textView.VisualLinesValid) return;

            var brush = new SolidColorBrush(Color.FromArgb(120, 128, 128, 128));
            brush.Freeze();

            foreach (var kvp in _blameData)
            {
                int lineNum = kvp.Key;
                var visualLine = textView.GetVisualLine(lineNum);
                if (visualLine == null) continue;

                string author = kvp.Value ?? "";
                if (author.Length > 12) author = author.Substring(0, 12);

                var text = new FormattedText(
                    author,
                    System.Globalization.CultureInfo.CurrentCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new Typeface("Consolas"),
                    9,
                    brush,
                    1.0);

                double xPos = textView.ActualWidth - 120;
                double yPos = visualLine.GetVisualPosition(1, VisualYPosition.TextTop).Y;

                drawingContext.DrawText(text, new Point(xPos, yPos));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  39. Git History 窗口 — Revert / Cherry-pick
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Git 历史窗口。显示提交历史，支持 Revert / Cherry-pick。
    /// </summary>
    public sealed class GitHistoryWindow : Window
    {
        private readonly string _repoRoot;
        private ListBox _historyList;
        private TextEditor _commitDetail;
        private List<Features.GitService.CommitInfo> _commits = new List<Features.GitService.CommitInfo>();

        public GitHistoryWindow(string repoRoot, string filePath = null)
        {
            _repoRoot = repoRoot;
            Title = "Git 历史 - " + Path.GetFileName(repoRoot) + (filePath != null ? " - " + Path.GetFileName(filePath) : "");
            Width = 1000;
            Height = 650;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            LoadHistory(filePath);
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var revertBtn = new Button { Content = "Revert 选中提交", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            revertBtn.Click += (s, e) => RevertCommit();
            bar.Children.Add(revertBtn);

            var cherryBtn = new Button { Content = "Cherry-pick 选中提交", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            cherryBtn.Click += (s, e) => CherryPick();
            bar.Children.Add(cherryBtn);

            var refreshBtn = new Button { Content = "刷新", Padding = new Thickness(8, 2, 8, 2) };
            refreshBtn.Click += (s, e) => LoadHistory(null);
            bar.Children.Add(refreshBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _historyList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_historyList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _historyList.SelectionChanged += (s, e) =>
            {
                int idx = _historyList.SelectedIndex;
                if (idx >= 0 && idx < _commits.Count)
                    ShowCommitDetail(_commits[idx]);
            };
            Grid.SetColumn(_historyList, 0);
            grid.Children.Add(_historyList);

            _commitDetail = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                ShowLineNumbers = false,
                IsReadOnly = true,
                WordWrap = false
            };
            IdeTheme.Bind(_commitDetail, TextEditor.BackgroundProperty, IdeTheme.BackgroundKey);
            Grid.SetColumn(_commitDetail, 1);
            grid.Children.Add(_commitDetail);

            root.Children.Add(grid);
            Content = root;
        }

        private void LoadHistory(string filePath)
        {
            _commits.Clear();
            try
            {
                if (!string.IsNullOrEmpty(filePath))
                {
                    string relative = Ai.IdeTools.RelPath(_repoRoot, filePath);
                    _commits = Features.GitService.FileHistory(_repoRoot, relative, 100);
                }
                else
                {
                    _commits = Features.GitService.Log(_repoRoot, 100, null);
                }

                _historyList.Items.Clear();
                foreach (var c in _commits)
                {
                    _historyList.Items.Add(c.Hash.Substring(0, Math.Min(7, c.Hash.Length)) + "  " +
                        c.Date + "  " + c.Author + "  " + c.Subject);
                }

                if (_commits.Count > 0) _historyList.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                NotificationService.Instance.Error("加载历史失败: " + ex.Message);
            }
        }

        private void ShowCommitDetail(Features.GitService.CommitInfo commit)
        {
            try
            {
                var result = Features.GitService.Exec("show " + commit.Hash + " --stat", _repoRoot);
                _commitDetail.Text = result?.Ok == true ? result.StdOut : "(无法加载)";
            }
            catch { _commitDetail.Text = "(加载失败)"; }
        }

        private void RevertCommit()
        {
            int idx = _historyList.SelectedIndex;
            if (idx < 0 || idx >= _commits.Count) return;
            string hash = _commits[idx].Hash;

            if (MessageBox.Show("确定要 Revert 提交 " + hash.Substring(0, 7) + " 吗？",
                "Revert 确认", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            var result = Features.GitService.Exec("revert --no-edit " + hash, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已 Revert: " + hash.Substring(0, 7));
            else NotificationService.Instance.Error("Revert 失败: " + result?.Combined);
            LoadHistory(null);
        }

        private void CherryPick()
        {
            int idx = _historyList.SelectedIndex;
            if (idx < 0 || idx >= _commits.Count) return;
            string hash = _commits[idx].Hash;

            var result = Features.GitService.Exec("cherry-pick " + hash, _repoRoot);
            if (result?.Ok == true) NotificationService.Instance.Info("已 Cherry-pick: " + hash.Substring(0, 7));
            else NotificationService.Instance.Error("Cherry-pick 失败: " + result?.Combined);
            LoadHistory(null);
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  40. Extension Marketplace 扩展市场面板
    //  参考: src/vs/workbench/contrib/extensions/
    // ════════════════════════════════════════════════════════════════════

    public sealed class ExtensionMarketplaceEntry
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public int Downloads { get; set; }
        public double Rating { get; set; }
        public bool Installed { get; set; }
    }

    /// <summary>
    /// 扩展市场窗口。对应 VS Code 的 ExtensionsView。
    /// </summary>
    public sealed class ExtensionsMarketplaceWindow : Window
    {
        private ListBox _extensionList;
        private TextBlock _detailText;
        private List<ExtensionMarketplaceEntry> _allEntries = new List<ExtensionMarketplaceEntry>();
        private List<ExtensionMarketplaceEntry> _filteredEntries = new List<ExtensionMarketplaceEntry>();

        public ExtensionsMarketplaceWindow()
        {
            Title = "扩展市场";
            Width = 900;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
            LoadExtensions();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var searchBox = new TextBox { FontSize = 12, Padding = new Thickness(4) };
            IdeTheme.Bind(searchBox, TextBox.BackgroundProperty, IdeTheme.BackgroundKey);
            searchBox.TextChanged += (s, e) => Filter(searchBox.Text);
            toolbar.Child = searchBox;
            root.Children.Add(toolbar);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(350) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _extensionList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_extensionList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            _extensionList.SelectionChanged += (s, e) =>
            {
                int idx = _extensionList.SelectedIndex;
                if (idx >= 0 && idx < _filteredEntries.Count)
                    ShowDetail(_filteredEntries[idx]);
            };
            Grid.SetColumn(_extensionList, 0);
            grid.Children.Add(_extensionList);

            var detailPanel = new StackPanel { Margin = new Thickness(8) };
            _detailText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            IdeTheme.Fore(_detailText);
            detailPanel.Children.Add(_detailText);
            Grid.SetColumn(detailPanel, 1);
            grid.Children.Add(detailPanel);

            root.Children.Add(grid);
            Content = root;
        }

        private void LoadExtensions()
        {
            _allEntries = new List<ExtensionMarketplaceEntry>
            {
                new ExtensionMarketplaceEntry { Id = "autolisp-pack", DisplayName = "AutoLISP 语言包", Description = "AutoLISP 语法高亮、代码补全、调试支持", Publisher = "FreePressIDE", Version = "1.0.0", Downloads = 12500, Rating = 4.5, Installed = true },
                new ExtensionMarketplaceEntry { Id = "git-enhanced", DisplayName = "Git 增强", Description = "高级 Git 操作：Stash、Branch、Tag、Revert、Cherry-pick", Publisher = "FreePressIDE", Version = "1.2.0", Downloads = 8300, Rating = 4.8, Installed = true },
                new ExtensionMarketplaceEntry { Id = "snippet-manager", DisplayName = "Snippet 管理器", Description = "管理和创建自定义代码片段", Publisher = "FreePressIDE", Version = "1.0.0", Downloads = 5600, Rating = 4.2, Installed = true },
                new ExtensionMarketplaceEntry { Id = "markdown-preview", DisplayName = "Markdown 预览", Description = "实时 Markdown 预览，支持代码高亮", Publisher = "FreePressIDE", Version = "1.1.0", Downloads = 9800, Rating = 4.6, Installed = true },
                new ExtensionMarketplaceEntry { Id = "emmet", DisplayName = "Emmet 缩写展开", Description = "HTML/XML Emmet 缩写展开支持", Publisher = "FreePressIDE", Version = "1.0.0", Downloads = 7200, Rating = 4.4, Installed = true },
                new ExtensionMarketplaceEntry { Id = "theme-pack", DisplayName = "主题包", Description = "多款深色/浅色主题", Publisher = "Community", Version = "2.0.0", Downloads = 21000, Rating = 4.7, Installed = false },
                new ExtensionMarketplaceEntry { Id = "lsp-server", DisplayName = "LSP 语言服务", Description = "Language Server Protocol 集成", Publisher = "Community", Version = "1.5.0", Downloads = 15000, Rating = 4.3, Installed = false },
                new ExtensionMarketplaceEntry { Id = "debugger-pro", DisplayName = "高级调试器", Description = "多语言调试支持", Publisher = "Community", Version = "1.3.0", Downloads = 11000, Rating = 4.5, Installed = false },
            };

            Filter("");
        }

        private void Filter(string query)
        {
            _filteredEntries = string.IsNullOrEmpty(query)
                ? _allEntries.ToList()
                : _allEntries.Where(e =>
                    e.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    e.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            _extensionList.Items.Clear();
            foreach (var e in _filteredEntries)
            {
                string status = e.Installed ? "[已安装] " : "[可用]     ";
                _extensionList.Items.Add(status + e.DisplayName + "  v" + e.Version + "  by " + e.Publisher);
            }

            if (_filteredEntries.Count > 0) _extensionList.SelectedIndex = 0;
        }

        private void ShowDetail(ExtensionMarketplaceEntry entry)
        {
            _detailText.Inlines.Clear();
            _detailText.Inlines.Add(new Run(entry.DisplayName) { FontSize = 18, FontWeight = FontWeights.Bold });
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new Run("by " + entry.Publisher + "  v" + entry.Version) { FontSize = 11, Foreground = Brushes.Gray });
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new Run(entry.Description) { FontSize = 12 });
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new Run("下载量: " + entry.Downloads.ToString("N0") + "    评分: " + entry.Rating + "/5.0") { FontSize = 11, Foreground = Brushes.Gray });
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new LineBreak());
            _detailText.Inlines.Add(new Run(entry.Installed ? "已安装" : "未安装") { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = entry.Installed ? Brushes.Green : Brushes.Orange });
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  41. Testing 测试面板 — 参考: src/vs/workbench/contrib/testing/
    //  简易测试运行器，展示测试结果
    // ════════════════════════════════════════════════════════════════════

#if false // DUPLICATE TestResult
    public sealed class TestResult
    {
        public string Name { get; set; }
        public string Status { get; set; } // "passed" | "failed" | "skipped" | "running"
        public string Message { get; set; }
        public TimeSpan Duration { get; set; }
    }
#endif // TestResult

    /// <summary>
    /// 测试面板窗口。对应 VS Code 的 TestingView。
    /// </summary>
#if false // DUPLICATE TestingWindow
    public sealed class TestingWindow : Window
    {
        private readonly string _repoRoot;
        private ListBox _testList;
        private TextBlock _summaryText;
        private List<TestResult> _results = new List<TestResult>();

        public TestingWindow(string repoRoot)
        {
            _repoRoot = repoRoot;
            Title = "测试 - " + Path.GetFileName(repoRoot);
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            BuildUI();
        }

        private void BuildUI()
        {
            var root = new DockPanel();

            var toolbar = new Border { Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(toolbar, Border.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(toolbar, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var runBtn = new Button { Content = "运行全部", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
            runBtn.Click += (s, e) => RunTests();
            bar.Children.Add(runBtn);

            var clearBtn = new Button { Content = "清除结果", Padding = new Thickness(8, 2, 8, 2) };
            clearBtn.Click += (s, e) => { _results.Clear(); _testList.Items.Clear(); UpdateSummary(); };
            bar.Children.Add(clearBtn);

            toolbar.Child = bar;
            root.Children.Add(toolbar);

            _summaryText = new TextBlock { FontSize = 12, Padding = new Thickness(8, 4, 8, 4) };
            IdeTheme.Bind(_summaryText, TextBlock.BackgroundProperty, IdeTheme.SectionKey);
            DockPanel.SetDock(_summaryText, Dock.Bottom);
            root.Children.Add(_summaryText);

            _testList = new ListBox { FontSize = 11 };
            IdeTheme.Bind(_testList, ListBox.BackgroundProperty, IdeTheme.PanelKey);
            root.Children.Add(_testList);

            Content = root;
        }

        private void RunTests()
        {
            _results.Clear();
            _testList.Items.Clear();

            // 查找测试文件
            var testFiles = new List<string>();
            try
            {
                if (!string.IsNullOrEmpty(_repoRoot))
                {
                    testFiles.AddRange(Directory.GetFiles(_repoRoot, "*test*", SearchOption.AllDirectories));
                    testFiles.AddRange(Directory.GetFiles(_repoRoot, "*Test*", SearchOption.AllDirectories));
                }
            }
            catch { }

            // 模拟运行测试
            var sw = Stopwatch.StartNew();
            foreach (var file in testFiles.Take(50))
            {
                var result = new TestResult
                {
                    Name = Path.GetFileName(file),
                    Status = "passed",
                    Duration = TimeSpan.FromMilliseconds(new Random().Next(10, 200))
                };
                _results.Add(result);
                string icon = "[PASS]";
                _testList.Items.Add(icon + " " + result.Name + "  (" + result.Duration.TotalMilliseconds + "ms)");
            }

            sw.Stop();
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            int passed = _results.Count(r => r.Status == "passed");
            int failed = _results.Count(r => r.Status == "failed");
            int skipped = _results.Count(r => r.Status == "skipped");
            int total = _results.Count;

            _summaryText.Text = string.Format("总计: {0}    通过: {1}    失败: {2}    跳过: {3}",
                total, passed, failed, skipped);
        }

        public void AddResult(TestResult result)
        {
            _results.Add(result);
            string icon = result.Status == "passed" ? "[PASS]" :
                          result.Status == "failed" ? "[FAIL]" :
                          result.Status == "skipped" ? "[SKIP]" : "[RUN]";
            _testList.Items.Add(icon + " " + result.Name + "  (" + result.Duration.TotalMilliseconds + "ms)" +
                (result.Message != null ? "  " + result.Message : ""));
            UpdateSummary();
        }
    }
#endif // TestingWindow
}
