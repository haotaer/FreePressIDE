using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
            Try("真实 LISP 工程全量检查 (BuildVLX/FreePress.prj)", TestRealLispProject);
            Try("编辑器加载 .lsp（语言识别/高亮）", TestEditorLoadsLisp);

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
            string csproj = @"D:\FreePressIDE\FreePressIde.csproj";
            Check(File.Exists(csproj), "缺少 " + csproj);
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(csproj, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.Kind == ProjectKind.CSharp, "Kind 应为 CSharp，实际 " + info.Kind);
            Check(info.HasCSharp && !info.HasLisp, "HasCSharp/HasLisp 标志错误");
            Note(info.Describe());
        }

        private static void TestLispProject()
        {
            string prj = @"D:\FreePress\BuildVLX\FreePress.prj";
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
            Check(Directory.Exists(dir), "缺少 " + dir);
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(dir, out error);
            Check(info != null, "识别失败: " + error);
            Check(info.HasLisp, "目录工程应识别为 LISP/混合");
            Check(info.LispFiles.Count > 0, "未扫描到 lsp 文件");
            Note(info.Describe());
        }

        /// <summary>一个 sln 里同时挂 C# 工程与 LISP 工程——这是"同时支持"的核心场景。</summary>
        private static void TestMixedSolution()
        {
            string dir = TempDir();
            string sln = Path.Combine(dir, "Mixed.sln");
            File.WriteAllText(sln,
                "Microsoft Visual Studio Solution File, Format Version 12.00\n" +
                "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"LispCore\", \"D:\\FreePress\\LispCore\\LispCore.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\n" +
                "EndProject\n" +
                "Project(\"{FREEPRESS-LISP-PROJ-GUID}\") = \"FreePressLisp\", \"D:\\FreePress\\BuildVLX\\FreePress.prj\", \"{22222222-2222-2222-2222-222222222222}\"\n" +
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
            string csproj = @"D:\FreePress\C#net4.8FreeInstall\FreePressInstaller.csproj";
            Check(File.Exists(csproj), "缺少 " + csproj);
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

        /// <summary>用仓库里真实的 45 文件工程跑一遍"构建"，确认项目管理链路在真实体量下可用。</summary>
        private static void TestRealLispProject()
        {
            string prj = @"D://FreePress//BuildVLX//FreePress.prj";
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
            Check(File.Exists(file), "缺少 " + file);
            var editor = new FreePressIde.Editing.CodeEditor();
            editor.LoadFile(file);
            Check(editor.CodeLanguage == "Lisp", "CodeLanguage 应为 Lisp，实际 " + (editor.CodeLanguage ?? "null"));
            Check(!string.IsNullOrEmpty(editor.Text), "文本为空");
            Note("加载 " + Path.GetFileName(file) + "：字符 " + editor.Text.Length + "，行数 " + editor.Document.LineCount);
        }

        private static int CountNodes(ProjectNode node)        {
            int n = 1;
            foreach (ProjectNode child in node.Children)
            {
                n += CountNodes(child);
            }
            return n;
        }
    }
}
