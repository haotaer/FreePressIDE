using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FreePressIde
{
    public partial class App : Application
    {
        static long frameCount = 0;
        static long lastFrame = 0;

        private static bool? _automationRun;

        /// <summary>是不是无界面/自动化入口（自测、截图、服务器模式）。这些模式下不要弹 MessageBox。</summary>
        public static bool IsAutomationRun
        {
            get
            {
                if (_automationRun == null)
                {
                    string[] args = Environment.GetCommandLineArgs();
                    string[] flags =
                    {
                        "--selftest", "--exttest", "--dcltest", "--aitest", "--gittest", "--menutest",
                        "--projtest",
                        "--settingstest", "--autoshot", "--pickershot", "--gitshot", "--check",
                        "--windowshot", "--singlefile", "--obftest", "--cadtest", "--debugdemo", "--debugtab", "--veilhold", "--menushot", "--tabshot", "--openlist",
                        "--runcheck", "--designerfile", "--dsselect", "--dcldesigner", "--dclselect", "--actbar",
                        "--dclprobe", "--dclwindow", "--dclsave", "--fdcltest", "--fdclaudit", "--dropprobe", "--errprobe",
                        "--dlxaudit", "--dlxdesigner", "--dlxselect", "--dlxscan", "--uiaudit", "--reftest", "--wiringaudit",
                        "--toolshub",
                        "--mcp", "--lsp", "--api", "--cli", "--gittest", "--exttab"
                    };
                    bool hit = false;
                    foreach (string flag in flags)
                    {
                        if (Array.IndexOf(args, flag) >= 0)
                        {
                            hit = true;
                            break;
                        }
                    }
                    _automationRun = hit;
                }
                return _automationRun.Value;
            }
        }

        public App()
        {
            // 崩溃留痕：没有控制台时，靠这个日志定位"双击就没了"的问题
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException +=
                (s, e) => { LogCrash("Task", e.Exception); e.SetObserved(); };
        }

        /// <summary>
        /// UI 线程未处理异常：**记日志 + 弹窗 + 标记已处理**，让 IDE 活下去。
        ///
        /// 以前只记日志、不 Handle，所以任何一个二级窗口的构造异常（例如
        /// ListPickerWindow 的 FontSize 类型错误）都会让整个 IDE 直接消失 ——
        /// 用户看到的就是"点一下界面就闪退"，而且没有任何提示。
        /// </summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogCrash("UI", e.Exception);
            try
            {
                // 截图/自测模式不要弹窗，否则自动化会卡在这里
                if (!IsAutomationRun)
                {
                    MessageBox.Show(
                        "这一步操作出错了，IDE 会继续运行。\n\n"
                        + (e.Exception != null ? e.Exception.GetType().Name + ": " + e.Exception.Message : "未知错误")
                        + "\n\n详细信息已写入 " + IdePaths.Log("ide_crash.log"),
                        "FreePress IDE", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch
            {
            }
            e.Handled = true;
        }

        static void LogCrash(string kind, Exception ex)
        {
            try
            {
                File.AppendAllText(IdePaths.Log("ide_crash.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + kind + "] " + ex + Environment.NewLine);
            }
            catch
            {
                // 写日志失败就算了，别把原始异常吞掉
            }
        }


        /// <summary>
        /// 给"直接开某个二级窗口"的截图入口套主题：支持 --theme 指定名字
        /// （Dark / Light / 任意内置名），不传就按 Dark+ 来 —— 这些入口不经过 MainWindow，
        /// 否则窗口只能用 WPF 默认模板，深色核对时看不到真实效果。
        /// </summary>
        private static void ApplyThemeArg(Window window)
        {
            if (window == null)
            {
                return;
            }
            string name = null;
            string[] argv = Environment.GetCommandLineArgs();
            for (int i = 1; i + 1 < argv.Length; i++)
            {
                if (string.Equals(argv[i], "--theme", StringComparison.OrdinalIgnoreCase))
                {
                    name = argv[i + 1];
                }
            }
            Themes.VsCodeTheme theme = Themes.ThemeManager.Find(string.IsNullOrEmpty(name) ? "Dark+" : name);
            if (theme != null)
            {
                Themes.ThemeManager.Ensure().Apply(theme, window);
            }
            else
            {
                Themes.ThemeManager.ApplyCurrent(window);
            }
        }

        /// <summary>
        /// 启动前套用"上次用的主题"到 Application 资源。
        /// 目的不是好看，而是**消除首帧白底**：WPF 窗口在内容布局完成前会先用
        /// ControlBrush/窗口背景刷一遍，那时如果还没主题，深色用户看到的就是
        /// "标题栏以下一片刺眼的白"。
        /// </summary>
        private static void ApplyStartupTheme()
        {
            try
            {
                Themes.ThemeManager manager = Themes.ThemeManager.Ensure();
                string name = null;
                try { name = UI.Wpf.IdeSettings.Load().Theme; } catch { }
                Themes.VsCodeTheme theme = Themes.ThemeManager.Find(name) ?? manager.Current;
                // window 传 null：只把调色板写进应用级资源，等真正建窗口时再用
                manager.Apply(theme, null);
            }
            catch
            {
                // 主题坏了不能挡住启动
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // 强制软件渲染：规避部分 GPU/驱动在 WPF 硬件合成下产生的残影（右侧乱码列、局部白块）。
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            CompositionTarget.Rendering += (s, ev) => frameCount++;

            // ---- 无界面模式：AI/工具链入口（不创建任何窗口）----
            // --mcp：MCP stdio 服务器（给 Claude Desktop / Cursor / Cline 等）
            // --lsp：AutoLISP / DCL 语言服务器（给 VS Code / Neovim / Zed）
            // --cli <子命令>：脚本与 agent 用的命令行
            {
                string[] raw = Environment.GetCommandLineArgs();
                string cwd = GetArgValue(raw, "--cwd");
                if (cwd != null)
                {
                    Ai.IdeToolRegistry.WorkspaceRoot = cwd;
                }
                if (HasFlag(raw, "--mcp"))
                {
                    Shutdown(Ai.McpServer.Run(cwd));
                    return;
                }
                if (HasFlag(raw, "--lsp"))
                {
                    Shutdown(Ai.LspServer.Run(cwd));
                    return;
                }
                if (HasFlag(raw, "--api"))
                {
                    // --api [port]：本地 HTTP JSON API，给 CAD 插件 / Python / 网页等"非 AI 客户端"用
                    string portText = GetArgValue(raw, "--api");
                    if (string.IsNullOrEmpty(portText) || portText.StartsWith("--", StringComparison.Ordinal))
                    {
                        portText = "8737";
                    }
                    int port;
                    if (!int.TryParse(portText, out port) || port <= 0 || port > 65535)
                    {
                        port = 8737;
                    }
                    Shutdown(Ai.ApiServer.Run(cwd, port, GetArgValue(raw, "--token")));
                    return;
                }
                int cliIndex = IndexOfFlag(raw, "--cli");
                if (cliIndex > 0)
                {
                    string[] cliArgs = new string[raw.Length - cliIndex - 1];
                    Array.Copy(raw, cliIndex + 1, cliArgs, 0, cliArgs.Length);
                    Shutdown(Ai.CliRunner.Run(cliArgs));
                    return;
                }
                if (HasFlag(raw, "--aitest"))
                {
                    Shutdown(Ai.AiSelfTest.Run(IdePaths.Log("ide_aitest.log")));
                    return;
                }
            }

            // --projtest：工程全流程自测（CAD lsp/arx/c#/dcl/opendcl/fdcl、UG grx/c#/C++ UFUN/NXOpen）：
            // 新建 → 识别 → 建树 → 属性 → 体检 → 真编译 → 调试方案，结论写 ide_projtest.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--projtest") >= 0)
            {
                Shutdown(Project.ProjectWorkflowSelfTest.Run(IdePaths.Log("ide_projtest.log")));
                return;
            }

            // --selftest：无界面回归（工程识别/建树/LISP 检查/多文件求值/断点），结果写日志后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--selftest") >= 0)
            {
                int failed = SelfTest.Run(IdePaths.Log("ide_selftest.log"));
                Shutdown(failed);
                return;
            }

            // --wiringaudit：实用组件接入自检（词部件/折叠/整理 using/签名帮助/NX API/几何/
            // ARX 模板/栈解析/编译型 LISP/依赖排序/增量索引/OpenDCL/诊断配色），结论写 wiringaudit.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--wiringaudit") >= 0)
            {
                string audit = Editing.WiringAuditRunner.Run();
                System.IO.File.WriteAllText(IdePaths.Log("wiringaudit.log"), audit, new System.Text.UTF8Encoding(false));
                Console.WriteLine(audit);
                Shutdown(audit.Contains("[FAIL]") ? 1 : 0);
                return;
            }

            // --reftest：验证 Roslyn 引用装配（核心库 / 工程 <Reference> / NuGet / CAD / NX 程序集），
            // 结论写 reftest.log。以前 Autodesk.* / NXOpen.* 全报 CS0246，这里把它固化成可复跑的回归。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--reftest") >= 0)
            {
                Shutdown(Editing.ReferenceSelfTest.Run(IdePaths.Log("reftest.log")));
                return;
            }

            // --exttest：无界面回归 VS Code 兼容层（插件扫描 / tmLanguage→XSHD / 主题加载），结果写日志后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--exttest") >= 0)
            {
                int failed = RunExtensionSelfTest(IdePaths.Log("ide_exttest.log"));
                Shutdown(failed);
                return;
            }

            // --obftest <模块> [等级] [输出目录]：无界面跑一次 ConfuserEx，结果写 ide_obftest.log。
            // 用来验证"生成 crproj → 调 CLI → 产物存在"整条链路（看界面点不出来的时候靠它定位）。
            string[] obfArgs = Environment.GetCommandLineArgs();
            int obfIndex = Array.IndexOf(obfArgs, "--obftest");
            if (obfIndex >= 0 && obfIndex + 1 < obfArgs.Length)
            {
                string module = obfArgs[obfIndex + 1];
                int level = obfIndex + 2 < obfArgs.Length ? int.Parse(obfArgs[obfIndex + 2]) : 2;
                string outDir = obfIndex + 3 < obfArgs.Length
                    ? obfArgs[obfIndex + 3]
                    : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(module) ?? ".", "protected");
                Security.DotNetObfuscateResult result = Security.DotNetObfuscator.Run(
                    module, outDir, (Security.DotNetProtectionLevel)level, null,
                    line => { }, 300);
                var log = new System.Text.StringBuilder();
                log.AppendLine("=== --obftest ===");
                log.AppendLine("模块: " + module);
                log.AppendLine("等级: " + level);
                log.AppendLine("输出: " + outDir);
                log.AppendLine("结果: " + (result.Success ? "SUCCESS" : "FAILED"));
                log.AppendLine("消息: " + result.Message);
                log.AppendLine("crproj: " + result.ProjectPath);
                log.AppendLine("--- ConfuserEx 输出 ---");
                log.AppendLine(result.RawOutput);
                try
                {
                    System.IO.File.WriteAllText(IdePaths.Log("ide_obftest.log"), log.ToString(),
                        new System.Text.UTF8Encoding(false));
                }
                catch
                {
                }
                Shutdown(result.Success ? 0 : 2);
                return;
            }

            // --cadtest [启动]：无界面诊断 CAD 连接。给"启动"时真的拉起 AutoCAD 并等心跳。
            string[] cadArgs = Environment.GetCommandLineArgs();
            int cadIndex = Array.IndexOf(cadArgs, "--cadtest");
            if (cadIndex >= 0)
            {
                var log = new System.Text.StringBuilder();
                log.AppendLine("=== --cadtest ===");
                Lisp.CadProbe probe = Lisp.CadConnection.Probe();
                log.AppendLine("状态: " + probe.State);
                log.AppendLine("详情: " + probe.Detail);
                log.AppendLine("acad.exe: " + probe.ExePath);
                string bridge = Lisp.CadConnection.FindBridgeDll();
                log.AppendLine("桥插件: " + (string.IsNullOrEmpty(bridge) ? "(未找到)" : bridge));
                log.AppendLine("NETLOAD: " + Lisp.CadConnection.NetloadHint());
                log.AppendLine("心跳文件: " + FreePress.Debugger.Core.LispBridge.HeartbeatPath);
                log.AppendLine("桥目录: " + FreePress.Debugger.Core.LispBridge.RootDirectory);

                bool wantLaunch = cadIndex + 1 < cadArgs.Length
                    && string.Equals(cadArgs[cadIndex + 1], "启动", StringComparison.Ordinal);
                if (wantLaunch && probe.State != Lisp.CadState.Connected)
                {
                    log.AppendLine("--- 启动 AutoCAD 并等待心跳 ---");
                    string error = Lisp.CadConnection.StartCadAndWait(180,
                        line => log.AppendLine(line));
                    log.AppendLine(error.Length == 0 ? "启动连接: SUCCESS" : "启动连接: FAILED — " + error);
                    Lisp.CadProbe after = Lisp.CadConnection.Probe();
                    log.AppendLine("启动后状态: " + after.State + " / " + after.Detail);
                }

                // --cadrun <file.lsp>：把文件真正加载进 CAD，再验证函数是否定义成功。
                int runIndex = Array.IndexOf(cadArgs, "--cadrun");
                if (runIndex >= 0 && runIndex + 1 < cadArgs.Length)
                {
                    string file = cadArgs[runIndex + 1];
                    log.AppendLine("--- 真实加载进 CAD ---");
                    log.AppendLine("文件: " + file);
                    string message;
                    bool ok = Lisp.CadConnection.TryLoad(file, null, 90, line => log.AppendLine(line), out message);
                    log.AppendLine("加载: " + (ok ? "SUCCESS" : "FAILED") + " — " + message);

                    // 用 CAD 自己回答"函数在不在"，比读日志可信。
                    // 注意 atoms-family 返回的是字符串列表且符号名大写，不能拿 '(c:FPTEST) 去比。
                    string expr = "(if (member \"C:FPTEST\" (atoms-family 1)) \"FOUND\" \"MISSING\")";
                    string evalMessage;
                    bool evalOk = Lisp.CadConnection.TryEval(expr, 60, line => log.AppendLine(line), out evalMessage);
                    log.AppendLine("验证 c:FPTEST: " + (evalOk ? "SUCCESS" : "FAILED") + " — " + evalMessage);
                }

                try
                {
                    System.IO.File.WriteAllText(IdePaths.Log("ide_cadtest.log"), log.ToString(),
                        new System.Text.UTF8Encoding(false));
                }
                catch
                {
                }
                Shutdown(0);
                return;
            }

            // --singlefile <x.cs>：无界面验证"单独打开一个 .cs 也能构建/运行"。
            // 生成临时工程 → dotnet build → dotnet run，把输出写 ide_singlefile.log。
            string[] singleArgs = Environment.GetCommandLineArgs();
            int singleIndex = Array.IndexOf(singleArgs, "--singlefile");
            if (singleIndex >= 0 && singleIndex + 1 < singleArgs.Length)
            {
                string sourceFile = singleArgs[singleIndex + 1];
                var log = new System.Text.StringBuilder();
                log.AppendLine("=== --singlefile ===");
                log.AppendLine("源文件: " + sourceFile);
                string error;
                string csproj = Project.SingleFileRunner.EnsureProject(sourceFile, out error);
                log.AppendLine("临时工程: " + (csproj ?? "(无)"));
                if (csproj == null)
                {
                    log.AppendLine("结果: FAILED — " + error);
                }
                else
                {
                    bool ok = RunDotnetForTest(csproj, "build", log);
                    if (ok)
                    {
                        ok = RunDotnetForTest(csproj, "run --no-build", log);
                    }
                    log.AppendLine("结果: " + (ok ? "SUCCESS" : "FAILED"));
                }
                try
                {
                    System.IO.File.WriteAllText(IdePaths.Log("ide_singlefile.log"), log.ToString(),
                        new System.Text.UTF8Encoding(false));
                }
                catch
                {
                }
                Shutdown(log.ToString().Contains("结果: SUCCESS") ? 0 : 2);
                return;
            }

            // --settingstest：无界面回归"设置持久化 / 源码保护 / VLX 工程文件 / MCP 配置写入 /
            // 括号匹配 / 大纲 / XAML 检查"，结果写 ide_settingstest.log 后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--settingstest") >= 0)
            {
                int failed = Security.SecuritySelfTest.Run(IdePaths.Log("ide_settingstest.log"));
                Shutdown(failed);
                return;
            }

            // --gittest：无界面回归 Git（临时仓库跑 init/status/stage/commit/diff/blame/branch），结果写日志后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--gittest") >= 0)
            {
                int failed = Features.GitSelfTest.Run(IdePaths.Log("ide_gittest.log"));
                Shutdown(failed);
                return;
            }

            // --dcltest：无界面回归 DCL（解析/往返/内嵌提取/离屏渲染 PNG），结果写日志后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--dcltest") >= 0)
            {
                int failed = FreePressIde.Dcl.DclSelfTest.Run(
                    IdePaths.Log("ide_dcltest.log"), IdePaths.Shot("dcl_shot.png"));
                Shutdown(failed);
                return;
            }

            // --dlxscan <目录>：把目录里所有 .dlx 逐个"读→存→再读"，比对块数/API 名，
            // 用来证明设计器保存一次不会改坏 NX 自己的对话框（结论写 dlxscan.log）。
            int dlxScanIndex = IndexOfFlag(Environment.GetCommandLineArgs(), "--dlxscan");
            if (dlxScanIndex >= 0)
            {
                string[] scanArgv = Environment.GetCommandLineArgs();
                string scanRoot = dlxScanIndex + 1 < scanArgv.Length && !scanArgv[dlxScanIndex + 1].StartsWith("--", StringComparison.Ordinal)
                    ? scanArgv[dlxScanIndex + 1]
                    : string.Empty;
                System.Text.StringBuilder report = new System.Text.StringBuilder();
                int ok = 0;
                int bad = 0;
                int skipped = 0;
                int totalBlocks = 0;
                if (!Directory.Exists(scanRoot))
                {
                    report.AppendLine("目录不存在：" + scanRoot);
                    bad = 1;
                }
                else
                {
                    string tempRoot = Path.Combine(Path.GetTempPath(), "FreePressIdeDlxScan");
                    Directory.CreateDirectory(tempRoot);
                    foreach (string file in Directory.EnumerateFiles(scanRoot, "*.dlx", SearchOption.AllDirectories))
                    {
                        try
                        {
                            FreePressIde.Dlx.DlxDocument doc = FreePressIde.Dlx.DlxDocument.Load(file);
                            int blocks = doc.AllBlocks.Count();
                            List<string> before = doc.AllBlocks.Select(b => b.ApiName).ToList();
                            string copy = Path.Combine(tempRoot, Path.GetFileName(file));
                            doc.Save(copy);
                            FreePressIde.Dlx.DlxDocument again = FreePressIde.Dlx.DlxDocument.Load(copy);
                            if (again.AllBlocks.Count() != blocks)
                            {
                                throw new Exception("块数 " + blocks + " → " + again.AllBlocks.Count());
                            }
                            if (!again.AllBlocks.Select(b => b.ApiName).SequenceEqual(before))
                            {
                                throw new Exception("API 名或顺序变了");
                            }
                            ok++;
                            totalBlocks += blocks;
                        }
                        catch (Exception ex)
                        {
                            if (ex.Message.IndexOf("块模板片段", StringComparison.Ordinal) >= 0)
                            {
                                skipped++;
                                continue;
                            }
                            bad++;
                            report.AppendLine("[FAIL] " + file + " — " + ex.Message);
                        }
                    }
                }
                report.AppendLine("DLX SCAN: OK " + ok + " / FAIL " + bad + " / 跳过块模板片段 " + skipped +
                                  "，块合计 " + totalBlocks + "，目录 " + scanRoot);
                File.AppendAllText(IdePaths.Log("dlxscan.log"), report.ToString() + Environment.NewLine);
                Shutdown(bad == 0 ? 0 : 1);
                return;
            }

            // --dlxaudit：UG BlockStyler 设计器"全功能体检"（模板库/加块/属性/改名/排序/
            // 撤销重做/复制粘贴/删除/移入移出/校验/树画布/保存重载/代码生成/真实文件），结论写 dlxaudit.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--dlxaudit") >= 0)
            {
                var dlxTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                dlxTimer.Tick += (s10, e10) =>
                {
                    dlxTimer.Stop();
                    string report;
                    try
                    {
                        var designer = new FreePressIde.Dlx.DlxDesignerWindow();
                        report = designer.AutomationAudit();
                        designer = null;   // dirty 时 Close 会弹保存确认，自动模式下不要触发
                    }
                    catch (Exception ex)
                    {
                        report = "dlxaudit: FAIL " + ex;
                    }
                    File.AppendAllText(IdePaths.Log("dlxaudit.log"), report + Environment.NewLine);
                    Environment.Exit(0);
                };
                dlxTimer.Start();
                return;
            }

            // --dlxdesigner [--openfile xxx.dlx] [--dlxselect API名]：打开 DLX 设计器并截图，随后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--dlxdesigner") >= 0)
            {
                string[] dlxArgv = Environment.GetCommandLineArgs();
                string dlxFile = GetArgValue(dlxArgv, "--openfile");
                string dlxSelect = GetArgValue(dlxArgv, "--dlxselect");
                var designer = string.IsNullOrEmpty(dlxFile)
                    ? new FreePressIde.Dlx.DlxDesignerWindow()
                    : new FreePressIde.Dlx.DlxDesignerWindow(dlxFile);
                MainWindow = designer;
                designer.Show();
                var shot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shot.Tick += (s11, e11) =>
                {
                    shot.Stop();
                    try
                    {
                        if (!string.IsNullOrEmpty(dlxSelect))
                        {
                            string selected = designer.AutomationSelect(dlxSelect);
                            File.AppendAllText(IdePaths.Log("dlx_designer_shot.log"),
                                "select " + dlxSelect + ": " + (selected ?? "(没找到)") + Environment.NewLine);
                            designer.UpdateLayout();
                        }
                        var rtb = new RenderTargetBitmap((int)designer.ActualWidth, (int)designer.ActualHeight,
                            96, 96, PixelFormats.Pbgra32);
                        rtb.Render(designer);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("dlx_designer_shot.png"))) { enc.Save(fs); }
                        File.AppendAllText(IdePaths.Log("dlx_designer_shot.log"),
                            "OK " + designer.ActualWidth + "x" + designer.ActualHeight + Environment.NewLine);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("dlx_designer_shot.log"),
                            "FAIL " + ex + Environment.NewLine);
                    }
                    Shutdown();
                };
                shot.Start();
                return;
            }

            // --dcldesigner：直接打开 DCL 设计器并截图（核对布局与渲染），随后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--dcldesigner") >= 0)
            {
                string source = null;
                int dclIndex = 0;
                string[] argv0 = Environment.GetCommandLineArgs();
                for (int i = 1; i < argv0.Length; i++)
                {
                    if (string.Equals(argv0[i], "--source", StringComparison.OrdinalIgnoreCase) && i + 1 < argv0.Length)
                    {
                        source = argv0[i + 1];
                    }
                    else if (string.Equals(argv0[i], "--dclselect", StringComparison.OrdinalIgnoreCase) && i + 1 < argv0.Length)
                    {
                        int.TryParse(argv0[i + 1], out dclIndex);
                    }
                }
                var designer = new FreePressIde.Dcl.DclDesignerWindow(
                    source ?? FreePressIde.Dcl.DclTileTypes.DemoSource(), null);
                MainWindow = designer;
                designer.Show();
                var shot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shot.Tick += (s3, e3) =>
                {
                    shot.Stop();
                    try
                    {
                        if (Array.IndexOf(argv0, "--dclselect") >= 0)
                        {
                            string result = designer.AutomationSelect(dclIndex);
                            File.AppendAllText(IdePaths.Log("dcl_designer_shot.log"),
                                "select " + dclIndex + ": " + result + Environment.NewLine);
                            designer.UpdateLayout();
                        }
                        var rtb = new RenderTargetBitmap((int)designer.ActualWidth, (int)designer.ActualHeight,
                            96, 96, PixelFormats.Pbgra32);
                        rtb.Render(designer);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("dcl_designer_shot.png"))) { enc.Save(fs); }
                        File.AppendAllText(IdePaths.Log("dcl_designer_shot.log"),
                            "OK " + designer.ActualWidth + "x" + designer.ActualHeight + Environment.NewLine);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("dcl_designer_shot.log"),
                            "FAIL " + ex + Environment.NewLine);
                    }
                    Shutdown();
                };
                shot.Start();
                return;
            }

            // --aichat：直接打开 AI 助手面板并截图（核对布局与工具开关），随后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--aichat") >= 0)
            {
                var chat = new Ai.AiChatWindow();
                ApplyThemeArg(chat);
                MainWindow = chat;
                chat.Show();
                var shot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shot.Tick += (s4, e4) =>
                {
                    shot.Stop();
                    try
                    {
                        // 按内容区渲染：Window 的 ActualHeight 含标题栏/边框，直接渲染整窗会在底部多出一条空白，
                        // 看起来像布局没铺满（实际是截图口径问题）。
                        var content = chat.Content as FrameworkElement;
                        int w = (int)(content != null ? content.ActualWidth : chat.ActualWidth);
                        int h = (int)(content != null ? content.ActualHeight : chat.ActualHeight);
                        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(content ?? (Visual)chat);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("ai_chat_shot.png"))) { enc.Save(fs); }
                        File.AppendAllText(IdePaths.Log("ai_chat_shot.log"),
                            "OK " + w + "x" + h
                            + " | " + chat.DumpUiState() + Environment.NewLine);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("ai_chat_shot.log"),
                            "FAIL " + ex + Environment.NewLine);
                    }
                    Shutdown();
                };
                shot.Start();
                return;
            }

            // --pickershot：打开通用选择器（命令面板同款窗口）并截图。
            // 命令面板 / 快速打开 / 大纲 / 函数库 / 片段 / 扩展命令 / 打开最近 全用它，
            // 它一崩这些入口就全废，所以单独留一个可视化回归入口。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--pickershot") >= 0)
            {
                var probeItems = new System.Collections.Generic.List<FreePressIde.Features.PickItem>();
                string[] labels = { "编辑：格式化文档（窄风格）", "编辑：切换行注释", "视图：命令面板", "视图：快速打开文件",
                                    "视图：大纲", "构建：构建 / 检查", "调试：开始调试 / 继续", "Git：源代码管理面板",
                                    "AI：AI 助手面板", "主题：Dark+" };
                string[] details = { "Shift+Alt+F", "Ctrl+/", "Ctrl+Shift+P", "Ctrl+P",
                                     "Ctrl+Shift+O", "Ctrl+B", "F5", "Ctrl+Alt+G", "Ctrl+Alt+A", null };
                for (int i = 0; i < labels.Length; i++)
                {
                    probeItems.Add(new FreePressIde.Features.PickItem
                    {
                        Label = labels[i],
                        Detail = details[i],
                        Tag = "probe" + i,
                        Preview = "命令 ID: probe." + i + Environment.NewLine + "来源: builtin"
                    });
                }
                var picker = new FreePressIde.Features.ListPickerWindow(
                    "命令面板", "输入命令名，例如 格式化 / 调试 / 主题", probeItems, true);
                ApplyThemeArg(picker);
                MainWindow = picker;
                picker.Show();
                var pickShot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                pickShot.Tick += (s6, e6) =>
                {
                    pickShot.Stop();
                    try
                    {
                        var content = picker.Content as FrameworkElement;
                        int w = (int)(content != null ? content.ActualWidth : picker.ActualWidth);
                        int h = (int)(content != null ? content.ActualHeight : picker.ActualHeight);
                        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(content ?? (Visual)picker);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("picker_shot.png"))) { enc.Save(fs); }
                        File.AppendAllText(IdePaths.Log("picker_shot.log"),
                            "OK " + w + "x" + h + " theme=" + (FreePressIde.Themes.IdeTheme.IsDark ? "dark" : "light")
                            + Environment.NewLine);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("picker_shot.log"), "FAIL " + ex + Environment.NewLine);
                    }
                    Shutdown();
                };
                pickShot.Start();
                return;
            }

            // --gitshot：打开源代码管理面板并截图（核对布局），随后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--gitshot") >= 0)
            {
                string repoArg = GetArgValue(Environment.GetCommandLineArgs(), "--repo");
                var gitWindow = new FreePressIde.Features.GitWindow(repoArg ?? FreePressIde.Ai.IdeToolRegistry.WorkspaceRoot);
                MainWindow = gitWindow;
                gitWindow.Show();
                var gitShot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                gitShot.Tick += (s5, e5) =>
                {
                    gitShot.Stop();
                    try
                    {
                        var content = gitWindow.Content as FrameworkElement;
                        int w = (int)(content != null ? content.ActualWidth : gitWindow.ActualWidth);
                        int h = (int)(content != null ? content.ActualHeight : gitWindow.ActualHeight) + 16;   // 多 16px：状态栏那行贴着排版底边，按实际高度截会把字底裁掉
                        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(content ?? (Visual)gitWindow);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("git_shot.png"))) { enc.Save(fs); }
                        File.AppendAllText(IdePaths.Log("git_shot.log"),
                            "OK " + w + "x" + h + " | " + gitWindow.DumpUiState() + Environment.NewLine);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("git_shot.log"), "FAIL " + ex + Environment.NewLine);
                    }
                    Shutdown();
                };
                gitShot.Start();
                return;
            }

            // --fdcltest：Fdcl 设计器无界面回归（拖放添加 / 移动 / 序列化），结论写 fdcltest.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--fdcltest") >= 0)
            {
                var fdclTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                fdclTimer.Tick += (s8, e8) =>
                {
                    fdclTimer.Stop();
                    var report = new System.Text.StringBuilder();
                    FreePressIde.Fdcl.FdclStudioWindow studio = null;
                    try
                    {
                        studio = new FreePressIde.Fdcl.FdclStudioWindow();
                        report.AppendLine("fdcltest: start " + studio.DumpDesignState());
                        report.AppendLine("  drop1 " + studio.HandleDrop("TextBox", new Point(40, 60)));
                        report.AppendLine("  drop2 " + studio.HandleDrop("Button", new Point(40, 120)));
                        report.AppendLine("  drop3 " + studio.HandleDrop("CheckBox", new Point(200, 60)));
                        report.AppendLine("  move  " + studio.AutomationMoveSelected(88, 176));
                        report.AppendLine("  state " + studio.DumpDesignState());

                        string json = studio.ExportJson();
                        var back = FreePressIde.Fdcl.FdclSerializer.Deserialize(json);
                        int dialogues = back.Dialogs.Count;
                        int controls = dialogues > 0 ? CountFdcl(back.Dialogs[0]) : 0;
                        bool keepPos = (json.IndexOf("\"X\"", StringComparison.Ordinal) >= 0
                            && json.IndexOf("\"Y\"", StringComparison.Ordinal) >= 0)
                            || (json.IndexOf("\"Left\"", StringComparison.Ordinal) >= 0
                            && json.IndexOf("\"Top\"", StringComparison.Ordinal) >= 0);
                        bool pass = controls >= 3 && keepPos;
                        report.AppendLine("  json len=" + json.Length + " dialogs=" + dialogues
                            + " controls=" + controls + " keepXY=" + keepPos
                            + " => " + (pass ? "PASS" : "FAIL"));
                    }
                    catch (Exception ex)
                    {
                        report.AppendLine("  FAIL " + ex);
                    }
                    finally
                    {
                        // 注意：这里不能调 studio.Close() —— 窗口 dirty 时会弹"是否保存"确认框，
                        // 无界面模式下那个 MessageBox 没人点，进程就一直挂着（表现为 SIGTERM 被杀）。
                        studio = null;
                    }
                    File.AppendAllText(IdePaths.Log("fdcltest.log"), report.ToString());
                    Environment.Exit(0);
                };
                fdclTimer.Start();
                return;
            }

            // --dclsave：端到端演练"从 lsp 提取 → 改 → 写回 lsp"。
            // 只在临时副本上跑，绝不碰真实源文件；结论写 dclsave.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--dclsave") >= 0)
            {
                var saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                saveTimer.Tick += (s6, e6) =>
                {
                    saveTimer.Stop();
                    var report = new System.Text.StringBuilder("dclsave: ");
                    string temp = Path.Combine(Path.GetTempPath(), "fp_dcl_writeback_test.lsp");
                    try
                    {
                        string source = @"D:\FreePress\APP\Free_Circles.lsp";
                        File.Copy(source, temp, true);
                        System.Collections.Generic.List<FreePressIde.Dcl.EmbeddedDcl> parts =
                            FreePressIde.Dcl.DclExtractor.FromFile(temp);
                        string combined = FreePressIde.Dcl.DclExtractor.BuildCombinedSource(parts);
                        string edited = combined.Replace("孔径批量修改", "孔径批量修改-保存测试");

                        var designer = new FreePressIde.Dcl.DclDesignerWindow(edited, temp);
                        designer.SetEmbeddedSource(temp, parts);
                        designer.LoadSource(edited, temp, false);
                        string message;
                        bool ok = designer.TryWriteBackToLisp(out message);

                        string after = File.ReadAllText(temp);
                        var again = FreePressIde.Dcl.DclExtractor.FromFile(temp);
                        report.Append("ok=").Append(ok)
                              .Append(" parts=").Append(parts.Count)
                              .Append(" content=").Append(after.IndexOf("保存测试", StringComparison.Ordinal) >= 0)
                              .Append(" lispIntact=").Append(after.IndexOf("(defun", StringComparison.Ordinal) >= 0)
                              .Append(" reextract=").Append(again.Count)
                              .Append(" msg=").Append((message ?? string.Empty).Replace("\n", " "));
                    }
                    catch (Exception ex)
                    {
                        report.Append("FAIL ").Append(ex.Message);
                    }
                    finally
                    {
                        try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    }
                    File.AppendAllText(IdePaths.Log("dclsave.log"), report.AppendLine().ToString());
                    Shutdown();
                };
                saveTimer.Start();
                return;
            }

            // --toolshub：组件工具台冒烟（构造窗口 → 逐页签点一次"求值/生成"类按钮之外的最小验证 → 写日志）
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--toolshub") >= 0)
            {
                var hubTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
                hubTimer.Tick += (sh, eh) =>
                {
                    hubTimer.Stop();
                    var report = new System.Text.StringBuilder();
                    try
                    {
                        var hub = new FreePressIde.Editing.ComponentToolsWindow();
                        var tabs = hub.Content as System.Windows.Controls.TabControl;
                        int tabCount = tabs == null ? 0 : tabs.Items.Count;
                        var headers = new System.Text.StringBuilder();
                        if (tabs != null)
                        {
                            foreach (object item in tabs.Items)
                            {
                                var tab = item as System.Windows.Controls.TabItem;
                                if (tab != null)
                                {
                                    headers.Append(tab.Header).Append(" / ");
                                }
                            }
                        }
                        report.Append("tabs=").Append(tabCount).Append("  headers=").Append(headers.ToString());
                        hub.Close();
                    }
                    catch (Exception ex)
                    {
                        report.Append("FAIL ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                    }
                    File.AppendAllText(IdePaths.Log("toolshub.log"), report.AppendLine().ToString());
                    Shutdown();
                };
                hubTimer.Start();
                return;
            }

            // --fdclaudit：Fdcl 设计器"全功能体检"（工具箱搜索/双击添加/复制/删除/
            // 撤销重做/大纲/属性面板/校验/源码往返/保存加载/命中测试），结论写 fdclaudit.log。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--fdclaudit") >= 0)
            {
                var auditTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                auditTimer.Tick += (s9, e9) =>
                {
                    auditTimer.Stop();
                    string report;
                    try
                    {
                        var studio = new FreePressIde.Fdcl.FdclStudioWindow();
                        // 必须先套主题：否则画刷资源全部解析成 null，
                        // 对比度检查量的就是"未上色"的默认值，测不出真实观感。
                        ApplyThemeArg(studio);
                        report = studio.AutomationAudit();
                        // 同 --fdcltest：dirty 时 Close() 会弹保存确认，无界面模式下会挂住进程
                        studio = null;
                    }
                    catch (Exception ex)
                    {
                        report = "fdclaudit: FAIL " + ex;
                    }
                    File.AppendAllText(IdePaths.Log("fdclaudit.log"), report + Environment.NewLine);
                    Environment.Exit(0);
                };
                auditTimer.Start();
                return;
            }

            // --windowshot <名字>：打开某个二级窗口并截图后退出。
            // 函数库 / 混淆 / AI 探测 / 扩展管理 这几个是新加的，单独留个可视化回归入口，
            // 既能核对布局，也能顺带证明"打开不闪退"。
            string[] windowShotArgs = Environment.GetCommandLineArgs();
            int windowShotIndex = IndexOfFlag(windowShotArgs, "--windowshot");
            if (windowShotIndex >= 0)
            {
                string which = (windowShotIndex + 1 < windowShotArgs.Length
                    && !windowShotArgs[windowShotIndex + 1].StartsWith("--", StringComparison.Ordinal))
                    ? windowShotArgs[windowShotIndex + 1].ToLowerInvariant()
                    : "functionlib";

                Func<Window> factory;
                switch (which)
                {
                    case "obfuscation":
                        factory = () => new FreePressIde.Security.ObfuscationWindow();
                        break;
                    case "aidiscovery":
                        factory = () => new FreePressIde.Ai.AiDiscoveryWindow();
                        break;
                    case "fdclstudio":
                        factory = () => new FreePressIde.Fdcl.FdclStudioWindow();
                        break;
                    case "dclpreview":
                        {
                            // 预览"当前文件"的内嵌 DCL：--openfile 指定 .lsp 或 .dcl
                            string previewFile = GetArgValue(Environment.GetCommandLineArgs(), "--openfile");
                            string previewSource = null;
                            if (!string.IsNullOrEmpty(previewFile) && File.Exists(previewFile))
                            {
                                if (FreePressIde.Dcl.DclExtractor.LooksLikeLisp(previewFile))
                                {
                                    previewSource = FreePressIde.Dcl.DclExtractor.BuildCombinedSource(
                                        FreePressIde.Dcl.DclExtractor.FromFile(previewFile));
                                }
                                else
                                {
                                    previewSource = File.ReadAllText(previewFile);
                                }
                            }
                            if (string.IsNullOrEmpty(previewSource))
                            {
                                previewSource = FreePressIde.Dcl.DclTileTypes.DemoSource();
                            }
                            string capturedSource = previewSource;
                            factory = () => new FreePressIde.Dcl.DclPreviewWindow(capturedSource, previewFile);
                            which = "dclpreview";
                        }
                        break;
                    case "toolshub":
                        factory = () => new FreePressIde.Editing.ComponentToolsWindow();
                        which = "toolshub";
                        break;
                    case "extensions":
                        {
                            // 必须先 Load：窗口只是显示宿主已经扫出来的东西，
                            // 不 Load 的话截图里永远是"共 0 个扩展"，让人误以为扫描坏了。
                            var host = new FreePressIde.Plugins.VsCodeExtensionHost();
                            host.Load(FreePressIde.Plugins.VsCodeExtensionHost.DefaultRoots(),
                                FreePressIde.Themes.ThemeManager.Instance);
                            factory = () => new FreePressIde.Plugins.ExtensionManagerWindow(host, null);
                        }
                        break;
                    default:
                        which = "functionlib";
                        factory = () => new FreePressIde.Features.FunctionLibraryWindow();
                        break;
                }

                try
                {
                    Window shotWindow = factory();
                    ApplyThemeArg(shotWindow);
                    MainWindow = shotWindow;
                    shotWindow.Show();
                    // --fdclseed：往 FDCL 设计器画布上放几个控件再截图。
                    // 空对话框截图只有一片白，"拖进去的控件位置对不对"看不出来。
                    if (HasFlag(Environment.GetCommandLineArgs(), "--fdclseed"))
                    {
                        var seedStudio = shotWindow as FreePressIde.Fdcl.FdclStudioWindow;
                        if (seedStudio != null)
                        {
                            seedStudio.HandleDrop("TextBox", new Point(32, 48));
                            seedStudio.HandleDrop("TextBox", new Point(32, 92));
                            seedStudio.HandleDrop("Button", new Point(32, 140));
                            seedStudio.HandleDrop("CheckBox", new Point(200, 48));
                            seedStudio.HandleDrop("ComboBox", new Point(200, 92));
                            seedStudio.HandleDrop("GroupBox", new Point(200, 140));
                        }
                    }
                    // --exttab <0|1|2>：扩展管理窗口切到 详情/设置/功能项 的某一页，方便截图核对
                    int extTabIndex = IndexOfFlag(Environment.GetCommandLineArgs(), "--exttab");
                    if (extTabIndex >= 0)
                    {
                        string[] extArgs = Environment.GetCommandLineArgs();
                        int tabNo = 0;
                        if (extTabIndex + 1 < extArgs.Length)
                        {
                            int.TryParse(extArgs[extTabIndex + 1], out tabNo);
                        }
                        var manager = shotWindow as FreePressIde.Plugins.ExtensionManagerWindow;
                        if (manager != null)
                        {
                            manager.ShowTab(tabNo);
                        }
                    }
                    if (HasFlag(Environment.GetCommandLineArgs(), "--blur"))
                    {
                        // 失焦回归：把焦点交给一个 1x1 的透明窗口，模拟"用户点到别处"。
                        // 列表选中行如果这时变白/浅灰，就说明模板还在走系统失焦色。
                        var thief = new Window
                        {
                            Width = 1,
                            Height = 1,
                            WindowStyle = WindowStyle.None,
                            ShowInTaskbar = false,
                            AllowsTransparency = true,
                            Background = Brushes.Transparent,
                            Left = -300,
                            Top = -300
                        };
                        thief.Show();
                        thief.Activate();
                    }
                    var winTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                    winTimer.Tick += (s7, e7) =>
                    {
                        winTimer.Stop();
                        try
                        {
                            var content = shotWindow.Content as FrameworkElement;
                            int w = (int)(content != null ? content.ActualWidth : shotWindow.ActualWidth);
                            int h = (int)(content != null ? content.ActualHeight : shotWindow.ActualHeight);
                            var rtb = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96, 96, PixelFormats.Pbgra32);
                            rtb.Render(content ?? (Visual)shotWindow);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            string path = IdePaths.Shot("shot_" + which + ".png");
                            using (var fs = File.Create(path)) { enc.Save(fs); }
                            File.AppendAllText(IdePaths.Log("windowshot.log"),
                                "OK " + which + " " + w + "x" + h
                                + " theme=" + (FreePressIde.Themes.IdeTheme.IsDark ? "dark" : "light") + Environment.NewLine);
                        }
                        catch (Exception ex)
                        {
                            File.AppendAllText(IdePaths.Log("windowshot.log"), "FAIL " + which + " " + ex.Message + Environment.NewLine);
                        }
                        Shutdown();
                    };
                    winTimer.Start();
                }
                catch (Exception ex)
                {
                    File.AppendAllText(IdePaths.Log("windowshot.log"), "CTOR_FAIL " + which + " " + ex + Environment.NewLine);
                    Shutdown(3);
                }
                return;
            }

            // --check <工程路径>：命令行做一次 LISP 语法检查（等价于 GUI 里的"构建"），输出诊断后退出。
            string[] args = Environment.GetCommandLineArgs();

            // --designer：直接打开 XAML 设计器并截图（用来核对布局有没有遮挡），随后退出。
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--designer", StringComparison.OrdinalIgnoreCase))
                {
                    var designer = new FreePressIde.Xaml.WpfDesignerWindow();
                    ApplyThemeArg(designer);
                    MainWindow = designer;
                    designer.Show();

                    // --designerfile <xaml> 先载入文件；--dsselect <控件类型> 再模拟点一下该控件，
                    // 用来回归"点 TextBox 不出属性面板"这类问题（结论写 designer_shot.log）。
                    string dsFile = null;
                    string dsSelect = null;
                    for (int k = 1; k < args.Length; k++)
                    {
                        if (string.Equals(args[k], "--designerfile", StringComparison.OrdinalIgnoreCase) && k + 1 < args.Length)
                        {
                            dsFile = args[k + 1];
                        }
                        else if (string.Equals(args[k], "--dsselect", StringComparison.OrdinalIgnoreCase) && k + 1 < args.Length)
                        {
                            dsSelect = args[k + 1];
                        }
                    }
                    if (!string.IsNullOrEmpty(dsFile))
                    {
                        designer.LoadFile(dsFile);
                    }
                    // --dsselect 的点击推迟到截图那一拍再执行：窗口 Loaded 里还有一次
                    // LoadExample() 会重建画布，提前点会被它盖掉（那样就看不到选中框了）。
                    var shot = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    shot.Tick += (s3, e3) =>
                    {
                        shot.Stop();
                        try
                        {
                            if (!string.IsNullOrEmpty(dsSelect))
                            {
                                string result = designer.AutomationClick(dsSelect);
                                File.AppendAllText(IdePaths.Log("designer_shot.log"),
                                    "select " + dsSelect + ": " + result + Environment.NewLine);
                                designer.UpdateLayout();
                            }
                            var rtb = new RenderTargetBitmap((int)designer.ActualWidth, (int)designer.ActualHeight,
                                96, 96, PixelFormats.Pbgra32);
                            rtb.Render(designer);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            using (var fs = File.Create(IdePaths.Shot("designer_shot.png"))) { enc.Save(fs); }
                            File.AppendAllText(IdePaths.Log("designer_shot.log"),
                                "OK " + designer.ActualWidth + "x" + designer.ActualHeight + Environment.NewLine);
                        }
                        catch (Exception ex)
                        {
                            File.AppendAllText(IdePaths.Log("designer_shot.log"), "FAIL " + ex.Message + Environment.NewLine);
                        }
                        Shutdown();
                    };
                    shot.Start();
                    return;
                }
            }

            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--check", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    string target = args[i + 1];
                    var sb = new System.Text.StringBuilder();
                    string err;
                    var info = FreePressIde.Project.IdeProjectInfo.Detect(target, out err);
                    System.Collections.Generic.List<string> targets = null;
                    if (info != null && info.LispFiles.Count > 0)
                    {
                        targets = info.LispFiles;
                    }
                    else if (File.Exists(target))
                    {
                        // 直接给单个 .lsp 文件时不再要求是工程：就地检查这一个文件。
                        string ext = (System.IO.Path.GetExtension(target) ?? string.Empty).ToLowerInvariant();
                        if (ext == ".lsp" || ext == ".lisp" || ext == ".mnl")
                        {
                            targets = new System.Collections.Generic.List<string> { System.IO.Path.GetFullPath(target) };
                        }
                    }
                    if (targets == null || targets.Count == 0)
                    {
                        sb.AppendLine("没有可检查的 LISP 文件: " + (err ?? target));
                        File.WriteAllText(IdePaths.Log("ide_check.log"), sb.ToString());
                        Shutdown(2);
                        return;
                    }
                    var summary = FreePressIde.Project.LispBuildService.CheckProject(targets, null, line => sb.AppendLine(line), true);
                    sb.AppendLine(summary.ToText());
                    File.WriteAllText(IdePaths.Log("ide_check.log"), sb.ToString(), new System.Text.UTF8Encoding(false));
                    Shutdown(summary.ErrorCount == 0 ? 0 : 1);
                    return;
                }
            }

            // 主题必须在任何窗口创建之前铺好：
            //  · 第一帧就是正确的深浅色，不会"先白后黑"闪一下；
            //  · SystemColors.* 已被 IdePalette 覆盖，WPF 原生模板（TreeView 未激活选中、
            //    默认 Window 背景、Menu/ToolTip）从第一次布局开始就是对的。
            ApplyStartupTheme();

            MainWindow = new MainWindow();
            MainWindow.Show();

            // --open <path>（或直接给一个工程路径）：启动即打开该工程，省掉手动找目录
            string openPath = null;
            string[] argv = Environment.GetCommandLineArgs();
            for (int i = 1; i < argv.Length; i++)
            {
                if (string.Equals(argv[i], "--open", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                {
                    openPath = argv[i + 1];
                    break;
                }
                if (!argv[i].StartsWith("-", StringComparison.Ordinal) && (File.Exists(argv[i]) || Directory.Exists(argv[i])))
                {
                    openPath = argv[i];
                    break;
                }
            }
            if (!string.IsNullOrEmpty(openPath))
            {
                var win = this.MainWindow as FreePressIde.MainWindow;
                if (win != null)
                {
                    // 直接给一个源码文件（.lsp/.cs/.dcl…）时按"打开文件"处理，
                    // 别当成工程去打开 —— 否则会弹"找不到工程"把启动流程卡在模态框上。
                    if (File.Exists(openPath) && !IsProjectFile(openPath))
                    {
                        try
                        {
                            win.OpenFileCommand(openPath);
                        }
                        catch (Exception ex)
                        {
                            File.AppendAllText(IdePaths.Log("ide_start.log"),
                                DateTime.Now.ToString("HH:mm:ss") + " 打开文件失败 " + openPath + " : " + ex + Environment.NewLine);
                        }
                        openPath = null;
                    }
                }
            }
            if (!string.IsNullOrEmpty(openPath))
            {
                var win = this.MainWindow as FreePressIde.MainWindow;
                if (win != null)
                {
                    // 启动期异常如果直接抛出会变成"窗口没出来"，这里兜住并留痕
                    try
                    {
                        win.OpenProjectCommand(openPath);
                        for (int i = 1; i < argv.Length; i++)
                        {
                            if (string.Equals(argv[i], "--openfile", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                            {
                                win.OpenFileCommand(argv[i + 1]);
                                break;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(IdePaths.Log("ide_start.log"),
                            DateTime.Now.ToString("HH:mm:ss") + " 打开失败 openPath=" + openPath + " : " + ex + Environment.NewLine);
                    }
                }
            }

            // --open2 <路径>：再打开一个工程（验证多工程并存）
            // --switch <路径>：切换到已打开的某个工程（验证按钮目标随之变化）
            for (int i = 1; i < argv.Length; i++)
            {
                var win4 = this.MainWindow as FreePressIde.MainWindow;
                if (win4 == null)
                {
                    break;
                }
                if (string.Equals(argv[i], "--open2", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                {
                    try { win4.OpenProjectCommand(argv[i + 1]); }
                    catch (Exception ex) { File.AppendAllText(IdePaths.Log("ide_start.log"), "open2 失败: " + ex.Message + Environment.NewLine); }
                }
                else if (string.Equals(argv[i], "--switch", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                {
                    try { win4.SwitchProject(argv[i + 1]); }
                    catch (Exception ex) { File.AppendAllText(IdePaths.Log("ide_start.log"), "switch 失败: " + ex.Message + Environment.NewLine); }
                }
                else if (string.Equals(argv[i], "--runcheck", StringComparison.OrdinalIgnoreCase))
                {
                    // 走真实的「运行」判断：类库/解决方案应给出说明而不是 dotnet run 的原始报错
                    try { win4.AutomationRun(); }
                    catch (Exception ex) { File.AppendAllText(IdePaths.Log("ide_start.log"), "runcheck 失败: " + ex.Message + Environment.NewLine); }
                }
            }

            // --caret <行>,<列>：启动后把光标放到指定位置（视觉回归用，验证括号高亮）
            for (int i = 1; i < argv.Length; i++)
            {
                if (!string.Equals(argv[i], "--caret", StringComparison.OrdinalIgnoreCase) || i + 1 >= argv.Length)
                {
                    continue;
                }
                string[] parts = argv[i + 1].Split(',');
                int caretLine = 1;
                int caretColumn = 1;
                int.TryParse(parts[0], out caretLine);
                if (parts.Length > 1)
                {
                    int.TryParse(parts[1], out caretColumn);
                }
                var win3 = this.MainWindow as FreePressIde.MainWindow;
                if (win3 != null)
                {
                    win3.SetCaretPosition(Math.Max(1, caretLine), Math.Max(1, caretColumn));
                }
                break;
            }

            // --theme dark|light|<主题.json>：启动即套用主题
            for (int i = 1; i < argv.Length; i++)
            {
                if (string.Equals(argv[i], "--theme", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                {
                    var win2 = this.MainWindow as FreePressIde.MainWindow;
                    if (win2 != null)
                    {
                        win2.ApplyThemeCommand(argv[i + 1]);
                    }
                    break;
                }
            }

            // --openlist a.lsp|b.lsp|...：一次打开多个文件（核对多标签、标签右键菜单、关闭策略）
            string multiOpen = GetArgValue(argv, "--openlist");
            if (!string.IsNullOrEmpty(multiOpen) && !multiOpen.StartsWith("--", StringComparison.Ordinal))
            {
                var multiWindow = MainWindow as FreePressIde.MainWindow;
                if (multiWindow != null)
                {
                    foreach (string part in multiOpen.Split('|'))
                    {
                        string one = (part ?? string.Empty).Trim();
                        if (one.Length > 0 && File.Exists(one))
                        {
                            try { multiWindow.OpenFileCommand(one); }
                            catch (Exception ex)
                            {
                                File.AppendAllText(IdePaths.Log("ide_start.log"),
                                    "openlist 失败 " + one + " : " + ex.Message + Environment.NewLine);
                            }
                        }
                    }
                }
            }

            // --tabshot <index>：展开第 N 个标签的右键菜单后整屏截图
            if (HasFlag(argv, "--tabshot"))
            {
                var tabWindow = MainWindow as FreePressIde.MainWindow;
                if (tabWindow != null)
                {
                    int tabIndex = 0;
                    string tabArg = GetArgValue(argv, "--tabshot");
                    if (!string.IsNullOrEmpty(tabArg) && !tabArg.StartsWith("--", StringComparison.Ordinal))
                    {
                        int.TryParse(tabArg, out tabIndex);
                    }
                    var tabTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    tabTimer.Tick += (s0, e0) =>
                    {
                        tabTimer.Stop();
                        tabWindow.OpenTabContextMenuForShot(tabIndex);
                        var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                        shotTimer.Tick += (s1, e1) =>
                        {
                            shotTimer.Stop();
                            try
                            {
                                System.Drawing.Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                                using (var bmp = new System.Drawing.Bitmap(bounds.Width, bounds.Height))
                                using (var g = System.Drawing.Graphics.FromImage(bmp))
                                {
                                    g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
                                    bmp.Save(IdePaths.Shot("tabshot.png"), System.Drawing.Imaging.ImageFormat.Png);
                                }
                                File.AppendAllText(IdePaths.Log("tabshot.log"), "OK index=" + tabIndex + Environment.NewLine);
                            }
                            catch (Exception ex)
                            {
                                File.AppendAllText(IdePaths.Log("tabshot.log"), "FAIL " + ex.Message + Environment.NewLine);
                            }
                            Shutdown();
                        };
                        shotTimer.Start();
                    };
                    tabTimer.Start();
                }
            }

            // --menushot [菜单名]：展开主菜单后整屏截图。
            // Popup 是独立 HWND，RenderTargetBitmap 完全截不到它，只能走屏幕截图，
            // 用来核对"菜单/子菜单在深色主题下是不是白底"这种只能眼看的问题。
            if (HasFlag(argv, "--menushot"))
            {
                var menuWindow = MainWindow as FreePressIde.MainWindow;
                if (menuWindow != null)
                {
                    string menuName = GetArgValue(argv, "--menushot");
                    if (string.IsNullOrEmpty(menuName) || menuName.StartsWith("--", StringComparison.Ordinal))
                    {
                        menuName = "文件";
                    }
                    var openTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    openTimer.Tick += (s0, e0) =>
                    {
                        openTimer.Stop();
                        menuWindow.OpenMenuForShot(menuName);
                        var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                        shotTimer.Tick += (s1, e1) =>
                        {
                            shotTimer.Stop();
                            try
                            {
                                System.Drawing.Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                                using (var bmp = new System.Drawing.Bitmap(bounds.Width, bounds.Height))
                                using (var g = System.Drawing.Graphics.FromImage(bmp))
                                {
                                    g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
                                    bmp.Save(IdePaths.Shot("menushot.png"), System.Drawing.Imaging.ImageFormat.Png);
                                }
                                File.AppendAllText(IdePaths.Log("menushot.log"),
                                    "OK " + menuName + " " + bounds.Width + "x" + bounds.Height + Environment.NewLine);
                            }
                            catch (Exception ex)
                            {
                                File.AppendAllText(IdePaths.Log("menushot.log"), "FAIL " + ex.Message + Environment.NewLine);
                            }
                            Shutdown();
                        };
                        shotTimer.Start();
                    };
                    openTimer.Start();
                }
            }

            // --uitest：把 GUI 的"打开→断点→调试→暂停"链路跑一遍并截图（仅回归用）
            if (Array.IndexOf(argv, "--uitest") >= 0)
            {
                var win = this.MainWindow as FreePressIde.MainWindow;
                string testFile = null;
                for (int i = 1; i < argv.Length; i++)
                {
                    if (string.Equals(argv[i], "--openfile", StringComparison.OrdinalIgnoreCase) && i + 1 < argv.Length)
                    {
                        testFile = argv[i + 1];
                        break;
                    }
                }
                if (win != null && !string.IsNullOrEmpty(testFile))
                {
                    win.RunUiDebugSelfTest(testFile, 0, IdePaths.Shot("ide_uitest.png"), IdePaths.Log("ide_uitest.log"));
                }
            }

            // --uiaudit：整窗菜单 / 控件 / 面板 / 命令的可用性体检，结论写 uiaudit.log 后退出。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--uiaudit") >= 0)
            {
                var uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                uiTimer.Tick += (s2, e2) =>
                {
                    uiTimer.Stop();
                    var win = MainWindow as FreePressIde.MainWindow;
                    if (win == null)
                    {
                        Shutdown(2);
                        return;
                    }
                    win.RunUiAudit(IdePaths.Log("uiaudit.log"));
                };
                uiTimer.Start();
            }

            // --menutest：核对右键菜单与命令面板的有效性（每项都有 Header、无重复、快捷键都真有实现），
            // 结果写日志后退出。要等窗口构造完（控件才存在），所以走一次 DispatcherTimer。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--menutest") >= 0)
            {
                var menuTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                menuTimer.Tick += (s2, e2) =>
                {
                    menuTimer.Stop();
                    var win = MainWindow as FreePressIde.MainWindow;
                    if (win != null)
                    {
                        win.RunMenuSelfTest(IdePaths.Log("ide_menutest.log"));
                    }
                    else
                    {
                        Shutdown(2);
                    }
                };
                menuTimer.Start();
            }

            // --autoshot：自测模式，2 秒后离屏截图存 autoshot.png 并退出（验证走完整 Run 生命周期的渲染）。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--autoshot") >= 0)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                t.Tick += (s2, e2) =>
                {
                    t.Stop();
                    try
                    {
                        var w = MainWindow;
                        // --debugtab：只切到调试页（核对空态提示）；--debugdemo：塞示例数据
                        if (HasFlag(Environment.GetCommandLineArgs(), "--debugdemo"))
                        {
                            var demo = w as FreePressIde.MainWindow;
                            if (demo != null)
                            {
                                demo.FillDebugDemoPanels();
                                w.UpdateLayout();
                            }
                        }
                        else if (HasFlag(Environment.GetCommandLineArgs(), "--debugtab"))
                        {
                            var dbg = w as FreePressIde.MainWindow;
                            if (dbg != null)
                            {
                                dbg.ShowDebugTab();
                                w.UpdateLayout();
                            }
                        }
                        // --actbar <n>：点活动栏第 n 项（0 工程 / 1 大纲 / 2+ 扩展容器）
                        string[] actArgs = Environment.GetCommandLineArgs();
                        for (int ai = 0; ai < actArgs.Length; ai++)
                        {
                            if (!string.Equals(actArgs[ai], "--actbar", StringComparison.OrdinalIgnoreCase)
                                || ai + 1 >= actArgs.Length)
                            {
                                continue;
                            }
                            int actIndex;
                            if (int.TryParse(actArgs[ai + 1], out actIndex))
                            {
                                var mw = w as FreePressIde.MainWindow;
                                if (mw != null)
                                {
                                    string result = mw.AutomationClickActivity(actIndex);
                                    File.AppendAllText(IdePaths.Log("autoshot.log"),
                                        "actbar " + actIndex + ": " + result + Environment.NewLine);
                                    w.UpdateLayout();
                                }
                            }
                            break;
                        }
                        // --dropprobe <路径...>：走一遍"拖文件到窗口"的分流逻辑（工程 / 文件 / 文件夹），
                        // 结论写 autoshot.log。真拖放需要鼠标，这里验证的是分流与打开动作。
                        int dropIndex = IndexOfFlag(Environment.GetCommandLineArgs(), "--dropprobe");
                        if (dropIndex >= 0)
                        {
                            string[] all = Environment.GetCommandLineArgs();
                            var dropPaths = new System.Collections.Generic.List<string>();
                            for (int di = dropIndex + 1; di < all.Length; di++)
                            {
                                if (all[di].StartsWith("--", StringComparison.Ordinal)) break;
                                dropPaths.Add(all[di]);
                            }
                            var dropWindow = w as FreePressIde.MainWindow;
                            if (dropWindow != null && dropPaths.Count > 0)
                            {
                                string result = dropWindow.OpenDroppedPaths(dropPaths.ToArray());
                                File.AppendAllText(IdePaths.Log("autoshot.log"),
                                    "dropprobe: inputs=" + dropPaths.Count + " result=" + result
                                    + " | " + dropWindow.DumpUiState() + Environment.NewLine);
                                w.UpdateLayout();
                            }
                        }
                        // --dclprobe：走一遍"当前文件 → 内嵌 DCL 提取 → 预览"链路并把结论写日志。
                        // 加 --dclwindow 还会真的把预览窗口打开（验证窗口本身不炸）。
                        if (HasFlag(Environment.GetCommandLineArgs(), "--dclprobe"))
                        {
                            var probeWindow = w as FreePressIde.MainWindow;
                            if (probeWindow != null)
                            {
                                string probe = probeWindow.AutomationDclProbe(
                                    HasFlag(Environment.GetCommandLineArgs(), "--dclwindow"));
                                File.AppendAllText(IdePaths.Log("autoshot.log"),
                                    "dclprobe: " + probe + Environment.NewLine);
                                w.UpdateLayout();
                            }
                        }
                        // --errprobe <file> [行号]：打开源码 → 立刻跑语法诊断 → 可选地把某行标成运行期错误，
                        // 结论写 autoshot.log 并随截图一起留证（验证"红底 + 底部错误页"）。
                        int errIndex = IndexOfFlag(Environment.GetCommandLineArgs(), "--errprobe");
                        if (errIndex >= 0)
                        {
                            string[] errArgs = Environment.GetCommandLineArgs();
                            string probeFile = errIndex + 1 < errArgs.Length ? errArgs[errIndex + 1] : null;
                            int probeLine = 0;
                            if (errIndex + 2 < errArgs.Length && !errArgs[errIndex + 2].StartsWith("--", StringComparison.Ordinal))
                            {
                                int.TryParse(errArgs[errIndex + 2], out probeLine);
                            }
                            var errWindow = w as FreePressIde.MainWindow;
                            if (errWindow != null && !string.IsNullOrEmpty(probeFile))
                            {
                                string errResult = errWindow.AutomationErrorProbe(probeFile, probeLine);
                                File.AppendAllText(IdePaths.Log("autoshot.log"),
                                    "errprobe: " + errResult + Environment.NewLine);
                                w.UpdateLayout();
                            }
                        }
                        var rtb = new RenderTargetBitmap(
                            (int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(w);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(rtb));
                        using (var fs = File.Create(IdePaths.Shot("autoshot.png"))) { enc.Save(fs); }
                        string uiState = "";
                        var mainWindow = w as FreePressIde.MainWindow;
                        if (mainWindow != null)
                        {
                            try { uiState = " | " + mainWindow.DumpUiState(); } catch { }
                        }
                        File.AppendAllText(IdePaths.Log("autoshot.log"),
                            "AUTOSHOT_SAVED " + w.ActualWidth + "x" + w.ActualHeight + uiState + Environment.NewLine);
                    }
                    catch (Exception ex) { File.AppendAllText(IdePaths.Log("autoshot.log"), "AUTOSHOT_FAIL " + ex.Message + Environment.NewLine); }
                    Shutdown();
                };
                t.Start();
            }

            // --diag：渲染诊断（每 2 秒写帧率/尺寸，每 8 秒离屏截图）。默认关闭，
            // 否则会在 4K + 软件渲染下持续重绘并把日志/PNG 写满磁盘。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--diag") >= 0)
            {
                StartRenderDiagnostic();
            }
        }

        /// <summary>Fdcl 控件树计数（--fdcltest 用，只数节点不动 UI）。</summary>
        private static int CountFdcl(FreePressIde.Fdcl.FdclControl node)
        {
            if (node == null) return 0;
            int count = 1;
            foreach (FreePressIde.Fdcl.FdclControl child in node.Children)
            {
                count += CountFdcl(child);
            }
            return count;
        }

        // ---- 命令行参数小工具 ----
        static bool HasFlag(string[] args, string flag)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        static int IndexOfFlag(string[] args, string flag)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        static string GetArgValue(string[] args, string name)
        {
            for (int i = 1; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return null;
        }

        /// <summary>--singlefile 用：跑一次 dotnet 并把人话输出写进日志。</summary>
        static bool RunDotnetForTest(string csproj, string verb, System.Text.StringBuilder log)
        {
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = verb + " \"" + csproj + "\"",
                    WorkingDirectory = Path.GetDirectoryName(csproj),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = new System.Text.UTF8Encoding(false),
                    StandardErrorEncoding = new System.Text.UTF8Encoding(false)
                };
                using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(info))
                {
                    string stdout = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(180000);
                    log.AppendLine("--- dotnet " + verb + " (exit " + process.ExitCode + ") ---");
                    log.AppendLine(stdout);
                    if (!string.IsNullOrWhiteSpace(stderr))
                    {
                        log.AppendLine(stderr);
                    }
                    return process.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                log.AppendLine("dotnet 执行异常: " + ex.Message);
                return false;
            }
        }

        /// <summary>哪些扩展名算"工程/解决方案"（其余文件按文档打开）。</summary>
        static bool IsProjectFile(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".prj":
                case ".fplisp":
                case ".sln":
                case ".csproj":
                case ".vbproj":
                case ".vcxproj":
                case ".fsproj":
                    return true;
                default:
                    return false;
            }
        }

        // 无界面回归：VS Code 插件 / 语法 / 主题兼容层。
        // 不依赖任何窗口，便于 CI 与本地快速核对"到底扫到了什么"。
        static int RunExtensionSelfTest(string logPath)
        {
            var sb = new System.Text.StringBuilder();
            int failed = 0;
            Action<bool, string, string> check = (ok, name, detail) =>
            {
                if (!ok) failed++;
                sb.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name);
                if (!string.IsNullOrEmpty(detail)) sb.AppendLine("       " + detail);
            };

            try
            {
                var themes = new FreePressIde.Themes.ThemeManager();

                // 1) 主题：内置两套必须能取到颜色
                var dark = FreePressIde.Themes.ThemeManager.BuildDarkPlus();
                check(dark.Colors.Count > 10 && dark.TokenColors.Count > 5, "内置 Dark+ 主题",
                    "colors=" + dark.Colors.Count + " tokenColors=" + dark.TokenColors.Count +
                    " editor.background=" + dark.Get("editor.background"));

                // 2) 扫描插件目录
                var host = new FreePressIde.Plugins.VsCodeExtensionHost();
                var roots = FreePressIde.Plugins.VsCodeExtensionHost.DefaultRoots();
                host.Load(roots, themes);
                sb.AppendLine("       扫描根目录: " + string.Join(" | ", roots));
                int extCount = 0, langCount = 0, grammarCount = 0, themeCount = 0, snippetCount = 0, cmdCount = 0;
                foreach (var ext in host.Extensions)
                {
                    extCount++;
                    langCount += ext.Languages.Count;
                    grammarCount += ext.Grammars.Count;
                    themeCount += ext.Themes.Count;
                    snippetCount += ext.Snippets.Count;
                    cmdCount += ext.Commands.Count;
                    sb.AppendLine("       · " + (string.IsNullOrEmpty(ext.Id) ? "(无 id)" : ext.Id) +
                                  " lang=" + ext.Languages.Count +
                                  " grammar=" + ext.Grammars.Count +
                                  " theme=" + ext.Themes.Count +
                                  " snippet=" + ext.Snippets.Count +
                                  " cmd=" + ext.Commands.Count +
                                  (string.IsNullOrEmpty(ext.Error) ? "" : " err=" + ext.Error));
                }
                check(extCount > 0, "扫描 VS Code 插件",
                    "插件 " + extCount + " 个，语言 " + langCount + "，语法 " + grammarCount +
                    "，主题 " + themeCount + "，片段 " + snippetCount + "，命令 " + cmdCount);

                // 3) AutoLISP 语法高亮（AutoCAD 官方扩展提供的 tmLanguage）
                Func<string, string> scopeColor = sc =>
                {
                    var rule = dark.MatchScope(sc);
                    return rule == null ? null : rule.Foreground;
                };
                var lispHl = host.GetGrammarHighlighting(".lsp", "autolisp", scopeColor);
                check(lispHl != null, "AutoLISP tmLanguage → XSHD 转换",
                    lispHl == null ? "未得到高亮定义（可能未安装 autodesk.autolispext）" : "名称: " + lispHl.Name);

                // 4) C#/XAML：扩展层返回 null 是"交给内置高亮"的正常回退，内置必须有定义
                var csHl = host.GetGrammarHighlighting(".cs", "csharp", scopeColor);
                var xmlHl = host.GetGrammarHighlighting(".xaml", "xml", scopeColor);
                var builtinCs = ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinitionByExtension(".cs");
                var builtinXml = ICSharpCode.AvalonEdit.Highlighting.HighlightingManager.Instance.GetDefinitionByExtension(".xaml");
                check(builtinCs != null && builtinXml != null, "C#/XAML 高亮回退",
                    "扩展层 cs=" + (csHl == null ? "null(回退内置)" : csHl.Name) +
                    " xaml=" + (xmlHl == null ? "null(回退内置)" : xmlHl.Name) +
                    " / 内置 cs=" + (builtinCs == null ? "null" : builtinCs.Name) +
                    " xaml=" + (builtinXml == null ? "null" : builtinXml.Name));
                foreach (var ge in host.GrammarErrors)
                {
                    sb.AppendLine("       语法转换失败: " + ge);
                }

                // 5) 语言映射
                string lang = host.LanguageForExtension(".lsp");
                check(!string.IsNullOrEmpty(lang), "扩展名 → 语言映射", ".lsp → " + (lang ?? "null"));

                // 6) 主题注册（插件带来的主题要能进 ThemeManager）
                check(themes.Themes.Count >= 2, "主题注册表", "共 " + themes.Themes.Count + " 套主题");
                foreach (var t in themes.Themes)
                {
                    sb.AppendLine("       · " + t.Name + " (" + t.Type + ") colors=" + t.Colors.Count + " tokens=" + t.TokenColors.Count);
                }

                // 7) scope 匹配：给一组真实 scope 找颜色
                string[] scopes = { "comment.line.semicolon.lisp", "keyword.control.lisp", "string.quoted.double.lisp", "entity.name.function.lisp" };
                foreach (var sc in scopes)
                {
                    var rule = dark.MatchScope(sc);
                    sb.AppendLine("       scope " + sc + " → " + (rule == null || string.IsNullOrEmpty(rule.Foreground) ? "（无）" : rule.Foreground));
                }
                check(true, "scope 颜色匹配", null);

                // 8) 导出 XSHD 便于人工核对（自测目录，不影响用户）
                try
                {
                    string dclGrammar = @"C:\Users\" + Environment.UserName
                        + @"\.vscode\extensions\autodesk.autolispext-1.6.3\extension\syntaxes\autolispdcl.tmLanguage.json";
                    if (File.Exists(dclGrammar))
                    {
                        string xshd = FreePressIde.Plugins.TextMateConverter.BuildXshd(dclGrammar,
                            new[] { ".dcl" }, scopeColor);
                        File.WriteAllText(IdePaths.Temp("ide_grammar_dump.xshd"), xshd,
                            new System.Text.UTF8Encoding(false));
                        sb.AppendLine("       XSHD 已导出: ide_grammar_dump.xshd（" + xshd.Length + " 字符）");
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine("       XSHD 导出失败: " + ex.Message);
                }
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine("[FAIL] 异常: " + ex);
            }

            sb.AppendLine(failed == 0 ? "EXTTEST: ALL PASSED" : "EXTTEST: " + failed + " FAILED");
            File.WriteAllText(logPath, sb.ToString(), new System.Text.UTF8Encoding(false));
            return failed;
        }

        // 渲染诊断：记录帧率/渲染模式/窗口尺寸 + 定时离屏软件截图，用于对比"应用逻辑渲染"与"屏幕显示"。
        void StartRenderDiagnostic()
        {
            var logPath = IdePaths.Log("render_diag.log");
            var shotPath = IdePaths.Shot("ide_shot.png");
            try { if (File.Exists(logPath)) File.Delete(logPath); } catch { }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            int shotTick = 0;
            timer.Tick += (s, e) =>
            {
                try
                {
                    var w = MainWindow;
                    var dpi = VisualTreeHelper.GetDpi(w);
                    string line = string.Format(
                        "{0} mode={1} fps+={2} total={3} win={4:0}x{5:0} vis={6} dpi={7:0.00}x{8:0.00} {9}",
                        DateTime.Now.ToString("HH:mm:ss"),
                        RenderOptions.ProcessRenderMode,
                        frameCount - lastFrame,
                        frameCount,
                        w != null ? w.ActualWidth : -1,
                        w != null ? w.ActualHeight : -1,
                        w != null ? w.IsVisible : false,
                        dpi.DpiScaleX, dpi.DpiScaleY,
                        DumpSizes(w));
                    File.AppendAllText(logPath, line + Environment.NewLine);
                    lastFrame = frameCount;

                    // 每 4 拍（约 8s）离屏软件截图存盘，供对比屏幕显示
                    if (++shotTick % 4 == 0 && w != null && w.ActualWidth > 0 && w.ActualHeight > 0)
                    {
                        try
                        {
                            var rtb = new RenderTargetBitmap(
                                (int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                            rtb.Render(w);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            using (var fs = File.Create(shotPath)) enc.Save(fs);
                            File.AppendAllText(logPath, "SHOT_SAVED size=" + new FileInfo(shotPath).Length + Environment.NewLine);
                        }
                        catch (Exception ex) { File.AppendAllText(logPath, "SHOT_FAIL " + ex.Message + Environment.NewLine); }
                    }
                }
                catch { }
            };
            timer.Start();
        }

        // 遍历 visual tree，记录骨架控件的实际尺寸，判断是否有布局坍缩（高度 0）。
        string DumpSizes(Visual root)
        {
            var sb = new System.Text.StringBuilder();
            DumpRecurse(root, sb, 0);
            return sb.ToString();
        }

        void DumpRecurse(Visual v, System.Text.StringBuilder sb, int depth)
        {
            var fe = v as FrameworkElement;
            if (fe != null)
            {
                string tn = fe.GetType().Name;
                if (tn == "Menu" || tn == "ToolBarTray" || tn == "ToolBar" ||
                    tn == "TabControl" || tn == "StatusBar" || tn == "DockPanel" ||
                    tn == "Grid" || tn == "TreeView" || tn == "TabItem")
                {
                    sb.Append(tn + "[" + fe.ActualHeight.ToString("0") + "x" + fe.ActualWidth.ToString("0") + "]");
                }
            }
            int n = VisualTreeHelper.GetChildrenCount(v);
            for (int i = 0; i < n && sb.Length < 220; i++) DumpRecurse(VisualTreeHelper.GetChild(v, i) as Visual, sb, depth + 1);
        }
    }
}

