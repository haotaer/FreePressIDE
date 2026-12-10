using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Fdcl;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// FDCL 打包窗口：把 .fdcl 编译成 .fdb（可压缩/加密），或直接导出“内嵌到 LSP”的自包含代码。
    /// 打开时会先读一遍源文件，二进制/密码错误会当场显示，不会生成坏包。
    /// </summary>
    public sealed class FdclPackWindow : Window
    {
        private readonly string _sourcePath;
        private readonly TextBox _output = new TextBox();
        private readonly PasswordBox _password = new PasswordBox();
        private readonly CheckBox _compress = new CheckBox { Content = "压缩（Deflate）", IsChecked = true };
        private readonly CheckBox _embedPassword = new CheckBox { Content = "把密码写进 LSP（仅内部调试）", IsChecked = false };
        private readonly TextBox _licenseDays = new TextBox { Width = 60, Text = "0", ToolTip = "到期天数：0 = 永久" };
        private readonly CheckBox _bindMachine = new CheckBox { Content = "绑定本机", IsChecked = false };
        private readonly TextBox _licenseNote = new TextBox { Width = 180, ToolTip = "许可证备注（可空）" };
        private readonly TextBox _log = new TextBox();
        private readonly TextBlock _summary = new TextBlock();

        public FdclPackWindow(string sourcePath)
        {
            _sourcePath = sourcePath ?? string.Empty;
            Title = "FDCL 打包 — " + Path.GetFileName(_sourcePath);
            Width = 720;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel top = new StackPanel();
            _summary.FontSize = 15;
            _summary.FontWeight = FontWeights.SemiBold;
            _summary.TextWrapping = TextWrapping.Wrap;
            _summary.Margin = new Thickness(0, 0, 0, 8);
            top.Children.Add(_summary);

            top.Children.Add(new TextBlock { Text = "输出路径（留空 = 源文件同目录）", Margin = new Thickness(0, 4, 0, 4) });
            _output.Text = string.Empty;
            _output.Margin = new Thickness(0, 0, 0, 8);
            top.Children.Add(_output);

            StackPanel options = new StackPanel { Orientation = Orientation.Horizontal };
            options.Children.Add(new TextBlock { Text = "密码", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            _password.Width = 180;
            _password.Margin = new Thickness(0, 0, 12, 0);
            options.Children.Add(_password);
            options.Children.Add(_compress);
            _embedPassword.Margin = new Thickness(12, 0, 0, 0);
            options.Children.Add(_embedPassword);
            top.Children.Add(options);

            StackPanel licenseRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            licenseRow.Children.Add(new TextBlock { Text = "许可证：到期天数", VerticalAlignment = VerticalAlignment.Center });
            _licenseDays.Margin = new Thickness(4, 0, 12, 0);
            licenseRow.Children.Add(_licenseDays);
            licenseRow.Children.Add(_bindMachine);
            licenseRow.Children.Add(new TextBlock { Text = "备注", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0) });
            licenseRow.Children.Add(_licenseNote);
            top.Children.Add(licenseRow);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 10) };
            actions.Children.Add(Button("编译为 .fdb", Compile));
            actions.Children.Add(Button("导出内嵌 LSP", ExportLisp));
            actions.Children.Add(Button("验证读取", Verify));
            Grid.SetRow(actions, 1);
            root.Children.Add(actions);

            _log.IsReadOnly = true;
            _log.AcceptsReturn = true;
            _log.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _log.FontFamily = new FontFamily("Consolas");
            _log.FontSize = 12;
            _log.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));
            Grid.SetRow(_log, 2);
            root.Children.Add(_log);

            StackPanel bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            bottom.Children.Add(Button("关闭", Close));
            Grid.SetRow(bottom, 3);
            root.Children.Add(bottom);

            Content = root;
            Loaded += (s, e) => Initialize();
        }

        private static Button Button(string text, Action click)
        {
            var button = new Button { Content = text, Width = 120, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (s, e) => click();
            return button;
        }

        private void Initialize()
        {
            try
            {
                string error;
                FdclDocument doc = FdclSerializer.Load(_sourcePath, out error);
                if (!string.IsNullOrEmpty(error))
                {
                    _summary.Text = "读取失败：" + error;
                    return;
                }
                _summary.Text = string.Format("{0} · {1} 个对话框 · 建议先“验证读取”",
                    Path.GetFileName(_sourcePath), doc.Dialogs.Count);
                _log.AppendText("源文件：" + _sourcePath + Environment.NewLine);
                foreach (FdclControl dialog in doc.Dialogs)
                {
                    _log.AppendText("  · " + (string.IsNullOrEmpty(dialog.Name) ? "(未命名)" : dialog.Name)
                        + "  子控件 " + dialog.Children.Count + Environment.NewLine);
                }
                _log.AppendText("当前：" + FdclBinary.Describe(File.ReadAllBytes(_sourcePath)) + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _summary.Text = "读取失败：" + ex.Message;
            }
        }

        private string SourceJson()
        {
            string error;
            FdclDocument doc = FdclSerializer.Load(_sourcePath, out error);
            if (!string.IsNullOrEmpty(error))
            {
                MessageBox.Show(this, error, "FDCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (doc.Dialogs.Count == 0)
            {
                MessageBox.Show(this, "这个文件里没有对话框，不能打包。", "FDCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            return FdclSerializer.Serialize(doc);
        }

        private FdclLicense BuildLicense()
        {
            int days;
            if (!int.TryParse(_licenseDays.Text.Trim(), out days) || days < 0) days = 0;
            bool bound = _bindMachine.IsChecked == true;
            string note = _licenseNote.Text.Trim();
            if (days == 0 && !bound && string.IsNullOrEmpty(note)) return null;
            DateTime? expires = days > 0 ? DateTime.UtcNow.AddDays(days) : (DateTime?)null;
            FdclLicense license = new FdclLicense
            {
                ExpiresUtc = expires,
                MachineId = bound ? FdclBinary.CurrentMachineId() : string.Empty,
                Note = note
            };
            return license;
        }

        private void Compile()
        {
            try
            {
                string json = SourceJson();
                if (json == null) return;
                FdclLicense license = BuildLicense();
                if (license != null && string.IsNullOrEmpty(_password.Password))
                {
                    MessageBox.Show(this, "许可证必须配合密码签名，请先输入密码。", "FDCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string output = ResolveOutput(".fdb");
                FdclCompileResult result = FdclIncrementalCompiler.Compile(new FdclCompileRequest
                {
                    SourcePath = _sourcePath,
                    OutputPath = output,
                    Password = _password.Password,
                    Compress = _compress.IsChecked == true,
                    License = license
                });
                if (!result.Success)
                {
                    MessageBox.Show(this, result.Message, "FDCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                _log.AppendText((result.Skipped ? "跳过：" : "已生成 ") + output + "（" + result.BinarySize + " 字节）" + Environment.NewLine);
                _log.AppendText("  " + result.Message + Environment.NewLine);
                _log.AppendText("  " + FdclBinary.Describe(File.ReadAllBytes(output)) + Environment.NewLine);
                if (license != null) _log.AppendText("  许可证：" + license.Describe() + Environment.NewLine);
                _log.AppendText("  加密时请设置 FREEPRESS_FDCL_KEY=" + (_password.Password.Length > 0 ? "***" : "（未加密）") + Environment.NewLine);
            }
            catch (Exception ex)
            {
                FreePressIde.Diagnostics.DiagnosticHub.ReportException(ex, FreePressIde.Diagnostics.DiagnosticLanguages.Fdcl,
                    "IDE", "构建", _sourcePath, 0, 0, _sourcePath, "FDCL 打包");
                MessageBox.Show(this, "编译失败：" + ex.Message, "FDCL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportLisp()
        {
            try
            {
                string json = SourceJson();
                if (json == null) return;
                FdclLicense license = BuildLicense();
                if (license != null && string.IsNullOrEmpty(_password.Password))
                {
                    MessageBox.Show(this, "许可证必须配合密码签名，请先输入密码。", "FDCL", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                byte[] data = FdclBinary.Compile(json, _password.Password, _compress.IsChecked == true, license);
                FdclDocument doc = FdclSerializer.Deserialize(json);
                string form = doc.Dialogs.Count > 0 ? doc.Dialogs[0].Name : string.Empty;
                if (string.IsNullOrEmpty(form) && doc.Dialogs.Count > 0)
                {
                    form = doc.Dialogs[0].GetText("Title") ?? doc.Dialogs[0].GetText("label") ?? "Dialog";
                }
                string command = Path.GetFileNameWithoutExtension(_sourcePath);
                string password = _embedPassword.IsChecked == true ? _password.Password : string.Empty;
                FdclEmbedResult embed = FdclLispEmbedder.Embed(data, command, command, form, password);
                string output = ResolveOutput(".embedded.lsp");
                File.WriteAllText(output, embed.Code, new System.Text.UTF8Encoding(true));
                _log.AppendText("已生成内嵌 LSP：" + output + Environment.NewLine);
                _log.AppendText("  命令：" + embed.Command + "  表单：" + embed.Dialog + Environment.NewLine);
                _log.AppendText("  运行时需 NETLOAD FreePressIde.Fdcl.dll；" + Environment.NewLine);
                _log.AppendText("  加密包需在 CAD 进程里设置 FREEPRESS_FDCL_KEY 再加载。" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：" + ex.Message, "FDCL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Verify()
        {
            try
            {
                string path = _output.Text;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    path = Path.ChangeExtension(_sourcePath, ".fdb");
                }
                if (!File.Exists(path))
                {
                    // 验证源文件本身：文本 / 已有二进制
                    FdclDocument source = FdclSerializer.Load(_sourcePath);
                    _log.AppendText("源文件可读：" + source.Dialogs.Count + " 个对话框" + Environment.NewLine);
                    return;
                }
                string error;
                FdclDocument doc = FdclSerializer.Load(path, out error);
                if (!string.IsNullOrEmpty(error))
                {
                    _log.AppendText("读取失败：" + error + Environment.NewLine);
                    return;
                }
                _log.AppendText("读取成功：" + Path.GetFileName(path) + " · " + doc.Dialogs.Count
                    + " 个对话框 · " + FdclBinary.Describe(File.ReadAllBytes(path)) + Environment.NewLine);
            }
            catch (Exception ex)
            {
                _log.AppendText("验证失败：" + ex.Message + Environment.NewLine);
            }
        }

        private string ResolveOutput(string suffix)
        {
            string output = _output.Text;
            if (string.IsNullOrWhiteSpace(output))
            {
                string baseName = Path.Combine(Path.GetDirectoryName(_sourcePath) ?? string.Empty,
                    Path.GetFileNameWithoutExtension(_sourcePath));
                output = baseName + suffix;
                _output.Text = output;
            }
            string dir = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            return output;
        }
    }
}
