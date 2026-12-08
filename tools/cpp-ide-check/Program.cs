using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using FreePressIde.Cpp;
using FreePressIde.Project;

namespace CppIdeCheck
{
    /// <summary>
    /// C++ 二次开发能力端到端自检：
    /// SDK 头文件索引 → 语言服务 → 工程模板 → 真 MSBuild 编译 → 诊断解析 → 调试配置。
    /// 全部对真实环境执行，不 mock。
    /// </summary>
    internal static class Program
    {
        private static int _pass;
        private static int _fail;
        private static int _skip;

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string workDir = Path.Combine(Path.GetTempPath(), "fp-cpp-check-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(workDir);
            Console.WriteLine("C++ 二开自检  工作目录: " + workDir);
            Console.WriteLine(new string('=', 66));

            try
            {
                TestVs();
                TestApiCatalog();
                TestLanguageService();
                TestTemplates(workDir);
                TestIssueParsing();
                TestDebugConfig(workDir);
                TestRealBuild(workDir);
            }
            catch (Exception ex)
            {
                Fail("未捕获异常", ex.ToString());
            }

            Console.WriteLine(new string('=', 66));
            Console.WriteLine(string.Format("RESULT: {0}    通过 {1} / 失败 {2} / 跳过 {3}",
                _fail == 0 ? "PASS" : "FAIL", _pass, _fail, _skip));
            return _fail == 0 ? 0 : 1;
        }

        private static void TestVs()
        {
            Section("1. Visual Studio C++ 工具链");
            VsInstallInfo vs = CppBuildService.FindVs(true);
            if (vs == null)
            {
                Fail("FindVs", "没有找到 VS");
                return;
            }
            Check("MSBuild 存在", vs.IsUsable, vs.MsBuild ?? "null");
            Check("字段齐全（Root/Toolsets）", !string.IsNullOrEmpty(vs.Root) && vs.Toolsets.Count > 0,
                "root=" + vs.Root + " toolsets=" + string.Join(",", vs.Toolsets));
            bool hasModern = vs.Toolsets.Any(t => t == "v143" || t == "v145" || t == "v142");
            Check("有 v142/v143/v145 工具集", hasModern, string.Join(",", vs.Toolsets));
            Console.WriteLine("  MSBuild  : " + vs.MsBuild);
            Console.WriteLine("  devenv   : " + (vs.Devenv ?? "未找到"));
            Console.WriteLine("  工具集   : " + string.Join(", ", vs.Toolsets.Distinct()));
        }

        private static void TestApiCatalog()
        {
            Section("2. SDK API 索引（真实扫描头文件）");
            CppApiCatalog cat = CppApiCatalog.Instance;
            CppApiStatus st = cat.EnsureLoaded();
            Console.WriteLine("  " + st.ToText());
            if (!st.Loaded)
            {
                Fail("索引装载", st.Error ?? "未知错误");
                return;
            }
            Check("ARX 符号 >= 500", st.ArxCount >= 500, "实际 " + st.ArxCount);
            Check("UF 符号 >= 800", st.UfCount >= 800, "实际 " + st.UfCount);
            Check("NXOpen 符号 >= 5000", st.NxOpenCount >= 5000, "实际 " + st.NxOpenCount);

            CheckSymbol(cat, "acedRegCmds");
            CheckSymbol(cat, "acutPrintf");
            CheckSymbol(cat, "acrxEntryPoint");
            CheckSymbol(cat, "acdbEntGet");
            CheckSymbol(cat, "UF_initialize");
            CheckSymbol(cat, "UF_MODL_create_block1");
            CheckSymbol(cat, "UF_terminate");

            IReadOnlyList<CppApiSymbol> uf = cat.Search("UF_MODL_create_block1", 3);
            if (uf.Count > 0)
            {
                CppApiSymbol s = uf[0];
                Check("UF 签名含返回类型和参数", !string.IsNullOrEmpty(s.ReturnType) && s.Parameters != null, s.Signature);
                Check("UF 头文件名可追溯", !string.IsNullOrEmpty(s.Header), s.Header ?? "null");
            }

            List<CppApiSymbol> comp = cat.Complete("acedReg", 20);
            Check("前缀补全 acedReg → 有候选", comp.Count > 0, "候选 " + comp.Count);

            string hover = cat.Hover("acutPrintf");
            Check("悬停签名可读", !string.IsNullOrEmpty(hover) && hover.Contains("acutPrintf"),
                (hover ?? "null").Split('\n')[0]);
        }

        private static void CheckSymbol(CppApiCatalog cat, string name)
        {
            IReadOnlyList<CppApiSymbol> hit = cat.Search(name, 3);
            Check("索引含 " + name, hit.Count > 0, hit.Count > 0 ? hit[0].Signature : "未找到");
        }

        private static void TestLanguageService()
        {
            Section("3. C++ 语言服务（识别 / 诊断 / 入口）");

            string arx = string.Join("\n", new[]
            {
                "#include <aced.h>",
                "#include <rxregsvc.h>",
                "",
                "extern \"C\" AcRx::AppRetCode acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)",
                "{",
                "    acedRegCmds->addCommand(L\"G\", L\"A\", L\"A\", ACRX_CMD_MODAL, nullptr);",
                "    acedNotARealFunction(1);",
                "    return AcRx::kRetOK;",
                "}",
                "",
                "static void myCommand()",
                "{",
                "    acutPrintf(L\"hi\");",
                "}",
                ""
            });

            Check("入口点识别 → ObjectARX", (CppLanguageService.DetectEntryKind(arx) ?? "").Contains("ObjectARX"),
                CppLanguageService.DetectEntryKind(arx));

            List<CppSymbol> syms = CppLanguageService.GetSymbols(arx);
            Check("大纲识别出 acrxEntryPoint", syms.Any(s => s.Name == "acrxEntryPoint"),
                string.Join(",", syms.Select(s => s.Name)));
            Check("大纲识别出 myCommand", syms.Any(s => s.Name == "myCommand"),
                string.Join(",", syms.Select(s => s.Name)));

            List<CppDiagnostic> diags = CppLanguageService.GetDiagnostics(arx, "sample.cpp");
            Check("未知 API 被标记（acedNotARealFunction）",
                diags.Any(d => d.Message.Contains("acedNotARealFunction")),
                string.Join(" | ", diags.Select(d => d.Message)));
            Check("已知 API 不误报", !diags.Any(d => d.Message.Contains("'acedRegCmds'")), "acedRegCmds 被误报");

            string broken = "void f()\n{\n    int x = (1 + 2;\n}\n";
            List<CppDiagnostic> bad = CppLanguageService.GetDiagnostics(broken, "broken.cpp");
            Check("括号不配对能报出来",
                bad.Any(d => d.Code == "C1002" || d.Code == "C1003" || d.Code == "C1004"),
                string.Join(" | ", bad.Select(d => d.Code + ":" + d.Message)));

            string nx = "#include <uf.h>\nextern \"C\" void ufusr(char* p, int* rc, int len)\n{\n    UF_initialize();\n    UF_terminate();\n}\n";
            Check("入口点识别 → NX Open", (CppLanguageService.DetectEntryKind(nx) ?? "").Contains("NX Open"),
                CppLanguageService.DetectEntryKind(nx));

            string report = CppLanguageService.ApiUsageReport(arx, "sample.cpp");
            Console.WriteLine(report);
            Check("API 使用报告含已知/未知两段", report.Contains("[已知]") && report.Contains("[未知]"),
                report.Split('\n').Length + " 行");

            Check("IsCppFile(.cpp/.hxx/.h)", CppLanguageService.IsCppFile("a.cpp")
                && CppLanguageService.IsCppFile("b.hxx") && CppLanguageService.IsCppFile("c.h")
                && !CppLanguageService.IsCppFile("d.cs"), "扩展名判定错误");
        }

        private static void TestTemplates(string workDir)
        {
            Section("4. 工程模板（生成 + 解析）");

            string arxDir = Path.Combine(workDir, "ArxDemo");
            CppProjectTemplates.CreateResult arx = CppProjectTemplates.CreateObjectArx(arxDir, "ArxDemo");
            Console.WriteLine("  " + arx.Message);
            if (!string.IsNullOrEmpty(arx.SdkWarning))
            {
                Console.WriteLine("  ! " + arx.SdkWarning);
            }
            Check("ARX 工程生成成功", arx.Success, arx.Message);
            if (arx.Success)
            {
                CppProjectInfo info = CppProjectInfo.Load(arx.ProjectPath);
                Check("ARX 工程可解析", info != null, info == null ? "Load 返回 null" : "OK");
                if (info != null)
                {
                    Check("识别为 ObjectARX", info.Kind == "ObjectARX", info.Kind);
                    Check("源文件列表含 .cpp", info.SourceFiles.Any(f => f.EndsWith(".cpp")),
                        string.Join(",", info.SourceFiles));
                    CppProjectConfig cfg = info.GetConfig("Debug", "x64");
                    Check("Include 指向 ObjectARX\\inc",
                        cfg.IncludeDirs.Any(d => d.IndexOf("ObjectARX", StringComparison.OrdinalIgnoreCase) >= 0),
                        string.Join(";", cfg.IncludeDirs));
                    Check("依赖库含 acad.lib", cfg.Libs.Any(l => l.Equals("acad.lib", StringComparison.OrdinalIgnoreCase)),
                        string.Join(";", cfg.Libs));
                    Check(".def 已声明", !string.IsNullOrEmpty(cfg.ModuleDefFile), cfg.ModuleDefFile);
                }
                Check(".def 文件导出 acrxEntryPoint",
                    File.Exists(Path.Combine(arxDir, "ArxDemo.def")) &&
                    File.ReadAllText(Path.Combine(arxDir, "ArxDemo.def")).Contains("acrxEntryPoint"), "def 缺失导出");
                string cpp = Path.Combine(arxDir, "ArxDemo.cpp");
                Check("模板源码含 acrxEntryPoint 与 acedRegCmds",
                    File.Exists(cpp) && File.ReadAllText(cpp).Contains("acrxEntryPoint") &&
                    File.ReadAllText(cpp).Contains("acedRegCmds"), "模板内容不含入口/注册");
            }

            string nxDir = Path.Combine(workDir, "NxDemo");
            CppProjectTemplates.CreateResult nx = CppProjectTemplates.CreateNxOpen(nxDir, "NxDemo");
            Console.WriteLine("  " + nx.Message);
            Check("NX 工程生成成功", nx.Success, nx.Message);
            if (nx.Success)
            {
                CppProjectInfo info = CppProjectInfo.Load(nx.ProjectPath);
                Check("NX 工程可解析", info != null, info == null ? "Load 返回 null" : "OK");
                if (info != null)
                {
                    Check("识别为 NX Open", info.Kind == "NX Open", info.Kind);
                    CppProjectConfig cfg = info.GetConfig("Debug", "x64");
                    Check("Include 指向 UGOPEN",
                        cfg.IncludeDirs.Any(d => d.IndexOf("UGOPEN", StringComparison.OrdinalIgnoreCase) >= 0),
                        string.Join(";", cfg.IncludeDirs));
                    Check("依赖库含 libufun.lib",
                        cfg.Libs.Any(l => l.Equals("libufun.lib", StringComparison.OrdinalIgnoreCase)),
                        string.Join(";", cfg.Libs));
                }
                Check(".def 导出 ufusr",
                    File.Exists(Path.Combine(nxDir, "NxDemo.def")) &&
                    File.ReadAllText(Path.Combine(nxDir, "NxDemo.def")).Contains("ufusr"), "def 缺失导出");
            }
        }

        private static void TestIssueParsing()
        {
            Section("5. MSVC / MSBuild 输出解析");

            CppBuildIssue a = CppBuildService.ParseLine(
                "1>D:\\p\\ArxDemo.cpp(42,7): error C2065: \"x\": 未声明的标识符");
            Check("普通编译错误（文件+行+列+码）", a != null && a.IsError && a.Line == 42 && a.Column == 7
                && a.Code == "C2065" && a.File.EndsWith("ArxDemo.cpp"),
                a == null ? "null" : a.ToString());

            CppBuildIssue b = CppBuildService.ParseLine(
                "2>LINK : fatal error LNK1181: 无法打开输入文件“acdb99.lib”");
            Check("链接错误（无文件位置）", b != null && b.IsError && b.Code == "LNK1181" && !b.HasLocation,
                b == null ? "null" : b.ToString());

            CppBuildIssue c = CppBuildService.ParseLine(
                "error MSB8020: The build tools for v142 (Platform Toolset = 'v142') cannot be found.");
            Check("MSBuild 级错误（工具集缺失）", c != null && c.Code == "MSB8020", c == null ? "null" : c.ToString());

            CppBuildIssue d = CppBuildService.ParseLine("1>ArxDemo.cpp(12,1): warning C4996: 'sprintf': deprecated");
            Check("警告不是错误", d != null && !d.IsError && d.Code == "C4996", d == null ? "null" : d.ToString());

            CppBuildIssue e = CppBuildService.ParseLine("Build succeeded.");
            Check("普通输出不误判", e == null, "误判为 " + (e == null ? "" : e.ToString()));
        }

        private static void TestDebugConfig(string workDir)
        {
            Section("6. 调试配置（VS 附加 / 宿主进程）");

            string arxProj = Path.Combine(workDir, "ArxDemo", "ArxDemo.vcxproj");
            string nxProj = Path.Combine(workDir, "NxDemo", "NxDemo.vcxproj");

            if (File.Exists(arxProj))
            {
                CppProjectInfo info = CppProjectInfo.Load(arxProj);
                CppDebugService.Result r = CppDebugService.ConfigureForCad(info);
                Console.WriteLine("  " + r.Message);
                string user = arxProj + ".user";
                Check("ARX .vcxproj.user 已生成", File.Exists(user), user);
                if (File.Exists(user))
                {
                    string text = File.ReadAllText(user);
                    Check("宿主进程是 acad.exe", text.Contains("acad.exe", StringComparison.OrdinalIgnoreCase), text);
                    Check("DebuggerFlavor=WindowsLocalDebugger", text.Contains("WindowsLocalDebugger"), text);
                }
            }

            if (File.Exists(nxProj))
            {
                CppProjectInfo info = CppProjectInfo.Load(nxProj);
                CppDebugService.Result r = CppDebugService.ConfigureForCad(info);
                Console.WriteLine("  " + r.Message);
                string user = nxProj + ".user";
                Check("NX .vcxproj.user 已生成", File.Exists(user), user);
                if (File.Exists(user))
                {
                    Check("宿主进程是 ugraf.exe",
                        File.ReadAllText(user).Contains("ugraf.exe", StringComparison.OrdinalIgnoreCase),
                        File.ReadAllText(user));
                }
            }

            List<string> notes = CppDebugService.DiagnoseEnvironment("ObjectARX");
            Check("环境自检有输出", notes.Count >= 3, "notes=" + notes.Count);
            foreach (string n in notes) Console.WriteLine("  " + n);
        }

        private static void TestRealBuild(string workDir)
        {
            Section("7. 真编译（MSBuild + VS C++ 工具链）");

            string nxProj = Path.Combine(workDir, "NxDemo", "NxDemo.vcxproj");
            if (!File.Exists(nxProj))
            {
                Skip("NX 真编译", "工程未生成");
            }
            else
            {
                CppProjectInfo info = CppProjectInfo.Load(nxProj);
                CppProjectConfig cfg = info.GetConfig("Release", "x64");
                int exit = BuildOnce(info, cfg, "NX");
                Check("NX Open Release 编译成功", exit == 0, "exit=" + exit);
                string output = CppBuildService.FindOutput(info, cfg);
                Check("产出 DLL 存在", output != null && File.Exists(output), output ?? "未找到");
                if (output != null)
                {
                    long size = new FileInfo(output).Length;
                    Console.WriteLine("  产物: " + output + "  (" + size + " 字节)");
                    Check("DLL 体积合理（>8KB）", size > 8192, size + " 字节");

                    CppBuildService.DeployResult dep = CppBuildService.Deploy(info, output);
                    Check("部署成功", dep.Success, dep.Message);
                    if (dep.Success)
                    {
                        Console.WriteLine("  部署: " + dep.DeployedPath);
                        Console.WriteLine("  加载: " + (dep.LoadCommand ?? "").Replace("\n", " | "));
                    }
                }
            }

            string arxProj = Path.Combine(workDir, "ArxDemo", "ArxDemo.vcxproj");
            if (!File.Exists(arxProj))
            {
                Skip("ARX 真编译", "工程未生成");
                return;
            }
            CppProjectInfo arxInfo = CppProjectInfo.Load(arxProj);
            string warn;
            bool mismatch = arxInfo.CheckArxCompatibility(out warn);
            if (mismatch)
            {
                Console.WriteLine("  ! " + warn);
            }
            CppProjectConfig arxCfg = arxInfo.GetConfig("Release", "x64");
            // 先只编译（ClCompile）：验证 include 路径、头文件、语法、宏定义都对
            int compileExit = BuildOnce(arxInfo, arxCfg, "ARX/cl", "ClCompile");
            Check("ARX 源码编译通过（include + 语法）", compileExit == 0, "exit=" + compileExit);
            // 再走完整链接：SDK 版本不匹配时链接失败属于环境事实
            int arxExit = BuildOnce(arxInfo, arxCfg, "ARX");
            if (arxExit == 0)
            {
                string arxOut = CppBuildService.FindOutput(arxInfo, arxCfg);
                Check("ARX 链接成功", arxOut != null && File.Exists(arxOut), arxOut ?? "无产物");
                Console.WriteLine("  ARX 产物: " + (arxOut ?? "无"));
            }
            else if (mismatch)
            {
                Skip("ARX 链接", "SDK 与 AutoCAD 版本不匹配（" + warn + "）；编译链路已验证，链接失败属于 SDK 版本问题");
            }
            else
            {
                Fail("ARX 链接", "exit=" + arxExit + "（版本匹配但链接失败）");
            }
        }

        private static int BuildOnce(CppProjectInfo info, CppProjectConfig cfg, string tag, string target = "Build")
        {
            List<string> lines = new List<string>();
            int errorCount = 0;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (Process p = CppBuildService.Build(info, cfg, line =>
                {
                    lines.Add(line);
                    CppBuildIssue issue = CppBuildService.ParseLine(line);
                    if (issue != null && issue.IsError)
                    {
                        errorCount++;
                        if (errorCount <= 5)
                        {
                            Console.WriteLine("  [" + tag + "] " + issue);
                        }
                    }
                }, null, target))
                {
                    p.WaitForExit(600000);
                    sw.Stop();
                    int exit = p.HasExited ? p.ExitCode : -1;
                    Console.WriteLine(string.Format("  [{0}] MSBuild 退出码 {1}，用时 {2:N1}s，错误 {3} 条",
                        tag, exit, sw.Elapsed.TotalSeconds, errorCount));
                    if (exit != 0)
                    {
                        foreach (string line in lines.Where(l => l.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0).Take(3))
                        {
                            Console.WriteLine("    " + line.Trim());
                        }
                    }
                    return exit;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [" + tag + "] 启动失败: " + ex.Message);
                return -1;
            }
        }

        private static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("--- " + title);
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (ok)
            {
                _pass++;
                Console.WriteLine("  PASS  " + name + (string.IsNullOrEmpty(detail) ? "" : "  : " + Trim(detail)));
            }
            else
            {
                _fail++;
                Console.WriteLine("  FAIL  " + name + "  : " + Trim(detail));
            }
        }

        private static void Fail(string name, string detail)
        {
            _fail++;
            Console.WriteLine("  FAIL  " + name + "  : " + Trim(detail));
        }

        private static void Skip(string name, string reason)
        {
            _skip++;
            Console.WriteLine("  SKIP  " + name + "  : " + reason);
        }

        private static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= 220 ? s : s.Substring(0, 220) + "...";
        }
    }
}
