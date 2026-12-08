using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Plugins
{
    /// <summary>
    /// 扩展管理：启用 / 禁用 / 看贡献 / 打开目录 / 重载。
    ///
    /// 之前"扩展"菜单只有"已加载扩展"（一个只读弹窗）和"重新加载"，
    /// 用户既没法关掉某个碍事的扩展，也看不到它到底贡献了什么 —— 这就是
    /// "扩展不能进行设置"的实际含义。这里把它补齐：
    ///   * 禁用后不加载它的语法/片段/主题/命令（状态存 ~/.freepress/extensions.json）；
    ///   * 详情里列出它贡献的语言、命令、片段数、主题数、语法文件，出错也显示 Error；
    ///   * 双击 = 打开它的 package.json，能直接看/改声明。
    /// </summary>
    public sealed class ExtensionManagerWindow : Window
    {
        private readonly VsCodeExtensionHost _host;
        private readonly Action _onReload;
        private readonly ListBox _list;
        private readonly TextBox _detail;
        private readonly TextBlock _summary;
        private readonly TextBox _log;
        private readonly TextBlock _emptyHint;
        private readonly TabControl _detailTabs;
        private readonly StackPanel _settingsPanel;
        private readonly ScrollViewer _settingsScroll;
        private readonly StackPanel _featuresPanel;
        private readonly ScrollViewer _featuresScroll;
        private List<Row> _rows = new List<Row>();

        private sealed class Row
        {
            public VsCodeExtension Extension;
            public bool Enabled;
            public string Text;
            public override string ToString()
            {
                return Text ?? string.Empty;
            }
        }

        public ExtensionManagerWindow(VsCodeExtensionHost host, Action onReload)
        {
            _host = host;
            _onReload = onReload;

            Title = "扩展管理";
            // 右栏要放"设置页"（标题 + 键名 + 说明 + 控件），360 太窄会把标题挤成竖排
            Width = 1180;
            Height = 680;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid { Margin = new Thickness(12) };
            IdeTheme.Bind(root, Panel.BackgroundProperty, IdeTheme.BackgroundKey);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(110) });

            _summary = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8) };
            IdeTheme.ForeDim(_summary);
            root.Children.Add(_summary);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(540), MinWidth = 320 });

            _list = new ListBox { BorderThickness = new Thickness(1) };
            IdeTheme.List(_list);
            Style itemStyle = Application.Current != null
                ? Application.Current.TryFindResource("IdeFlatListItem") as Style : null;
            if (itemStyle != null)
            {
                _list.ItemContainerStyle = itemStyle;
            }
            _list.SelectionChanged += (s, e) => ShowDetail();
            // 双击不再去翻 package.json（那是开发者视角），直接跳到"设置"页 —— 用户要的是能调的东西
            _list.MouseDoubleClick += (s, e) =>
            {
                if (_detailTabs != null && _detailTabs.Items.Count > 1)
                {
                    _detailTabs.SelectedIndex = 1;
                }
            };
            body.Children.Add(_list);

            // 空态：一个扩展都没装时列表是全空的，"共 0 个扩展"这行字很容易被忽略，
            // 用户会以为窗口没加载出来。这里直接把"怎么装"写在列表中间。
            _emptyHint = new TextBlock
            {
                Text = "还没有安装任何 VS Code 扩展。\n\n点下面「打开扩展目录」，把解压好的扩展文件夹放进去，\n再点「重新加载扩展」即可。",
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24, 0, 24, 0),
                IsHitTestVisible = false
            };
            IdeTheme.ForeDim(_emptyHint);
            Panel.SetZIndex(_emptyHint, 5);
            Grid.SetColumn(_emptyHint, 0);
            body.Children.Add(_emptyHint);

            var splitter = new GridSplitter { Width = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
            IdeTheme.Bind(splitter, Control.BackgroundProperty, IdeTheme.BorderKey);
            Grid.SetColumn(splitter, 1);
            body.Children.Add(splitter);

            _detail = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 6, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                // 只读多行框不写这两行，不同系统主题下文字会垂直居中，看着像"内容飘在框中间"
                VerticalContentAlignment = VerticalAlignment.Top,
                Padding = new Thickness(4, 2, 4, 2)
            };
            IdeTheme.Input(_detail);

            // ---------- 右栏：详情 / 设置 / 功能项 ----------
            // 以前右栏只有一个只读文本框，"设置"实际等于"自己去翻 package.json"。
            // 现在按 VS Code 的做法分三页：设置页由 contributes.configuration 自动生成控件。
            _settingsPanel = new StackPanel { Margin = new Thickness(0, 6, 14, 0) };
            _settingsScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _settingsPanel
            };

            _featuresPanel = new StackPanel { Margin = new Thickness(0, 6, 14, 0) };
            _featuresScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _featuresPanel
            };

            _detailTabs = new TabControl { BorderThickness = new Thickness(0), Margin = new Thickness(10, 0, 0, 0) };
            Style detailTabStyle = Application.Current != null
                ? Application.Current.TryFindResource("IdeFlatTabItem") as Style : null;
            if (detailTabStyle != null)
            {
                _detailTabs.ItemContainerStyle = detailTabStyle;
            }
            var infoTab = new TabItem { Header = "详情", Content = _detail };
            var settingsTab = new TabItem { Header = "设置", Content = _settingsScroll };
            var featuresTab = new TabItem { Header = "功能项", Content = _featuresScroll };
            _detailTabs.Items.Add(infoTab);
            _detailTabs.Items.Add(settingsTab);
            _detailTabs.Items.Add(featuresTab);
            Grid.SetColumn(_detailTabs, 2);
            body.Children.Add(_detailTabs);

            root.Children.Add(body);
            Grid.SetRow(body, 1);

            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 8) };
            buttons.Children.Add(MakeButton("启用 / 禁用", ToggleSelected, true));
            buttons.Children.Add(MakeButton("重新加载扩展", () => Reload(true), false));
            buttons.Children.Add(MakeButton("打开扩展目录", OpenExtensionFolder, false));
            buttons.Children.Add(MakeButton("打开 package.json", OpenManifest, false));
            buttons.Children.Add(MakeButton("复制扩展 ID", CopyId, false));
            buttons.Children.Add(MakeButton("全部启用（清空禁用表）", EnableAll, false));
            root.Children.Add(buttons);
            Grid.SetRow(buttons, 2);

            _log = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                BorderThickness = new Thickness(1),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top,
                Padding = new Thickness(4, 2, 4, 2)
            };
            IdeTheme.Input(_log);
            root.Children.Add(_log);
            Grid.SetRow(_log, 3);

            Content = root;
            Loaded += (s, e) => Refresh();
        }

        // ------------------------------------------------------------------
        // 数据
        // ------------------------------------------------------------------

        private void Refresh()
        {
            _rows = new List<Row>();
            int enabledCount = 0;
            int disabledCount = 0;
            if (_host != null)
            {
                foreach (VsCodeExtension extension in _host.Extensions)
                {
                    _rows.Add(MakeRow(extension, true));
                    enabledCount++;
                }
                foreach (VsCodeExtension extension in _host.DisabledExtensions)
                {
                    _rows.Add(MakeRow(extension, false));
                    disabledCount++;
                }
            }
            _rows = _rows
                .OrderByDescending(r => r.Enabled)
                .ThenBy(r => r.Extension.DisplayName ?? r.Extension.Id ?? string.Empty,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

            _list.ItemsSource = null;
            _list.ItemsSource = _rows;
            if (_rows.Count > 0)
            {
                _list.SelectedIndex = 0;
            }
            _summary.Text = "共 " + _rows.Count + " 个扩展：启用 " + enabledCount + "，禁用 " + disabledCount
                + "。双击条目看它的设置（有 contributes.configuration 就有可调的控件）。"
                + "　生效范围：语言/语法/片段/主题/设置 + 活动栏图标；扩展的 JS 主体不执行（无 Node 运行时）。";
            if (_emptyHint != null)
            {
                _emptyHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_rows.Count == 0 && _detail != null)
            {
                string root = VsCodeExtensionHost.DefaultRoots().FirstOrDefault(Directory.Exists)
                    ?? VsCodeExtensionHost.DefaultRoots().FirstOrDefault();
                _detail.Text = "（左侧还没有扩展，选中不了东西）" + Environment.NewLine
                    + Environment.NewLine
                    + "扩展目录：" + Environment.NewLine + root
                    + Environment.NewLine + Environment.NewLine
                    + "支持 VS Code 扩展的 package.json（语言/语法/命令/片段/主题），"
                    + "直接复制整个扩展文件夹进来再点「重新加载扩展」。";
            }
        }

        private static Row MakeRow(VsCodeExtension extension, bool enabled)
        {
            string name = string.IsNullOrEmpty(extension.DisplayName) ? extension.Id : extension.DisplayName;
            var parts = new List<string>();
            if (extension.Languages != null && extension.Languages.Count > 0)
            {
                parts.Add("语言 " + extension.Languages.Count);
            }
            if (extension.Commands != null && extension.Commands.Count > 0)
            {
                parts.Add("命令 " + extension.Commands.Count);
            }
            if (extension.Snippets != null && extension.Snippets.Count > 0)
            {
                parts.Add("片段 " + extension.Snippets.Count);
            }
            if (extension.Themes != null && extension.Themes.Count > 0)
            {
                parts.Add("主题 " + extension.Themes.Count);
            }
            if (!string.IsNullOrEmpty(extension.Error))
            {
                parts.Add("有错误");
            }
            return new Row
            {
                Extension = extension,
                Enabled = enabled,
                Text = (enabled ? "● " : "○ ") + name
                    + "  " + extension.Id
                    + (string.IsNullOrEmpty(extension.Version) ? "" : " v" + extension.Version)
                    + (parts.Count > 0 ? "  [" + string.Join(", ", parts.ToArray()) + "]" : "")
            };
        }

        private Row SelectedRow()
        {
            return _list.SelectedItem as Row;
        }

        /// <summary>视觉回归用：直接切到某一页（0 详情 / 1 设置 / 2 功能项）。</summary>
        public void ShowTab(int index)
        {
            if (_detailTabs != null && index >= 0 && index < _detailTabs.Items.Count)
            {
                _detailTabs.SelectedIndex = index;
            }
        }

        private void ShowDetail()
        {
            Row row = SelectedRow();
            if (row == null)
            {
                _detail.Text = string.Empty;
                BuildSettingsPanel(null);
                BuildFeaturesPanel(null);
                return;
            }
            VsCodeExtension extension = row.Extension;
            var text = new System.Text.StringBuilder();
            text.AppendLine("名称: " + extension.DisplayName);
            text.AppendLine("ID:   " + extension.Id);
            text.AppendLine("版本: " + extension.Version + "    发布者: " + extension.Publisher);
            text.AppendLine("状态: " + (row.Enabled ? "已启用" : "已禁用（语法/片段/主题/命令都不加载）"));
            text.AppendLine("目录: " + extension.Directory);
            text.AppendLine("入口: " + (extension.HasJavaScriptMain ? "有 JS 主程序（本 IDE 不执行扩展代码，只读贡献）" : "无 JS 主程序（纯声明式扩展）"));
            if (!string.IsNullOrEmpty(extension.Error))
            {
                text.AppendLine();
                text.AppendLine("!! 解析错误: " + extension.Error);
            }
            text.AppendLine();
            text.AppendLine("贡献语言: " + Join(extension.Languages));
            text.AppendLine("贡献命令: " + (extension.Commands != null
                ? string.Join(", ", extension.Commands.Take(30).ToArray())
                : "（无）"));
            text.AppendLine();
            text.AppendLine("片段 " + (extension.Snippets != null ? extension.Snippets.Count : 0)
                + " 个，主题 " + (extension.Themes != null ? extension.Themes.Count : 0)
                + " 个，语法文件 " + (extension.Grammars != null ? extension.Grammars.Count : 0) + " 个，"
                + "设置项 " + (extension.Settings != null ? extension.Settings.Count : 0) + " 个，"
                + "视图 " + (extension.Views != null ? extension.Views.Count : 0) + " 个");
            if (extension.Themes != null && extension.Themes.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("主题（可在 视图→主题 里选）:");
                foreach (VsCodeTheme theme in extension.Themes)
                {
                    text.AppendLine("  · " + theme.Name + (theme.IsDark ? " (深色)" : " (浅色)"));
                }
            }
            if (extension.Grammars != null && extension.Grammars.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("语法:");
                foreach (VsCodeGrammar grammar in extension.Grammars.Take(20))
                {
                    text.AppendLine("  · " + grammar.Language + "  →  " + Path.GetFileName(grammar.Path));
                }
            }
            _detail.Text = text.ToString();
            BuildSettingsPanel(extension);
            BuildFeaturesPanel(extension);
        }

        // ------------------------------------------------------------------
        // 设置页（由 contributes.configuration 生成控件，改完立刻落盘）
        // ------------------------------------------------------------------

        private void BuildSettingsPanel(VsCodeExtension extension)
        {
            if (_settingsPanel == null)
            {
                return;
            }
            _settingsPanel.Children.Clear();
            if (extension == null)
            {
                _settingsPanel.Children.Add(DimText("左边选一个扩展。"));
                return;
            }
            if (extension.Settings == null || extension.Settings.Count == 0)
            {
                _settingsPanel.Children.Add(DimText(
                    "这个扩展没有声明可以通过界面调整的设置（contributes.configuration 为空）。\n"
                    + "它的能力全部由 package.json 静态决定，可以点「打开 package.json」直接看/改。"));
                return;
            }

            _settingsPanel.Children.Add(DimText(
                "共 " + extension.Settings.Count + " 项。改动即时保存到 "
                + ExtensionSettings.ConfigPath + "，" + Environment.NewLine
                + "只记录与默认值不同的项；「恢复默认」只清这个扩展的覆盖值。"));

            var resetButton = new Button
            {
                Content = "全部恢复默认",
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 8, 0, 6)
            };
            IdeTheme.Section(resetButton);
            IdeTheme.Outline(resetButton);
            resetButton.Click += (s, e) =>
            {
                int count = _host.Settings.ResetValues(extension.Id);
                _host.Settings.Save();
                Write("已恢复 " + extension.Id + " 的 " + count + " 项设置。");
                BuildSettingsPanel(extension);
            };
            _settingsPanel.Children.Add(resetButton);

            foreach (VsCodeSettingDefinition definition in extension.Settings)
            {
                _settingsPanel.Children.Add(BuildSettingRow(extension, definition));
            }
        }

        private FrameworkElement BuildSettingRow(VsCodeExtension extension, VsCodeSettingDefinition definition)
        {
            var box = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 6, 0, 8),
                Margin = new Thickness(0, 0, 0, 2)
            };
            IdeTheme.Bind(box, Border.BorderBrushProperty, IdeTheme.BorderKey);

            // 竖向堆叠（标题/键名/说明 → 控件）。一开始做成"左文字右控件"两列，
            // 右栏只有 500 多像素，控件被挤出可视区（右边框都看不见），
            // 竖向排布最稳，也与窗口宽度无关。
            var grid = new StackPanel();

            var left = new StackPanel();
            var title = new TextBlock
            {
                Text = definition.DisplayTitle,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.Fore(title);
            left.Children.Add(title);
            var keyText = new TextBlock
            {
                Text = definition.Key,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.ForeDim(keyText);
            left.Children.Add(keyText);
            if (!string.IsNullOrEmpty(definition.Description))
            {
                var desc = new TextBlock
                {
                    Text = definition.Description,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0),
                    Opacity = 0.85
                };
                IdeTheme.ForeDim(desc);
                left.Children.Add(desc);
            }
            grid.Children.Add(left);

            string current = _host.Settings.GetValue(definition.Key, definition.DefaultValue);
            FrameworkElement editor;
            if (definition.IsBoolean)
            {
                var check = new CheckBox
                {
                    IsChecked = string.Equals(current, "true", StringComparison.OrdinalIgnoreCase),
                    VerticalAlignment = VerticalAlignment.Top,
                    MinWidth = 60
                };
                IdeTheme.Fore(check);
                check.Checked += (s, e) => SaveSettingValue(extension, definition, "true");
                check.Unchecked += (s, e) => SaveSettingValue(extension, definition, "false");
                editor = check;
            }
            else if (definition.HasEnum)
            {
                var combo = new ComboBox
                {
                    Width = 260,
                    Height = 26,
                    FontSize = 12.5,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                IdeTheme.Input(combo);
                foreach (string option in definition.EnumValues)
                {
                    combo.Items.Add(option);
                }
                int index = definition.EnumValues.FindIndex(
                    o => string.Equals(o, current, StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndex = index >= 0 ? index : -1;
                if (combo.SelectedIndex < 0 && !string.IsNullOrEmpty(current))
                {
                    // 当前值不在枚举里（扩展改过），仍然显示出来，避免看起来"值丢了"
                    combo.Items.Add(current);
                    combo.SelectedIndex = combo.Items.Count - 1;
                }
                combo.SelectionChanged += (s, e) =>
                {
                    string selected = combo.SelectedItem as string;
                    if (selected != null)
                    {
                        SaveSettingValue(extension, definition, selected);
                    }
                };
                editor = combo;
            }
            else
            {
                var input = new TextBox
                {
                    Width = 220,
                    Height = 26,
                    FontSize = 12.5,
                    Text = current ?? string.Empty,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 2, 4, 2),
                    BorderThickness = new Thickness(1)
                };
                IdeTheme.Input(input);
                // 失焦才写：边打边存会把 "1." 这类中间状态也写进去
                input.LostFocus += (s, e) => SaveSettingValue(extension, definition, input.Text);
                input.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        SaveSettingValue(extension, definition, input.Text);
                        e.Handled = true;
                    }
                };
                editor = input;
            }
            editor.Margin = new Thickness(0, 6, 0, 0);
            editor.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(editor);

            box.Child = grid;
            return box;
        }

        private void SaveSettingValue(VsCodeExtension extension, VsCodeSettingDefinition definition, string value)
        {
            if (definition.IsNumber)
            {
                double parsed;
                if (!double.TryParse(value, out parsed))
                {
                    Write("「" + definition.DisplayTitle + "」要填数字，已忽略：" + value);
                    return;
                }
            }
            _host.Settings.SetValue(definition.Key, value, definition.DefaultValue);
            _host.Settings.Save();
            Write("设置已保存：" + definition.Key + " = " + value);
        }

        // ------------------------------------------------------------------
        // 功能项（扩展往 IDE 里注册了哪些东西）
        // ------------------------------------------------------------------

        private void BuildFeaturesPanel(VsCodeExtension extension)
        {
            if (_featuresPanel == null)
            {
                return;
            }
            _featuresPanel.Children.Clear();
            if (extension == null)
            {
                _featuresPanel.Children.Add(DimText("左边选一个扩展。"));
                return;
            }

            _featuresPanel.Children.Add(DimText(
                "下面是这个扩展声明、并且本 IDE 真正认得的贡献。"
                + Environment.NewLine
                + "命令能在命令面板（Ctrl+Shift+P）里搜到；主题在 视图→主题；片段在编辑器里按前缀触发。"));

            AddFeatureGroup("命令（" + extension.Commands.Count + "）",
                "在命令面板里搜命令 id 即可执行；扩展的 JS 本体不执行，点了会说明原因。",
                extension.Commands.Select(id =>
                {
                    string title;
                    extension.CommandTitles.TryGetValue(id, out title);
                    return (string.IsNullOrEmpty(title) ? id : title + "    " + id);
                }).ToList());

            AddFeatureGroup("视图（" + extension.Views.Count + "）",
                "VS Code 的活动栏/面板图标。activitybar 容器已经出现在 IDE 左侧活动栏里（点图标看说明）；"
                + "视图内容由扩展 JS 渲染，本 IDE 不执行扩展代码，所以只展示声明信息。",
                extension.Views.Select(v => v.Name + "    " + v.Id + "  ·  " + v.ContainerTitle).ToList());

            AddFeatureGroup("活动栏容器（" + extension.Containers.Count + "）",
                "contributes.viewsContainers 里的条目。activitybar 这类会在 IDE 左侧活动栏生成图标。",
                extension.Containers.Select(c => c.Kind + "  ·  " + c.Title + "    " + c.Id
                    + (string.IsNullOrEmpty(c.IconPath) ? "  (无图标文件)" : "  " + Path.GetFileName(c.IconPath))).ToList());

            AddFeatureGroup("语言（" + extension.Languages.Count + "）",
                "扩展名 → 语言 id，状态栏与高亮选择用它。",
                extension.Languages.ToList());

            AddFeatureGroup("语法（" + extension.Grammars.Count + "）",
                "TextMate 语法已转成编辑器高亮。",
                extension.Grammars.Select(g => g.Language + "  →  " + g.ScopeName + "  (" + Path.GetFileName(g.Path) + ")").ToList());

            AddFeatureGroup("片段（" + extension.Snippets.Count + "）",
                "在对应语言的编辑器里输入前缀即可展开。",
                extension.Snippets.Select(s => (string.IsNullOrEmpty(s.Prefix) ? "(无前缀)" : s.Prefix)
                    + "  —  " + (s.Description ?? string.Empty)).ToList());

            AddFeatureGroup("主题（" + extension.Themes.Count + "）",
                "在 视图→主题 里选。",
                extension.Themes.Select(t => t.Name + (t.IsDark ? "  (深色)" : "  (浅色)")).ToList());
        }

        private void AddFeatureGroup(string title, string hint, List<string> items)
        {
            var header = new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 2)
            };
            IdeTheme.Fore(header);
            _featuresPanel.Children.Add(header);

            if (items == null || items.Count == 0)
            {
                _featuresPanel.Children.Add(DimText("（无）"));
                return;
            }

            var hintBlock = new TextBlock
            {
                Text = hint,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
                Margin = new Thickness(0, 0, 0, 3)
            };
            IdeTheme.ForeDim(hintBlock);
            _featuresPanel.Children.Add(hintBlock);

            const int limit = 40;
            foreach (string item in items.Take(limit))
            {
                var line = new TextBlock
                {
                    Text = "· " + item,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(8, 1, 0, 0)
                };
                IdeTheme.ForeDim(line);
                _featuresPanel.Children.Add(line);
            }
            if (items.Count > limit)
            {
                _featuresPanel.Children.Add(DimText("… 另有 " + (items.Count - limit) + " 项（只显示前 " + limit + " 项）"));
            }
        }

        private static TextBlock DimText(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
                Margin = new Thickness(0, 4, 0, 4)
            };
            IdeTheme.ForeDim(block);
            return block;
        }

        private static string Join(IEnumerable<string> values)
        {
            if (values == null)
            {
                return "（无）";
            }
            var list = values.ToList();
            return list.Count == 0 ? "（无）" : string.Join(", ", list.ToArray());
        }

        // ------------------------------------------------------------------
        // 操作
        // ------------------------------------------------------------------

        private void ToggleSelected()
        {
            Row row = SelectedRow();
            if (row == null || _host == null)
            {
                return;
            }
            bool target = !row.Enabled;
            _host.Settings.SetEnabled(row.Extension.Id, row.Extension.Version, target);
            _host.Settings.Save();
            Write((target ? "已启用 " : "已禁用 ") + row.Extension.Id);
            Reload(false);
        }

        private void EnableAll()
        {
            if (_host == null)
            {
                return;
            }
            _host.Settings.Disabled.Clear();
            _host.Settings.Save();
            Write("已清空禁用表，所有扩展恢复启用。");
            Reload(true);
        }

        private void Reload(bool verbose)
        {
            if (_host == null)
            {
                return;
            }
            try
            {
                _host.ReloadSettings();
                if (_onReload != null)
                {
                    _onReload();
                }
                Refresh();
                if (verbose)
                {
                    Write("已重新加载扩展。");
                }
            }
            catch (Exception ex)
            {
                Write("重新加载失败: " + ex.Message);
            }
        }

        private void OpenExtensionFolder()
        {
            Row row = SelectedRow();
            string target = row != null && !string.IsNullOrEmpty(row.Extension.Directory)
                ? row.Extension.Directory
                : VsCodeExtensionHost.DefaultRoots().FirstOrDefault(Directory.Exists);
            try
            {
                if (!string.IsNullOrEmpty(target))
                {
                    Process.Start("explorer.exe", "\"" + target + "\"");
                }
                else
                {
                    Write("没有可打开的扩展目录。");
                }
            }
            catch (Exception ex)
            {
                Write("打开目录失败: " + ex.Message);
            }
        }

        private void OpenManifest()
        {
            Row row = SelectedRow();
            if (row == null || string.IsNullOrEmpty(row.Extension.Directory))
            {
                return;
            }
            string manifest = Path.Combine(row.Extension.Directory, "package.json");
            try
            {
                if (File.Exists(manifest))
                {
                    Process.Start("explorer.exe", "/select,\"" + manifest + "\"");
                }
                else
                {
                    Write("没有 package.json：" + manifest);
                }
            }
            catch (Exception ex)
            {
                Write("打开失败: " + ex.Message);
            }
        }

        private void CopyId()
        {
            Row row = SelectedRow();
            if (row == null)
            {
                return;
            }
            try
            {
                Clipboard.SetText(row.Extension.Id ?? string.Empty);
                Write("已复制扩展 ID：" + row.Extension.Id);
            }
            catch (Exception ex)
            {
                Write("复制失败: " + ex.Message);
            }
        }

        private Button MakeButton(string text, Action action, bool primary)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 116,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 12.5
            };
            if (primary)
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.AccentKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.BackgroundKey);
            }
            else
            {
                IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.SectionKey);
                IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            }
            button.Click += (s, e) => action();
            return button;
        }

        private void Write(string text)
        {
            if (_log == null)
            {
                return;
            }
            _log.AppendText((text ?? string.Empty) + Environment.NewLine);
            _log.ScrollToEnd();
        }
    }
}
