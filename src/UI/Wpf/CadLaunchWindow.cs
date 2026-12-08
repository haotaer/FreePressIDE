using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FreePressIde.Lisp;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// "加载到 CAD"选择框：CAD 版本、新开还是附加到已打开的实例、加载源码还是编译产物。
    ///
    /// 放在一个独立窗口里而不是一串 MessageBox：这几项是用户每次都要看的决定，
    /// 弹三个对话框问一遍比一次选完更烦。
    /// </summary>
    public sealed class CadLaunchWindow : Window
    {
        private readonly ComboBox _products = new ComboBox();
        private readonly ComboBox _instances = new ComboBox();
        private readonly RadioButton _newInstance = new RadioButton();
        private readonly RadioButton _reuseInstance = new RadioButton();
        private readonly CheckBox _preferCompiled = new CheckBox();
        private readonly TextBlock _pluginState = new TextBlock();

        private readonly List<CadProduct> _installed;
        private readonly List<RunningProcess> _running;

        /// <summary>选中的产品（新开实例时用它启动；复用时用于确定插件 flavor 与 COM ProgID）。</summary>
        public CadProduct Product { get; private set; }

        /// <summary>复用的已打开实例；null 表示新开。</summary>
        public CadHostInfo ReuseHost { get; private set; }

        /// <summary>优先加载工程的编译产物（.vlx/.fas），找不到再退回源码。</summary>
        public bool PreferCompiled { get; private set; }

        public CadLaunchWindow(List<CadProduct> installed, List<RunningProcess> running, bool hasProject)
        {
            _installed = installed ?? new List<CadProduct>();
            _running = running ?? new List<RunningProcess>();

            Title = "加载到 CAD";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;

            var root = new StackPanel { Margin = new Thickness(16) };
            Content = root;

            root.Children.Add(new TextBlock
            {
                Text = "选择目标 CAD。插件会从 IDE 目录自动 NETLOAD，再把工程加载进去。",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            root.Children.Add(new TextBlock
            {
                Text = "CAD 版本（新开实例时启动它）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            _products.Margin = new Thickness(0, 0, 0, 4);
            _products.DisplayMemberPath = "PickerText";
            foreach (CadProduct product in _installed)
            {
                _products.Items.Add(product);
            }
            // 默认选"没有附加说明"的最高版本（列表已按版本从新到旧）：
            // 有 Note 的（例如 2025 需 2025.1 补丁）只做提示，不该抢占默认值。
            int defaultIndex = 0;
            for (int i = 0; i < _installed.Count; i++)
            {
                if (string.IsNullOrEmpty(_installed[i].Note))
                {
                    defaultIndex = i;
                    break;
                }
            }
            if (_products.Items.Count > 0)
            {
                _products.SelectedIndex = defaultIndex;
            }
            _products.SelectionChanged += (s, e) => UpdatePluginState();
            root.Children.Add(_products);

            var fresh = new TextBlock
            {
                Text = "插件位置：" + DescribePlugin(),
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 12)
            };
            root.Children.Add(fresh);

            var modePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            root.Children.Add(modePanel);

            _newInstance.Content = "新开一个实例";
            _newInstance.GroupName = "cadMode";
            _newInstance.Margin = new Thickness(0, 0, 0, 6);
            _newInstance.Checked += (s, e) => UpdateMode();
            modePanel.Children.Add(_newInstance);

            var reuseRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _reuseInstance.Content = "使用已打开的实例：";
            _reuseInstance.GroupName = "cadMode";
            _reuseInstance.Margin = new Thickness(0, 0, 6, 0);
            reuseRow.Children.Add(_reuseInstance);
            _instances.Width = 330;
            _instances.DisplayMemberPath = "DisplayName";
            foreach (RunningProcess process in _running)
            {
                _instances.Items.Add(process);
            }
            if (_instances.Items.Count > 0)
            {
                _instances.SelectedIndex = 0;
            }
            reuseRow.Children.Add(_instances);
            modePanel.Children.Add(reuseRow);

            _instances.SelectionChanged += (s, e) => UpdateMode();
            _instances.IsEnabled = false;
            _reuseInstance.IsEnabled = _running.Count > 0;
            if (_running.Count == 0)
            {
                _reuseInstance.Content = "使用已打开的实例（没有检测到）";
            }

            _newInstance.IsChecked = true;
            if (_running.Count > 0 && _installed.Count == 0)
            {
                // 没装 CAD 但已经开着一个：默认走附加，否则选了也没法启动
                _reuseInstance.IsChecked = true;
            }
            UpdateMode();

            _preferCompiled.Content = hasProject
                ? "优先加载工程编译产物（.vlx / .fas），找不到再退回源码"
                : "优先加载编译产物（.vlx / .fas，当前没有工程，仅按目录查找）";
            _preferCompiled.IsChecked = false;
            _preferCompiled.IsEnabled = hasProject;
            _preferCompiled.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(_preferCompiled);

            _pluginState.TextWrapping = TextWrapping.Wrap;
            _pluginState.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(_pluginState);
            UpdatePluginState();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            root.Children.Add(buttons);

            var cancel = new Button { Content = "取消", Width = 88, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += (s, e) => { DialogResult = false; };
            buttons.Children.Add(cancel);

            var ok = new Button { Content = "加载", Width = 88, IsDefault = true };
            ok.Click += (s, e) => Accept();
            buttons.Children.Add(ok);
        }

        private void Accept()
        {
            if (_reuseInstance.IsChecked == true)
            {
                var process = _instances.SelectedItem as RunningProcess;
                if (process == null)
                {
                    MessageBox.Show(this, "请选择一个已打开的 CAD 实例。", "加载到 CAD",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                Product = process.Product ?? ResolveProductFor(process.ExePath);
                ReuseHost = process.Host;
                if (Product == null)
                {
                    MessageBox.Show(this, "认不出这个实例是哪个 CAD 产品，无法确定要装哪份插件。",
                        "加载到 CAD", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            else
            {
                Product = _products.SelectedItem as CadProduct;
                ReuseHost = null;
                if (Product == null)
                {
                    MessageBox.Show(this, "没有可启动的 CAD。请先安装 AutoCAD / GstarCAD / ZWCAD，"
                        + "或从「工具 → CAD 连接」指定可执行文件。", "加载到 CAD",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }


            if (!CadBootstrap.HasPlugin(Product.Kind))
            {
                MessageBox.Show(this, "IDE 目录里没有这份插件：\r\n" + CadBootstrap.PluginPath(Product.Kind)
                    + "\r\n\r\n先运行 FreeDebugger\\build-FreeDebugger.ps1 生成插件。",
                    "加载到 CAD", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            PreferCompiled = _preferCompiled.IsChecked == true;
            DialogResult = true;
        }

        private void UpdateMode()
        {
            bool reuse = _reuseInstance.IsChecked == true;
            _instances.IsEnabled = reuse;
            _products.IsEnabled = !reuse || _installed.Count > 0;
            UpdatePluginState();
        }

        private void UpdatePluginState()
        {
            CadProduct product = _reuseInstance.IsChecked == true
                ? ResolveProductFor((_instances.SelectedItem as RunningProcess)?.ExePath)
                : _products.SelectedItem as CadProduct;

            if (product == null)
            {
                _pluginState.Text = string.Empty;
                return;
            }

            bool has = CadBootstrap.HasPlugin(product.Kind);
            _pluginState.Text = (has ? "✔ 插件就位：" : "⚠ 缺少插件：") + CadBootstrap.PluginPath(product.Kind);
            _pluginState.Foreground = has
                ? System.Windows.Media.Brushes.SeaGreen
                : System.Windows.Media.Brushes.Firebrick;
        }

        private string DescribePlugin()
        {
            foreach (CadProduct product in _installed)
            {
                if (CadBootstrap.HasPlugin(product.Kind))
                {
                    return Path.GetDirectoryName(CadBootstrap.PluginPath(product.Kind)) ?? string.Empty;
                }
            }
            return CadBootstrap.PluginDirectory(CadProductKind.AutoCAD);
        }

        /// <summary>按 exe 路径反查已安装产品（已打开实例可能没有产品描述）。</summary>
        private CadProduct ResolveProductFor(string exePath)
        {
            if (!string.IsNullOrEmpty(exePath))
            {
                foreach (CadProduct product in _installed)
                {
                    if (string.Equals(product.ExePath, exePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return product;
                    }
                }

                string name = Path.GetFileName(exePath) ?? string.Empty;
                CadProductKind kind = name.Equals("gcad.exe", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("gstarcad.exe", StringComparison.OrdinalIgnoreCase)
                        ? CadProductKind.GstarCAD
                        : name.Equals("ZWCAD.exe", StringComparison.OrdinalIgnoreCase)
                            ? CadProductKind.ZWCAD
                            : CadProductKind.AutoCAD;

                return new CadProduct
                {
                    Kind = kind,
                    Name = kind == CadProductKind.GstarCAD ? "GstarCAD"
                        : kind == CadProductKind.ZWCAD ? "ZWCAD" : "AutoCAD",
                    ExePath = exePath,
                    ProgId = kind == CadProductKind.GstarCAD ? "GstarCAD.Application"
                        : kind == CadProductKind.ZWCAD ? "ZWCAD.Application" : "AutoCAD.Application"
                };
            }
            return _installed.Count > 0 ? _installed[0] : null;
        }
    }
}
