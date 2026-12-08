using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Features
{
    /// <summary>
    /// 源代码管理面板（Git）。
    ///
    /// 布局参照 VS Code 的 SCM 面板：左边变更清单（暂存/未暂存分组），右边差异预览，
    /// 顶部是分支 + 提交框。不做"全功能 Git 客户端"—— 目标是把 90% 的日常动作
    /// （看一眼改了什么 → 暂存 → 提交 → 切分支）留在 IDE 里，不用来回切窗口。
    /// </summary>
    public sealed class GitWindow : Window
    {
        private readonly string _root;
        private readonly ListBox _changes;
        private readonly TextBox _diff;
        private readonly TextBox _message;
        private readonly TextBlock _branch;
        private readonly TextBlock _status;
        private readonly ComboBox _branches;
        private readonly TextBox _log;

        private List<GitFileChange> _items = new List<GitFileChange>();

        public GitWindow(string path)
        {
            string start = string.IsNullOrEmpty(path) ? Ai.IdeToolRegistry.WorkspaceRoot : path;
            _root = GitService.FindRepository(start);

            Title = "源代码管理 (Git)" + (_root != null ? " — " + Path.GetFileName(_root) : string.Empty);
            Width = 1080;
            Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            Grid root = new Grid { Margin = new Thickness(8, 8, 8, 10) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 分支栏
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 提交区
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // 状态栏

            // ---------- 分支栏 ----------
            Border branchBar = new Border
            {
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            IdeTheme.Section(branchBar);
            Grid branchGrid = new Grid();
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            branchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock branchLabel = new TextBlock
            {
                Text = "分支",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            IdeTheme.Fore(branchLabel);
            branchGrid.Children.Add(branchLabel);

            _branch = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_branch, 1);
            branchGrid.Children.Add(_branch);

            _branches = new ComboBox { Width = 180, Height = 26, Margin = new Thickness(8, 0, 8, 0) };
            Grid.SetColumn(_branches, 2);
            branchGrid.Children.Add(_branches);

            Button switchButton = SmallButton("切换");
            switchButton.Click += (s, e) => SwitchBranch();
            Grid.SetColumn(switchButton, 3);
            branchGrid.Children.Add(switchButton);

            Button refreshButton = SmallButton("刷新");
            refreshButton.Click += (s, e) => Reload();
            Grid.SetColumn(refreshButton, 4);
            branchGrid.Children.Add(refreshButton);

            Button pullButton = SmallButton("拉取");
            pullButton.Click += (s, e) => RunSync("pull");
            Grid.SetColumn(pullButton, 5);
            pullButton.Margin = new Thickness(6, 0, 0, 0);
            branchGrid.Children.Add(pullButton);

            branchBar.Child = branchGrid;
            Grid.SetRow(branchBar, 0);
            root.Children.Add(branchBar);

            // ---------- 主体：变更 + 差异 ----------
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Pixel) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock changeHeader = new TextBlock
            {
                Text = "变更",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 0, 0, 4)
            };
            Grid.SetRow(changeHeader, 0);
            left.Children.Add(changeHeader);

            _changes = new ListBox
            {
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                FontSize = 12
            };
            IdeTheme.List(_changes);
            _changes.SelectionChanged += (s, e) => ShowSelectedDiff();
            Grid.SetRow(_changes, 1);
            left.Children.Add(_changes);

            WrapPanel changeButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            changeButtons.Children.Add(button("暂存选中", () => StageSelected(true)));
            changeButtons.Children.Add(button("取消暂存", () => StageSelected(false)));
            changeButtons.Children.Add(button("暂存全部", () => StageAll()));
            changeButtons.Children.Add(button("丢弃改动", DiscardSelected));
            Grid.SetRow(changeButtons, 2);
            left.Children.Add(changeButtons);

            Grid.SetColumn(left, 0);
            body.Children.Add(left);

            GridSplitter splitter = new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            body.Children.Add(splitter);

            Grid right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock diffHeader = new TextBlock
            {
                Text = "差异",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(6, 0, 0, 4)
            };
            Grid.SetRow(diffHeader, 0);
            right.Children.Add(diffHeader);

            _diff = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                FontSize = 12,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Margin = new Thickness(6, 0, 0, 0)
            };
            IdeTheme.Input(_diff);
            Grid.SetRow(_diff, 1);
            right.Children.Add(_diff);

            _log = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                FontSize = 11,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Margin = new Thickness(6, 6, 0, 0)
            };
            IdeTheme.List(_log);
            Grid.SetRow(_log, 2);
            right.Children.Add(_log);

            WrapPanel rightButtons = new WrapPanel { Margin = new Thickness(6, 6, 0, 0) };
            rightButtons.Children.Add(button("当前文件历史", OpenFileHistory));
            rightButtons.Children.Add(button("逐行责问", OpenBlame));
            rightButtons.Children.Add(button("复制差异", () =>
            {
                try { Clipboard.SetText(_diff.Text ?? string.Empty); } catch { }
            }));
            Grid.SetRow(rightButtons, 3);
            right.Children.Add(rightButtons);

            Grid.SetColumn(right, 2);
            body.Children.Add(right);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            // ---------- 提交区 ----------
            Grid commitArea = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            commitArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            commitArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            commitArea.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _message = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 60,
                MaxHeight = 120,
                Padding = new Thickness(6),
                FontFamily = new FontFamily("Consolas, Microsoft YaHei"),
                FontSize = 12,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(_message);
            // 空提交框是一大块白，看着像坏了；叠一层提示文字，有输入就隐藏。
            TextBlock hint = new TextBlock
            {
                Text = "提交信息：第一行是标题，空一行后写正文",
                Margin = new Thickness(10, 9, 10, 0),
                IsHitTestVisible = false,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.ForeDim(hint);
            _message.TextChanged += (s, e) =>
            {
                hint.Visibility = string.IsNullOrEmpty(_message.Text) ? Visibility.Visible : Visibility.Collapsed;
            };

            Grid messageHost = new Grid();
            messageHost.Children.Add(_message);
            messageHost.Children.Add(hint);
            commitArea.Children.Add(messageHost);
            Grid.SetColumn(messageHost, 0);

            StackPanel commitButtons = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            Button commitButton = new Button
            {
                Content = "提交",
                Width = 96,
                Height = 32,
                Margin = new Thickness(0, 0, 0, 6),
                ToolTip = "提交暂存区的改动（只是暂存过的）"
            };
            commitButton.Click += (s, e) => Commit(false);
            commitButtons.Children.Add(commitButton);
            Button commitAllButton = new Button
            {
                Content = "全部提交",
                Width = 96,
                Height = 26,
                ToolTip = "相当于 git commit -a：跳过暂存，把所有已跟踪文件的改动一起提交"
            };
            commitAllButton.Click += (s, e) => Commit(true);
            commitButtons.Children.Add(commitAllButton);
            Grid.SetColumn(commitButtons, 1);
            commitArea.Children.Add(commitButtons);

            Grid.SetRow(commitArea, 2);
            root.Children.Add(commitArea);

            // ---------- 状态栏 ----------
            _status = new TextBlock
            {
                Margin = new Thickness(2, 6, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            IdeTheme.ForeDim(_status);
            Grid.SetRow(_status, 3);
            root.Children.Add(_status);

            Content = root;
            Loaded += (s, e) => Reload();
        }

        /// <summary>自测用的界面状态摘要（--gitshot 写日志时用）。</summary>
        public string DumpUiState()
        {
            return "repo=" + (_root ?? "(不是仓库)")
                + " branch=" + (_branch.Text ?? string.Empty)
                + " changes=" + _items.Count
                + " diffChars=" + (_diff.Text ?? string.Empty).Length
                + " branches=" + _branches.Items.Count
                + " logChars=" + (_log.Text ?? string.Empty).Length;
        }

        // ------------------------------------------------------------------
        // 数据加载
        // ------------------------------------------------------------------

        public void Reload()
        {
            if (_root == null)
            {
                _status.Text = "当前目录不是 git 仓库。可以在这个目录执行 git init，或用「Git > 源代码管理面板」选择别的仓库。";
                _changes.Items.Clear();
                _diff.Text = string.Empty;
                _branch.Text = "(不是仓库)";
                return;
            }
            if (!GitService.Available)
            {
                _status.Text = "未找到 git.exe。安装 Git for Windows 后会立即生效（无需重启 IDE）。";
                return;
            }

            int ahead, behind;
            List<GitService.BranchInfo> branches = GitService.Branches(_root, out ahead, out behind);
            string current = GitService.CurrentBranch(_root);
            _branch.Text = current + (ahead > 0 || behind > 0
                ? "   领先 " + ahead + " / 落后 " + behind : string.Empty);

            string selected = _branches.SelectedItem as string;
            _branches.Items.Clear();
            foreach (GitService.BranchInfo branch in branches)
            {
                _branches.Items.Add(branch.Name);
            }
            if (selected != null && _branches.Items.Contains(selected))
            {
                _branches.SelectedItem = selected;
            }
            else if (_branches.Items.Contains(current))
            {
                _branches.SelectedItem = current;
            }

            _items = GitService.Status(_root);
            _changes.Items.Clear();
            int staged = 0;
            foreach (GitFileChange change in _items)
            {
                staged += change.IsStaged ? 1 : 0;
                // 用 ListBoxItem 而不是裸字符串：面板宽度有限，深目录（比如
                // .workbuddy/memory_bak_xxx/…）的路径必然被截断，
                // 挂个 ToolTip 让鼠标停上去能看到完整路径，不然连文件名都认不出来。
                _changes.Items.Add(new ListBoxItem
                {
                    Content = FormatChange(change),
                    ToolTip = change.DisplayPath
                });
            }
            _status.Text = _items.Count == 0
                ? "工作区干净，没有未提交的改动。"
                : (_items.Count + " 个变更（已暂存 " + staged + "）；双击某条看差异。");

            List<GitService.CommitInfo> commits = GitService.Log(_root, 8, null);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (GitService.CommitInfo commit in commits)
            {
                sb.Append(commit.Hash).Append("  ").Append(commit.Date).Append("  ").AppendLine(commit.Subject);
            }
            _log.Text = sb.Length == 0 ? "（还没有提交）" : sb.ToString();

            if (_changes.Items.Count > 0 && _changes.SelectedIndex < 0)
            {
                _changes.SelectedIndex = 0;
            }
        }

        private static string FormatChange(GitFileChange change)
        {
            // 用 ● 标出"已暂存"，和 VS Code 的观感一致；再给出状态码和中文类型
            string mark = change.IsStaged ? "●" : "○";
            string prefix = change.IsStaged ? "暂存  " : (change.IsUntracked ? "未跟踪" : "工作区");
            return mark + " " + prefix + "  [" + change.CodeText + "] " + change.KindText + "  " + change.DisplayPath;
        }

        private GitFileChange Selected()
        {
            int index = _changes.SelectedIndex;
            return index >= 0 && index < _items.Count ? _items[index] : null;
        }

        private void ShowSelectedDiff()
        {
            GitFileChange change = Selected();
            if (change == null || _root == null)
            {
                _diff.Text = string.Empty;
                return;
            }
            _diff.Text = GitService.Diff(_root, change.Path, change.IsStaged);
            _diff.ScrollToHome();
        }

        // ------------------------------------------------------------------
        // 动作
        // ------------------------------------------------------------------

        private void StageSelected(bool stage)
        {
            GitFileChange change = Selected();
            if (change == null)
            {
                _status.Text = "先选中一条变更。";
                return;
            }
            GitResult result = stage
                ? GitService.Stage(_root, new[] { change.Path }, false)
                : GitService.Unstage(_root, new[] { change.Path }, false);
            _status.Text = result.Ok ? (stage ? "已暂存 " : "已取消暂存 ") + change.Path : result.Combined;
            Reload();
        }

        private void StageAll()
        {
            GitResult result = GitService.Stage(_root, null, true);
            _status.Text = result.Ok ? "已暂存全部改动。" : result.Combined;
            Reload();
        }

        private void DiscardSelected()
        {
            GitFileChange change = Selected();
            if (change == null)
            {
                return;
            }
            MessageBoxResult confirm = MessageBox.Show(
                "丢弃 " + change.DisplayPath + " 的改动？\n\n这会执行 git checkout -- <文件>，未提交的修改会丢失。",
                "丢弃改动", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.OK)
            {
                return;
            }
            GitResult result = GitService.Exec("checkout -- " + "\"" + change.Path + "\"", _root);
            _status.Text = result.Ok ? "已丢弃 " + change.Path : result.Combined;
            Reload();
        }

        private void Commit(bool stageAll)
        {
            string message = _message.Text != null ? _message.Text.Trim() : string.Empty;
            if (message.Length == 0)
            {
                _status.Text = "提交信息不能为空。";
                _message.Focus();
                return;
            }
            GitResult result = GitService.Commit(_root, message, stageAll);
            if (result.Ok)
            {
                _message.Text = string.Empty;
                _status.Text = "已提交。";
                Reload();
            }
            else
            {
                _status.Text = result.Combined;
                // 常见情况：忘了暂存。提示一下比让人对着 "nothing added to commit" 发呆好
                if (result.Combined.IndexOf("nothing added", StringComparison.OrdinalIgnoreCase) >= 0
                    || result.Combined.IndexOf("no changes added", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _status.Text += "   → 试试「暂存全部」或「全部提交」。";
                }
            }
        }

        private void SwitchBranch()
        {
            string target = _branches.SelectedItem as string;
            if (string.IsNullOrEmpty(target) || target == GitService.CurrentBranch(_root))
            {
                return;
            }
            GitResult result = GitService.Checkout(_root, target, false);
            _status.Text = result.Ok ? "已切到 " + target : result.Combined;
            Reload();
        }

        private void RunSync(string action)
        {
            GitResult result = action == "push" ? GitService.Push(_root) : GitService.Pull(_root);
            _status.Text = result.Ok
                ? (action == "push" ? "已推送。" : "已拉取。") : result.Combined;
            Reload();
        }

        private void OpenFileHistory()
        {
            GitFileChange change = Selected();
            if (change == null)
            {
                _status.Text = "先选中一条变更。";
                return;
            }
            List<GitService.CommitInfo> commits = GitService.FileHistory(_root, change.Path, 50);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine("== " + change.Path + " 的历史 ==");
            foreach (GitService.CommitInfo commit in commits)
            {
                sb.Append(commit.Hash).Append("  ").Append(commit.Date).Append("  ")
                  .Append(commit.Author).Append("  ").AppendLine(commit.Subject);
            }
            if (commits.Count == 0)
            {
                sb.AppendLine("（没有历史，可能还没提交过）");
            }
            _log.Text = sb.ToString();
            _status.Text = "已列出 " + commits.Count + " 条历史。";
        }

        private void OpenBlame()
        {
            GitFileChange change = Selected();
            string path = change != null ? change.Path
                : (Ai.IdeToolRegistry.GetActiveFile != null ? Ai.IdeToolRegistry.GetActiveFile() : null);
            if (string.IsNullOrEmpty(path))
            {
                _status.Text = "选中一条变更，或先在编辑器里打开一个文件。";
                return;
            }
            string relative = Ai.IdeTools.RelPath(_root, path);
            _log.Text = GitService.Blame(_root, relative, 1, 80);
            _status.Text = "已列出 " + relative + " 前 80 行的 blame。";
        }

        // ------------------------------------------------------------------
        // 小部件
        // ------------------------------------------------------------------

        private static Button SmallButton(string text)
        {
            return new Button { Content = text, Height = 26, MinWidth = 64 };
        }

        private static Button button(string text, Action action)
        {
            Button b = new Button
            {
                Content = text,
                Height = 26,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(8, 0, 8, 0)
            };
            b.Click += (s, e) => action();
            return b;
        }
    }
}
