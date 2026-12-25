using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using FreePressIde.Cpp;
using FreePressIde.Editing;
using FreePressIde.Features;
using FreePressIde.Project;

namespace FreePressIde
{
    /// <summary>
    /// C++ 二次开发（ObjectARX / NX Open）的 UI 入口：
    /// 新建工程、编译、部署、调试、API 索引与使用报告。
    /// 构建/调试实际调用的是 VS 的 MSBuild 与调试引擎，不是自研编译器。
    /// </summary>
    public partial class MainWindow
    {
        private Process _cppBuildProcess;
        private CppProjectInfo _cppProject;
        private bool _cppMultiBuildRunning;
        private List<CppBuildVariant> _cppMultiBuildQueue = new List<CppBuildVariant>();
        private int _cppMultiBuildIndex;
        private CppProjectInfo _cppMultiBuildProject;
        private CppProjectConfig _cppMultiBuildConfig;
        private List<string> _cppMultiBuildOk = new List<string>();
        private List<string> _cppMultiBuildFail = new List<string>();
        private string _cppMultiBuildFirstError;

        public CppProjectInfo ActiveCppProject
        {
            get
            {
                if (_cppProject != null && File.Exists(_cppProject.Path))
                {
                    return _cppProject;
                }
                string path = ResolveCppProjectPath();
                _cppProject = string.IsNullOrEmpty(path) ? null : CppProjectInfo.Load(path);
                return _cppProject;
            }
        }

        // ---------------- 菜单接线 ----------------

        private void WireCppMenu()
        {
            if (miCppNewArx != null) miCppNewArx.Click += (s, e) => CppNewProject(true);
            if (miCppNewNx != null) miCppNewNx.Click += (s, e) => CppNewProject(false);
            if (miCppOpen != null) miCppOpen.Click += (s, e) => CppOpenProject();
            if (miCppBuild != null) miCppBuild.Click += (s, e) => BuildCpp();
            if (miCppBuildAll != null) miCppBuildAll.Click += (s, e) => BuildCppAllVersions();
            if (miCppDeploy != null) miCppDeploy.Click += (s, e) => DeployCpp();
            if (miCppDebug != null) miCppDebug.Click += (s, e) => DebugCpp();
            if (miCppAttach != null) miCppAttach.Click += (s, e) => AttachCpp();
            if (miCppEnv != null) miCppEnv.Click += (s, e) => CppEnvironmentCheck();
            if (miCppApiStatus != null) miCppApiStatus.Click += (s, e) => CppApiStatusReport();
            if (miCppApiRebuild != null) miCppApiRebuild.Click += (s, e) => CppApiRebuild();
            if (miCppApiReport != null) miCppApiReport.Click += (s, e) => CppApiFileReport();
        }

        /// <summary>命令面板里也注册一份，Ctrl+Shift+P 能直接搜到。</summary>
        private void RegisterCppCommands()
        {
            CommandRegistry.Instance.RegisterRange(new[]
            {
                Cmd("cpp.newArx", "C++：新建 ObjectARX 工程", "C++", null, () => CppNewProject(true)),
                Cmd("cpp.newNx", "C++：新建 NX Open 工程", "C++", null, () => CppNewProject(false)),
                Cmd("cpp.open", "C++：打开 .vcxproj 工程", "C++", null, CppOpenProject),
                Cmd("cpp.build", "C++：编译当前工程", "C++", "Ctrl+F7", BuildCpp),
                Cmd("cpp.buildAll", "C++：多版本同时编译（全部 ARX SDK × C++ 工具集）", "C++", "Ctrl+Shift+F7", BuildCppAllVersions),
                Cmd("cpp.deploy", "C++：部署产物到 CAD", "C++", null, DeployCpp),
                Cmd("cpp.debug", "C++：用 VS 启动调试", "C++", null, DebugCpp),
                Cmd("cpp.attach", "C++：附加到 CAD 进程", "C++", null, AttachCpp),
                Cmd("cpp.env", "C++：环境自检（VS/SDK/CAD）", "C++", null, CppEnvironmentCheck),
                Cmd("cpp.apiStatus", "C++：API 索引状态", "C++", null, CppApiStatusReport),
                Cmd("cpp.apiReport", "C++：当前文件 API 使用报告", "C++", null, CppApiFileReport)
            });
        }

        // ---------------- 新建 / 打开 ----------------

        private void CppNewProject(bool arx)
        {
            Microsoft.Win32.SaveFileDialog dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = arx ? "新建 ObjectARX 工程" : "新建 NX Open 工程",
                Filter = "Visual C++ 工程 (*.vcxproj)|*.vcxproj",
                FileName = arx ? "MyArxApp" : "MyNxApp",
                OverwritePrompt = false,
                AddExtension = true,
                DefaultExt = ".vcxproj"
            };
            if (dlg.ShowDialog() != true)
            {
                return;
            }
            string dir = Path.GetDirectoryName(dlg.FileName);
            string name = Path.GetFileNameWithoutExtension(dlg.FileName);
            CppProjectTemplates.CreateResult r = arx
                ? CppProjectTemplates.CreateObjectArx(dir, name)
                : CppProjectTemplates.CreateNxOpen(dir, name);
            Log(r.Message);
            if (!string.IsNullOrEmpty(r.SdkWarning))
            {
                Log("⚠ " + r.SdkWarning);
            }
            if (!r.Success)
            {
                MessageBox.Show(r.Message, "C++ 工程", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SetStatus(r.Message);
            OpenProject(r.ProjectPath);
            string cpp = Path.Combine(dir, name + ".cpp");
            if (File.Exists(cpp))
            {
                OpenEditor(cpp);
            }
            // 顺手把 API 索引预热，后面补全/悬停才有内容
            EnsureCppApiLoaded();
        }

        private void CppOpenProject()
        {
            Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开 C++ 工程",
                Filter = "Visual C++ 工程 (*.vcxproj)|*.vcxproj|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                OpenProject(dlg.FileName);
                EnsureCppApiLoaded();
            }
        }

        // ---------------- 编译 ----------------

        /// <summary>当前目标是不是 C++ 工程（决定 Build/Run 走哪条链路）。</summary>
        private bool IsCppTarget()
        {
            if (ActiveCppProject != null)
            {
                return true;
            }
            CodeEditor editor = CurrentEditor();
            return editor != null && CppLanguageService.IsCppFile(editor.FilePath);
        }

        /// <summary>Build() 分发给 C++ 的入口。</summary>
        private void BuildCpp()
        {
            CppProjectInfo proj = ActiveCppProject;
            if (proj == null)
            {
                Log("当前没有可编译的 C++ 工程（.vcxproj）。请先「C++ → 新建 / 打开工程」。");
                SetStatus("没有 C++ 工程");
                return;
            }
            if (_cppMultiBuildRunning)
            {
                Log("C++ 多版本构建正在进行中。");
                return;
            }
            if (_cppBuildProcess != null && !_cppBuildProcess.HasExited)
            {
                Log("C++ 构建正在进行中。");
                return;
            }
            VsInstallInfo vs = CppBuildService.FindVs();
            if (vs == null || !vs.IsUsable)
            {
                string msg = "没有找到 Visual Studio C++ 工具链（MSBuild.exe）。请安装 VS2022/2026 并勾选「使用 C++ 的桌面开发」。";
                Log(msg);
                MessageBox.Show(msg, "C++ 编译", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            CppProjectConfig config = PickCppConfig(proj);
            buildOutput.Items.Clear();
            FreePressIde.Diagnostics.DiagnosticHub.RemoveWhere(d =>
                d.Phase == "构建" && string.Equals(d.ProjectPath, proj.Path, StringComparison.OrdinalIgnoreCase));
            bottomTabs.SelectedIndex = 0;
            SetStatus("正在编译 C++（" + config.Name + "|" + config.Platform + "）…");
            Log("开始编译 C++：" + proj.Name + "  [" + proj.Kind + "]  " + config.Name + "|" + config.Platform);
            Log("MSBuild：" + vs.MsBuild);
            if (!string.IsNullOrEmpty(proj.PlatformToolset))
            {
                Log("工程工具集：" + proj.PlatformToolset + "（可用：" + string.Join(", ", vs.Toolsets.Distinct()) + "）");
            }

            try
            {
                _cppBuildProcess = CppBuildService.Build(proj, config, line =>
                {
                    ReportCppBuildLine(proj, line);
                });
            }
            catch (Exception ex)
            {
                Log("启动编译失败：" + ex.Message);
                SetStatus("C++ 编译启动失败");
                return;
            }

            _cppBuildProcess.Exited += (s, e) =>
            {
                SafeUi(() =>
                {
                    int exit = 0;
                    try { exit = _cppBuildProcess.ExitCode; } catch { }
                    if (exit == 0)
                    {
                        string output = CppBuildService.FindOutput(proj, config);
                        SetStatus("C++ 编译成功" + (output != null ? "：" + Path.GetFileName(output) : "") + "。");
                        Log("C++ 编译成功（退出码 0）" + (output != null ? "，产物 " + output : "，但没找到 DLL/EXE 产物"));
                        if (output != null)
                        {
                            Log("下一步：「C++ → 部署到 CAD」或「C++ → 用 VS 启动调试」。");
                        }
                        else
                        {
                            Log(CppBuildService.ExplainMissingOutput(proj, config));
                        }
                    }
                    else
                    {
                        SetStatus("C++ 编译失败（退出码 " + exit + "）。");
                        Log("C++ 编译失败，退出码 " + exit + "。");
                        foreach (object item in buildOutput.Items)
                        {
                            string line = item as string;
                            if (line == null) continue;
                            CppBuildIssue first = CppBuildService.ParseLine(line);
                            if (first != null && first.IsError && first.HasLocation && File.Exists(first.File))
                            {
                                Log("第一个错误：" + first);
                                JumpToLocation(first.File, first.Line, first.Column);
                                break;
                            }
                        }
                    }
                    _cppBuildProcess = null;
                });
            };
        }

        private CppProjectConfig PickCppConfig(CppProjectInfo proj)
        {
            ProjectProperties props = ProjectProperties.Load(_activeProjectPath);
            string cfgName = props.Configuration == BuildConfiguration.Release ? "Release" : "Debug";
            CppProjectConfig cfg = proj.GetConfig(cfgName, "x64");
            if (cfg == null)
            {
                cfg = new CppProjectConfig { Name = cfgName, Platform = "x64" };
            }
            return cfg;
        }

        private void ReportCppBuildLine(CppProjectInfo proj, string line)
        {
            string language = proj.Kind.IndexOf("GRX", StringComparison.OrdinalIgnoreCase) >= 0
                ? "GRX"
                : proj.Kind.IndexOf("NX", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "NXOpen"
                    : "C++";
            string cadHost = proj.Kind.IndexOf("GRX", StringComparison.OrdinalIgnoreCase) >= 0
                ? "GstarCAD"
                : proj.Kind.IndexOf("NX", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "NX"
                    : "AutoCAD";
            FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(line, language, cadHost, "构建", proj.Path);
            CppBuildIssue issue = CppBuildService.ParseLine(line);
            SafeUi(() =>
            {
                buildOutput.Items.Add(issue != null
                    ? (issue.IsError ? "❌ " : "⚠ ") + line
                    : line);
            });
        }

        // ---------------- 多版本同时编译（全部 ARX SDK × C++ 工具集） ----------------

        /// <summary>
        /// 与 ARX 项目 build_arx.ps1 同一思路：一份 vcxproj，按 SDK / 工具集逐个覆盖 MSBuild 属性，
        /// 每个变体独立 TargetName / OutDir / IntDir，顺序编译后汇总成功与失败清单。
        /// </summary>
        private void BuildCppAllVersions()
        {
            if (_cppMultiBuildRunning || (_cppBuildProcess != null && !_cppBuildProcess.HasExited))
            {
                Log("C++ 构建正在进行中。");
                return;
            }
            CppProjectInfo proj = ActiveCppProject;
            if (proj == null)
            {
                Log("当前没有可编译的 C++ 工程（.vcxproj）。请先「C++ → 新建 / 打开工程」。");
                SetStatus("没有 C++ 工程");
                return;
            }
            VsInstallInfo vs = CppBuildService.FindVs();
            if (vs == null || !vs.IsUsable)
            {
                string msg = "没有找到 Visual Studio C++ 工具链（MSBuild.exe）。请安装 VS2022/2026 并勾选「使用 C++ 的桌面开发」。";
                Log(msg);
                MessageBox.Show(msg, "C++ 多版本编译", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            CppProjectConfig config = PickCppConfig(proj);
            CppMultiBuildPlan plan = CppMultiBuildService.CreatePlan(proj, config);

            buildOutput.Items.Clear();
            FreePressIde.Diagnostics.DiagnosticHub.RemoveWhere(d =>
                d.Phase == "构建" && string.Equals(d.ProjectPath, proj.Path, StringComparison.OrdinalIgnoreCase));
            bottomTabs.SelectedIndex = 0;
            Log("========== C++ 多版本同时编译 ==========");
            Log("工程：" + proj.Path + "  [" + proj.Kind + "]");
            Log("MSBuild：" + vs.MsBuild);
            foreach (string note in plan.Notes)
            {
                Log("  " + note);
            }
            Log(plan.SummaryText());
            if (plan.Variants.Count == 0)
            {
                Log("没有可执行的编译变体，请检查 SDK / 工具集安装情况。");
                SetStatus("多版本编译未启动：缺少 SDK 或工具集");
                return;
            }
            foreach (CppBuildVariant v in plan.Variants)
            {
                Log("  - " + v.Label + " → " + v.ExpectedOutput);
            }

            _cppMultiBuildRunning = true;
            _cppMultiBuildQueue = plan.Variants;
            _cppMultiBuildIndex = 0;
            _cppMultiBuildProject = proj;
            _cppMultiBuildConfig = config;
            _cppMultiBuildOk = new List<string>();
            _cppMultiBuildFail = new List<string>();
            _cppMultiBuildFirstError = null;
            SetStatus("多版本编译 0/" + _cppMultiBuildQueue.Count + " …");
            StartNextCppMultiBuild();
        }

        private void StartNextCppMultiBuild()
        {
            if (!_cppMultiBuildRunning)
            {
                return;
            }
            CppProjectInfo proj = _cppMultiBuildProject;
            CppProjectConfig config = _cppMultiBuildConfig;
            if (_cppMultiBuildIndex >= _cppMultiBuildQueue.Count)
            {
                FinishCppMultiBuild();
                return;
            }

            int total = _cppMultiBuildQueue.Count;
            int index = _cppMultiBuildIndex;
            CppBuildVariant variant = _cppMultiBuildQueue[index];
            Log("");
            Log("=== [" + (index + 1) + "/" + total + "] " + variant.Label + " ===");
            Log("  参数：" + variant.ExtraArgs);
            SetStatus("正在编译 " + (index + 1) + "/" + total + "：" + variant.Label);

            Process proc;
            try
            {
                proc = CppMultiBuildService.StartVariantBuild(proj, config, variant, line =>
                {
                    ReportCppBuildLine(proj, line);
                    if (_cppMultiBuildFirstError == null)
                    {
                        CppBuildIssue issue = CppBuildService.ParseLine(line);
                        if (issue != null && issue.IsError && issue.HasLocation)
                        {
                            _cppMultiBuildFirstError = issue.ToString();
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                _cppMultiBuildFail.Add(variant.Label + "（启动失败：" + ex.Message + "）");
                Log("✘ 启动失败：" + ex.Message);
                _cppMultiBuildIndex++;
                StartNextCppMultiBuild();
                return;
            }

            _cppBuildProcess = proc;
            proc.Exited += (s, e) =>
            {
                int exit = 0;
                try { exit = proc.ExitCode; } catch { }
                SafeUi(() =>
                {
                    _cppBuildProcess = null;
                    string output = exit == 0 ? CppMultiBuildService.ResolveVariantOutput(variant) : null;
                    if (exit == 0 && output != null)
                    {
                        _cppMultiBuildOk.Add(variant.Label + " → " + output);
                        Log("✔ 成功：" + variant.Label + " → " + output);
                    }
                    else
                    {
                        string reason = exit == 0 ? "未找到产物 " + variant.ExpectedOutput : "退出码 " + exit;
                        _cppMultiBuildFail.Add(variant.Label + "（" + reason + "）");
                        Log("✘ 失败：" + variant.Label + "（" + reason + "）");
                    }
                    _cppMultiBuildIndex++;
                    StartNextCppMultiBuild();
                });
            };
        }

        private void FinishCppMultiBuild()
        {
            int ok = _cppMultiBuildOk.Count;
            int fail = _cppMultiBuildFail.Count;
            Log("");
            Log("========== 多版本编译汇总 ==========");
            Log("成功 " + ok + " 个，失败 " + fail + " 个，共 " + (ok + fail) + " 个变体");
            foreach (string s in _cppMultiBuildOk)
            {
                Log("  ✔ " + s);
            }
            foreach (string s in _cppMultiBuildFail)
            {
                Log("  ✘ " + s);
            }
            if (!string.IsNullOrEmpty(_cppMultiBuildFirstError))
            {
                Log("第一个错误位置：" + _cppMultiBuildFirstError);
            }
            SetStatus(fail == 0
                ? "多版本编译成功（" + ok + " 个变体）"
                : "多版本编译完成：" + ok + " 成功，" + fail + " 失败");
            _cppMultiBuildRunning = false;
            _cppMultiBuildQueue = new List<CppBuildVariant>();
            _cppMultiBuildIndex = 0;
            _cppMultiBuildProject = null;
            _cppMultiBuildConfig = null;
        }

        private string ResolveCppProjectPath()
        {
            if (_project != null && !string.IsNullOrEmpty(_project.CppProjectPath) && File.Exists(_project.CppProjectPath))
            {
                return _project.CppProjectPath;
            }
            if (!string.IsNullOrEmpty(_activeProjectPath))
            {
                if (File.Exists(_activeProjectPath) && CppProjectInfo.IsCppProjectFile(_activeProjectPath))
                {
                    return _activeProjectPath;
                }
                // 目录工程：向下找一层 vcxproj
                if (Directory.Exists(_activeProjectPath))
                {
                    string hit = Directory.GetFiles(_activeProjectPath, "*.vcxproj", SearchOption.AllDirectories).FirstOrDefault();
                    if (hit != null)
                    {
                        return hit;
                    }
                }
            }
            string current = CurrentFilePath();
            if (!string.IsNullOrEmpty(current) && CppLanguageService.IsCppFile(current))
            {
                string dir = Path.GetDirectoryName(current);
                while (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    string hit = Directory.GetFiles(dir, "*.vcxproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
                    if (hit != null)
                    {
                        return hit;
                    }
                    dir = Path.GetDirectoryName(dir);
                }
            }
            return null;
        }

        private string CurrentFilePath()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                return null;
            }
            TabItem tab = editor.Parent as TabItem;
            if (tab == null && editor.Parent is Grid)
            {
                tab = (editor.Parent as Grid).TemplatedParent as TabItem;
            }
            return editor.FilePath;
        }

        // ---------------- 部署 / 调试 ----------------

        private void DeployCpp()
        {
            CppProjectInfo proj = ActiveCppProject;
            if (proj == null)
            {
                Log("没有活动的 C++ 工程。");
                return;
            }
            CppProjectConfig config = PickCppConfig(proj);
            string dll = CppBuildService.FindOutput(proj, config);
            if (dll == null)
            {
                Log(CppBuildService.ExplainMissingOutput(proj, config));
                SetStatus("没有可部署的产物");
                return;
            }
            CppBuildService.DeployResult r = CppBuildService.Deploy(proj, dll);
            Log(r.Message);
            if (!string.IsNullOrEmpty(r.LoadCommand))
            {
                Log("加载方式：");
                foreach (string line in r.LoadCommand.Split('\n'))
                {
                    Log("  " + line.Trim());
                }
                try
                {
                    Clipboard.SetText(r.LoadCommand);
                    Log("（加载命令已复制到剪贴板）");
                }
                catch
                {
                }
            }
            SetStatus(r.Success ? "已部署：" + Path.GetFileName(r.DeployedPath) : "部署失败");
        }

        private void DebugCpp()
        {
            CppProjectInfo proj = ActiveCppProject;
            if (proj == null)
            {
                Log("没有活动的 C++ 工程。");
                return;
            }
            CppDebugService.Result cfg = CppDebugService.ConfigureForCad(proj);
            Log(cfg.Message);
            CppDebugService.Result start = CppDebugService.StartDebug(proj);
            Log(start.Message);
            if (!string.IsNullOrEmpty(start.Command))
            {
                Log("命令：" + start.Command);
            }
            SetStatus(start.Success ? "已用 VS 启动调试" : "调试启动失败");
            if (!start.Success)
            {
                MessageBox.Show(start.Message, "C++ 调试", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void AttachCpp()
        {
            CppProjectInfo proj = ActiveCppProject;
            bool nx = proj != null && proj.Kind == "NX Open";
            CppDebugService.Result r = CppDebugService.AttachToCad(nx);
            Log(r.Message);
            if (!string.IsNullOrEmpty(r.Command))
            {
                Log("命令：" + r.Command);
            }
            SetStatus(r.Success ? "已发起附加" : r.Message);
        }

        private void CppEnvironmentCheck()
        {
            CppProjectInfo proj = ActiveCppProject;
            string kind = proj != null ? proj.Kind : "ObjectARX";
            Log("=== C++ 开发环境自检（" + kind + "）===");
            foreach (string line in CppDebugService.DiagnoseEnvironment(kind))
            {
                Log("  " + line);
            }
            if (!string.Equals(kind, "NX Open", StringComparison.OrdinalIgnoreCase))
            {
                List<CppArxSdkInfo> sdks = CppMultiBuildService.FindObjectArxSdks();
                Log("  多版本编译可用 SDK：" + (sdks.Count > 0
                    ? string.Join(" / ", sdks.Select(s => s.DisplayLabel + " @ " + s.Root))
                    : "未检测到 ObjectARX SDK"));
            }
            if (proj != null)
            {
                Log("  工程：" + proj.Path);
                Log("  " + proj.Summary().Replace("\n", "\n  "));
            }
            else
            {
                Log("  （当前没有打开 C++ 工程）");
            }
        }

        // ---------------- API 索引 ----------------

        private void EnsureCppApiLoaded()
        {
            CppApiCatalog catalog = CppApiCatalog.Instance;
            if (catalog.IsLoaded)
            {
                return;
            }
            Log("正在建立 C++ API 索引（扫描 ObjectARX / NX Open 头文件，首次约需数秒）…");
            catalog.EnsureLoadedAsync(st =>
            {
                SafeUi(() =>
                {
                    Log(st.ToText());
                    SetStatus(st.Loaded ? "C++ API 索引就绪" : "C++ API 索引失败");
                });
            });
        }

        private void CppApiStatusReport()
        {
            CppApiCatalog catalog = CppApiCatalog.Instance;
            CppApiStatus st = catalog.Status;
            Log(st.ToText());
            if (st.Loaded)
            {
                Log("  ARX SDK：" + (st.ObjectArxRoot ?? "未找到"));
                Log("  NX 根目录：" + (st.NxRoot ?? "未找到"));
                Log("  缓存：" + catalog.CacheFile);
                Log("  示例查询 acedRegCmds → " + catalog.Search("acedRegCmds", 3).Count + " 条");
                Log("  示例查询 UF_MODL_create_block1 → " + catalog.Search("UF_MODL_create_block1", 3).Count + " 条");
            }
            else
            {
                EnsureCppApiLoaded();
            }
            SetStatus(st.ToText());
        }

        private void CppApiRebuild()
        {
            CppApiCatalog catalog = CppApiCatalog.Instance;
            Log("重建 C++ API 索引（忽略缓存）…");
            Task.Run(() =>
            {
                CppApiStatus st = catalog.Rebuild(msg => SafeUi(() => Log("  " + msg)));
                SafeUi(() =>
                {
                    Log(st.ToText());
                    SetStatus(st.Loaded ? "C++ API 索引已重建" : "索引失败：" + st.Error);
                });
            });
        }

        private void CppApiFileReport()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                Log("没有打开的编辑器。");
                return;
            }
            string path = editor.FilePath;
            if (!CppLanguageService.IsCppFile(path))
            {
                Log("当前文件不是 C++（" + (path ?? "未命名") + "）。");
                SetStatus("当前文件不是 C++");
                return;
            }
            string report = CppLanguageService.ApiUsageReport(editor.Text, path);
            Log("========== API 使用报告 ==========");
            foreach (string line in report.Split('\n'))
            {
                Log(line.TrimEnd('\r'));
            }
            SetStatus("已生成 API 使用报告");
        }
    }
}
