using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using FreePressIde.Features;
using FreePressIde.Plugins;
using FreePressIde.Themes;

namespace FreePressIde
{
    /// <summary>
    /// 左侧活动栏（VS Code 那种 48px 图标条）。
    ///
    /// 内置入口（工程 / 大纲）+ 每个扩展的 activitybar 容器。
    /// 点击扩展图标会在左侧打开功能面板：命令列表（可点击执行）、设置项（可直接编辑）、
    /// 已生效能力展示、主题切换、片段查看等。
    /// </summary>
    public partial class MainWindow
    {
        private readonly List<Border> _activityButtons = new List<Border>();
        private int _activityIndex = -1;

        // 内置图标用几何图形，不依赖字体（写死字形码换台机器就会变方块）
        private const string FolderGeometry = "M2,5 L9,5 L11,7 L21,7 L21,19 L2,19 Z";
        private const string ListGeometry = "M2,5 H21 V7 H2 Z M2,11 H21 V13 H2 Z M2,17 H21 V19 H2 Z";

        /// <summary>构造活动栏：先放两个内置入口，再把扩展容器追加进去。</summary>
        private void BuildActivityBar()
        {
            if (activityItems == null)
            {
                return;
            }
            activityItems.Children.Clear();
            _activityButtons.Clear();
            _activityIndex = -1;

            AddActivityButton("工程", FolderGeometry, true, "解决方案 / 工程树", () => SelectLeftTab(0));
            AddActivityButton("大纲", ListGeometry, true, "当前文件大纲", () => SelectLeftTab(1));
            AddActivitySeparator();
            BuildActivityBarExtensionItems();
            HighlightActivity(0);
        }

        private void SelectLeftTab(int index)
        {
            ShowLeftPanel(index);
            HighlightActivity(index);
            // 持久化左侧面板索引
            try
            {
                if (_settings != null && index >= 0)
                {
                    _settings.LeftPanelTab = index;
                    _settings.Save();
                }
            }
            catch { }
        }

        /// <summary>切换左侧面板可见性（不再用 TabControl，直接显隐 Grid 页面）。</summary>
        private void ShowLeftPanel(int index)
        {
            if (pageProject != null) pageProject.Visibility = (index == 0) ? Visibility.Visible : Visibility.Collapsed;
            if (pageOutline != null) pageOutline.Visibility = (index == 1) ? Visibility.Visible : Visibility.Collapsed;
            if (pageExtension != null) pageExtension.Visibility = (index >= 2) ? Visibility.Visible : Visibility.Collapsed;
        }

        private Border AddActivityButton(string title, string geometry, bool fill, string tip, Action onClick)
        {
            var icon = new Path
            {
                Data = Geometry.Parse(geometry),
                Stretch = Stretch.Uniform,
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (fill)
            {
                icon.Fill = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro);
            }
            else
            {
                icon.Stroke = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro);
                icon.StrokeThickness = 1.6;
            }
            return AddActivityButtonCore(title, icon, tip, onClick, true);
        }

        /// <summary>
        /// 一个活动栏格子。showLabel=true 时在图标下面加两个字的标签（内置项用），
        /// 扩展项只显示图标 —— 它们的标题多是 "AutoLISP Project Manager" 这种，
        /// 挤进 48px 只会变成 "AutoLIS..."，还不如靠图标 + ToolTip 辨认。
        /// </summary>
        private Border AddActivityButtonCore(string title, UIElement icon, string tip, Action onClick, bool showLabel)
        {
            var host = new Border
            {
                Width = 48,
                Height = showLabel ? 48 : 44,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(2, 0, 0, 0),
                BorderBrush = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = string.IsNullOrEmpty(tip) ? title : title + "\n" + tip
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            stack.Children.Add(icon);
            if (showLabel)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = title,
                    FontSize = 9,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0),
                    Foreground = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 44
                });
            }
            host.Child = stack;
            host.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                onClick();
            };
            // 悬停反馈：深色主题下不加的话完全看不出这是可点的
            host.MouseEnter += (s, e) =>
            {
                if (host.BorderBrush == null || host.BorderBrush == Brushes.Transparent)
                {
                    host.Background = ResourceBrush("IdeHoverBrush", Brushes.DimGray);
                }
            };
            host.MouseLeave += (s, e) =>
            {
                int index = _activityButtons.IndexOf(host);
                if (index != _activityIndex)
                {
                    host.Background = Brushes.Transparent;
                }
            };
            _activityButtons.Add(host);
            activityItems.Children.Add(host);
            return host;
        }

        private void AddActivitySeparator()
        {
            var line = new Border
            {
                Height = 1,
                Width = 28,
                Margin = new Thickness(10, 4, 10, 4),
                Background = ResourceBrush("IdeBorderBrush", Brushes.DimGray)
            };
            activityItems.Children.Add(line);
        }

        /// <summary>高亮第 index 个活动栏项（左侧强调色竖条 + 底色）。</summary>
        private void HighlightActivity(int index)
        {
            _activityIndex = index;
            for (int i = 0; i < _activityButtons.Count; i++)
            {
                Border button = _activityButtons[i];
                bool active = i == index;
                button.BorderBrush = active
                    ? ResourceBrush("IdeAccentBrush", Brushes.DodgerBlue)
                    : Brushes.Transparent;
                button.Background = active
                    ? ResourceBrush("IdePanelBrush", Brushes.Black)
                    : Brushes.Transparent;
            }
        }

        private static Brush ResourceBrush(string key, Brush fallback)
        {
            try
            {
                object value = Application.Current != null ? Application.Current.TryFindResource(key) : null;
                return value as Brush ?? fallback;
            }
            catch
            {
                return fallback;
            }
        }

        // ------------------------------------------------------------------
        // 扩展注册的活动栏图标
        // ------------------------------------------------------------------

        /// <summary>把已加载扩展的 activitybar 容器追加到活动栏（由 ReloadExtensions 触发）。</summary>
        private void BuildActivityBarExtensionItems()
        {
            if (activityItems == null)
            {
                return;
            }
            var containers = CollectActivityContainers();
            foreach (VsCodeViewContainer container in containers)
            {
                UIElement icon = LoadContainerIcon(container, 20);
                VsCodeViewContainer captured = container;
                AddActivityButtonCore(container.Title, icon,
                    "扩展：" + container.ExtensionName + "\n视图 " + container.Views.Count + " 个",
                    () => ShowExtensionContainer(captured), false);
                _activityButtons[_activityButtons.Count - 1].Tag = container;
            }
            Log("活动栏：内置 2 项 + 扩展容器 " + containers.Count + " 个。");
        }

        /// <summary>当前启用的扩展里，所有 activitybar 容器（同 id 只保留第一个）。</summary>
        private List<VsCodeViewContainer> CollectActivityContainers()
        {
            var result = new List<VsCodeViewContainer>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_extensions == null)
            {
                return result;
            }
            // Extensions 里只有启用的扩展；禁用的在 DisabledExtensions 里
            foreach (VsCodeExtension extension in _extensions.Extensions)
            {
                foreach (VsCodeViewContainer container in extension.Containers)
                {
                    if (!container.IsActivityBar || !seen.Add(container.Id))
                    {
                        continue;
                    }
                    result.Add(container);
                }
            }
            return result;
        }

        /// <summary>容器图标：svg / png 文件 → 单色图标；没有就退化成首字。</summary>
        private UIElement LoadContainerIcon(VsCodeViewContainer container, double size)
        {
            Brush brush = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro);
            if (!string.IsNullOrEmpty(container.IconPath))
            {
                try
                {
                    string ext = System.IO.Path.GetExtension(container.IconPath).ToLowerInvariant();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                    {
                        var image = new Image
                        {
                            Source = new BitmapImage(new Uri(container.IconPath)),
                            Width = size,
                            Height = size,
                            Stretch = Stretch.Uniform
                        };
                        return image;
                    }
                    if (ext == ".svg")
                    {
                        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
                        var doc = System.Xml.Linq.XDocument.Load(container.IconPath);
                        foreach (System.Xml.Linq.XElement node in doc.Descendants())
                        {
                            if (!string.Equals(node.Name.LocalName, "path", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            var d = (string)node.Attribute("d");
                            if (string.IsNullOrWhiteSpace(d))
                            {
                                continue;
                            }
                            try
                            {
                                group.Children.Add(Geometry.Parse(d));
                            }
                            catch
                            {
                                // 单条 path 解析失败不影响其它 path
                            }
                        }
                        if (group.Children.Count > 0)
                        {
                            return new Path
                            {
                                Data = group,
                                Fill = brush,
                                Stretch = Stretch.Uniform,
                                Width = size,
                                Height = size
                            };
                        }
                    }
                }
                catch
                {
                    // 图标坏了不影响入口本身
                }
            }
            return new TextBlock
            {
                Text = string.IsNullOrEmpty(container.Title) ? "扩" : container.Title.Substring(0, 1),
                FontSize = 14,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        // ------------------------------------------------------------------
        // 扩展面板：点击扩展图标后显示的功能面板
        // ------------------------------------------------------------------

        /// <summary>
        /// 点扩展图标：在左侧打开功能面板。
        /// 面板包含：命令列表（可点击执行）、设置项（可直接编辑）、
        /// 已生效能力展示、主题切换、片段查看、快捷操作。
        /// </summary>
        private void ShowExtensionContainer(VsCodeViewContainer container)
        {
            if (pageExtension == null)
            {
                return;
            }

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = ResourceBrush("IdePanelBrush", Brushes.Black)
            };
            var panel = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };

            // 标题
            var title = new TextBlock
            {
                Text = container.Title,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 2)
            };
            title.Foreground = ResourceBrush("IdeForegroundBrush", Brushes.White);
            panel.Children.Add(title);

            var source = new TextBlock
            {
                Text = "来自扩展：" + container.ExtensionName + "（" + container.ExtensionId + "）",
                FontSize = 11,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            source.Foreground = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro);
            panel.Children.Add(source);

            // 查找对应的扩展对象
            VsCodeExtension ext = null;
            if (_extensions != null)
            {
                foreach (VsCodeExtension e in _extensions.Extensions)
                {
                    if (string.Equals(e.Id, container.ExtensionId, StringComparison.OrdinalIgnoreCase))
                    {
                        ext = e;
                        break;
                    }
                }
            }

            // === 命令列表（可点击执行）===
            if (ext != null && ext.Commands.Count > 0)
            {
                panel.Children.Add(SectionLabel("命令（点击执行，" + ext.Commands.Count + " 个）"));
                foreach (string commandId in ext.Commands)
                {
                    string cmdTitle;
                    if (!ext.CommandTitles.TryGetValue(commandId, out cmdTitle))
                    {
                        cmdTitle = commandId;
                    }
                    var cmdButton = new Button
                    {
                        Content = cmdTitle,
                        Tag = commandId,
                        Padding = new Thickness(8, 3, 8, 3),
                        Margin = new Thickness(0, 2, 0, 2),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        FontSize = 11.5,
                        ToolTip = commandId
                    };
                    IdeTheme.Outline(cmdButton);
                    string capturedId = commandId;
                    string capturedTitle = cmdTitle;
                    VsCodeExtension capturedExt = ext;
                    cmdButton.Click += (s, e) => ExecuteExtensionCommand(capturedExt, capturedId, capturedTitle);
                    panel.Children.Add(cmdButton);
                }
            }

            // === 设置项（可直接编辑）===
            if (ext != null && ext.Settings.Count > 0)
            {
                panel.Children.Add(SectionLabel("设置（" + ext.Settings.Count + " 项，修改即时保存）"));
                foreach (VsCodeSettingDefinition def in ext.Settings)
                {
                    panel.Children.Add(BuildExtensionSettingRow(ext, def));
                }
            }

            // === 已生效的能力 ===
            if (ext != null)
            {
                var caps = new List<string>();
                if (ext.Grammars.Count > 0) caps.Add("语法高亮 " + ext.Grammars.Count + " 条");
                if (ext.Snippets.Count > 0) caps.Add("代码片段 " + ext.Snippets.Count + " 个");
                if (ext.Themes.Count > 0) caps.Add("主题 " + ext.Themes.Count + " 个");
                if (ext.Languages.Count > 0) caps.Add("语言 " + ext.Languages.Count + " 种");
                if (caps.Count > 0)
                {
                    panel.Children.Add(SectionLabel("已生效的能力"));
                    foreach (string cap in caps)
                    {
                        panel.Children.Add(BodyText("✓ " + cap));
                    }
                    // 主题可直接切换
                    if (ext.Themes.Count > 0)
                    {
                        var themeCombo = new ComboBox { Width = 200, Margin = new Thickness(0, 4, 0, 4), FontSize = 11.5 };
                        IdeTheme.Input(themeCombo);
                        foreach (VsCodeTheme theme in ext.Themes)
                        {
                            themeCombo.Items.Add(theme.Name);
                        }
                        themeCombo.SelectedIndex = 0;
                        themeCombo.SelectionChanged += (s, e) =>
                        {
                            string selected = themeCombo.SelectedItem as string;
                            if (selected != null)
                            {
                                ApplyThemeByName(selected);
                                Log("已切换主题：" + selected);
                            }
                        };
                        panel.Children.Add(themeCombo);
                    }
                    // 片段可直接查看
                    if (ext.Snippets.Count > 0)
                    {
                        VsCodeExtension capturedForSnippets = ext;
                        var snippetButton = SmallPanelButton("查看代码片段（" + ext.Snippets.Count + " 个）", () =>
                        {
                            var sb = new System.Text.StringBuilder();
                            foreach (VsCodeSnippet sn in capturedForSnippets.Snippets)
                            {
                                sb.AppendLine(sn.Prefix + "  —  " + (sn.Description ?? sn.Body ?? "").Split('\n')[0]);
                            }
                            MessageBox.Show(sb.ToString(), capturedForSnippets.DisplayName + " 代码片段",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                        });
                        panel.Children.Add(snippetButton);
                    }
                }
            }

            // === 视图声明 ===
            if (container.Views.Count > 0)
            {
                panel.Children.Add(SectionLabel("声明的视图（" + container.Views.Count + "）"));
                foreach (VsCodeViewContribution view in container.Views)
                {
                    panel.Children.Add(BodyText("· " + view.Name + "\n   " + view.Id));
                }
            }

            // === 快捷操作 ===
            panel.Children.Add(SectionLabel("操作"));
            panel.Children.Add(SmallPanelButton("打开扩展管理", () => ShowExtensionManager()));
            panel.Children.Add(SmallPanelButton("打开扩展目录", () => OpenExtensionFolder()));
            panel.Children.Add(SmallPanelButton("重新加载扩展", () => ReloadExtensions(true)));

            // === 简要说明 ===
            panel.Children.Add(SectionLabel("说明"));
            if (ext != null && ext.HasJavaScriptMain)
            {
                panel.Children.Add(BodyText(
                    "此扩展包含 JavaScript 主程序。语法/片段/主题/设置已直接生效，"
                    + "JS 交互逻辑需 Node 运行时（如已安装可点击命令尝试）。"));
            }
            else
            {
                panel.Children.Add(BodyText(
                    "此扩展为纯声明式扩展，所有能力（语法/片段/主题/设置/命令）均已在 IDE 中生效。"));
            }

            scroll.Content = panel;
            pageExtension.Content = scroll;
            ShowLeftPanel(2);
            HighlightActivity(_activityButtons.FindIndex(b => ReferenceEquals(b.Tag, container)));
        }

        /// <summary>执行扩展命令：先检查是否能映射到内置功能，不能则提示。</summary>
        private void ExecuteExtensionCommand(VsCodeExtension ext, string commandId, string title)
        {
            // 尝试映射到内置命令
            IdeCommand internalCmd = CommandRegistry.Instance.Find(commandId);
            if (internalCmd != null && internalCmd.CanExecute)
            {
                try { internalCmd.Execute(); return; }
                catch (Exception ex) { Log("执行命令失败: " + ex.Message); return; }
            }
            // 尝试在命令面板里搜
            string paletteId = "vscode:" + commandId;
            IdeCommand paletteCmd = CommandRegistry.Instance.Find(paletteId);
            if (paletteCmd != null && paletteCmd.CanExecute)
            {
                try { paletteCmd.Execute(); return; }
                catch (Exception ex) { Log("执行命令失败: " + ex.Message); return; }
            }
            // 无法执行时给出明确提示和帮助
            string nodeStatus = IsNodeAvailable() ? "检测到 Node.js，" : "未检测到 Node.js，";
            MessageBox.Show(
                "命令：" + title + "\nID：" + commandId + "\n来自：" + ext.DisplayName + "\n\n" +
                nodeStatus + "该命令的交互逻辑需要扩展的 JavaScript 运行时。\n\n" +
                "已生效的能力：\n" +
                (ext.Grammars.Count > 0 ? "  · 语法高亮 " + ext.Grammars.Count + " 条\n" : "") +
                (ext.Snippets.Count > 0 ? "  · 代码片段 " + ext.Snippets.Count + " 个\n" : "") +
                (ext.Themes.Count > 0 ? "  · 主题 " + ext.Themes.Count + " 个\n" : "") +
                (ext.Settings.Count > 0 ? "  · 设置项 " + ext.Settings.Count + " 个\n" : "") +
                "\n这些能力不需要 Node.js，已直接在 IDE 中生效。",
                "扩展命令", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>构建扩展设置行（可在左侧面板直接编辑）。</summary>
        private FrameworkElement BuildExtensionSettingRow(VsCodeExtension ext, VsCodeSettingDefinition def)
        {
            var border = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 4, 0, 6),
                Margin = new Thickness(0, 0, 0, 2)
            };
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);
            var stack = new StackPanel();
            // 标题
            var titleBlock = new TextBlock
            {
                Text = def.DisplayTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.Fore(titleBlock);
            stack.Children.Add(titleBlock);
            // 键名
            var keyBlock = new TextBlock
            {
                Text = def.Key,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.ForeDim(keyBlock);
            stack.Children.Add(keyBlock);

            string currentValue = _extensions.Settings.GetValue(def.Key, def.DefaultValue);
            FrameworkElement editor;
            if (def.IsBoolean)
            {
                var check = new CheckBox
                {
                    IsChecked = string.Equals(currentValue, "true", StringComparison.OrdinalIgnoreCase),
                    Margin = new Thickness(0, 2, 0, 0)
                };
                IdeTheme.Fore(check);
                check.Checked += (s, e) => { _extensions.Settings.SetValue(def.Key, "true", def.DefaultValue); _extensions.Settings.Save(); };
                check.Unchecked += (s, e) => { _extensions.Settings.SetValue(def.Key, "false", def.DefaultValue); _extensions.Settings.Save(); };
                editor = check;
            }
            else if (def.HasEnum)
            {
                var combo = new ComboBox { Width = 220, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
                IdeTheme.Input(combo);
                foreach (string opt in def.EnumValues) combo.Items.Add(opt);
                int idx = def.EnumValues.FindIndex(o => string.Equals(o, currentValue, StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndex = idx >= 0 ? idx : -1;
                combo.SelectionChanged += (s, e) =>
                {
                    string sel = combo.SelectedItem as string;
                    if (sel != null)
                    {
                        _extensions.Settings.SetValue(def.Key, sel, def.DefaultValue);
                        _extensions.Settings.Save();
                    }
                };
                editor = combo;
            }
            else
            {
                var input = new TextBox
                {
                    Width = 220,
                    FontSize = 11.5,
                    Text = currentValue ?? string.Empty,
                    Margin = new Thickness(0, 2, 0, 0),
                    Padding = new Thickness(4, 2, 4, 2)
                };
                IdeTheme.Input(input);
                input.LostFocus += (s, e) =>
                {
                    _extensions.Settings.SetValue(def.Key, input.Text, def.DefaultValue);
                    _extensions.Settings.Save();
                };
                editor = input;
            }
            stack.Children.Add(editor);
            border.Child = stack;
            return border;
        }

        /// <summary>快速检测 Node.js 是否可用（不弹窗）。</summary>
        private static bool IsNodeAvailable()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "node",
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(3000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private List<KeyValuePair<string, string>> CollectExtensionCommands(string extensionId)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (_extensions == null || string.IsNullOrEmpty(extensionId))
            {
                return list;
            }
            foreach (VsCodeExtension extension in _extensions.Extensions)
            {
                if (!string.Equals(extension.Id, extensionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (string command in extension.Commands)
                {
                    string title;
                    if (!extension.CommandTitles.TryGetValue(command, out title))
                    {
                        title = command;
                    }
                    list.Add(new KeyValuePair<string, string>(command, title));
                }
            }
            return list;
        }

        private TextBlock SectionLabel(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11,
                Opacity = 0.85,
                Margin = new Thickness(0, 10, 0, 4),
                TextWrapping = TextWrapping.Wrap
            };
            block.Foreground = ResourceBrush("IdeForegroundBrush", Brushes.White);
            return block;
        }

        private TextBlock BodyText(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4),
                LineHeight = 18
            };
            block.Foreground = ResourceBrush("IdePanelTextBrush", Brushes.Gainsboro);
            return block;
        }

        private Button SmallPanelButton(string text, Action onClick)
        {
            var button = new Button
            {
                Content = text,
                Padding = new Thickness(10, 3, 10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 4)
            };
            IdeTheme.Outline(button);
            button.Click += (s, e) => onClick();
            return button;
        }

        /// <summary>自动化（--actbar n）：点一下活动栏第 n 项，返回诊断串。</summary>
        internal string AutomationClickActivity(int index)
        {
            if (index < 0 || index >= _activityButtons.Count)
            {
                return "out-of-range count=" + _activityButtons.Count;
            }
            Border button = _activityButtons[index];
            string label = button.Tag is VsCodeViewContainer container
                ? container.Title
                : (button.ToolTip as string ?? string.Empty).Split('\n')[0];
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent
            });
            string pageName = pageProject != null && pageProject.Visibility == Visibility.Visible ? "project"
                : pageOutline != null && pageOutline.Visibility == Visibility.Visible ? "outline"
                : pageExtension != null && pageExtension.Visibility == Visibility.Visible ? "extension"
                : "none";
            return string.Format("clicked={0} label={1} page={2}",
                index, label, pageName);
        }

        /// <summary>把底部面板切到可见并聚焦（"打开查找引用"用）。</summary>
        private void ShowBottomPanel()
        {
            if (bottomTabs == null)
            {
                return;
            }
            bottomTabs.Visibility = Visibility.Visible;
            bottomTabs.Focus();
        }
    }
}
