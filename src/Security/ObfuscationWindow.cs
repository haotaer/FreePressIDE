using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Security
{
    /// <summary>
    /// 加密/混淆中心：.NET 程序集（ConfuserEx，分级）与 AutoLISP 源码（去注释/压缩/形参改名）。
    ///
    /// 两个页签分开，是因为它们的"可信度"不一样：
    ///   .NET 混淆是第三方工具，产出直接可跑；
    ///   LISP 保护是我们自己做的源码变换，所以每一级都必须过 <see cref="LispPacker.Verify"/>
    ///   才允许落盘 —— 宁可不产出，也不产出一个跑不起来的包。
    /// </summary>
    public sealed class ObfuscationWindow : Window
    {
        private readonly TextBox _dotNetPath;
        private readonly ComboBox _dotNetLevel;
        private readonly TextBox _dotNetExclude;
        private readonly TextBox _dotNetOut;
        private readonly TextBox _dotNetLog;

        private readonly TextBox _lispPath;
        private readonly ComboBox _lispLevel;
        private readonly TextBox _lispOut;
        private readonly TextBox _lispLog;
        private readonly CheckBox _lispRecurse;

        public ObfuscationWindow()
        {
            Title = "加密与混淆";
            Width = 940;
            Height = 660;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            IdeTheme.Apply(this);
            IdeTheme.Whole(this);

            var root = new Grid { Margin = new Thickness(12) };
            IdeTheme.Bind(root, Panel.BackgroundProperty, IdeTheme.BackgroundKey);

            var tabs = new TabControl { BorderThickness = new Thickness(0) };
            Style tabStyle = Application.Current != null
                ? Application.Current.TryFindResource("IdeFlatTabItem") as Style
                : null;
            if (tabStyle != null)
            {
                tabs.ItemContainerStyle = tabStyle;
            }

            // ================= .NET =================
            var dotNet = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            Columns(dotNet);
            for (int i = 0; i < 7; i++)
            {
                dotNet.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            dotNet.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _dotNetPath = AddFileRow(dotNet, 0, "程序集", "程序集 (*.dll;*.exe)|*.dll;*.exe|所有文件|*.*", false);
            _dotNetOut = AddFileRow(dotNet, 1, "输出目录", null, true);

            _dotNetLevel = AddComboRow(dotNet, 2, "防护等级", new[]
            {
                "1 轻 — 只重命名（公共成员不动，兼容性最好）",
                "2 标准 — 重命名 + 控制流",
                "3 强 — 再叠加引用代理 / 反调试 / 防篡改"
            }, 1);

            _dotNetExclude = AddTextRow(dotNet, 3, "排除命名空间",
                "多个用英文逗号分隔。反射 / JSON 序列化 / WPF 绑定用到的命名空间必须排除改名。");

            var dotNetButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 10, 0, 6)
            };
            Button runDotNet = MakeButton("开始混淆", RunDotNet, true);
            dotNetButtons.Children.Add(runDotNet);
            dotNetButtons.Children.Add(MakeButton("找 ConfuserEx", () => ProbeConfuser(true), false));
            dotNetButtons.Children.Add(MakeButton("打开输出目录", () => OpenFolder(_dotNetOut.Text), false));
            Grid.SetRow(dotNetButtons, 4);
            Grid.SetColumnSpan(dotNetButtons, 2);
            dotNet.Children.Add(dotNetButtons);

            TextBlock dotNetHint = Hint(
                "ConfuserEx 会自动在 <程序目录>\\tools\\ConfuserEx\\、D:\\FreePressProjects\\packages\\ConfuserEx\\ 里找。"
                + "混淆后的程序集调试符号会丢失，建议只对要发布的 Release 产物做。");
            Grid.SetRow(dotNetHint, 5);
            Grid.SetColumnSpan(dotNetHint, 2);
            dotNet.Children.Add(dotNetHint);

            _dotNetLog = AddLog(dotNet, 6);

            var dotNetTab = new TabItem { Header = ".NET 混淆" };
            dotNetTab.Content = dotNet;
            tabs.Items.Add(dotNetTab);

            // ================= LISP =================
            var lisp = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            Columns(lisp);
            for (int i = 0; i < 7; i++)
            {
                lisp.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            lisp.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _lispPath = AddFileRow(lisp, 0, "源码",
                "AutoLISP (*.lsp;*.lisp;*.mnl)|*.lsp;*.lisp;*.mnl|所有文件|*.*", false);
            _lispOut = AddFileRow(lisp, 1, "输出目录", null, true);

            _lispLevel = AddComboRow(lisp, 2, "保护等级", new[]
            {
                "1 去注释 — 语义零风险，体积略减",
                "2 压缩 — 再去掉缩进与多余空白",
                "3 符号 — 再叠加形参改名（会做等价校验）"
            }, 1);

            _lispRecurse = new CheckBox
            {
                Content = "源是文件夹时包含子目录",
                Margin = new Thickness(0, 4, 0, 0),
                FontSize = 12.5
            };
            IdeTheme.Fore(_lispRecurse);
            Grid.SetRow(_lispRecurse, 3);
            Grid.SetColumnSpan(_lispRecurse, 2);
            lisp.Children.Add(_lispRecurse);

            var lispButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 10, 0, 6)
            };
            lispButtons.Children.Add(MakeButton("开始保护", RunLisp, true));
            lispButtons.Children.Add(MakeButton("打开输出目录", () => OpenFolder(_lispOut.Text), false));
            lispButtons.Children.Add(MakeButton("编译为 FAS/VLX 说明", ShowFasHelp, false));
            Grid.SetRow(lispButtons, 4);
            Grid.SetColumnSpan(lispButtons, 2);
            lisp.Children.Add(lispButtons);

            TextBlock lispHint = Hint(
                "每一级都会做等价校验（可解析、defun 名字不变、字符串常量不变），"
                + "校验不过就不写文件。真正的字节码保护仍走 AutoCAD 的 MAKELISPAPP（见 BuildVLX）。");
            Grid.SetRow(lispHint, 5);
            Grid.SetColumnSpan(lispHint, 2);
            lisp.Children.Add(lispHint);

            _lispLog = AddLog(lisp, 6);

            var lispTab = new TabItem { Header = "AutoLISP 加密" };
            lispTab.Content = lisp;
            tabs.Items.Add(lispTab);

            root.Children.Add(tabs);
            Content = root;

            Loaded += (s, e) =>
            {
                ProbeConfuser(false);
                Write(_dotNetLog, "提示：先选程序集和输出目录，再点「开始混淆」。");
                Write(_lispLog, "提示：可以选单个 .lsp 或整个文件夹（批量）。");
            };
        }

        // ------------------------------------------------------------------
        // .NET
        // ------------------------------------------------------------------

        private void ProbeConfuser(bool verbose)
        {
            string cli = DotNetObfuscator.FindCli();
            if (cli == null)
            {
                if (verbose)
                {
                    Write(_dotNetLog, "没有找到 Confuser.CLI.exe。");
                    Write(_dotNetLog, "放置位置：<程序目录>\\tools\\ConfuserEx\\Confuser.CLI.exe，");
                    Write(_dotNetLog, "或设置环境变量 FREEPRESS_CONFUSER。");
                }
                return;
            }
            Write(_dotNetLog, "已找到 ConfuserEx：" + cli);
            if (!string.IsNullOrEmpty(_dotNetPath.Text) && File.Exists(_dotNetPath.Text))
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(_dotNetPath.Text));
                if (string.IsNullOrEmpty(_dotNetOut.Text) && !string.IsNullOrEmpty(dir))
                {
                    _dotNetOut.Text = Path.Combine(dir, "protected");
                }
            }
        }

        private void RunDotNet()
        {
            string path = (_dotNetPath.Text ?? string.Empty).Trim();
            if (!File.Exists(path))
            {
                Write(_dotNetLog, "请先选择要混淆的 .dll 或 .exe。");
                return;
            }
            var level = (DotNetProtectionLevel)(_dotNetLevel.SelectedIndex + 1);
            var excludes = (_dotNetExclude.Text ?? string.Empty)
                .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();

            Write(_dotNetLog, "=== 开始：" + Path.GetFileName(path) + "（等级 " + level + "）===");
            Write(_dotNetLog, "[说明] " + DotNetObfuscator.SkippedProtectionsNote);
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                DotNetObfuscateResult result = DotNetObfuscator.Run(
                    path, (_dotNetOut.Text ?? string.Empty).Trim(), level, excludes,
                    line => Write(_dotNetLog, line));
                Write(_dotNetLog, result.Success ? "[成功] " + result.Message : "[失败] " + result.Message);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        // ------------------------------------------------------------------
        // LISP
        // ------------------------------------------------------------------

        private void RunLisp()
        {
            string source = (_lispPath.Text ?? string.Empty).Trim();
            if (source.Length == 0)
            {
                Write(_lispLog, "请先选择 .lsp 文件或文件夹。");
                return;
            }
            if (!File.Exists(source) && !Directory.Exists(source))
            {
                Write(_lispLog, "路径不存在：" + source);
                return;
            }

            var level = (LispProtectionLevel)(_lispLevel.SelectedIndex + 1);
            string outDir = (_lispOut.Text ?? string.Empty).Trim();
            if (outDir.Length == 0)
            {
                outDir = File.Exists(source)
                    ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source)), "protected")
                    : Path.Combine(source, "protected");
                _lispOut.Text = outDir;
            }

            List<string> files = new List<string>();
            if (File.Exists(source))
            {
                files.Add(source);
            }
            else
            {
                SearchOption option = _lispRecurse.IsChecked == true ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                files.AddRange(Directory.GetFiles(source, "*.lsp", option));
                files.AddRange(Directory.GetFiles(source, "*.lisp", option));
                files.AddRange(Directory.GetFiles(source, "*.mnl", option));
            }
            if (files.Count == 0)
            {
                Write(_lispLog, "这个位置没有 .lsp 文件。");
                return;
            }

            // 文件夹批量时保持相对目录结构，避免同名文件互相覆盖
            string rootDir = Directory.Exists(source) ? Path.GetFullPath(source) : Path.GetDirectoryName(Path.GetFullPath(source));
            int ok = 0;
            int fail = 0;
            long before = 0;
            long after = 0;
            Write(_lispLog, "=== 开始：" + files.Count + " 个文件，等级 " + level + " ===");
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                foreach (string file in files)
                {
                    string relative;
                    try
                    {
                        relative = Path.GetRelativePath(rootDir, file);
                    }
                    catch
                    {
                        relative = Path.GetFileName(file);
                    }
                    if (relative.StartsWith("..", StringComparison.Ordinal))
                    {
                        relative = Path.GetFileName(file);
                    }
                    string target = Path.Combine(outDir, relative);

                    LispPackResult result = LispPacker.ProtectFile(file, target, level);
                    if (result.Success)
                    {
                        ok++;
                        before += result.OriginalBytes;
                        after += result.OutputBytes;
                        Write(_lispLog, "[OK] " + relative + "  " + result.Message);
                    }
                    else
                    {
                        fail++;
                        Write(_lispLog, "[跳过] " + relative + "  " + result.Message);
                    }
                }
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            Write(_lispLog, "=== 结束：成功 " + ok + "，失败/跳过 " + fail
                + (ok > 0 ? "，总体积 " + before + " → " + after + " 字节" : "") + " ===");
        }

        private void ShowFasHelp()
        {
            MessageBox.Show(
                "AutoLISP 的字节码保护由 AutoCAD 自己提供，IDE 不能替代：\n\n"
                + "1) 生成工程文件（.prj）：把要打进一个包里的 .lsp 列进去；\n"
                + "    仓库里的 D:\\FreePressProjects\\BuildVLX\\gen_prj.lsp 就是自动生成 .prj 的脚本。\n"
                + "2) 在 AutoCAD 里（LISPSYS=1）执行 MAKELISPAPP，选择 .prj，产出 .vlx。\n"
                + "    也可以由 IDE 通过 COM 注入到已打开的 AutoCAD：BuildVLX.ps1 就是这么做的。\n"
                + "3) 单文件编译：AutoCAD 里执行 (vlisp-compile 'st \"a.lsp\" \"a.fas\")。\n\n"
                + "本页的「开始保护」是**编译之前**的源码层处理：去掉注释、压缩、混淆形参，\n"
                + "先降可读性，再把产物交给 MAKELISPAPP 编成 VLX，两层叠加效果最好。",
                "编译为 FAS / VLX", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------------
        // 控件辅助
        // ------------------------------------------------------------------

        private static void Columns(Grid grid)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        private TextBox AddFileRow(Grid grid, int row, string label, string filter, bool folder)
        {
            var caption = Caption(label);
            Grid.SetRow(caption, row);
            grid.Children.Add(caption);

            var host = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new TextBox
            {
                Height = 28,
                FontSize = 12.5,
                Padding = new Thickness(6, 3, 6, 3),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1)
            };
            IdeTheme.Input(box);
            host.Children.Add(box);

            var button = new Button
            {
                Content = "浏览...",
                Width = 76,
                Height = 28,
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 12.5
            };
            IdeTheme.Bind(button, Control.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(button, Control.ForegroundProperty, IdeTheme.ForegroundKey);
            button.Click += (s, e) =>
            {
                if (folder)
                {
                    using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dialog.Description = "选择" + label;
                        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                        {
                            box.Text = dialog.SelectedPath;
                        }
                    }
                }
                else
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter ?? "所有文件|*.*" };
                    if (dialog.ShowDialog(this) == true)
                    {
                        box.Text = dialog.FileName;
                        if (string.IsNullOrEmpty(_dotNetOut.Text) && ReferenceEquals(box, _dotNetPath))
                        {
                            _dotNetOut.Text = Path.Combine(Path.GetDirectoryName(dialog.FileName) ?? string.Empty, "protected");
                        }
                        if (string.IsNullOrEmpty(_lispOut.Text) && ReferenceEquals(box, _lispPath))
                        {
                            _lispOut.Text = Path.Combine(Path.GetDirectoryName(dialog.FileName) ?? string.Empty, "protected");
                        }
                    }
                }
            };
            Grid.SetColumn(button, 1);
            host.Children.Add(button);

            Grid.SetRow(host, row);
            Grid.SetColumn(host, 1);
            grid.Children.Add(host);
            return box;
        }

        private ComboBox AddComboRow(Grid grid, int row, string label, string[] options, int selected)
        {
            var caption = Caption(label);
            Grid.SetRow(caption, row);
            grid.Children.Add(caption);

            var combo = new ComboBox
            {
                Height = 28,
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            IdeTheme.Input(combo);
            foreach (string option in options)
            {
                combo.Items.Add(option);
            }
            combo.SelectedIndex = Math.Min(Math.Max(selected, 0), options.Length - 1);
            Grid.SetRow(combo, row);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(combo);
            return combo;
        }

        private TextBox AddTextRow(Grid grid, int row, string label, string hint)
        {
            var caption = Caption(label);
            Grid.SetRow(caption, row);
            grid.Children.Add(caption);

            var box = new TextBox
            {
                Height = 28,
                FontSize = 12.5,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 4, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1),
                ToolTip = hint
            };
            IdeTheme.Input(box);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            return box;
        }

        /// <summary>
        /// 日志框。固定放在页面的最后一个（星号高度）行 —— 传进来的 row 只作说明用，
        /// 早期版本写死 7 会让人以为每个页面行数不同，这里统一按"最后一行"处理。
        /// </summary>
        private TextBox AddLog(Grid grid, int row)
        {
            var box = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 3, 4, 3),
                // 明确顶部对齐：不写的话不同系统主题下文字会贴到底边，看着像"日志跑到框外了"
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                MinHeight = 160
            };
            IdeTheme.Input(box);
            Grid.SetRow(box, Math.Max(0, grid.RowDefinitions.Count - 1));
            Grid.SetColumnSpan(box, 2);
            grid.Children.Add(box);
            return box;
        }

        private static TextBlock Caption(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 8, 0)
            };
            IdeTheme.ForeDim(block);
            return block;
        }

        private static TextBlock Hint(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Margin = new Thickness(0, 4, 0, 0)
            };
            IdeTheme.ForeDim(block);
            return block;
        }

        private Button MakeButton(string text, Action action, bool primary)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 96,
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

        private static void Write(TextBox log, string line)
        {
            if (log == null)
            {
                return;
            }
            log.AppendText((line ?? string.Empty) + Environment.NewLine);
            log.ScrollToEnd();
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                {
                    MessageBox.Show("输出目录还不存在，先跑一次或手动选一个。", "加密与混淆",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开目录失败: " + ex.Message, "加密与混淆",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
