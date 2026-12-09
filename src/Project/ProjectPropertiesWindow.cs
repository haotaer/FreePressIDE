using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FreePressIde.Project;

namespace FreePressIde.UI.Wpf
{
    /// <summary>
    /// 项目属性对话框：设置构建配置（Debug/Release）、混淆加密、LISP 加载顺序等。
    /// 对标 VS 的项目属性页 + Visual LISP IDE 的工程属性。
    /// </summary>
    public sealed class ProjectPropertiesWindow : Window
    {
        private readonly IdeProjectInfo _project;
        private readonly ProjectProperties _props;
        private ComboBox _cfgCombo;
        private CheckBox _obfCheck;
        private ComboBox _obfLevelCombo;
        private ComboBox _lispLevelCombo;
        private ListBox _lispOrderList;
        private TextBox _startupBox;
        private CheckBox _autoCopyCheck;
        private TextBox _copyTargetBox;
        private TextBox _extraArgsBox;
        private ComboBox _debugHostKindCombo;
        private TextBox _debugHostPathBox;
        private TextBox _debugCommandBox;
        private TextBox _debugFdclBox;
        private TextBox _debugFdclKeyBox;
        private TextBox _debugEnvBox;
        private TextBox _debugArgsBox;
        private Button _upBtn;
        private Button _downBtn;
        // 工具链
        private ComboBox _toolchainCombo;
        private Button _refreshToolchainBtn;
        private TextBox _msbuildPathBox;
        private TextBox _vcvarsPathBox;
        private ComboBox _vcToolsetCombo;
        // CAD 多版本
        private CheckBox _multiCadCheck;
        private ListBox _cadTargetsList;
        private Button _addCadTargetBtn;
        private Button _removeCadTargetBtn;
        private CheckBox _autoNetLoadCheck;
        private TextBox _cadExePathBox;
        // UG(NX)
        private CheckBox _isNxProjectCheck;
        private TextBox _nxInstallDirBox;
        private TextBox _nxVersionBox;
        private ComboBox _nxApiTypeCombo;
        // C++ / ARX
        private CheckBox _useCppArxCheck;
        private ComboBox _cppArchCombo;
        // LISP 编译
        private CheckBox _compileFasCheck;
        private CheckBox _packVlxCheck;

        public ProjectPropertiesWindow(IdeProjectInfo project)
        {
            _project = project ?? throw new ArgumentNullException(nameof(project));
            _props = ProjectProperties.Load(project.Path);
            Title = "项目属性 — " + project.Name;
            Width = 520;
            Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 460;
            MinHeight = 560;
            BuildContent();
        }

        private void BuildContent()
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0) };
            var panel = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };

            // -- 构建配置 --
            panel.Children.Add(MakeHeader("构建配置"));
            _cfgCombo = new ComboBox { Margin = new Thickness(0, 4, 0, 8) };
            _cfgCombo.Items.Add("Debug（调试，不加密）");
            _cfgCombo.Items.Add("Release（发行版，可加密）");
            _cfgCombo.SelectedIndex = _props.Configuration == BuildConfiguration.Release ? 1 : 0;
            panel.Children.Add(_cfgCombo);

            // -- .NET 混淆 --
            var obfPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            _obfCheck = new CheckBox
            {
                Content = "Release 构建后启用 .NET 混淆（ConfuserEx）",
                IsChecked = _props.EnableObfuscation,
                Margin = new Thickness(0, 4, 0, 4)
            };
            obfPanel.Children.Add(_obfCheck);
            var obfLevelPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 4) };
            obfLevelPanel.Children.Add(new TextBlock { Text = "混淆强度：", VerticalAlignment = VerticalAlignment.Center });
            _obfLevelCombo = new ComboBox { Margin = new Thickness(4, 0, 0, 0) };
            _obfLevelCombo.Items.Add("轻 — 只重命名（兼容最好）");
            _obfLevelCombo.Items.Add("标准 — 重命名 + 控制流");
            _obfLevelCombo.Items.Add("强 — 叠加反调试/防篡改");
            _obfLevelCombo.SelectedIndex = Math.Max(0, Math.Min(2, _props.ObfuscationLevel - 1));
            obfLevelPanel.Children.Add(_obfLevelCombo);
            obfPanel.Children.Add(obfLevelPanel);
            panel.Children.Add(obfPanel);

            // -- LISP 保护 --
            if (_project.HasLisp)
            {
                panel.Children.Add(MakeHeader("AutoLISP 保护"));
                var lispPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
                var lispLevelRow = new StackPanel { Orientation = Orientation.Horizontal };
                lispLevelRow.Children.Add(new TextBlock { Text = "保护等级：", VerticalAlignment = VerticalAlignment.Center });
                _lispLevelCombo = new ComboBox { Margin = new Thickness(4, 0, 0, 0) };
                _lispLevelCombo.Items.Add("去注释（零风险）");
                _lispLevelCombo.Items.Add("压缩空白");
                _lispLevelCombo.Items.Add("形参改名");
                _lispLevelCombo.SelectedIndex = Math.Max(0, Math.Min(2, _props.LispProtectionLevel - 1));
                lispLevelRow.Children.Add(_lispLevelCombo);
                lispPanel.Children.Add(lispLevelRow);
                panel.Children.Add(lispPanel);

                // -- LISP 加载顺序 --
                panel.Children.Add(MakeHeader("LISP 文件加载顺序"));
                var orderHint = new TextBlock
                {
                    Text = "拖动或用按钮调整顺序。LISP 按加载顺序执行，\n如果函数还没加载就去调用会报错。",
                    FontSize = 11,
                    Foreground = System.Windows.Media.Brushes.Gray,
                    Margin = new Thickness(0, 2, 0, 4),
                    TextWrapping = TextWrapping.Wrap
                };
                panel.Children.Add(orderHint);

                _lispOrderList = new ListBox { Margin = new Thickness(0, 4, 0, 4), Height = 140 };
                var orderedFiles = _props.ResolveLispOrder(_project);
                foreach (string f in orderedFiles)
                {
                    string rel = MakeRelative(f);
                    _lispOrderList.Items.Add(rel);
                }
                panel.Children.Add(_lispOrderList);

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                _upBtn = new Button { Content = "↑ 上移", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
                _upBtn.Click += (s, e) => MoveItem(-1);
                _downBtn = new Button { Content = "↓ 下移", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
                _downBtn.Click += (s, e) => MoveItem(1);
                btnRow.Children.Add(_upBtn);
                btnRow.Children.Add(_downBtn);
                panel.Children.Add(btnRow);

                // -- 启动命令 --
                panel.Children.Add(MakeHeader("启动命令"));
                _startupBox = new TextBox
                {
                    Margin = new Thickness(0, 4, 0, 8),
                    Text = _props.StartupCommand ?? string.Empty,
                    ToolTip = "调试/运行时执行的入口表达式，如 c:free-cmdx 或 (free:main)"
                };
                panel.Children.Add(_startupBox);
            }

            // -- 构建后操作 --
            panel.Children.Add(MakeHeader("构建后操作"));
            _autoCopyCheck = new CheckBox
            {
                Content = "构建后自动复制到目标目录",
                IsChecked = _props.AutoCopyOutput,
                Margin = new Thickness(0, 4, 0, 4)
            };
            panel.Children.Add(_autoCopyCheck);
            var copyRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 8) };
            copyRow.Children.Add(new TextBlock { Text = "目标目录：", VerticalAlignment = VerticalAlignment.Center });
            _copyTargetBox = new TextBox
            {
                Width = 300,
                Margin = new Thickness(4, 0, 0, 0),
                Text = _props.CopyTargetDir ?? string.Empty
            };
            copyRow.Children.Add(_copyTargetBox);
            panel.Children.Add(copyRow);

            // -- 额外构建参数 --
            panel.Children.Add(MakeHeader("额外构建参数"));
            _extraArgsBox = new TextBox
            {
                Margin = new Thickness(0, 4, 0, 8),
                Text = _props.ExtraBuildArgs ?? string.Empty,
                ToolTip = "直接传给 dotnet build 的参数，如 -p:Version=1.0.0 --no-restore"
            };
            panel.Children.Add(_extraArgsBox);

            // -- 调试（CAD / UG 联动） --
            panel.Children.Add(MakeHeader("调试（CAD / UG 联动）"));
            var debugPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var hostRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            hostRow.Children.Add(new TextBlock { Text = "宿主：", VerticalAlignment = VerticalAlignment.Center });
            _debugHostKindCombo = new ComboBox { Width = 110, Margin = new Thickness(4, 0, 8, 0) };
            _debugHostKindCombo.Items.Add("Auto");
            _debugHostKindCombo.Items.Add("AutoCAD");
            _debugHostKindCombo.Items.Add("NX");
            _debugHostKindCombo.SelectedItem = string.IsNullOrEmpty(_props.DebugHostKind) ? "Auto" : _props.DebugHostKind;
            if (_debugHostKindCombo.SelectedIndex < 0) _debugHostKindCombo.SelectedIndex = 0;
            hostRow.Children.Add(_debugHostKindCombo);
            hostRow.Children.Add(new TextBlock { Text = "exe：", VerticalAlignment = VerticalAlignment.Center });
            _debugHostPathBox = new TextBox { Width = 260, Margin = new Thickness(4, 0, 0, 0), Text = _props.DebugHostPath ?? string.Empty, ToolTip = "留空自动探测；已停用的 CAD 不会被选" };
            hostRow.Children.Add(_debugHostPathBox);
            debugPanel.Children.Add(hostRow);

            var cmdRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            cmdRow.Children.Add(new TextBlock { Text = "启动命令：", VerticalAlignment = VerticalAlignment.Center });
            _debugCommandBox = new TextBox { Width = 320, Margin = new Thickness(4, 0, 0, 0), Text = _props.DebugCommand ?? string.Empty, ToolTip = "宿主起来后执行，如 c:free-cmdx 或 (free:main)" };
            cmdRow.Children.Add(_debugCommandBox);
            debugPanel.Children.Add(cmdRow);

            var fdclRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            fdclRow.Children.Add(new TextBlock { Text = "联动 FDCL：", VerticalAlignment = VerticalAlignment.Center });
            _debugFdclBox = new TextBox { Width = 240, Margin = new Thickness(4, 0, 8, 0), Text = _props.DebugFdclPath ?? string.Empty, ToolTip = "相对工程目录的 .fdcl / .fdb；调试时自动插入 fdcl:project-load" };
            fdclRow.Children.Add(_debugFdclBox);
            fdclRow.Children.Add(new TextBlock { Text = "键：", VerticalAlignment = VerticalAlignment.Center });
            _debugFdclKeyBox = new TextBox { Width = 90, Margin = new Thickness(4, 0, 0, 0), Text = _props.DebugFdclKey ?? string.Empty, ToolTip = "留空用文件名" };
            fdclRow.Children.Add(_debugFdclKeyBox);
            debugPanel.Children.Add(fdclRow);

            var envRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            envRow.Children.Add(new TextBlock { Text = "环境变量：", VerticalAlignment = VerticalAlignment.Center });
            _debugEnvBox = new TextBox { Width = 260, Margin = new Thickness(4, 0, 8, 0), Text = _props.DebugEnvironment ?? string.Empty, ToolTip = "NAME=VALUE;NAME=VALUE，如 FREEPRESS_FDCL_KEY=xxx" };
            envRow.Children.Add(_debugEnvBox);
            envRow.Children.Add(new TextBlock { Text = "参数：", VerticalAlignment = VerticalAlignment.Center });
            _debugArgsBox = new TextBox { Width = 120, Margin = new Thickness(4, 0, 0, 0), Text = _props.DebugArguments ?? string.Empty, ToolTip = "传给宿主的启动参数" };
            envRow.Children.Add(_debugArgsBox);
            debugPanel.Children.Add(envRow);
            panel.Children.Add(debugPanel);

            // -- 工具链设置 --
            panel.Children.Add(MakeHeader("编译工具链"));
            var tcPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var tcRow = new StackPanel { Orientation = Orientation.Horizontal };
            tcRow.Children.Add(new TextBlock { Text = "首选工具链：", VerticalAlignment = VerticalAlignment.Center });
            _toolchainCombo = new ComboBox { Width = 320, Margin = new Thickness(4, 0, 0, 0) };
            var toolchains = ToolchainDiscoveryService.Instance.AllToolchains;
            if (toolchains.Count == 0) toolchains = ToolchainDiscoveryService.Instance.DiscoverAll();
            foreach (var tc in toolchains)
                _toolchainCombo.Items.Add(tc.DisplayName + (tc.IsAvailable ? "  ✓" : "  ✗"));
            _toolchainCombo.SelectedIndex = 0;
            tcRow.Children.Add(_toolchainCombo);
            _refreshToolchainBtn = new Button { Content = "🔄 搜索", Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(4, 0, 0, 0) };
            _refreshToolchainBtn.Click += (s, e) =>
            {
                _toolchainCombo.Items.Clear();
                foreach (var tc in ToolchainDiscoveryService.Instance.DiscoverAll())
                    _toolchainCombo.Items.Add(tc.DisplayName + (tc.IsAvailable ? "  ✓" : "  ✗"));
                if (_toolchainCombo.Items.Count > 0) _toolchainCombo.SelectedIndex = 0;
            };
            tcRow.Children.Add(_refreshToolchainBtn);
            tcPanel.Children.Add(tcRow);
            // MSBuild 路径
            var msbRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            msbRow.Children.Add(new TextBlock { Text = "MSBuild：", VerticalAlignment = VerticalAlignment.Center });
            _msbuildPathBox = new TextBox { Width = 340, Margin = new Thickness(4, 0, 0, 0), Text = _props.PreferredMsbuildPath ?? string.Empty };
            msbRow.Children.Add(_msbuildPathBox);
            tcPanel.Children.Add(msbRow);
            // vcvarsall
            var vcRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            vcRow.Children.Add(new TextBlock { Text = "vcvarsall：", VerticalAlignment = VerticalAlignment.Center });
            _vcvarsPathBox = new TextBox { Width = 310, Margin = new Thickness(4, 0, 0, 0), Text = _props.VcVarsPath ?? string.Empty };
            vcRow.Children.Add(_vcvarsPathBox);
            tcPanel.Children.Add(vcRow);
            // MSVC 工具集版本
            var vctRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            vctRow.Children.Add(new TextBlock { Text = "MSVC 工具集：", VerticalAlignment = VerticalAlignment.Center });
            _vcToolsetCombo = new ComboBox { Width = 100, Margin = new Thickness(4, 0, 0, 0) };
            _vcToolsetCombo.Items.Add("v143"); _vcToolsetCombo.Items.Add("v142"); _vcToolsetCombo.Items.Add("v141");
            _vcToolsetCombo.SelectedItem = _props.VcToolsetVersion ?? "v143";
            vctRow.Children.Add(_vcToolsetCombo);
            tcPanel.Children.Add(vctRow);
            panel.Children.Add(tcPanel);

            // -- CAD 多版本编译 --
            panel.Children.Add(MakeHeader("CAD 多版本一次编译"));
            _multiCadCheck = new CheckBox
            {
                Content = "启用 CAD 多版本编译（一次开发，多版本输出）",
                IsChecked = _props.EnableMultiCadBuild,
                Margin = new Thickness(0, 4, 0, 4)
            };
            panel.Children.Add(_multiCadCheck);
            _cadTargetsList = new ListBox { Height = 120, Margin = new Thickness(0, 4, 0, 4) };
            if (_props.CadTargets.Count == 0)
            {
                // 自动检测
                _props.CadTargets = ToolchainDiscoveryService.Instance.AutoDetectCadVersions();
            }
            foreach (var t in _props.CadTargets)
                _cadTargetsList.Items.Add(DescribeCadTarget(t));
            panel.Children.Add(_cadTargetsList);
            var cadBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _addCadTargetBtn = new Button { Content = "+ 添加 CAD 版本", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
            _addCadTargetBtn.Click += (s, e) =>
            {
                var newTarget = new CadVersionTarget { CadVersion = "2024", TargetFramework = "net48", OutputSubDir = "CAD2024", IsEnabled = true };
                _props.CadTargets.Add(newTarget);
                _cadTargetsList.Items.Add(DescribeCadTarget(newTarget));
            };
            _removeCadTargetBtn = new Button { Content = "− 删除选中", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 0) };
            _removeCadTargetBtn.Click += (s, e) =>
            {
                int idx = _cadTargetsList.SelectedIndex;
                if (idx >= 0 && idx < _props.CadTargets.Count)
                {
                    _props.CadTargets.RemoveAt(idx);
                    _cadTargetsList.Items.RemoveAt(idx);
                }
            };
            var detectSdkBtn = new Button { Content = "检测本机 SDK", Padding = new Thickness(6, 2, 6, 2) };
            detectSdkBtn.Click += (s, e) => RefreshCadTargetList();
            cadBtnRow.Children.Add(_addCadTargetBtn);
            cadBtnRow.Children.Add(_removeCadTargetBtn);
            cadBtnRow.Children.Add(detectSdkBtn);
            panel.Children.Add(cadBtnRow);
            _autoNetLoadCheck = new CheckBox
            {
                Content = "构建后自动 NETLOAD 到 AutoCAD",
                IsChecked = _props.AutoNetLoad,
                Margin = new Thickness(0, 4, 0, 4)
            };
            panel.Children.Add(_autoNetLoadCheck);
            var cadExeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 8) };
            cadExeRow.Children.Add(new TextBlock { Text = "AutoCAD 路径：", VerticalAlignment = VerticalAlignment.Center });
            _cadExePathBox = new TextBox { Width = 290, Margin = new Thickness(4, 0, 0, 0), Text = _props.AutoCadExePath ?? string.Empty };
            cadExeRow.Children.Add(_cadExePathBox);
            panel.Children.Add(cadExeRow);

            // -- C++ / ARX 编译 --
            panel.Children.Add(MakeHeader("C++ / ARX 编译"));
            _useCppArxCheck = new CheckBox
            {
                Content = "使用 C++ 编译 ARX（而非 .NET）",
                IsChecked = _props.UseCppArx,
                Margin = new Thickness(0, 4, 0, 4)
            };
            panel.Children.Add(_useCppArxCheck);
            var archRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 8) };
            archRow.Children.Add(new TextBlock { Text = "编译架构：", VerticalAlignment = VerticalAlignment.Center });
            _cppArchCombo = new ComboBox { Width = 80, Margin = new Thickness(4, 0, 0, 0) };
            _cppArchCombo.Items.Add("x64"); _cppArchCombo.Items.Add("x86");
            _cppArchCombo.SelectedItem = _props.CppArch ?? "x64";
            archRow.Children.Add(_cppArchCombo);
            panel.Children.Add(archRow);

            // -- UG(NX) 二次开发 --
            panel.Children.Add(MakeHeader("UG(NX) 二次开发"));
            _isNxProjectCheck = new CheckBox
            {
                Content = "这是 UG(NX) 二次开发项目",
                IsChecked = _props.IsNxProject,
                Margin = new Thickness(0, 4, 0, 4)
            };
            panel.Children.Add(_isNxProjectCheck);
            var nxDirRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 4) };
            nxDirRow.Children.Add(new TextBlock { Text = "NX 安装目录：", VerticalAlignment = VerticalAlignment.Center });
            _nxInstallDirBox = new TextBox { Width = 260, Margin = new Thickness(4, 0, 0, 0), Text = _props.NxConfig?.NxInstallDir ?? string.Empty };
            nxDirRow.Children.Add(_nxInstallDirBox);
            var nxDetectBtn = new Button { Content = "🔍 检测", Padding = new Thickness(4, 1, 4, 1), Margin = new Thickness(4, 0, 0, 0) };
            nxDetectBtn.Click += (s, e) =>
            {
                var nx = ToolchainDiscoveryService.Instance.AutoDetectNx();
                _nxInstallDirBox.Text = nx.NxInstallDir ?? string.Empty;
                _nxVersionBox.Text = nx.NxVersion ?? string.Empty;
            };
            nxDirRow.Children.Add(nxDetectBtn);
            panel.Children.Add(nxDirRow);
            var nxVerRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 4) };
            nxVerRow.Children.Add(new TextBlock { Text = "NX 版本：", VerticalAlignment = VerticalAlignment.Center });
            _nxVersionBox = new TextBox { Width = 60, Margin = new Thickness(4, 0, 0, 0), Text = _props.NxConfig?.NxVersion ?? string.Empty };
            nxVerRow.Children.Add(_nxVersionBox);
            nxVerRow.Children.Add(new TextBlock { Text = "  API 类型：", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) });
            _nxApiTypeCombo = new ComboBox { Width = 100, Margin = new Thickness(4, 0, 0, 0) };
            _nxApiTypeCombo.Items.Add("NXOpen"); _nxApiTypeCombo.Items.Add("UFUNC"); _nxApiTypeCombo.Items.Add("GRIP");
            _nxApiTypeCombo.SelectedItem = _props.NxConfig?.ApiType ?? "NXOpen";
            nxVerRow.Children.Add(_nxApiTypeCombo);
            panel.Children.Add(nxVerRow);

            // -- LISP 编译打包 --
            if (_project.HasLisp)
            {
                panel.Children.Add(MakeHeader("LISP 编译/打包"));
                _compileFasCheck = new CheckBox { Content = "编译 LISP 为 FAS（需要 VLISP 编译器）", IsChecked = _props.CompileLispToFas, Margin = new Thickness(0, 4, 0, 4) };
                panel.Children.Add(_compileFasCheck);
                _packVlxCheck = new CheckBox { Content = "打包 LISP 为 VLX", IsChecked = _props.PackLispToVlx, Margin = new Thickness(0, 0, 0, 8) };
                panel.Children.Add(_packVlxCheck);
            }

            // -- 确定取消 --
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var okBtn = new Button { Content = "确定", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) => { SaveAndClose(); };
            var cancelBtn = new Button { Content = "取消", Padding = new Thickness(16, 4, 16, 4) };
            cancelBtn.Click += (s, e) => { DialogResult = false; Close(); };
            btnPanel.Children.Add(okBtn);
            btnPanel.Children.Add(cancelBtn);
            panel.Children.Add(btnPanel);

            scroll.Content = panel;
            Content = scroll;
        }

        private string DescribeCadTarget(CadVersionTarget target)
        {
            if (target == null)
            {
                return string.Empty;
            }
            string sdk = ProjectPreflight.ResolveCadSdk(target, _props);
            bool ready = sdk != null && System.IO.Directory.Exists(System.IO.Path.Combine(sdk, "inc"));
            return (target.IsEnabled ? "☑ " : "☐ ") + target.CadName + " " + target.CadVersion
                + " [" + target.TargetFramework + "] · " + (ready ? "SDK ✔" : "SDK ✘");
        }

        /// <summary>重新按当前配置探测 SDK，把"能不能编"直接标在版本列表里。</summary>
        private void RefreshCadTargetList()
        {
            if (_cadTargetsList == null)
            {
                return;
            }
            int selected = _cadTargetsList.SelectedIndex;
            _cadTargetsList.Items.Clear();
            foreach (CadVersionTarget target in _props.CadTargets)
            {
                _cadTargetsList.Items.Add(DescribeCadTarget(target));
            }
            if (selected >= 0 && selected < _cadTargetsList.Items.Count)
            {
                _cadTargetsList.SelectedIndex = selected;
            }
        }

        private void MoveItem(int delta)
        {
            int i = _lispOrderList.SelectedIndex;
            if (i < 0) return;
            int j = i + delta;
            if (j < 0 || j >= _lispOrderList.Items.Count) return;
            object tmp = _lispOrderList.Items[i];
            _lispOrderList.Items[i] = _lispOrderList.Items[j];
            _lispOrderList.Items[j] = tmp;
            _lispOrderList.SelectedIndex = j;
        }

        private void SaveAndClose()
        {
            _props.Configuration = _cfgCombo.SelectedIndex == 1 ? BuildConfiguration.Release : BuildConfiguration.Debug;
            _props.EnableObfuscation = _obfCheck.IsChecked == true;
            _props.ObfuscationLevel = _obfLevelCombo.SelectedIndex + 1;
            if (_lispLevelCombo != null)
                _props.LispProtectionLevel = _lispLevelCombo.SelectedIndex + 1;
            if (_startupBox != null)
                _props.StartupCommand = _startupBox.Text.Trim();
            if (_lispOrderList != null)
            {
                _props.LispLoadOrder = new List<string>();
                foreach (var item in _lispOrderList.Items)
                    _props.LispLoadOrder.Add(item.ToString());
            }
            _props.AutoCopyOutput = _autoCopyCheck.IsChecked == true;
            _props.CopyTargetDir = _copyTargetBox.Text.Trim();
            _props.ExtraBuildArgs = _extraArgsBox.Text.Trim();
            // 调试（CAD / UG 联动）
            _props.DebugHostKind = _debugHostKindCombo.SelectedItem?.ToString() ?? "Auto";
            _props.DebugHostPath = _debugHostPathBox.Text.Trim();
            _props.DebugCommand = _debugCommandBox.Text.Trim();
            _props.DebugFdclPath = _debugFdclBox.Text.Trim();
            _props.DebugFdclKey = _debugFdclKeyBox.Text.Trim();
            _props.DebugEnvironment = _debugEnvBox.Text.Trim();
            _props.DebugArguments = _debugArgsBox.Text.Trim();
            // 工具链
            _props.PreferredMsbuildPath = _msbuildPathBox.Text.Trim();
            _props.VcVarsPath = _vcvarsPathBox.Text.Trim();
            _props.VcToolsetVersion = _vcToolsetCombo.SelectedItem?.ToString() ?? "v143";
            // CAD 多版本
            _props.EnableMultiCadBuild = _multiCadCheck.IsChecked == true;
            _props.AutoNetLoad = _autoNetLoadCheck.IsChecked == true;
            _props.AutoCadExePath = _cadExePathBox.Text.Trim();
            // 更新选中状态
            for (int i = 0; i < _cadTargetsList.Items.Count && i < _props.CadTargets.Count; i++)
                _props.CadTargets[i].IsEnabled = _cadTargetsList.Items[i].ToString().StartsWith("☑");
            // C++ / ARX
            _props.UseCppArx = _useCppArxCheck.IsChecked == true;
            _props.CppArch = _cppArchCombo.SelectedItem?.ToString() ?? "x64";
            // UG(NX)
            _props.IsNxProject = _isNxProjectCheck.IsChecked == true;
            _props.NxConfig = new NxDevConfig
            {
                NxInstallDir = _nxInstallDirBox.Text.Trim(),
                NxVersion = _nxVersionBox.Text.Trim(),
                ApiType = _nxApiTypeCombo.SelectedItem?.ToString() ?? "NXOpen"
            };
            // LISP 编译
            if (_compileFasCheck != null) _props.CompileLispToFas = _compileFasCheck.IsChecked == true;
            if (_packVlxCheck != null) _props.PackLispToVlx = _packVlxCheck.IsChecked == true;
            _props.Save(_project.Path);
            DialogResult = true;
            Close();
        }

        private TextBlock MakeHeader(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Margin = new Thickness(0, 8, 0, 2)
            };
        }

        private string MakeRelative(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return string.Empty;
            string root = _project?.RootDirectory;
            if (string.IsNullOrEmpty(root)) return fullPath;
            try
            {
                return Path.GetRelativePath(root, fullPath);
            }
            catch
            {
                return Path.GetFileName(fullPath);
            }
        }

        /// <summary>获取当前项目属性（对话框关闭后可调用）。</summary>
        public ProjectProperties Properties => _props;
    }
}
