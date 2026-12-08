using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/quickinput/common/quickAccess.ts
    //  和 src/vs/workbench/browser/parts/quickaccess/quickAccess.ts
    //
    //  VS Code 的 QuickAccess 是命令面板(Ctrl+Shift+P)、快速打开(Ctrl+P)、
    //  转到行(Ctrl+G)的统一框架：
    //    - 一个输入框 + 结果列表
    //    - 不同的 QuickAccessProvider 提供不同类型的结果
    //    - 输入前缀决定用哪个 Provider（">" = 命令，"@" = 符号，":" = 转到行）
    //
    //  本实现把现有的命令面板和快速打开统一到 QuickAccess 框架：
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// QuickAccess 结果项。对应 VS Code 的 IQuickPickItem。
    /// </summary>
    public sealed class QuickAccessItem
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public string Detail { get; set; }
        public string Icon { get; set; }
        public object Data { get; set; }
        public int Score { get; set; }
    }

    /// <summary>
    /// QuickAccess Provider 接口。对应 VS Code 的 IQuickAccessProvider。
    /// </summary>
    public interface IQuickAccessProvider
    {
        /// <summary>前缀（如 ">"、"@"、":"、"#"）。null 或空字符串表示默认。</summary>
        string Prefix { get; }

        /// <summary>提供者名称。</summary>
        string Name { get; }

        /// <summary>根据用户输入获取结果。</summary>
        IEnumerable<QuickAccessItem> GetItems(string query);
    }

    /// <summary>
    /// QuickAccess 注册表。对应 VS Code 的 QuickAccessRegistry。
    /// </summary>
    public sealed class QuickAccessRegistry
    {
        private static readonly QuickAccessRegistry _instance = new QuickAccessRegistry();
        public static QuickAccessRegistry Instance => _instance;

        private readonly List<IQuickAccessProvider> _providers = new List<IQuickAccessProvider>();

        /// <summary>注册 Provider。</summary>
        public void RegisterProvider(IQuickAccessProvider provider)
        {
            if (provider == null) return;
            _providers.Add(provider);
            // 按前缀长度降序排序（长前缀优先匹配）
            _providers.Sort((a, b) => (b.Prefix?.Length ?? 0).CompareTo(a.Prefix?.Length ?? 0));
        }

        /// <summary>根据输入查找匹配的 Provider。</summary>
        public IQuickAccessProvider GetProvider(string input)
        {
            if (string.IsNullOrEmpty(input))
                return _providers.FirstOrDefault(p => string.IsNullOrEmpty(p.Prefix));

            foreach (var p in _providers)
            {
                if (!string.IsNullOrEmpty(p.Prefix) && input.StartsWith(p.Prefix, StringComparison.OrdinalIgnoreCase))
                    return p;
            }

            return _providers.FirstOrDefault(p => string.IsNullOrEmpty(p.Prefix));
        }

        /// <summary>获取结果。</summary>
        public IEnumerable<QuickAccessItem> GetItems(string input)
        {
            var provider = GetProvider(input);
            if (provider == null) return Enumerable.Empty<QuickAccessItem>();

            // 去掉前缀
            string query = input;
            if (!string.IsNullOrEmpty(provider.Prefix) && query.StartsWith(provider.Prefix, StringComparison.OrdinalIgnoreCase))
                query = query.Substring(provider.Prefix.Length).Trim();

            return provider.GetItems(query);
        }
    }

    /// <summary>
    /// 命令面板 QuickAccess Provider。">" 前缀触发。
    /// 对应 VS Code 的 CommandPaletteQuickAccessProvider。
    /// </summary>
    public sealed class CommandPaletteProvider : IQuickAccessProvider
    {
        public string Prefix => ">";
        public string Name => "命令";

        public IEnumerable<QuickAccessItem> GetItems(string query)
        {
            var items = new List<QuickAccessItem>();
            foreach (var cmd in Features.CommandRegistry.Instance.All)
            {
                if (!cmd.CanExecute) continue;

                int score = Features.CommandRegistry.Score(query, cmd.Title);
                if (score == 0 && !string.IsNullOrEmpty(query)) continue;

                items.Add(new QuickAccessItem
                {
                    Id = cmd.Id,
                    Label = cmd.Title,
                    Description = cmd.Category,
                    Detail = cmd.KeyHint,
                    Icon = "▶",
                    Data = cmd,
                    Score = score
                });
            }
            return items.OrderByDescending(i => i.Score).Take(50);
        }
    }

    /// <summary>
    /// 文件快速打开 Provider。无前缀或 "@" 前缀。
    /// 对应 VS Code 的 GotoSymbolQuickAccessProvider。
    /// </summary>
    public sealed class FileQuickOpenProvider : IQuickAccessProvider
    {
        private readonly Func<List<string>> _getOpenFiles;
        private readonly Func<List<string>> _getProjectFiles;

        public string Prefix => null;  // 默认
        public string Name => "文件";

        public FileQuickOpenProvider(Func<List<string>> getOpenFiles, Func<List<string>> getProjectFiles)
        {
            _getOpenFiles = getOpenFiles;
            _getProjectFiles = getProjectFiles;
        }

        public IEnumerable<QuickAccessItem> GetItems(string query)
        {
            var items = new List<QuickAccessItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 已打开的文件
            if (_getOpenFiles != null)
            {
                foreach (string file in _getOpenFiles())
                {
                    if (seen.Add(file))
                    {
                        int score = Features.CommandRegistry.Score(query, System.IO.Path.GetFileName(file));
                        if (score == 0 && !string.IsNullOrEmpty(query)) continue;
                        items.Add(new QuickAccessItem
                        {
                            Id = file,
                            Label = System.IO.Path.GetFileName(file),
                            Description = System.IO.Path.GetDirectoryName(file),
                            Icon = "📄",
                            Data = file,
                            Score = score + 20  // 已打开的文件加权
                        });
                    }
                }
            }

            // 工程中的文件
            if (_getProjectFiles != null)
            {
                foreach (string file in _getProjectFiles())
                {
                    if (seen.Add(file))
                    {
                        int score = Features.CommandRegistry.Score(query, System.IO.Path.GetFileName(file));
                        if (score == 0 && !string.IsNullOrEmpty(query)) continue;
                        items.Add(new QuickAccessItem
                        {
                            Id = file,
                            Label = System.IO.Path.GetFileName(file),
                            Description = System.IO.Path.GetDirectoryName(file),
                            Icon = "🐍",
                            Data = file,
                            Score = score
                        });
                    }
                }
            }

            return items.OrderByDescending(i => i.Score).Take(50);
        }
    }

    /// <summary>
    /// QuickAccess 弹窗控件。
    /// 对应 VS Code 的 QuickInput 界面：输入框 + 过滤结果列表。
    /// </summary>
    public class QuickAccessWindow : Window
    {
        private readonly TextBox _inputBox;
        private readonly ListBox _resultList;
        private readonly TextBlock _hintText;
        private List<QuickAccessItem> _currentItems = new List<QuickAccessItem>();

        /// <summary>选中项事件。</summary>
        public event Action<QuickAccessItem> OnItemSelected;

        /// <summary>创建 QuickAccess 弹窗。</summary>
        public QuickAccessWindow()
        {
            Width = 600;
            MaxHeight = 400;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Topmost = true;

            IdeTheme.Apply(this);

            var root = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4)
            };
            IdeTheme.Bind(root, Border.BorderBrushProperty, IdeTheme.BorderKey);
            IdeTheme.Bind(root, Border.BackgroundProperty, IdeTheme.BackgroundKey);

            var panel = new StackPanel();

            // 输入框
            _inputBox = new TextBox
            {
                FontSize = 14,
                Padding = new Thickness(10, 8, 10, 8),
                BorderThickness = new Thickness(0)
            };
            IdeTheme.Bind(_inputBox, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_inputBox, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _inputBox.TextChanged += (s, e) => RefreshItems();
            _inputBox.KeyDown += OnInputKeyDown;
            panel.Children.Add(_inputBox);

            // 分隔线
            var sep = new Border { Height = 1 };
            IdeTheme.Bind(sep, Border.BackgroundProperty, IdeTheme.BorderKey);
            panel.Children.Add(sep);

            // 提示文字
            _hintText = new TextBlock
            {
                FontSize = 10,
                Opacity = 0.6,
                Padding = new Thickness(10, 4, 10, 2),
                Text = "> 命令    @ 符号    : 转到行    # 设置"
            };
            IdeTheme.ForeDim(_hintText);
            panel.Children.Add(_hintText);

            // 结果列表
            _resultList = new ListBox
            {
                BorderThickness = new Thickness(0),
                MaxHeight = 300,
                FontSize = 12
            };
            IdeTheme.Bind(_resultList, Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_resultList, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            _resultList.MouseDoubleClick += (s, e) => SelectCurrent();
            panel.Children.Add(_resultList);

            root.Child = panel;
            Content = root;

            // 失焦关闭
            Deactivated += (s, e) => Close();
        }

        /// <summary>刷新结果列表。</summary>
        private void RefreshItems()
        {
            string input = _inputBox.Text ?? string.Empty;
            _currentItems = QuickAccessRegistry.Instance.GetItems(input).ToList();
            _resultList.Items.Clear();
            foreach (var item in _currentItems)
            {
                string display = item.Label;
                if (!string.IsNullOrEmpty(item.Description))
                    display += "  —  " + item.Description;
                _resultList.Items.Add(display);
            }
            if (_resultList.Items.Count > 0)
                _resultList.SelectedIndex = 0;
        }

        /// <summary>输入框键盘事件。</summary>
        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down:
                    e.Handled = true;
                    if (_resultList.SelectedIndex < _resultList.Items.Count - 1)
                        _resultList.SelectedIndex++;
                    break;
                case Key.Up:
                    e.Handled = true;
                    if (_resultList.SelectedIndex > 0)
                        _resultList.SelectedIndex--;
                    break;
                case Key.Enter:
                    e.Handled = true;
                    SelectCurrent();
                    break;
                case Key.Escape:
                    e.Handled = true;
                    Close();
                    break;
            }
        }

        /// <summary>选中当前项。</summary>
        private void SelectCurrent()
        {
            int idx = _resultList.SelectedIndex;
            if (idx >= 0 && idx < _currentItems.Count)
            {
                OnItemSelected?.Invoke(_currentItems[idx]);
            }
            Close();
        }

        /// <summary>显示弹窗。</summary>
        public new void Show()
        {
            base.Show();
            _inputBox.Focus();
            RefreshItems();
        }

        /// <summary>设置初始输入。</summary>
        public void SetInput(string text)
        {
            _inputBox.Text = text;
            _inputBox.Select(text.Length, 0);
            _inputBox.Focus();
            RefreshItems();
        }
    }
}
