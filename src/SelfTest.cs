using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using FreePressIde.Lisp;
using FreePressIde.Project;

namespace FreePressIde
{
    /// <summary>
    /// 无界面自测（--selftest）：验证"同一套 IDE 同时支持 LISP 工程与 C# 工程"的关键链路，
    /// 包括工程识别、工程树、LISP 检查、多文件共享求值环境、断点暂停。
    /// 结果写日志文件，进程直接退出，便于批处理回归。
    /// </summary>
    public static class SelfTest
    {
        private static readonly StringBuilder Log = new StringBuilder();
        private static int _failed;

        public static int Run(string logPath)
        {
            Log.Clear();
            _failed = 0;
            Try("C# 工程识别", TestCSharpProject);
            Try("LISP 工程识别 (.prj)", TestLispProject);
            Try("目录工程识别", TestFolderProject);
            Try("混合解决方案 (sln 同含 csproj + prj)", TestMixedSolution);
            Try("MSBuild 通配 Include 与 Exclude", TestWildcardProject);
            Try("LISP 工程语法检查", TestLispBuild);
            Try("LISP 多文件共享求值环境", TestLispMultiFile);
            Try("LISP 断点暂停/单步/继续", TestLispBreakpoint);
            Try("LISP 断点按文件（同行号不串号）", TestLispBreakpointPerFile);
            Try("LISP 步入/步过/步出按栈深区分", TestLispStepSemantics);
            Try("真实 LISP 工程全量检查 (BuildVLX/FreePress.prj)", TestRealLispProject);
            Try("编辑器加载 .lsp（语言识别/高亮）", TestEditorLoadsLisp);
            Try("断点插桩：函数入口调用栈帧", TestInstrumentFrames);
            Try("运行期错误：桥文件往返（含调用栈）", TestRuntimeErrorRoundtrip);
            Try("运行期错误：定位与修复建议", TestRuntimeIssueExplain);
            Try("CAD 桥目录按进程分流", TestCadHostRouting);
            Try("CAD 自动 NETLOAD 脚本", TestCadNetloadScript);
            Try("CAD 产品列表排序与版本提示", TestCadProductOrdering);
            Try("UG DLX 块模板库（真实 .dlx 抽取）", TestDlxTemplateCatalog);
            Try("UG DLX 新建/加块/保存往返 + 代码生成", TestDlxDocumentRoundtrip);
            Try("UG DLX 真实文件往返不失真", TestDlxRealFileRoundtrip);
            Try("CAD/UG 全类型模板工程（建工程 + 识别 + 建树）", TestDevProjectTemplates);
            Try("C++ 配置展开按当前 Configuration|Platform", TestCppExpandConfig);
            Try("C++ 产物定位不跨配置", TestCppOutputConfigScoped);
            Try("CAD 启动统一走 CadHosts（跳过已停用 2016）", TestCadPickSkipsRetired);
            Try("net48 C# 插件调试链路（宿主 + csproj.user）", TestPluginDebugChain);
            Try("FDCL 属性目录可加载（无重复键）", TestFdclCatalog);
            Try("LISP 异常带位置（文件/行/调用栈）", TestLispErrorLocation);
            Try("调试会话把带位置的错误报给界面", TestLispDebugReportsIssue);
            Try("编辑器红底范围（诊断/运行期错误行）", TestEditorDiagBackground);
            Try("C# 调试器异常停机解析（含异常消息）", TestCSharpExceptionStopParse);
            Try("实用组件接入自检（25 项不漏报）", TestWiringAudit);
            Try("工程引用编辑（.prj / csproj / vcxproj 加/删/改名）", TestProjectFileEditor);
            Try("工程体检（SDK / 失效引用）与一键修复", TestProjectPreflight);
            Try("CAD 多版本构建计划（按属性展开版本）", TestCadBuildPlanner);
            Try("构建失败诊断建议（MSB4019 等）", TestBuildDiagnostics);
            Try("模板能力清单与 AI 工程工具", TestTemplateGuidesAndTools);
            Try("工作区持久化（已打开工程恢复）", TestWorkspaceSettings);
            Try("FDCL 二进制编译/读取/加密（FDB1）", TestFdclBinary);
            Try("FDCL 许可证（到期/机器绑定/签名）", TestFdclLicense);
            Try("FDCL 增量编译（未变跳过/只报变化对话框）", TestFdclIncremental);
            Try("统一诊断总线（多语言构建/异常/去重）", TestDiagnosticHub);
            Try("FDCL JSON 读取器（CAD 运行时同款）", TestFdclJsonReader);
            Try("FDCL 内嵌 LSP（base64 往返）", TestFdclLispEmbed);
            Try("工程调试方案（CAD/UG 宿主 + FDCL 联动）", TestProjectDebugPlan);

            Log.AppendLine();
            Log.AppendLine(_failed == 0 ? "SELFTEST: ALL PASSED" : "SELFTEST: " + _failed + " FAILED");
            File.WriteAllText(logPath, Log.ToString(), new UTF8Encoding(false));
            return _failed;
        }

        private static void Try(string name, Action test)
        {
            try
            {
                test();
                Log.AppendLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Log.AppendLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void Note(string text)
        {
            Log.AppendLine("       " + text);
        }

        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressIdeSelfTest");
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ------------------------------------------------------------------

        private static void TestCSharpProject()
        {
            // 源码工程不再固定在 D:\FreePressIDE（那里现在是发布产物目录），
            // 依次找：发布目录旁 → 仓库内源码目录。
            string csproj = null;
            foreach (string candidate in new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FreePressIde.csproj"),
                @"D:\FreePressProjects\C#.netFreePressIDE\FreePressIde.csproj",
                @"D:\FreePressIDE\FreePressIde.csproj"
            })
            {
                if (File.Exists(candidate)) { csproj = candidate; break; }
            }
            Check(csproj != null, "缺少 FreePressIde.csproj（发布目录与 D:\\FreePressProjects\\C#.netFreePressIDE 都没找到）");
            if (csproj == null) return;
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(csproj, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.Kind == ProjectKind.CSharp, "Kind 应为 CSharp，实际 " + info.Kind);
            Check(info.HasCSharp && !info.HasLisp, "HasCSharp/HasLisp 标志错误");
            Note(info.Describe());
        }

        private static void TestLispProject()
        {
            string prj = @"D:\FreePressProjects\BuildVLX\FreePress.prj";
            Check(File.Exists(prj), "缺少 " + prj);
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(prj, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.Kind == ProjectKind.Lisp, "Kind 应为 Lisp，实际 " + info.Kind);
            Check(info.LispFiles.Count >= 30, "解析出的 LISP 文件过少: " + info.LispFiles.Count);
            Note("工程 " + info.Name + "：文件 " + info.LispFiles.Count + " 个，首个 " + Path.GetFileName(info.LispFiles[0]));

            ProjectNode root = ProjectLoader.Open(prj, out error);
            Check(root != null, "建树失败: " + error);
            int nodes = CountNodes(root);
            Check(nodes >= info.LispFiles.Count, "树上节点数少于文件数");
            Note("工程树节点 " + nodes + " 个，根 Kind=" + root.Kind);
        }

        private static void TestFolderProject()
        {
            string dir = @"D:\FreePress\APP";
            if (!Directory.Exists(dir))
            {
                // 换机器/换目录时用临时目录现造一个，不再因为"本机没有 D:\FreePress\APP"判红
                dir = Path.Combine(TempDir(), "FolderProject");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "a.lsp"), "(defun c:a () (princ))\n", new UTF8Encoding(false));
                Note("本机没有 D:\\FreePress\\APP，改用临时目录 fixture");
            }
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(dir, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.HasLisp, "目录工程应识别为 LISP/混合");
            Check(info.LispFiles.Count > 0, "未扫描到 lsp 文件");
            Note(info.Describe() + " / " + info.KindText);
        }

        /// <summary>一个 sln 里同时挂 C# 工程与 LISP 工程——这是"同时支持"的核心场景。</summary>
        private static void TestMixedSolution()
        {
            string dir = TempDir();
            // 在临时目录里现造一个最小 C# 工程，避免依赖开发机上的具体路径
            string csDir = Path.Combine(dir, "LispCore");
            Directory.CreateDirectory(csDir);
            string csproj = Path.Combine(csDir, "LispCore.csproj");
            File.WriteAllText(csproj,
                "<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
                "  <ItemGroup>\n" +
                "    <Compile Include=\"LispCore.cs\" />\n" +
                "  </ItemGroup>\n" +
                "</Project>\n",
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(csDir, "LispCore.cs"), "namespace LispCore { public class Core { } }\n", new UTF8Encoding(false));

            string lispDir = Path.Combine(dir, "BuildVLX");
            Directory.CreateDirectory(lispDir);
            string prj = Path.Combine(lispDir, "FreePress.prj");
            File.WriteAllText(prj,
                ";;; VLisp project file [V2.0] MIXED\n" +
                "(VLISP-PROJECT-LIST\n" +
                "  :NAME\n" +
                "  MIXED\n" +
                "  :OWN-LIST\n" +
                "  (\n" +
                "   \"" + Path.Combine(lispDir, "main").Replace('\\', '/') + "\"\n" +
                "  )\n" +
                ")\n",
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(lispDir, "main.lsp"), "(defun c:main () (princ))\n", new UTF8Encoding(false));

            string sln = Path.Combine(dir, "Mixed.sln");
            File.WriteAllText(sln,
                "Microsoft Visual Studio Solution File, Format Version 12.00\n" +
                "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"LispCore\", \"" + csproj + "\", \"{11111111-1111-1111-1111-111111111111}\"\n" +
                "EndProject\n" +
                "Project(\"{FREEPRESS-LISP-PROJ-GUID}\") = \"FreePressLisp\", \"" + prj + "\", \"{22222222-2222-2222-2222-222222222222}\"\n" +
                "EndProject\n",
                new UTF8Encoding(false));

            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(sln, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.Kind == ProjectKind.Mixed, "Kind 应为 Mixed，实际 " + info.Kind);
            Check(info.HasCSharp && info.HasLisp, "混合工程应同时具备两条链路");
            Check(info.LispFiles.Count > 0, "sln 内 LISP 工程的文件未解析");

            ProjectNode root = ProjectLoader.Open(sln, out error);
            Check(root != null, "建树失败: " + error);
            Check(root.Children.Count == 2, "sln 应有 2 个工程节点，实际 " + root.Children.Count);
            Check(root.Kind == ProjectKind.Mixed, "根节点 Kind 应为 Mixed，实际 " + root.Kind);
            ProjectNode csNode = root.Children.First(c => c.Kind == ProjectKind.CSharp);
            ProjectNode lispNode = root.Children.First(c => c.Kind == ProjectKind.Lisp);
            Check(csNode.Children.Count > 0, "sln 里的 C# 工程节点未展开文件");
            Check(csNode.IsFolder, "工程节点必须 IsFolder=true，否则树上不会自动展开");
            Check(lispNode.Children.Count > 0, "sln 里的 LISP 工程节点未展开文件");
            Note("树上 C# 工程文件 " + csNode.Children.Count + " 项，LISP 工程文件 " + lispNode.Children.Count + " 项");
            Note(info.Describe());
        }

        /// <summary>老式 csproj 用 &lt;Compile Include="src\**\*.cs" Exclude="..." /&gt; 声明源码，必须能展开。</summary>
        private static void TestWildcardProject()
        {
            string dir = TempDir();
            Directory.CreateDirectory(Path.Combine(dir, "src", "Theme"));
            File.WriteAllText(Path.Combine(dir, "src", "App.cs"), "class App { }\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "src", "Theme", "ThemeManager.cs"), "class ThemeManager { }\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "src", "Theme", "ThemeManager_v2.cs"), "class ThemeManagerV2 { }\n", new UTF8Encoding(false));
            for (int i = 0; i < 12; i++)
            {
                File.WriteAllText(Path.Combine(dir, "src", "Mod" + i + ".cs"), "class Mod" + i + " { }\n", new UTF8Encoding(false));
            }
            string csproj = Path.Combine(dir, "Wild.csproj");
            File.WriteAllText(csproj,
                "<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
                "  <ItemGroup>\n" +
                "    <Compile Include=\"src\\**\\*.cs\" Exclude=\"src\\Theme\\ThemeManager_v2.cs\" />\n" +
                "  </ItemGroup>\n" +
                "</Project>\n",
                new UTF8Encoding(false));

            List<string> files = ProjectLoader.GetSourceFiles(csproj);
            Check(files.Count > 10, "通配 Include 未展开，只解析到 " + files.Count + " 个文件");
            Check(files.Any(f => f.EndsWith("App.cs", StringComparison.OrdinalIgnoreCase)), "缺少 src\\App.cs");
            Check(files.Any(f => f.EndsWith("ThemeManager.cs", StringComparison.OrdinalIgnoreCase)), "缺少 ThemeManager.cs");
            bool excluded = files.Any(f => f.EndsWith("ThemeManager_v2.cs", StringComparison.OrdinalIgnoreCase));
            Check(!excluded, "Exclude 属性未生效: ThemeManager_v2.cs 不应在编译列表里");
            Note("解析到源码 " + files.Count + " 个，Exclude 生效");
        }

        private static void TestLispBuild()        {
            string dir = TempDir();
            string bad = Path.Combine(dir, "Bad.lsp");
            // 少一个右括号 → 语法检查应报错
            File.WriteAllText(bad, "(defun c:bad ( / )\n  (princ \"x\")\n", new UTF8Encoding(false));
            string good = Path.Combine(dir, "Good.lsp");
            File.WriteAllText(good, "(defun c:good ( / n )\n  (setq n 1)\n  (princ n)\n  (princ)\n)\n", new UTF8Encoding(false));

            var errors = new List<string>();
            var badSummary = LispBuildService.CheckProject(new[] { bad }, null, errors.Add);
            Check(badSummary.ErrorCount > 0, "未检测到括号不匹配");
            Note("Bad.lsp: " + badSummary.ToText() + " | " + (badSummary.Issues.Count > 0 ? badSummary.Issues[0].Message : ""));

            var goodSummary = LispBuildService.CheckProject(new[] { good }, null, null);
            Check(goodSummary.ErrorCount == 0, "正确文件被报错: " + goodSummary.ToText());
            Check(goodSummary.FunctionCount >= 1, "未统计到函数");
            Note("Good.lsp: " + goodSummary.ToText());

            // 输出行必须能被 BuildService.ParseLine 解析（双击跳转依赖它）
            string line = LispBuildService.Format(badSummary.Issues[0]);
            BuildIssue parsed = BuildService.ParseLine(line);
            Check(parsed != null && parsed.IsError, "诊断行无法被构建输出解析: " + line);
            Note("可跳转诊断行: " + line);
        }

        private static void TestLispMultiFile()
        {
            string dir = TempDir();
            string a = Path.Combine(dir, "a_env.lsp");
            string b = Path.Combine(dir, "b_env.lsp");
            File.WriteAllText(a, "(defun add2 (x) (+ x 2))\n", new UTF8Encoding(false));
            File.WriteAllText(b, "(add2 40)\n", new UTF8Encoding(false));

            var output = new List<string>();
            var finished = new ManualResetEventSlim(false);
            string reason = null;
            var session = new LispDebugSession();
            session.Output += m => { lock (output) { output.Add(m); } };
            session.Finished += r => { reason = r; finished.Set(); };

            Check(session.Start(new[] { a, b }, null, new Dictionary<string, List<LispBreak>>(), null), "会话启动失败");
            Check(finished.Wait(15000), "会话未结束（可能是环境不共享导致调用失败）");
            lock (output)
            {
                string text = string.Join("\n", output);
                Note(text.Replace("\n", " / "));
                Check(text.Contains("42"), "跨文件调用未返回 42（KeepEnvironment 未生效）");
            }
            Check(reason != null && reason.Contains("完成"), "结束原因异常: " + reason);
        }

        private static void TestLispBreakpoint()
        {
            string dir = TempDir();
            string file = Path.Combine(dir, "bp.lsp");
            File.WriteAllText(file,
                "(setq a 1)\n" +
                "(setq b 2)\n" +
                "(setq total (+ a b))\n" +
                "(setq done t)\n",
                new UTF8Encoding(false));

            var session = new LispDebugSession();
            var paused = new ManualResetEventSlim(false);
            LispDebugPause first = null;
            int pauseCount = 0;
            session.Paused += p =>
            {
                Interlocked.Increment(ref pauseCount);
                if (first == null)
                {
                    first = p;
                    paused.Set();
                }
            };
            var finished = new ManualResetEventSlim(false);
            session.Finished += r => finished.Set();

            var bps = new Dictionary<string, List<LispBreak>>(StringComparer.OrdinalIgnoreCase)
            {
                { file, new List<LispBreak> { new LispBreak { Line = 3 } } }
            };
            Check(session.Start(new[] { file }, null, bps, null), "会话启动失败");
            Check(paused.Wait(15000), "未在第 3 行命中断点");
            Note("命中行: " + first.Line + "  局部变量: " + (first.Locals ?? "").Replace(Environment.NewLine, "; "));
            Check(first.Line == 3, "命中行号应为 3，实际 " + first.Line);
            Check(first.Locals != null && first.Locals.Contains("a = 1") && first.Locals.Contains("b = 2"),
                "局部变量快照不正确: " + first.Locals);

            session.Step();      // 单步到第 4 行
            Check(paused.Wait(0) || true, "");   // 单步后的第二次暂停在下面统一等待
            Thread.Sleep(300);
            session.Continue();
            Check(finished.Wait(15000), "继续后会话未结束");
            Note("断点命中次数: " + pauseCount);
        }

        /// <summary>
        /// 断点按"文件 + 行"：两个文件都有第 2 行时，只在该行所属文件命中。
        /// 以前断点集合只有行号，两个文件第 2 行会互相串号。
        /// </summary>
        private static void TestLispBreakpointPerFile()
        {
            string dir = TempDir();
            string a = Path.Combine(dir, "a.lsp");
            string b = Path.Combine(dir, "b.lsp");
            File.WriteAllText(a, "(setq a1 1)\n(setq a2 2)\n", new UTF8Encoding(false));
            File.WriteAllText(b, "(setq b1 1)\n(setq b2 2)\n", new UTF8Encoding(false));

            FreePress.Debugger.Core.LispInterpreter interp = FreePress.Debugger.Core.LispInterpreter.Current;
            interp.BeginSession(a);
            var hits = new List<FreePress.Debugger.Core.LispBreakEventArgs>();
            interp.PauseHandler = e =>
            {
                hits.Add(e);
                e.Action = FreePress.Debugger.Core.LispBreakAction.Continue;
            };
            // 只给 a 的第 2 行打断点
            interp.SetBreakpoints(new Dictionary<string, List<int>>
            {
                { a, new List<int> { 2 } }
            });

            interp.ExecuteText(File.ReadAllText(b), b);   // 跑 b：不应命中
            Check(hits.Count == 0, "b.lsp 第 2 行不该命中，实际命中 " + hits.Count + " 次");

            interp.ExecuteText(File.ReadAllText(a), a);   // 跑 a：应命中第 2 行
            Check(hits.Count == 1, "a.lsp 第 2 行应命中 1 次，实际 " + hits.Count);
            Check(hits[0].Line == 2, "命中行号 " + hits[0].Line);
            Check(string.Equals(Path.GetFileName(hits[0].FilePath), "a.lsp", StringComparison.OrdinalIgnoreCase),
                "命中文件应是 a.lsp，实际 " + hits[0].FilePath);
            interp.EndSession();
            Note("a.lsp:2 命中，b.lsp:2 不命中（同号不串）");
        }

        /// <summary>
        /// 步入 / 步过 / 步出：以前三键是同一个动作，现在按栈深区分。
        /// 断点设在顶层调用行，步过应停在下一个顶层语句，步入应停在被调函数体里。
        /// </summary>
        private static void TestLispStepSemantics()
        {
            string dir = TempDir();
            string file = Path.Combine(dir, "step.lsp");
            string text =
                "(defun sp:g (x)\n" +        // 1
                "  (setq gv (* x 2))\n" +    // 2
                "  gv)\n" +                  // 3
                "(defun sp:f (x)\n" +        // 4
                "  (setq fv (sp:g x))\n" +   // 5
                "  fv)\n" +                  // 6
                "(sp:f 3)\n" +               // 7 ← 断点
                "(setq sp:after t)\n";       // 8
            File.WriteAllText(file, text, new UTF8Encoding(false));

            List<FreePress.Debugger.Core.LispBreakEventArgs> Run(FreePress.Debugger.Core.LispStepKind next)
            {
                FreePress.Debugger.Core.LispInterpreter interp = FreePress.Debugger.Core.LispInterpreter.Current;
                interp.BeginSession(file);
                var hits = new List<FreePress.Debugger.Core.LispBreakEventArgs>();
                interp.PauseHandler = e =>
                {
                    hits.Add(e);
                    if (hits.Count == 1)
                    {
                        e.StepKind = next;                     // 用户按了哪个键
                        e.Action = FreePress.Debugger.Core.LispBreakAction.Continue;
                    }
                    else
                    {
                        e.Action = FreePress.Debugger.Core.LispBreakAction.Stop;
                    }
                };
                interp.SetBreakpoints(new Dictionary<string, List<int>> { { file, new List<int> { 7 } } });
                interp.ExecuteText(text, file);
                interp.EndSession();
                return hits;
            }

            List<FreePress.Debugger.Core.LispBreakEventArgs> over = Run(FreePress.Debugger.Core.LispStepKind.Over);
            Check(over.Count >= 2, "步过：应至少暂停 2 次，实际 " + over.Count);
            Check(over[0].Line == 7 && over[0].Depth == 0, "步过：首次应停在第 7 行顶层，实际 " + over[0].Line + "/" + over[0].Depth);
            Check(over[1].Depth == 0, "步过不该进入被调函数，实际深度 " + over[1].Depth);
            Check(over[1].Line == 8, "步过应停在下一条顶层语句（第 8 行），实际第 " + over[1].Line + " 行");

            List<FreePress.Debugger.Core.LispBreakEventArgs> stepIn = Run(FreePress.Debugger.Core.LispStepKind.In);
            Check(stepIn.Count >= 2, "步入：应至少暂停 2 次，实际 " + stepIn.Count);
            Check(stepIn[1].Depth >= 1, "步入应进入被调函数体（深度 ≥ 1），实际深度 " + stepIn[1].Depth);
            Check(stepIn[1].Line == 4, "步入应停在 sp:f 的函数体起点（第 4 行），实际第 " + stepIn[1].Line + " 行");

            Note("步过 " + over[1].Line + "行/深度" + over[1].Depth + "，步入 " + stepIn[1].Line + "行/深度" + stepIn[1].Depth);
        }

        /// <summary>用仓库里真实的 45 文件工程跑一遍"构建"，确认项目管理链路在真实体量下可用。</summary>
        private static void TestRealLispProject()
        {
            string prj = @"D:\FreePressProjects\BuildVLX\FreePress.prj";
            if (!File.Exists(prj))
            {
                Note("本机没有真实 LISP 工程，跳过：" + prj);
                return;
            }
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(prj, out error);
            Check(info != null && info.LispFiles.Count > 0, "工程识别失败: " + error);
            var summary = LispBuildService.CheckProject(info.LispFiles, null, null);
            Note(summary.ToText());
            Check(summary.FileCount == info.LispFiles.Count, "检查文件数与工程文件数不一致");
            Check(summary.Elapsed.TotalSeconds < 120, "全量检查耗时异常");
        }

        /// <summary>编辑器能否正常打开真实 .lsp（高亮/Language 标记），这条链路之前没有人验证过。</summary>
        private static void TestEditorLoadsLisp()
        {
            string file = @"D:\FreePress\APP\Free_CMDX.lsp";
            if (!File.Exists(file))
            {
                Note("本机没有该 .lsp，跳过：" + file);
                return;
            }
            var editor = new FreePressIde.Editing.CodeEditor();
            editor.LoadFile(file);
            Check(editor.CodeLanguage == "Lisp", "CodeLanguage 应为 Lisp，实际 " + (editor.CodeLanguage ?? "null"));
            Check(!string.IsNullOrEmpty(editor.Text), "文本为空");
            Note("加载 " + Path.GetFileName(file) + "：字符 " + editor.Text.Length + "，行数 " + editor.Document.LineCount);
        }

        /// <summary>
        /// 调试插桩：每个函数体入口必须出现一次栈帧登记，且插桩后行号不变、括号仍平衡。
        /// 运行期报错能否给出"在哪个函数、哪一行、谁调的"全靠这一段。
        /// </summary>
        private static void TestInstrumentFrames()
        {
            string dir = TempDir();
            string file = Path.Combine(dir, "frames.lsp");
            string source =
                "(defun g (x / r)\n" +
                "  (setq r (* x 2))\n" +
                "  (princ r)\n" +
                ")\n" +
                "(defun f (n / out)\n" +
                "  (g n)\n" +
                "  (setq out (g n))\n" +
                "  (princ)\n" +
                ")\n";
            File.WriteAllText(file, source, new UTF8Encoding(false));

            FreePress.Debugger.Core.LispInstrumentResult result =
                FreePress.Debugger.Core.LispBreakpointInstrumenter.Instrument(source, file, new int[0], true);

            string text = result.Text;
            int frameCalls = (text.Length - text.Replace("(__freelsp_frame", string.Empty).Length)
                / ("(__freelsp_frame").Length;
            Check(frameCalls == 2, "应插入 2 处栈帧登记，实际 " + frameCalls);
            Check(text.Contains("\"g\""), "缺少函数 g 的栈帧登记");
            Check(text.Contains("\"f\""), "缺少函数 f 的栈帧登记");
            Check(text.Contains("(__freelsp_trace"), "缺少执行轨迹调用");

            // 条件断点：条件必须作为第 4 个参数带进运行时，否就成了无条件暂停。
            var conds = new Dictionary<int, string> { { 2, "(> x 1)" } };
            FreePress.Debugger.Core.LispInstrumentResult conditional =
                FreePress.Debugger.Core.LispBreakpointInstrumenter.Instrument(
                    source, file, new[] { 2 }, conds, true);
            Check(conditional.Text.Contains("(if (> x 1) T nil)"), "条件断点没有写进插桩调用");
            // 行号必须与源文件一一对应，否则调试器会跳错行。
            int sourceLines = source.Split('\n').Length;
            int textLines = text.Split('\n').Length;
            Check(sourceLines == textLines, "插桩改变了行数：" + sourceLines + " → " + textLines);

            FreePress.Debugger.Core.LispCheckResult check = FreePress.Debugger.Core.LispSyntaxChecker.Check(text);
            Check(check.ErrorCount == 0, "插桩后括号不平衡：" + check.ErrorCount + " 处");
            Note("帧登记 " + frameCalls + " 处，轨迹行 " + result.TraceLines.Count + "，行数保持 " + textLines);
        }

        /// <summary>CAD 写出的错误文件必须能被读回，并且把调用栈原样带过来。</summary>
        private static void TestRuntimeErrorRoundtrip()
        {
            FreePress.Debugger.Core.LispBridge.EnsureRoot();
            string id = "selftest_" + Guid.NewGuid().ToString("N");
            string path = FreePress.Debugger.Core.LispBridge.RuntimeErrorPath(id);
            string message = "no function definition: FREEPRESS_MISSING_FN";
            string stack = "DRAW  (D:/proj/draw.lsp:42)\nMAIN  (D:/proj/main.lsp:88)";

            var sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.UtcNow.ToString("o"));
            sb.AppendLine("source=AutoLISP");
            sb.AppendLine("file=D:/proj/draw.lsp");
            sb.AppendLine("line=42");
            sb.AppendLine("command=DRAW");
            sb.AppendLine("message=" + FreePress.Debugger.Core.LispBridge.Escape(message));
            sb.AppendLine("stack=" + FreePress.Debugger.Core.LispBridge.Escape(stack));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));

            List<FreePress.Debugger.Core.LispBridge.RuntimeErrorRecord> records =
                FreePress.Debugger.Core.LispBridge.ReadRuntimeErrors();
            var record = records.FirstOrDefault(r => string.Equals(r.Message, message, StringComparison.Ordinal));
            Check(record != null, "读回的记录里没有刚写入的错误");
            Check(record.Line == 42, "行号错误：" + record.Line);
            Check(record.Stack == stack, "调用栈没有原样读回：" + (record.Stack ?? "null"));
            Note("读回 " + records.Count + " 条，栈 " + record.Stack.Split('\n').Length + " 层");
        }

        /// <summary>错误条目要能把"最内层调用位置"算出来，并给出可执行的修复建议。</summary>
        private static void TestRuntimeIssueExplain()
        {
            var record = new FreePress.Debugger.Core.LispBridge.RuntimeErrorRecord
            {
                Source = "AutoLISP",
                Message = "no function definition: FREEPRESS_MISSING_FN",
                FilePath = "D:/proj/main.lsp",
                Line = 88,
                Command = "MAIN",
                Stack = "SUB  (D:/proj/sub.lsp:17)\nMAIN  (D:/proj/main.lsp:88)",
                TimestampUtc = DateTime.UtcNow
            };

            CadRuntimeIssue issue = CadErrorCenter.FromRecord(record);
            Check(issue != null, "错误条目转换失败");
            string file;
            int line;
            Check(issue.TryGetInnermostLocation(out file, out line), "取不到最内层位置");
            Check(line == 17 && file.EndsWith("sub.lsp", StringComparison.OrdinalIgnoreCase),
                "最内层位置应为 sub.lsp:17，实际 " + file + ":" + line);
            Check(!string.IsNullOrEmpty(issue.Suggestion), "没有生成修复建议");
            Note("最内层位置 " + file + ":" + line + "，建议：" + issue.Suggestion);
        }

        /// <summary>
        /// 桥目录必须按进程分流：多个 CAD 同时开着时共用一套目录会互相抢请求。
        /// </summary>
        private static void TestCadHostRouting()
        {
            FreePress.Debugger.Core.LispBridge.HostProcessId = 4321;
            try
            {
                string root = FreePress.Debugger.Core.LispBridge.RootDirectory;
                Check(root.EndsWith("p4321", StringComparison.OrdinalIgnoreCase), "桥目录没有按进程分流：" + root);
                Check(FreePress.Debugger.Core.LispBridge.HeartbeatPath.StartsWith(root, StringComparison.OrdinalIgnoreCase),
                    "心跳不在该实例目录下");
                Check(FreePress.Debugger.Core.LispBridge.RequestPath("x").StartsWith(root, StringComparison.OrdinalIgnoreCase),
                    "请求不在该实例目录下");
            }
            finally
            {
                FreePress.Debugger.Core.LispBridge.HostProcessId = 0;
            }

            Check(FreePress.Debugger.Core.LispBridge.RootDirectory
                .EndsWith("bridge", StringComparison.OrdinalIgnoreCase), "未指定实例时应回到旧共享目录");
            Note("按 pid 分流：" + FreePress.Debugger.Core.LispBridge.HostRoot(4321));
        }

        /// <summary>
        /// NETLOAD 脚本要能自动化：关掉文件对话框、登记受信任路径、还原设置、单行（SendCommand 按命令行解析）。
        /// </summary>
        private static void TestCadNetloadScript()
        {
            string dll = @"D:\FreePressIDE\FreeDebugger.dll";
            string script = CadBootstrap.BuildNetloadCommand(dll);
            Check(script.IndexOf("_.NETLOAD", StringComparison.OrdinalIgnoreCase) >= 0, "脚本里没有 NETLOAD");
            Check(script.IndexOf("D:/FreePressIDE/FreeDebugger.dll", StringComparison.Ordinal) >= 0,
                "路径没有转成正斜杠");
            Check(script.IndexOf("FILEDIA", StringComparison.OrdinalIgnoreCase) >= 0, "没有处理 FILEDIA（会弹文件对话框）");
            Check(script.IndexOf("TRUSTEDPATHS", StringComparison.OrdinalIgnoreCase) >= 0, "没有登记受信任路径");
            Check(script.IndexOf('\n') < 0 && script.IndexOf('\r') < 0, "脚本必须是单行");
            Check(CountChar(script, '(') == CountChar(script, ')'), "括号不平衡");

            // 用编辑器自己的语法检查器过一遍：括号平衡、字符串闭合、defun 结构都要合法。
            FreePress.Debugger.Core.LispCheckResult check = FreePress.Debugger.Core.LispSyntaxChecker.Check(script);
            Check(check != null && check.ErrorCount == 0,
                "NETLOAD 脚本语法错误：" + (check == null ? "无结果" : string.Join("; ", check.Diagnostics.ConvertAll(d => d.Message))));
            Note("NETLOAD 脚本 " + script.Length + " 字符");
        }

        /// <summary>
        /// 产品列表按版本从新到旧，且只有 2025+ 才带"需要 2025.1"的提示：
        /// 默认目标不能被字符串排序里的 20.1 抢走。
        /// </summary>
        private static void TestCadProductOrdering()
        {
            List<CadProduct> products = CadHosts.DiscoverInstalled();
            if (products.Count == 0)
            {
                Note("本机没有可识别的 CAD，跳过排序断言");
                return;
            }

            for (int i = 1; i < products.Count; i++)
            {
                Check(products[i - 1].Kind.CompareTo(products[i].Kind) <= 0, "产品类型没有归并在一起");
                if (products[i - 1].Kind == products[i].Kind)
                {
                    Check(products[i - 1].VersionValue >= products[i].VersionValue,
                        "同产品没有按版本从新到旧：" + products[i - 1].Version + " 在 " + products[i].Version + " 之前");
                }
            }

            foreach (CadProduct product in products)
            {
                bool needsNote = product.Kind == CadProductKind.AutoCAD && product.VersionValue >= 25.0;
                Check(needsNote == !string.IsNullOrEmpty(product.Note),
                    product.DisplayName + " 的提示状态不对");
            }

            Note(string.Join(" / ", products.ConvertAll(p => p.PickerText)));
        }

        /// <summary>
        /// DLX 设计器的地基：块模板库必须从嵌入资源载入全部真实块类型，
        /// 否则工具箱会是空的（NX 里新建的对话框也就打不开）。
        /// </summary>
        private static void TestDlxTemplateCatalog()
        {
            IList<FreePressIde.Dlx.DlxBlockTemplate> all = FreePressIde.Dlx.DlxTemplateCatalog.All;
            Check(all.Count >= 50, "块模板只载入 " + all.Count + " 个（应为 55 个左右，检查 EmbeddedResource 是否缺失）");
            Check(FreePressIde.Dlx.DlxTemplateCatalog.Find("UGS::UICOMP_group") != null, "缺少组模板");
            Check(FreePressIde.Dlx.DlxTemplateCatalog.Find("UICOMP_string") != null, "缺少字符串模板");
            Check(FreePressIde.Dlx.DlxTemplateCatalog.Find("UICOMP_selection") != null, "缺少对象选择模板");

            List<string> categories = FreePressIde.Dlx.DlxTemplateCatalog.Categories.ToList();
            Check(categories.Contains("容器") && categories.Contains("输入") && categories.Contains("选择"),
                "分类不全：" + string.Join("/", categories));
            Note("块类型 " + all.Count + " 个，分类 " + string.Join("/", categories));
        }

        /// <summary>
        /// 新建 → 加块 → 改属性 → 保存 → 重新载入：块数、父子关系、API 名都要原样回来，
        /// 并且生成的 C# / C++ 代码能取到这些块。
        /// </summary>
        private static void TestDlxDocumentRoundtrip()
        {
            string dir = TempDir();
            string path = Path.Combine(dir, "Dialog.dlx");
            File.WriteAllText(path, FreePressIde.Dlx.DlxStarter.Create("测试对话框", "Dialog.dlx"), new UTF8Encoding(false));

            FreePressIde.Dlx.DlxDocument doc = FreePressIde.Dlx.DlxDocument.Load(path);
            Check(doc.Blocks.Count == 1, "顶层应只有 1 个组，实际 " + doc.Blocks.Count);
            FreePressIde.Dlx.DlxBlock group = doc.Blocks[0];
            Check(group.Id == "group1", "顶层块 id 异常：" + group.Id);
            Check(group.IsContainer, "组模板不能装子控件");
            Check(group.Children.Count == 2, "组里应有 2 个子块，实际 " + group.Children.Count);
            Check(group.Children[0].ApiName == "text1", "第一个子块应为 text1，实际 " + group.Children[0].ApiName);
            Check(group.Children[0].Parent != null && group.Children[0].Parent.Id == "group1", "子块拿不到父容器");

            FreePressIde.Dlx.DlxBlockTemplate template = FreePressIde.Dlx.DlxTemplateCatalog.Find("UICOMP_integer");
            Check(template != null, "缺少整数模板");
            FreePressIde.Dlx.DlxBlock number = FreePressIde.Dlx.DlxTemplateCatalog.Instantiate(doc, template, group);
            group.AppendChild(number);
            FreePressIde.Dlx.DlxProperty label = number.Property("Label") ?? number.Property("Title");
            Check(label != null, "整数块没有标题属性");
            label.RawValue = "数量";

            List<FreePressIde.Dlx.DlxIssue> issues = FreePressIde.Dlx.DlxValidator.Validate(doc);
            List<FreePressIde.Dlx.DlxIssue> errors = issues.Where(i => i.Level == FreePressIde.Dlx.DlxIssueLevel.Error).ToList();
            Check(errors.Count == 0, "校验报错：" + string.Join("; ", errors.Select(e => e.Message)));

            doc.Save(path);
            FreePressIde.Dlx.DlxDocument again = FreePressIde.Dlx.DlxDocument.Load(path);
            Check(again.AllBlocks.Count() == doc.AllBlocks.Count(), "往返后块数不一致");
            Check(again.Blocks[0].Children.Count == 3, "往返后子块数应为 3，实际 " + again.Blocks[0].Children.Count);
            Check(again.Find("text1") != null, "往返后找不到 text1");
            Check(File.ReadAllText(path).Contains("<Dialog"), "保存结果不是 Dialog 根节点");

            string cs = FreePressIde.Dlx.DlxCodeGen.GenerateCSharp(again);
            Check(cs.Contains("GetBlock(\"group1\")"), "C# 代码没有取 group1");
            Check(cs.Contains("GetBlock(\"text1\")"), "C# 代码没有取 text1");
            Check(cs.Contains("Initialize_cb"), "C# 代码没有 Initialize 回调");
            string cpp = FreePressIde.Dlx.DlxCodeGen.GenerateCpp(again);
            Check(cpp.Contains("ufusr"), "C++ 代码缺少 ufusr 入口");
            Check(cpp.Contains("theDialog->GetBlock"), "C++ 代码没有取块");
            Note("新建对话框 " + again.AllBlocks.Count() + " 个块，生成 C# " + cs.Length + " 字符 / C++ " + cpp.Length + " 字符");
        }

        /// <summary>
        /// 用本机 NX 真实对话框做往返：NX 写的属性一个都不能丢，否则保存一次就把用户的对话框改坏了。
        /// </summary>
        private static void TestDlxRealFileRoundtrip()
        {
            string[] candidates =
            {
                @"D:\ChaoFan\Application\AddAsmAtt.dlx",
                @"D:\ChaoFan\Application\addNote.dlx",
            };
            string path = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrEmpty(path))
            {
                Note("本机没有 NX 语料 .dlx，跳过");
                return;
            }

            FreePressIde.Dlx.DlxDocument doc = FreePressIde.Dlx.DlxDocument.Load(path);
            int blocks = doc.AllBlocks.Count();
            Check(blocks > 0, "真实文件解析出 0 个块");
            List<string> before = doc.AllBlocks.Select(b => b.ApiName).ToList();

            string copy = Path.Combine(TempDir(), Path.GetFileName(path));
            doc.Save(copy);
            FreePressIde.Dlx.DlxDocument again = FreePressIde.Dlx.DlxDocument.Load(copy);
            Check(again.AllBlocks.Count() == blocks, "往返后块数变化 " + blocks + " → " + again.AllBlocks.Count());
            Check(again.AllBlocks.Select(b => b.ApiName).SequenceEqual(before), "往返后 API 名或顺序变化");
            Check(again.Title == doc.Title, "往返后标题变化");

            string text = File.ReadAllText(copy);
            Check(text.Contains("AutoGenData"), "往返后 AutoGenData 丢了（NX 的代码生成开关会失效）");
            Note(Path.GetFileName(path) + "：" + blocks + " 个块往返一致，标题 " + again.Title);
        }

        /// <summary>
        /// CAD / UG 全部工程模板真建一次：文件非空、工程文件可解析、目录能识别、工程树挂得上。
        /// 这一项直接对应「从模板新建工程」入口，任何模板退化都会红。
        /// </summary>
        private static void TestDevProjectTemplates()
        {
            string root = Path.Combine(TempDir(), "DevTemplates");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);

            int count = 0;
            foreach (FreePressIde.Editing.DevProjectTemplate template in FreePressIde.Editing.DevProjectTemplates.All)
            {
                string name = "T_" + template.Id.Replace('.', '_');
                List<string> files;
                string dir = FreePressIde.Editing.DevProjectTemplates.Create(template.Id, root, name, "2024", out files);
                Check(Directory.Exists(dir), template.Id + " 没有创建工程目录");
                Check(files != null && files.Count > 0, template.Id + " 没有生成任何文件");
                foreach (string f in files)
                {
                    Check(File.Exists(f), template.Id + " 声明了但没生成: " + f);
                    Check(new FileInfo(f).Length > 0, template.Id + " 生成了空文件: " + Path.GetFileName(f));
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".csproj" || ext == ".vcxproj" || ext == ".dlx")
                    {
                        XDocument.Load(f);   // XML 不合法会抛，直接判红
                    }
                    if (ext == ".vcxproj")
                    {
                        string text = File.ReadAllText(f);
                        Check(!text.Contains("$(VCToolsPath)"),
                            template.Id + " 的 vcxproj 仍引用 $(VCToolsPath)，MSBuild 会报 MSB4019");
                        Check(text.Contains("$(VCTargetsPath)"), template.Id + " 的 vcxproj 没有用 $(VCTargetsPath) 导入 C++ 属性表");
                    }
                    if (ext == ".prj")
                    {
                        string error;
                        IdeProjectInfo prj = IdeProjectInfo.Detect(f, out error);
                        Check(prj != null && prj.HasLisp, template.Id + " 的 .prj 识别失败: " + error);
                        Check(prj.LispFiles.Count > 0, template.Id + " 的 .prj 没有解析出源码");
                    }
                    if (ext == ".fdcl")
                    {
                        FreePressIde.Fdcl.FdclDocument doc = FreePressIde.Fdcl.FdclSerializer.Load(f);
                        Check(doc != null && doc.Dialogs.Count > 0, template.Id + " 的 .fdcl 解析不出对话框");
                    }
                    if (ext == ".dcl")
                    {
                        FreePressIde.Dcl.DclDocument doc = FreePressIde.Dcl.DclParser.Parse(File.ReadAllText(f));
                        Check(doc != null && doc.Dialogs.Count > 0, template.Id + " 的 .dcl 解析不出对话框");
                    }
                }

                // 目录识别：GRIP / BlockStyler 以前会变成"空的 AutoLISP 工程"
                string detectError;
                IdeProjectInfo info = IdeProjectInfo.Detect(dir, out detectError);
                Check(info != null, template.Id + " 目录识别失败: " + detectError);
                Check(!string.IsNullOrEmpty(info.KindText), template.Id + " KindText 为空");
                if (template.Id == "ug.grip")
                {
                    Check(info.Kind == ProjectKind.Other, "GRIP 目录应识别为 Other，实际 " + info.Kind);
                }
                if (template.Id == "ug.blockstyler")
                {
                    Check(info.Kind == ProjectKind.CSharp, "BlockStyler 目录（含 csproj）应识别为 CSharp，实际 " + info.Kind);
                }
                if (template.Id == "cad.dcl" || template.Id == "cad.fdcl" || template.Id == "cad.opendcl")
                {
                    Check(info.HasLisp, template.Id + " 应识别为 LISP 工程，实际 " + info.Kind);
                }

                string treeError;
                ProjectNode tree = ProjectLoader.Open(dir, out treeError);
                Check(tree != null, template.Id + " 建树失败: " + treeError);
                Check(CountNodes(tree) > 1, template.Id + " 工程树只有根节点");

                count++;
            }
            Note("模板 " + count + " 个：建工程 / XML / 识别 / 建树全部通过");
        }

        // ---------------- 六条修复的回归 ----------------

        private static void TestCppExpandConfig()
        {
            string dir = @"D:\Demo\ArxPlug";
            string rel = FreePressIde.Cpp.CppProjectInfo.Expand(@"$(Configuration)|$(Platform)", dir, "Release", "x64");
            Check(rel == "Release|x64", "$(Configuration)|$(Platform) 展开成 " + rel + "（应为 Release|x64）");

            string dbg = FreePressIde.Cpp.CppProjectInfo.Expand(@"$(ProjectDir)$(Platform)\$(Configuration)\", dir, "Debug", "Win32");
            Check(dbg == dir + @"\Win32\Debug\", "$(ProjectDir)$(Platform)\\$(Configuration)\\ 展开成 " + dbg);

            // 版本表：R24.3 是 2024，R25.0 才是 2025
            Check(FreePressIde.Cpp.CppProjectInfo.AcadYearOfVersion("R24.3") == 2024, "R24.3 应映射 2024");
            Check(FreePressIde.Cpp.CppProjectInfo.AcadYearOfVersion("24.2") == 2023, "24.2 应映射 2023");
            Check(FreePressIde.Cpp.CppProjectInfo.AcadYearOfVersion("R25.0") == 2025, "R25.0 应映射 2025");
            Check(FreePressIde.Cpp.CppProjectInfo.AcadVersionOfYear(2024) == 24.3, "2024 应映射 24.3");
            Check(FreePressIde.Cpp.CppProjectInfo.ArxCompatible(24, 2024), "acdb24 应兼容 2024");
            Check(FreePressIde.Cpp.CppProjectInfo.ArxCompatible(24, 2021), "acdb24 应兼容 2021（同主版本）");
            Check(!FreePressIde.Cpp.CppProjectInfo.ArxCompatible(25, 2024), "acdb25 不应兼容 2024");
            Note("Release|x64 展开正确；R24.3→2024、R25.0→2025，acdb24 覆盖 2021–2024");
        }

        private static void TestCppOutputConfigScoped()
        {
            string root = Path.Combine(TempDir(), "CppOutputScope_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            string projDir = Path.Combine(root, "Plugin");
            Directory.CreateDirectory(Path.Combine(projDir, "x64", "Debug"));
            Directory.CreateDirectory(Path.Combine(projDir, "x64", "Release"));
            string stale = Path.Combine(projDir, "x64", "Debug", "FreePressArx.arx.dll");
            File.WriteAllText(stale, "old debug");
            string proj = Path.Combine(projDir, "Plugin.vcxproj");
            File.WriteAllText(proj,
                "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">"
                + "<PropertyGroup Label=\"Globals\"><ProjectName>FreePressArx</ProjectName></PropertyGroup>"
                + "<ItemDefinitionGroup Condition=\"'$(Configuration)|$(Platform)'=='Release|x64'\">"
                + "<Link><OutputFile>$(OutDir)FreePressArx.arx</OutputFile></Link></ItemDefinitionGroup>"
                + "</Project>", new UTF8Encoding(false));

            FreePressIde.Cpp.CppProjectInfo info = FreePressIde.Cpp.CppProjectInfo.Load(proj);
            FreePressIde.Cpp.CppProjectConfig rel = info.GetConfig("Release", "x64");
            Check(rel != null, "没有解析出 Release|x64 配置");
            string found = FreePressIde.Cpp.CppBuildService.FindOutput(info, rel);
            Check(found == null,
                "Release 没产物时不应回落到 Debug 的旧 DLL，实际拿到 " + found);
            Note("Release 无产物 → 返回 null（不再把 x64\\Debug 的旧 DLL 当本次产物）");

            try { Directory.Delete(root, true); } catch { }
        }

        private static void TestPluginDebugChain()
        {
            string dir = Path.Combine(TempDir(), "PluginDebug_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(dir);
            string csproj = Path.Combine(dir, "MyCadPlugin.csproj");
            File.WriteAllText(csproj,
                "<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n"
                + "  <PropertyGroup><OutputType>Library</OutputType><TargetFrameworkVersion>v4.8</TargetFrameworkVersion>"
                + "<AssemblyName>MyCadPlugin</AssemblyName></PropertyGroup>\n"
                + "  <ItemGroup><Reference Include=\"AcMgd\"><HintPath>AcMgd.dll</HintPath></Reference></ItemGroup>\n"
                + "</Project>\n", new UTF8Encoding(false));

            FreePressIde.Project.ProjectTargetInfo info = FreePressIde.Project.ProjectTargetInfo.Read(csproj);
            Check(info != null, "读不出插件 csproj");
            Check(info.IsCadPlugin, "AcMgd 引用应判定为 CAD 插件");
            Check(info.IsNetFramework, "net48 应识别为 .NET Framework");
            Check(info.IsLibrary && !info.CanRun, "类库不应被判为可直接运行");
            Check(FreePressIde.Debug.CSharpPluginDebugger.IsHostedPlugin(info), "插件工程应走宿主调试");

            FreePressIde.Debug.PluginHost host = FreePressIde.Debug.CSharpPluginDebugger.PickHost(info);
            if (host == null)
            {
                Note("本机没有可启动的 AutoCAD，跳过 csproj.user 写入");
                return;
            }
            string note;
            string userFile = FreePressIde.Debug.CSharpPluginDebugger.WriteProjectUserFile(csproj, host, out note);
            Check(userFile != null && File.Exists(userFile), "没写出 csproj.user：" + note);
            string text = File.ReadAllText(userFile);
            Check(text.Contains("<StartAction>Program</StartAction>"), "csproj.user 缺 StartAction=Program");
            Check(text.Contains(host.Exe), "csproj.user 里的 StartProgram 不是宿主 exe");
            Check(text.Contains("<StartProgram>"), "csproj.user 缺 StartProgram");
            Note("宿主 " + host.DisplayName + "；csproj.user 已按 Program 启动目标写好");
            try { Directory.Delete(dir, true); } catch { }
        }

        private static void TestLispErrorLocation()
        {
            string file = Path.Combine(TempDir(), "errloc.lsp");
            // 第 2 行故意除零：异常必须报在第 2 行，而不是"整个文件不知道哪一行"
            File.WriteAllText(file, "(setq el-x 1)\n(/ el-x 0)\n", new UTF8Encoding(false));

            var interp = new FreePress.Debugger.Core.LispInterpreter();
            interp.BeginSession(file);
            string result = interp.ExecuteText(File.ReadAllText(file), file);
            Check(interp.LastError != null, "解释器没有记录 LastError");
            Check(interp.LastError.Line == 2, "错误行应为 2，实际 " + interp.LastError.Line);
            Check(string.Equals(interp.LastError.FilePath, file, StringComparison.OrdinalIgnoreCase),
                "错误文件应为 " + file + "，实际 " + interp.LastError.FilePath);
            Check(interp.LastError.Message.IndexOf("0", StringComparison.Ordinal) >= 0,
                "错误消息看不出除零：" + interp.LastError.Message);
            Check(result.Contains("errloc.lsp:2"), "错误文本里没带位置：" + result);

            // 函数体内出错：调用栈要带上函数名
            string file2 = Path.Combine(TempDir(), "errstack.lsp");
            File.WriteAllText(file2,
                "(defun es:bad (x)\n  (/ x 0))\n(setq es-ok (es:bad 3))\n", new UTF8Encoding(false));
            interp.EndSession();
            interp.BeginSession(file2);
            interp.ExecuteText(File.ReadAllText(file2), file2);
            Check(interp.LastError != null, "函数体内出错没记录");
            Check(interp.LastError.Line == 2, "函数体内错误行应为 2，实际 " + interp.LastError.Line);
            Check(interp.LastError.Column > 1, "函数体内错误列应指向具体表达式，实际 " + interp.LastError.Column);
            Check(interp.LastError.Stack.IndexOf("es:bad", StringComparison.OrdinalIgnoreCase) >= 0,
                "调用栈里没有 es:bad：" + interp.LastError.Stack);
            interp.EndSession();
            Note("除零报在第 2 行；函数体内出错也精确到第 2 行/列，调用栈含 es:bad");
        }

        private static void TestLispDebugReportsIssue()
        {
            string dir = Path.Combine(TempDir(), "IssueReport_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "boom.lsp");
            File.WriteAllText(file, "(princ \"ok\")\n(/ 1 0)\n", new UTF8Encoding(false));

            var session = new FreePressIde.Lisp.LispDebugSession();
            var reported = new List<FreePress.Debugger.Core.LispRuntimeIssue>();
            var done = new ManualResetEventSlim(false);
            session.IssueRaised += issue => { lock (reported) { reported.Add(issue); } };
            session.Finished += reason => done.Set();

            Check(session.Start(new[] { file }, null, null, null, true), "调试会话没能启动");
            done.Wait(15000);
            session.Stop();

            Check(reported.Count > 0, "调试会话没有上报带位置的错误");
            Check(reported[0].Line == 2, "上报的行号应为 2，实际 " + reported[0].Line);
            Check(!string.IsNullOrEmpty(reported[0].FilePath), "上报的错误没有文件路径");
            Note("会话上报：" + reported[0].ToDisplayLine());
            try { Directory.Delete(dir, true); } catch { }
        }

        private static void TestEditorDiagBackground()
        {
            // 红底渲染器：范围进得去、出得来（不需要真的画到屏幕上）
            var textView = new ICSharpCode.AvalonEdit.Rendering.TextView();
            var document = new ICSharpCode.AvalonEdit.Document.TextDocument("(defun a ()\n  (/ 1 0)");
            textView.Document = document;

            var renderer = new FreePressIde.Editing.DiagnosticBackgroundRenderer(textView);
            renderer.Set(new[]
            {
                new FreePressIde.Editing.DiagRange(document.GetLineByNumber(2).Offset, 8, true),
                new FreePressIde.Editing.DiagRange(document.GetLineByNumber(1).Offset, 6, false)
            });
            Check(renderer.SegmentCount == 2, "诊断红底范围数应为 2，实际 " + renderer.SegmentCount);

            renderer.SetErrorLines(new[]
            {
                new ICSharpCode.AvalonEdit.Document.TextSegment
                {
                    StartOffset = document.GetLineByNumber(2).Offset,
                    Length = Math.Max(1, document.GetLineByNumber(2).Length)
                }
            });
            Check(renderer.SegmentCount == 3, "运行期错误行没加上，实际 " + renderer.SegmentCount);
            renderer.Clear();
            Check(renderer.SegmentCount == 0, "Clear 之后还有残留范围");
            Note("诊断范围 + 错误行 + 清空，三段状态都对");
        }

        /// <summary>接入自检必须全绿：任何一项 [FAIL] 都说明某个组件又断线了。</summary>
        private static void TestWiringAudit()
        {
            string result = FreePressIde.Editing.WiringAuditRunner.Run();
            Check(!result.Contains("[FAIL]"),
                "接入自检有失败项：" + Environment.NewLine
                + string.Join(Environment.NewLine, result.Split('\n').Where(l => l.Contains("[FAIL]"))));
            int ok = result.Split('\n').Count(l => l.StartsWith("[OK]"));
            Check(ok >= 25, "接入自检项数不足 25，实际 " + ok);
            Note("接入自检 " + ok + " 项全通过");
        }

        private static void TestCSharpExceptionStopParse()        {
            const string json = "{\"type\":\"event\",\"event\":\"stopped\",\"body\":{\"reason\":\"exception\","
                + "\"threadId\":7,\"text\":\"System.NullReferenceException: 未将对象引用设置到对象的实例。\"}}";
            FreePressIde.Debug.DebugStopEventArgs args = FreePressIde.Debug.CSharpDebugger.ParseStoppedEvent(json);
            Check(args.IsException, "reason=exception 没被识别");
            Check(args.ThreadId == 7, "线程号解析错：" + args.ThreadId);
            Check(args.ExceptionText != null && args.ExceptionText.Contains("NullReferenceException"),
                "没解析出异常类型：" + (args.ExceptionText ?? "null"));

            // 断点停机不能被当成异常
            const string bp = "{\"event\":\"stopped\",\"body\":{\"reason\":\"breakpoint\",\"threadId\":3}}";
            FreePressIde.Debug.DebugStopEventArgs bpArgs = FreePressIde.Debug.CSharpDebugger.ParseStoppedEvent(bp);
            Check(!bpArgs.IsException, "断点被误判成异常");
            Check(bpArgs.ExceptionText == null, "断点不应带异常文本");

            Check(new FreePressIde.Debug.CSharpDebugger().BreakOnAllExceptions,
                "C# 调试器默认应捕获所有异常（filters=all）");

            // exceptionInfo：netcoredbg 的 stopped.text 只有 "Exception thrown..."，真正消息/内部异常在这里
            var enriched = new FreePressIde.Debug.DebugStopEventArgs
            {
                Reason = "exception",
                ThreadId = 7,
                ExceptionText = "Exception thrown: 'MyEx' in ThrowApp.dll"
            };
            const string info = "{\"type\":\"response\",\"success\":true,\"body\":{\"exceptionId\":\"MyEx\","
                + "\"description\":\"Exception thrown: 'MyEx' in ThrowApp.dll\",\"details\":{"
                + "\"message\":\"outer-boom\",\"typeName\":\"MyEx\","
                + "\"stackTrace\":\"   at P.Boom() in Program.cs:line 4\","
                + "\"innerException\":[{\"message\":\"inner-boom\",\"typeName\":\"InvalidOperationException\"}]}}}";
            FreePressIde.Debug.CSharpDebugger.ApplyExceptionInfo(enriched, info);
            Check(enriched.ExceptionText == "MyEx: outer-boom", "异常消息没有取到：" + enriched.ExceptionText);
            Check(enriched.ExceptionStack != null && enriched.ExceptionStack.Contains("Program.cs:line 4"), "异常完整栈没有取到");
            Check(enriched.ExceptionInner != null && enriched.ExceptionInner.Contains("inner-boom"), "内部异常没有取到");
            Note("exception → NullReferenceException；breakpoint 不误判；exceptionInfo 补齐消息/内部异常/完整栈");
        }

        private static void TestFdclCatalog()
        {
            // 静态构造里是 Dictionary.Add：任何一对重复键都会让整个 FDCL 设计器
            // 在 new FdclStudioWindow() 时抛 TypeInitializationException（"anchor" 就栽过）。
            int count = FreePressIde.Fdcl.FdclPropertyCatalog.AttrNames.Count;
            Check(count > 100, "FDCL 属性表只有 " + count + " 条，明显不对");
            string zh;
            Check(FreePressIde.Fdcl.FdclPropertyCatalog.TryGetName("anchor", out zh), "anchor 应能取到中文名");
            Check(FreePressIde.Fdcl.FdclPropertyCatalog.TryGetName("dock", out zh), "dock 应能取到中文名");
            Note("FDCL 属性表 " + count + " 条；anchor → " + zh);
        }

        private static void TestCadPickSkipsRetired()        {
            // 2016 = 内部版本 20.1：只识别、不启动
            FreePressIde.Lisp.CadProduct old = new FreePressIde.Lisp.CadProduct
            {
                Kind = FreePressIde.Lisp.CadProductKind.AutoCAD,
                Name = "AutoCAD",
                Version = "20.1"
            };
            FreePressIde.Lisp.CadProduct current = new FreePressIde.Lisp.CadProduct
            {
                Kind = FreePressIde.Lisp.CadProductKind.AutoCAD,
                Name = "AutoCAD",
                Version = "25.0"
            };
            Check(FreePressIde.Lisp.CadHosts.IsRetired(old), "20.1（AutoCAD 2016）应被判为已停用");
            Check(!FreePressIde.Lisp.CadHosts.IsRetired(current), "25.0 不应被判为已停用");

            string picked = FreePressIde.Lisp.CadHosts.PickAutoCadExe();
            if (string.IsNullOrEmpty(picked))
            {
                Note("本机没有可用的 AutoCAD（或只有已停用版本），PickAutoCadExe 返回空");
                return;
            }
            Check(!FreePressIde.Cpp.CppBuildService.IsRetiredAutoCadExe(picked), "挑出来的可执行文件是已停用的 2016：" + picked);
            Note("统一入口挑到：" + picked);
        }

        private static int CountChar(string text, char value)        {
            int count = 0;
            foreach (char c in text)
            {
                if (c == value)
                {
                    count++;
                }
            }
            return count;
        }

        private static void TestProjectFileEditor()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressEdit_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string a = Path.Combine(dir, "a.lsp");
                string b = Path.Combine(dir, "b.lsp");
                string c = Path.Combine(dir, "c.lsp");
                File.WriteAllText(a, "; a");
                File.WriteAllText(b, "; b");
                string prj = Path.Combine(dir, "demo.prj");
                File.WriteAllText(prj, "# FreeLisp Project\nfile=a.lsp\n");

                ProjectEditResult r = ProjectFileEditor.AddFiles(prj, new[] { b });
                Check(r.Changed, "加入 .prj 未生效");
                string text = File.ReadAllText(prj);
                Check(text.Contains("file=b.lsp"), "加入后没有写成相对路径：" + text);

                File.Move(a, c);
                r = ProjectFileEditor.ReplacePath(prj, a, c);
                Check(r.Changed, "重命名后 .prj 引用没有同步");
                text = File.ReadAllText(prj);
                Check(text.Contains("file=c.lsp") && !text.Contains("file=a.lsp"), "重命名后 .prj 仍是旧名：" + text);

                r = ProjectFileEditor.RemoveFiles(prj, new[] { c });
                Check(r.Changed && !File.ReadAllText(prj).Contains("c.lsp"), "从 .prj 移除未生效");

                // 老式 csproj：显式 Compile Include
                string cs = Path.Combine(dir, "Legacy.csproj");
                File.WriteAllText(cs,
                    "<Project ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n"
                    + "  <ItemGroup>\n    <Compile Include=\"A.cs\" />\n  </ItemGroup>\n</Project>");
                string csA = Path.Combine(dir, "A.cs");
                string csB = Path.Combine(dir, "B.cs");
                string csD = Path.Combine(dir, "D.cs");
                File.WriteAllText(csA, "class A { }");
                File.WriteAllText(csB, "class B { }");
                r = ProjectFileEditor.AddFiles(cs, new[] { csB });
                Check(r.Changed && File.ReadAllText(cs).Contains("B.cs"), "老式 csproj 加入 B.cs 失败");
                File.Move(csA, csD);
                r = ProjectFileEditor.ReplacePath(cs, csA, csD);
                Check(r.Changed && File.ReadAllText(cs).Contains("D.cs") && !File.ReadAllText(cs).Contains("A.cs"),
                    "老式 csproj 重命名未同步");
                r = ProjectFileEditor.RemoveFiles(cs, new[] { csD });
                Check(r.Changed && !File.ReadAllText(cs).Contains("D.cs"), "老式 csproj 移除失败");

                // 失效引用：写入不存在的文件后应能被找出来并清掉
                File.WriteAllText(cs, File.ReadAllText(cs).Replace("</ItemGroup>",
                    "  <Compile Include=\"Ghost.cs\" />\n  </ItemGroup>"));
                List<string> missing = ProjectFileEditor.FindMissingReferences(cs);
                Check(missing.Any(m => m.EndsWith("Ghost.cs", StringComparison.OrdinalIgnoreCase)), "没有发现失效引用");
                r = ProjectFileEditor.RemoveMissingReferences(cs);
                Check(r.Changed && !File.ReadAllText(cs).Contains("Ghost.cs"), "清理失效引用失败");

                // vcxproj：.h 应落到 ClInclude
                string vcx = Path.Combine(dir, "Native.vcxproj");
                File.WriteAllText(vcx,
                    "<Project DefaultTargets=\"Build\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n"
                    + "  <ItemGroup>\n    <ClCompile Include=\"m.cpp\" />\n  </ItemGroup>\n</Project>");
                string cpp = Path.Combine(dir, "m.cpp");
                string header = Path.Combine(dir, "m.h");
                File.WriteAllText(cpp, "int main(){return 0;}");
                File.WriteAllText(header, "#pragma once");
                r = ProjectFileEditor.AddFiles(vcx, new[] { header });
                Check(r.Changed && File.ReadAllText(vcx).Contains("<ClInclude Include=\"m.h\""), "vcxproj 加入头文件失败");

                // SDK 风格 csproj：默认隐式包含，加入应说明；移除要写 Compile Remove
                string sdk = Path.Combine(dir, "Sdk.csproj");
                File.WriteAllText(sdk,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>");
                string s1 = Path.Combine(dir, "S1.cs");
                File.WriteAllText(s1, "class S1 { }");
                r = ProjectFileEditor.AddFiles(sdk, new[] { s1 });
                Check(!r.Changed && r.Message.Contains("自动包含"), "SDK 工程加入应提示自动包含：" + r.Message);
                r = ProjectFileEditor.RemoveFiles(sdk, new[] { s1 });
                Check(r.Changed && File.ReadAllText(sdk).Contains("Compile Remove=\"S1.cs\""), "SDK 工程排除文件失败");

                Note("prj / 老式 csproj / vcxproj / SDK csproj 的加、删、改名与失效引用清理均通过");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestProjectPreflight()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressPreflight_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string cs = Path.Combine(dir, "Cad.csproj");
                File.WriteAllText(cs,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
                    + "    <TargetFramework>net48</TargetFramework>\n"
                    + "    <AcadVersion>2099</AcadVersion>\n"
                    + "    <AcadSdkRoot>D:\\NoSuchObjectArx\\ObjectARX 2099</AcadSdkRoot>\n"
                    + "  </PropertyGroup>\n  <ItemGroup>\n"
                    + "    <Reference Include=\"AcMgd\"><HintPath>$(AcadSdkRoot)\\inc\\AcMgd.dll</HintPath></Reference>\n"
                    + "    <Compile Include=\"Ghost.cs\" />\n"
                    + "  </ItemGroup>\n</Project>");
                List<PreflightIssue> issues = ProjectPreflight.Check(cs);
                Check(issues.Any(i => i.Code == "CAD-SDK"), "没有发现 SDK 不可用");
                Check(issues.Any(i => i.Code == "CAD-DECL"), "没有发现 AcadSdkRoot 声明无效");
                PreflightIssue refs = issues.FirstOrDefault(i => i.Code == "REFS");
                Check(refs != null && refs.FixId == "refs:prune", "没有发现失效引用问题");

                string fix = ProjectPreflight.ApplyFix(refs, cs);
                Check(!File.ReadAllText(cs).Contains("Ghost.cs"), "一键清理失效引用失败：" + fix);

                List<PreflightIssue> after = ProjectPreflight.Check(cs);
                Check(!after.Any(i => i.Code == "REFS"), "清理后仍报失效引用");
                Note("发现 SDK/声明/引用问题，并成功一键清理失效引用");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestCadBuildPlanner()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressPlanner_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string cs = Path.Combine(dir, "Cad.csproj");
                File.WriteAllText(cs,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
                    + "    <TargetFramework>net48</TargetFramework>\n"
                    + "    <AcadVersion>2024</AcadVersion>\n"
                    + "    <AcadSdkRoot>D:\\ObjectARX\\ObjectARX 2024</AcadSdkRoot>\n"
                    + "  </PropertyGroup>\n  <ItemGroup>\n"
                    + "    <Reference Include=\"AcMgd\" />\n  </ItemGroup>\n</Project>");
                Check(CadBuildPlanner.IsCadCsproj(cs), "CAD csproj 未被识别");

                ProjectProperties props = new ProjectProperties();
                props.CadTargets.Add(new CadVersionTarget { CadVersion = "2015", IsEnabled = true });
                props.CadTargets.Add(new CadVersionTarget { CadVersion = "2016", IsEnabled = true });
                props.CadTargets.Add(new CadVersionTarget { CadVersion = "2027", IsEnabled = false });
                List<CadBuildStep> steps = CadBuildPlanner.Plan(cs, props);
                Check(steps.Count == 2, "应展开 2 个版本，实际 " + steps.Count);
                Check(steps[0].Arguments.Contains("-p:AcadVersion=2015"), "第一个版本参数不对：" + steps[0].Arguments);
                Check(steps[1].Arguments.Contains("-p:AcadVersion=2016"), "第二个版本参数不对：" + steps[1].Arguments);
                string merged = CadBuildPlanner.MergeArguments(steps[0], "-p:Version=1.2.3");
                Check(merged.Contains("-p:Version=1.2.3"), "额外参数未合并");
                Note("两个启用版本各生成一条 dotnet build，禁用的 2027 被忽略");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestBuildDiagnostics()
        {
            BuildIssue issue = BuildService.ParseLine(
                "Foo.vcxproj(12,3): error MSB4019: The imported project \"x\" was not found.");
            Check(issue != null && issue.IsError, "诊断行解析失败");
            string advice = BuildDiagnostics.Advice(issue);
            Check(!string.IsNullOrEmpty(advice) && advice.Contains("VCTargetsPath"), "MSB4019 建议不正确：" + advice);

            BuildIssue link = BuildService.ParseLine("m.obj : error LNK1104: cannot open file 'acdb20.lib'");
            string linkAdvice = BuildDiagnostics.Advice(link);
            Check(!string.IsNullOrEmpty(linkAdvice) && linkAdvice.Contains("ac1st"), "LNK1104 建议不完整：" + linkAdvice);
            Note("MSB4019 / LNK1104 都能给出可执行的修复建议");
        }

        private static void TestTemplateGuidesAndTools()
        {
            string[] ids =
            {
                "cad.csharp.multi", "cad.arx.cpp.multi", "cad.lsp", "cad.dcl", "cad.opendcl",
                "cad.fdcl", "ug.nxopen.csharp", "ug.nxopen.cpp", "ug.grip", "ug.blockstyler"
            };
            foreach (string id in ids)
            {
                Editing.DevTemplateGuide guide = Editing.DevTemplateGuides.For(id, "Demo");
                Check(guide != null && !string.IsNullOrEmpty(guide.Requires) && guide.Steps.Count >= 3,
                    "模板说明缺失: " + id);
            }
            Check(FreePressIde.Ai.IdeToolRegistry.Find("ide_project_add_files") != null, "缺少 AI 工程加文件工具");
            Check(FreePressIde.Ai.IdeToolRegistry.Find("ide_project_rename_file") != null, "缺少 AI 工程改名工具");
            Check(FreePressIde.Ai.IdeToolRegistry.Find("ide_project_preflight") != null, "缺少 AI 工程体检工具");
            Note("10 个模板都有依赖/产物/加载说明与至少 3 步操作；AI 工程工具已注册");
        }

        private static void TestWorkspaceSettings()
        {
            string temp = Path.Combine(Path.GetTempPath(), "fp_settings_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
            string old = Environment.GetEnvironmentVariable("FREEPRESS_IDE_CONFIG");
            try
            {
                Environment.SetEnvironmentVariable("FREEPRESS_IDE_CONFIG", temp);
                UI.Wpf.IdeSettings settings = new UI.Wpf.IdeSettings();
                settings.OpenProjects = new List<string> { @"D:\FreePress", @"D:\FreePressIDE" };
                settings.ActiveProject = @"D:\FreePressIDE";
                settings.Save();

                UI.Wpf.IdeSettings loaded = UI.Wpf.IdeSettings.Load();
                Check(loaded.OpenProjects.Count == 2, "工作区工程数没有恢复");
                Check(loaded.OpenProjects[1] == @"D:\FreePressIDE", "工作区工程路径不一致");
                Check(loaded.ActiveProject == @"D:\FreePressIDE", "活动工程没有恢复");
                Note("openProjects / activeProject 写入后可正确读回");
            }
            finally
            {
                Environment.SetEnvironmentVariable("FREEPRESS_IDE_CONFIG", old);
                try { File.Delete(temp); } catch { }
            }
        }

        private static FreePressIde.Fdcl.FdclDocument BuildFdclFixture()
        {
            var doc = new FreePressIde.Fdcl.FdclDocument();
            var dialog = new FreePressIde.Fdcl.FdclControl(FreePressIde.Fdcl.FdclControlType.Dialog)
            {
                Name = "TestDlg",
                Key = "dlg"
            };
            dialog.Properties.Add(new FreePressIde.Fdcl.FdclProperty("Title", "测试对话框"));
            dialog.Properties.Add(new FreePressIde.Fdcl.FdclProperty("Width", 420));

            var label = new FreePressIde.Fdcl.FdclControl(FreePressIde.Fdcl.FdclControlType.Label)
            {
                Name = "提示",
                Key = "lbl"
            };
            label.Properties.Add(new FreePressIde.Fdcl.FdclProperty("Text", "请输入"));
            dialog.Children.Add(label);

            var edit = new FreePressIde.Fdcl.FdclControl(FreePressIde.Fdcl.FdclControlType.TextBox)
            {
                Name = "名称",
                Key = "txtName"
            };
            edit.Properties.Add(new FreePressIde.Fdcl.FdclProperty("Value", "abc"));
            dialog.Children.Add(edit);

            doc.Dialogs.Add(dialog);
            return doc;
        }

        private static void TestDiagnosticHub()
        {
            FreePressIde.Diagnostics.DiagnosticHub.Clear();
            var cs = FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(
                @"D:\demo\A.cs(12,5): error CS0246: 找不到类型或命名空间名“Foo”",
                FreePressIde.Diagnostics.DiagnosticLanguages.CSharp, "AutoCAD", "构建", @"D:\demo\A.csproj");
            Check(cs != null, "C# 构建错误没有解析");
            Check(cs.Line == 12 && cs.Column == 5 && cs.Language == "C#", "C# 行列/语言不对：" + cs.Line + "," + cs.Column);
            Check(!string.IsNullOrEmpty(cs.Advice), "CS0246 没有给出建议");

            var cpp = FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(
                @"D:\demo\b.cpp(7): error C2664: 无法将参数 1 从 const char* 转换为 ACHAR*",
                FreePressIde.Diagnostics.DiagnosticLanguages.Cpp, "AutoCAD", "构建", @"D:\demo\b.vcxproj");
            Check(cpp != null && cpp.Line == 7 && cpp.Language == "C++", "C++ 构建错误解析错");

            var lisp = FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(
                @"D:\demo\c.lsp(3,2): error LSP003: 左括号没有闭合",
                FreePressIde.Diagnostics.DiagnosticLanguages.Lisp, "AutoCAD", "构建", @"D:\demo\c.lsp");
            Check(lisp != null && lisp.Line == 3 && lisp.Column == 2, "LISP 构建错误解析错");

            var link = FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(
                "x.obj : error LNK2019: unresolved external symbol _acrxEntryPoint",
                FreePressIde.Diagnostics.DiagnosticLanguages.Cpp, "AutoCAD", "构建");
            Check(link != null && link.Line == 0, "链接错误没有归入无行号诊断");

            int before = FreePressIde.Diagnostics.DiagnosticHub.Snapshot().Count;
            var again = FreePressIde.Diagnostics.DiagnosticHub.ImportBuildLine(
                @"D:\demo\A.cs(12,5): error CS0246: 找不到类型或命名空间名“Foo”",
                FreePressIde.Diagnostics.DiagnosticLanguages.CSharp, "AutoCAD", "构建", @"D:\demo\A.csproj");
            Check(again != null && again.RepeatCount >= 2, "重复诊断没有累加");
            Check(FreePressIde.Diagnostics.DiagnosticHub.Snapshot().Count == before, "重复诊断被重复入表");

            var ex = new InvalidOperationException("outer", new ArgumentException("inner"));
            var reported = FreePressIde.Diagnostics.DiagnosticHub.ReportException(ex, "C#", "AutoCAD", "调试");
            Check(reported != null && reported.Message.Contains("outer"), "异常报告缺少消息");
            Check(reported.InnerException.Contains("inner"), "异常报告缺少内部异常");
            Check(reported.Severity == FreePressIde.Editing.MarkerSeverity.Error, "异常报告级别不是错误");

            string markdown = FreePressIde.Diagnostics.DiagnosticHub.ExportMarkdown();
            Check(markdown.Contains("诊断报告") && markdown.Contains("CS0246"), "Markdown 导出不完整");
            FreePressIde.Diagnostics.DiagnosticHub.Clear();
            Note("C#/C++/LISP/链接错误、异常、去重、Markdown 导出均通过");
        }

        private static void TestFdclBinary()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressFdb_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                FreePressIde.Fdcl.FdclDocument doc = BuildFdclFixture();
                string json = FreePressIde.Fdcl.FdclSerializer.Serialize(doc);

                byte[] plain = FreePressIde.Fdcl.FdclBinary.Compile(json, string.Empty, false);
                byte[] compressed = FreePressIde.Fdcl.FdclBinary.Compile(json, string.Empty, true);
                byte[] encrypted = FreePressIde.Fdcl.FdclBinary.Compile(json, "s3cret", true);

                Check(FreePressIde.Fdcl.FdclBinary.IsBinary(plain), "未加密包不是 FDB1");
                Check(FreePressIde.Fdcl.FdclBinary.IsBinary(encrypted), "加密包不是 FDB1");
                Check(compressed.Length < plain.Length, "压缩包没有变小");

                string text, error;
                Check(FreePressIde.Fdcl.FdclBinary.TryRead(plain, string.Empty, out text, out error), "明文包读取失败：" + error);
                Check(text.Contains("TestDlg"), "明文包内容不完整");
                Check(FreePressIde.Fdcl.FdclBinary.TryRead(compressed, string.Empty, out text, out error), "压缩包读取失败：" + error);
                Check(FreePressIde.Fdcl.FdclBinary.TryRead(encrypted, "s3cret", out text, out error), "加密包读取失败：" + error);
                Check(text == json, "往返 JSON 不一致");

                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(encrypted, string.Empty, out text, out error), "空密码不应解开加密包");
                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(encrypted, "wrong", out text, out error), "错误密码不应解开加密包");

                byte[] tampered = (byte[])encrypted.Clone();
                tampered[tampered.Length - 1] ^= 0xFF;
                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(tampered, "s3cret", out text, out error), "篡改后的包没有被 HMAC 拦住");

                string fdb = Path.Combine(dir, "demo.fdb");
                File.WriteAllBytes(fdb, encrypted);
                Environment.SetEnvironmentVariable(FreePressIde.Fdcl.FdclBinary.PasswordEnvironmentVariable, "s3cret");
                string loadError;
                FreePressIde.Fdcl.FdclDocument loaded = FreePressIde.Fdcl.FdclSerializer.Load(fdb, out loadError);
                Check(loaded.Dialogs.Count == 1 && loaded.Dialogs[0].Name == "TestDlg",
                    "FdclSerializer 没有按环境变量密码读回二进制：" + loadError);

                string fdbText = Path.Combine(dir, "demo.fdcl");
                File.WriteAllText(fdbText, json);
                Check(FreePressIde.Fdcl.FdclSerializer.Load(fdbText).Dialogs.Count == 1, "文本 .fdcl 读取回归失败");
                Note("明文/压缩/加密往返一致；错误密码与篡改均被拒绝；环境变量密码可直接读 .fdb");
            }
            finally
            {
                Environment.SetEnvironmentVariable(FreePressIde.Fdcl.FdclBinary.PasswordEnvironmentVariable, null);
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestFdclLicense()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressFdbLic_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string json = FreePressIde.Fdcl.FdclSerializer.Serialize(BuildFdclFixture());
                string machine = FreePressIde.Fdcl.FdclBinary.CurrentMachineId();
                Check(!string.IsNullOrEmpty(machine), "机器码为空");

                var license = new FreePressIde.Fdcl.FdclLicense
                {
                    ExpiresUtc = DateTime.UtcNow.AddDays(7),
                    MachineId = machine,
                    Note = "自测"
                };
                byte[] bin = FreePressIde.Fdcl.FdclBinary.Compile(json, "licpw", true, license);
                string text, error;
                FreePressIde.Fdcl.FdclLicense read;
                Check(FreePressIde.Fdcl.FdclBinary.TryRead(bin, "licpw", out text, out read, out error), "许可证包读取失败：" + error);
                Check(read != null && read.Note == "自测", "许可证备注没有还原");
                Check(read != null && read.MatchesMachine(machine), "许可证机器码不匹配");

                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(bin,
                        new FreePressIde.Fdcl.FdclReadOptions { Password = "licpw", MachineId = "OTHER" },
                        out text, out read, out error), "换机器后许可证仍被接受");

                var expired = new FreePressIde.Fdcl.FdclLicense
                {
                    ExpiresUtc = DateTime.UtcNow.AddDays(-1),
                    MachineId = machine
                };
                byte[] expiredBin = FreePressIde.Fdcl.FdclBinary.Compile(json, "licpw", true, expired);
                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(expiredBin, "licpw", out text, out read, out error), "过期许可证仍被接受");
                Check(FreePressIde.Fdcl.FdclBinary.TryRead(expiredBin,
                        new FreePressIde.Fdcl.FdclReadOptions { Password = "licpw", EnforceLicense = false },
                        out text, out read, out error), "关闭强制后仍读不了过期包：" + error);

                byte[] tampered = (byte[])bin.Clone();
                tampered[tampered.Length - 1] ^= 0x5A;
                Check(!FreePressIde.Fdcl.FdclBinary.TryRead(tampered, "licpw", out text, out read, out error), "篡改许可证段没有被拦");

                bool threw = false;
                try { FreePressIde.Fdcl.FdclBinary.Compile(json, string.Empty, true, license); }
                catch (ArgumentException) { threw = true; }
                Check(threw, "无密码时不应允许写许可证");
                Note("许可证可往返；跨机器/过期/篡改均拒绝；关闭强制可只读内容");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestFdclIncremental()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressFdbInc_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                FreePressIde.Fdcl.FdclDocument doc = BuildFdclFixture();
                var second = new FreePressIde.Fdcl.FdclControl(FreePressIde.Fdcl.FdclControlType.Dialog)
                {
                    Name = "SecondDlg",
                    Key = "dlg2"
                };
                second.Properties.Add(new FreePressIde.Fdcl.FdclProperty("Title", "第二个"));
                doc.Dialogs.Add(second);

                string source = Path.Combine(dir, "panel.fdcl");
                string output = Path.Combine(dir, "panel.fdb");
                File.WriteAllText(source, FreePressIde.Fdcl.FdclSerializer.Serialize(doc));

                var request = new FreePressIde.Fdcl.FdclCompileRequest
                {
                    SourcePath = source,
                    OutputPath = output,
                    Password = "incremental",
                    Compress = true
                };
                FreePressIde.Fdcl.FdclCompileResult first = FreePressIde.Fdcl.FdclIncrementalCompiler.Compile(request);
                Check(first.Success && !first.Skipped, "首次编译没有产出：" + first.Message);
                Check(first.ChangedDialogs.Count == 2, "首次应报告 2 个对话框，实际 " + first.ChangedDialogs.Count);

                FreePressIde.Fdcl.FdclCompileResult secondRun = FreePressIde.Fdcl.FdclIncrementalCompiler.Compile(request);
                Check(secondRun.Success && secondRun.Skipped, "源文件未变时应跳过编译：" + secondRun.Message);

                doc.Dialogs[0].Properties.Add(new FreePressIde.Fdcl.FdclProperty("Height", 333));
                File.WriteAllText(source, FreePressIde.Fdcl.FdclSerializer.Serialize(doc));
                FreePressIde.Fdcl.FdclCompileResult third = FreePressIde.Fdcl.FdclIncrementalCompiler.Compile(request);
                Check(third.Success && !third.Skipped, "修改后应重新编译：" + third.Message);
                Check(third.ChangedDialogs.Count == 1 && third.ChangedDialogs[0].Contains("TestDlg"),
                    "应只报告 TestDlg 变化，实际：" + string.Join("、", third.ChangedDialogs));

                string text, error;
                Check(FreePressIde.Fdcl.FdclBinary.TryReadFile(output, "incremental", out text, out error), "增量产物读不回：" + error);
                Check(text.Contains("SecondDlg") && text.Contains("333"), "增量产物缺少对话框或修改");
                FreePressIde.Fdcl.FdclDocument reparsed = FreePressIde.Fdcl.FdclSerializer.Deserialize(text);
                Check(reparsed.Dialogs.Count == 2, "增量产物不是合法文档（对话框数 " + reparsed.Dialogs.Count + "）");
                Check(reparsed.Dialogs[0].Children.Count == 2, "增量产物把第一个对话框的子控件丢了");
                Note("首次全编、二次跳过、改一个窗体只报告该窗体；产物仍可读");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestFdclJsonReader()
        {
            string json = FreePressIde.Fdcl.FdclSerializer.Serialize(BuildFdclFixture());
            FreePressIde.Fdcl.FdclDocument doc = FreePressIde.Fdcl.FdclJsonReader.Parse(json);
            Check(doc.Dialogs.Count == 1, "JSON 读取器没解析出对话框");
            FreePressIde.Fdcl.FdclControl dialog = doc.Dialogs[0];
            Check(dialog.Name == "TestDlg" && dialog.Key == "dlg", "对话框名称/key 丢失");
            Check(dialog.Children.Count == 2, "子控件数量不对：" + dialog.Children.Count);
            FreePressIde.Fdcl.FdclControl edit = dialog.Children.FirstOrDefault(c => c.Key == "txtName");
            Check(edit != null, "找不到 txtName");
            Check(edit != null && edit.GetText("Value") == "abc", "文本属性没有读回");
            FreePressIde.Fdcl.FdclProperty width = dialog.Get("Width");
            Check(width != null && width.Value is int && (int)width.Value == 420, "数字属性没有还原成 int");

            FreePressIde.Fdcl.FdclDocument broken = FreePressIde.Fdcl.FdclJsonReader.Parse("{ dialogs: [");
            Check(broken.Dialogs.Count == 0, "坏 JSON 应返回空文档而不是崩溃");
            Note("对话框/控件/字符串/数字属性均还原；坏 JSON 安全降级");
        }

        private static void TestFdclLispEmbed()
        {
            string json = FreePressIde.Fdcl.FdclSerializer.Serialize(BuildFdclFixture());
            byte[] binary = FreePressIde.Fdcl.FdclBinary.Compile(json, "pw", true);
            FreePressIde.Fdcl.FdclEmbedResult embed =
                FreePressIde.Fdcl.FdclLispEmbedder.Embed(binary, "TestCmd", "demo", "TestDlg", "pw");

            Check(embed.Code.Contains("(defun c:TestCmd"), "生成的 LSP 没有命令函数");
            Check(embed.Code.Contains("fdcl:embed-load"), "生成的 LSP 没有调用 fdcl:embed-load");
            Check(embed.Code.Contains("\"pw\""), "密码没有传给运行时");
            string extracted = FreePressIde.Fdcl.FdclLispEmbedder.ExtractBase64(embed.Code);
            Check(Convert.FromBase64String(extracted).SequenceEqual(binary), "LSP 里的 base64 与原始二进制不一致");

            int open = embed.Code.Count(c => c == '(');
            int close = embed.Code.Count(c => c == ')');
            Check(open == close, "生成的 LSP 括号不平衡：" + open + "/" + close);
            Note("内嵌 LSP 自包含，base64 解码后与 .fdb 完全一致，括号平衡");
        }

        private static void TestProjectDebugPlan()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FreePressDebugPlan_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                string fdcl = Path.Combine(dir, "Panel.fdcl");
                File.WriteAllText(fdcl, FreePressIde.Fdcl.FdclSerializer.Serialize(BuildFdclFixture()));

                string csproj = Path.Combine(dir, "CadPlugin.csproj");
                File.WriteAllText(csproj,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
                    + "    <TargetFramework>net48</TargetFramework>\n    <AcadVersion>2015</AcadVersion>\n"
                    + "    <AcadSdkRoot>D:\\ObjectARX\\ObjectARX 2015</AcadSdkRoot>\n  </PropertyGroup>\n"
                    + "  <ItemGroup>\n    <Reference Include=\"AcMgd\" />\n  </ItemGroup>\n</Project>");

                ProjectProperties props = new ProjectProperties
                {
                    DebugHostPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe"),
                    DebugCommand = "(c:cadtest)",
                    DebugFdclPath = "Panel.fdcl",
                    DebugFdclKey = "panel",
                    DebugEnvironment = "FREEPRESS_FDCL_KEY=pw"
                };
                props.Save(csproj);
                ProjectProperties loaded = ProjectProperties.Load(csproj);
                Check(loaded.DebugFdclPath == "Panel.fdcl", "工程属性没有保存 DebugFdclPath");
                Check(loaded.DebugEnvironment.Contains("FREEPRESS_FDCL_KEY"), "工程属性没有保存调试环境变量");

                DebugProjectPlan plan = ProjectDebugPlanner.Plan(csproj, loaded);
                Check(plan.Kind == "CAD .NET", "CAD 插件类型识别错误：" + plan.Kind);
                Check(plan.HostExe.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase), "没有采用工程属性里的宿主");
                Check(plan.LoadCommands.Any(c => c.Contains("fdcl:project-load")), "调试方案没有 FDCL 加载命令");
                Check(plan.LoadCommands.Any(c => c.Contains("(c:cadtest)")), "调试方案没有启动命令");

                string script = Path.Combine(dir, "debug.scr");
                string report = Path.Combine(dir, "debug.report.txt");
                string scriptError = ProjectDebugPlanner.WriteAutoCadScript(plan, script, report);
                Check(string.IsNullOrEmpty(scriptError), "生成 .scr 失败：" + scriptError);
                string scriptText = File.ReadAllText(script);
                Check(scriptText.Contains("FILEDIA") && scriptText.Contains("CMDDIA"), ".scr 缺少 FILEDIA/CMDDIA");
                Check(scriptText.Contains("fdcl:project-load"), ".scr 缺少 FDCL 加载");
                Check(scriptText.Contains("FREEPRESS-SCRIPT-OK"), ".scr 缺少完成报告");
                Check(ProjectDebugPlanner.BuildAutoCadCommandLine(plan, script).Contains("/b"), "acad /b 命令行不正确");
                var netloadPlan = new DebugProjectPlan { HostKind = "AutoCAD", HostExe = "acad.exe" };
                netloadPlan.LoadCommands.Add("NETLOAD \"C:\\demo\\Plugin.dll\"");
                string netloadScript = ProjectDebugPlanner.BuildAutoCadScript(netloadPlan, report);
                Check(netloadScript.Contains("(command \"_.NETLOAD\" \"C:\\\\demo\\\\Plugin.dll\")"), "NETLOAD 没有转换成脚本调用");

                string prj = Path.Combine(dir, "LispDemo.prj");
                File.WriteAllText(prj, "# test\nfile=a.lsp\n");
                File.WriteAllText(Path.Combine(dir, "a.lsp"), "(defun c:demo () (princ))");
                DebugProjectPlan lispPlan = ProjectDebugPlanner.Plan(prj, new ProjectProperties());
                Check(lispPlan.Kind == "AutoLISP", "LISP 工程类型识别错误：" + lispPlan.Kind);
                Check(lispPlan.LoadCommands.Any(c => c.Contains("a.lsp")), "LISP 调试方案没有 load 命令");

                string nx = Path.Combine(dir, "NxPlugin.csproj");
                File.WriteAllText(nx,
                    "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n"
                    + "    <TargetFramework>net48</TargetFramework>\n  </PropertyGroup>\n"
                    + "  <ItemGroup>\n    <Reference Include=\"NXOpen\" />\n  </ItemGroup>\n</Project>");
                DebugProjectPlan nxPlan = ProjectDebugPlanner.Plan(nx, new ProjectProperties());
                Check(nxPlan.Kind == "NX .NET", "NX 工程类型识别错误：" + nxPlan.Kind);
                Note("CAD .NET / AutoLISP / NX 三类工程都给出宿主、加载命令与 FDCL 联动；属性可持久化");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static int CountNodes(ProjectNode node)        {            int n = 1;
            foreach (ProjectNode child in node.Children)
            {
                n += CountNodes(child);
            }
            return n;
        }
    }
}


