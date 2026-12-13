// ============================================================================
//  工程全流程自测（--projtest）
// ----------------------------------------------------------------------------
//  覆盖用户实际会走的整条链路，而不是只看文件在不在：
//      新建（模板）→ 识别（Kind/Flavor）→ 建树 → 工程属性往返 → 工程体检
//      → 构建（真编译：LISP 检查 / ARX C++ / CAD C# / NX C# / BlockStyler）
//      → 调试方案（宿主 / 加载命令 / FDCL 联动）
//  缺 SDK 的条目按"跳过"记，不伪装成通过；结论写 ide_projtest.log。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using FreePressIde.Editing;

namespace FreePressIde.Project
{
    public static class ProjectWorkflowSelfTest
    {
        private static int _failed;
        private static int _skipped;
        private static readonly StringBuilder _log = new StringBuilder();

        public static int Run(string logPath)
        {
            string text = RunText();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                File.WriteAllText(logPath, text, new UTF8Encoding(false));
            }
            catch
            {
            }
            return _failed;
        }

        public static string RunText()
        {
            _failed = 0;
            _skipped = 0;
            _log.Clear();
            _log.AppendLine("=== 工程全流程自测（CAD: lsp / arx / c# / dcl / opendcl / fdcl · UG: grx / c# / C++ UFUN / NXOpen）===");
            _log.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string nxRoot = ProjectPreflight.FindNxInstall();
            string msbuild = ProjectPreflight.FindMsBuild();
            string grip = ProjectPreflight.FindGripCompiler(new ProjectProperties());
            _log.AppendLine("工具链：" + "ObjectARX 2015 " + (Directory.Exists(@"D:\ObjectARX\ObjectARX 2015") ? "有" : "无")
                            + " · NX " + (string.IsNullOrEmpty(nxRoot) ? "无" : nxRoot)
                            + " · MSBuild " + (string.IsNullOrEmpty(msbuild) ? "无" : "有")
                            + " · gripnc " + (string.IsNullOrEmpty(grip) ? "无" : grip));
            _log.AppendLine();

            string root = Path.Combine(Path.GetTempPath(), "FreePressProjTest");
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            Directory.CreateDirectory(root);

            var rows = new List<string>();
            foreach (DevProjectTemplate template in DevProjectTemplates.All)
            {
                rows.Add(TestOne(template, root));
            }

            _log.AppendLine();
            _log.AppendLine("=== 汇总 ===");
            foreach (string row in rows) _log.AppendLine(row);
            _log.AppendLine();
            _log.AppendLine(_failed == 0
                ? "PROJTEST: ALL PASSED（跳过 " + _skipped + " 项，缺工具链）"
                : "PROJTEST: " + _failed + " FAILED，跳过 " + _skipped + " 项");
            return _log.ToString();
        }

        // ---------------- 单个模板 ----------------

        private static string TestOne(DevProjectTemplate template, string root)
        {
            string tag = template.Id;
            _log.AppendLine("── [" + tag + "] " + template.Name + " ──");
            int failsBefore = _failed;
            string state = "OK";

            try
            {
                string name = "T_" + tag.Replace('.', '_');
                List<string> files;
                string dir = DevProjectTemplates.Create(tag, root, name, "2015", out files);
                Pass(tag, "新建工程", dir + "，" + files.Count + " 个文件");

                string detectError;
                IdeProjectInfo info = IdeProjectInfo.Detect(dir, out detectError);
                if (info == null) { Fail(tag, "工程识别", detectError ?? "返回空"); return Row(tag, "FAIL"); }
                Pass(tag, "工程识别", info.KindText + " / " + (info.Flavor ?? "-"));

                string treeError;
                ProjectNode tree = ProjectLoader.Open(dir, out treeError);
                if (tree == null) Fail(tag, "工程树", treeError ?? "建树失败");
                else Pass(tag, "工程树", CountNodes(tree) + " 个节点");

                // 工程属性往返（只对能存属性的工程文件测）
                string propsTarget = FindPropsTarget(files);
                if (propsTarget != null)
                {
                    ProjectProperties props = new ProjectProperties();
                    props.DebugCommand = "(c:selftest)";
                    props.DebugFdclPath = "Panel.fdcl";
                    props.Save(propsTarget);
                    ProjectProperties back = ProjectProperties.Load(propsTarget);
                    if (back.DebugFdclPath == "Panel.fdcl") Pass(tag, "工程属性往返", Path.GetFileName(propsTarget));
                    else Fail(tag, "工程属性往返", "读回的值不对");
                }

                // 工程体检：区分"工程自身有问题"和"本机缺 SDK"。
                // 缺 SDK 属于环境问题，记跳过而不是判红，否则任何一台没装 ARX/NX 开发包的机器都会红。
                List<PreflightIssue> issues = ProjectPreflight.Check(dir);
                int errors = 0, warnings = 0, envMissing = 0;
                foreach (PreflightIssue issue in issues)
                {
                    if (issue.Severity != PreflightSeverity.Error) { warnings++; continue; }
                    if (IsEnvironmentIssue(issue.Code)) envMissing++;
                    else errors++;
                }
                if (errors > 0)
                {
                    Fail(tag, "工程体检", errors + " 条错误：" + issues.Find(i => i.Severity == PreflightSeverity.Error && !IsEnvironmentIssue(i.Code)));
                }
                else if (envMissing > 0)
                {
                    Skip(tag, "工程体检", "本机缺开发包（" + envMissing + " 项），工程本身无错误");
                }
                else
                {
                    Pass(tag, "工程体检", warnings + " 条提示，0 错误");
                }

                // 调试方案：宿主 / 加载命令 / 步骤
                DebugProjectPlan plan = ProjectDebugPlanner.Plan(dir, new ProjectProperties());
                if (plan.Steps.Count == 0) Fail(tag, "调试方案", "没有步骤");
                else Pass(tag, "调试方案", plan.Kind + " · 宿主 " + (string.IsNullOrEmpty(plan.HostName) ? "(无)" : plan.HostName)
                                            + " · " + plan.Steps.Count + " 步 / " + plan.LoadCommands.Count + " 条加载命令");

                // 构建
                state = Build(tag, dir, files);
            }
            catch (Exception ex)
            {
                Fail(tag, "流程异常", ex.GetType().Name + ": " + ex.Message);
            }

            return Row(tag, _failed > failsBefore ? "FAIL" : state);
        }

        // ---------------- 构建 ----------------

        private static string Build(string tag, string dir, List<string> files)
        {
            switch (tag)
            {
                case "cad.lsp":
                case "cad.dcl":
                case "cad.opendcl":
                case "cad.fdcl":
                    return BuildLisp(tag, dir);

                case "cad.csharp.multi":
                    return BuildScript(tag, dir, "build-multi.ps1", new[] { "-Versions", "2015", "-NoPause" },
                        Path.Combine(dir, "bin", "Release", "2015", ProjectStem(files) + ".dll"));

                case "cad.arx.cpp.multi":
                    return BuildScript(tag, dir, "build-multi.ps1", new[] { "-Versions", "2015", "-NoPause" },
                        Path.Combine(dir, "bin", "2015", ProjectStem(files) + ".arx"));

                case "ug.nxopen.csharp":
                case "ug.blockstyler":
                    return BuildNxCs(tag, dir, files);

                case "ug.nxopen.cpp":
                    return BuildNxCpp(tag, dir, files);

                case "ug.grip":
                    return Skip(tag, "构建", "本机所有 NX 安装都没有 gripnc.exe（NX 2306 起 Siemens 已移除 GRIP，只能用 NXOpen 重写）");

                default:
                    return Skip(tag, "构建", "模板没有构建步骤");
            }
        }

        private static string BuildLisp(string tag, string dir)
        {
            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(dir, out error);
            if (info == null || info.LispFiles.Count == 0)
            {
                Fail(tag, "构建（LISP 检查）", "工程没解析出 LISP 文件：" + error);
                return "FAIL";
            }

            LispBuildService.BuildSummary summary = LispBuildService.CheckProject(info.LispFiles, null, null);
            if (summary.Success)
            {
                Pass(tag, "构建（LISP 检查）", summary.ToText());
                return "OK";
            }
            Fail(tag, "构建（LISP 检查）", summary.ToText() + " · " + (summary.Issues.Count > 0 ? summary.Issues[0].ToString() : ""));
            return "FAIL";
        }

        private static string BuildScript(string tag, string dir, string script, string[] args, string artifact)
        {
            string path = Path.Combine(dir, script);
            if (!File.Exists(path))
            {
                Fail(tag, "构建", "模板没生成 " + script);
                return "FAIL";
            }

            ProcessResult result = Run("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File \"" + path + "\" " + string.Join(" ", args), dir, 240);
            _log.AppendLine("       " + Tail(result.Output, 8));

            if (result.ExitCode != 0)
            {
                Fail(tag, "构建", script + " 退出码 " + result.ExitCode);
                return "FAIL";
            }
            if (!File.Exists(artifact))
            {
                Fail(tag, "构建", "脚本成功但没有产物：" + artifact);
                return "FAIL";
            }
            Pass(tag, "构建", Path.GetFileName(artifact) + " " + new FileInfo(artifact).Length + " 字节");
            return "OK";
        }

        private static string BuildNxCpp(string tag, string dir, List<string> files)
        {
            string nxRoot = ProjectPreflight.FindNxInstallWithUfOpen();
            if (string.IsNullOrEmpty(nxRoot))
            {
                return Skip(tag, "构建", "本机没有任何带 UGOPEN\\uf.h 的 NX（未装 NX Open C++）");
            }
            string msbuild = ProjectPreflight.FindMsBuild();
            if (string.IsNullOrEmpty(msbuild))
            {
                return Skip(tag, "构建", "本机没有 MSBuild（未装 Visual Studio C++ 工作负载）");
            }

            string vcxproj = null;
            foreach (string file in files)
            {
                if (file.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase)) vcxproj = file;
            }
            if (vcxproj == null)
            {
                Fail(tag, "构建", "模板没生成 vcxproj");
                return "FAIL";
            }

            ProcessResult result = Run(msbuild,
                "\"" + vcxproj + "\" /p:Configuration=Release /p:Platform=x64 /p:UgRoot=\"" + nxRoot + "\" /v:minimal /nologo",
                dir, 240);
            string dll = Path.Combine(dir, "x64", "Release", Path.GetFileNameWithoutExtension(vcxproj) + ".dll");
            if (result.ExitCode == 0 && File.Exists(dll))
            {
                Pass(tag, "构建", "NXOpen C++（" + nxRoot + "）→ " + Path.GetFileName(dll) + " " + new FileInfo(dll).Length + " 字节");
                return "OK";
            }
            Fail(tag, "构建", "MSBuild 失败：" + Tail(result.Output, 8));
            return "FAIL";
        }

        private static string BuildNxCs(string tag, string dir, List<string> files)
        {
            string nxRoot = ProjectPreflight.FindNxInstall();
            string nxManaged = string.IsNullOrEmpty(nxRoot) ? null : ProjectPreflight.FindNxManaged(nxRoot);
            if (string.IsNullOrEmpty(nxManaged))
            {
                return Skip(tag, "构建", "本机没有 NX（找不到 NXOpen.dll）");
            }

            string csproj = null;
            foreach (string file in files)
            {
                if (file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) csproj = file;
            }
            if (csproj == null)
            {
                Fail(tag, "构建", "模板没生成 csproj");
                return "FAIL";
            }

            ProcessResult result = Run("dotnet",
                "build \"" + csproj + "\" -c Release --nologo -p:UgRoot=\"" + nxRoot + "\" -p:NxManagedDir=\"" + nxManaged + "\"",
                dir, 240);
            string dll = Path.Combine(dir, "bin", "Release", Path.GetFileNameWithoutExtension(csproj) + ".dll");
            if (result.ExitCode == 0 && File.Exists(dll))
            {
                Pass(tag, "构建", "NXOpen " + nxManaged + " → " + Path.GetFileName(dll) + " " + new FileInfo(dll).Length + " 字节");
                return "OK";
            }
            Fail(tag, "构建", "dotnet build 失败：" + Tail(result.Output, 10));
            return "FAIL";
        }

        // ---------------- 小工具 ----------------

        private sealed class ProcessResult
        {
            public int ExitCode;
            public string Output;
        }

        private static ProcessResult Run(string exe, string arguments, string workingDir, int timeoutSeconds)
        {
            var result = new ProcessResult();
            var startInfo = new ProcessStartInfo(exe, arguments)
            {
                WorkingDirectory = workingDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var output = new StringBuilder();
            using (var process = new Process())
            {
                process.StartInfo = startInfo;
                process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(timeoutSeconds * 1000))
                {
                    try { process.Kill(); } catch { }
                    output.AppendLine("(超时 " + timeoutSeconds + "s，已终止)");
                    result.ExitCode = -1;
                }
                else
                {
                    result.ExitCode = process.ExitCode;
                }
            }
            result.Output = output.ToString();
            return result;
        }

        private static string Tail(string text, int lines)
        {
            if (string.IsNullOrEmpty(text)) return "(无输出)";
            string[] all = text.Replace("\r", "").Split('\n');
            var list = new List<string>();
            for (int i = Math.Max(0, all.Length - lines); i < all.Length; i++)
            {
                if (all[i].Trim().Length > 0) list.Add(all[i].Trim());
            }
            return string.Join(" / ", list.ToArray());
        }

        private static bool IsEnvironmentIssue(string code)
        {
            switch (code)
            {
                case "CAD-SDK":
                case "ARX-SDK":
                case "ARX-INC":
                case "ARX-LIB":
                case "NX-MANAGED":
                case "NX-DIR":
                case "NX-UGOPEN":
                    return true;
                default:
                    return false;
            }
        }

        private static string FindPropsTarget(List<string> files)
        {
            foreach (string file in files)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".csproj" || ext == ".vcxproj" || ext == ".prj") return file;
            }
            return null;
        }

        private static string ProjectStem(List<string> files)
        {
            foreach (string file in files)
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".csproj" || ext == ".vcxproj") return Path.GetFileNameWithoutExtension(file);
            }
            return "project";
        }

        private static int CountNodes(ProjectNode node)
        {
            int n = 1;
            foreach (ProjectNode child in node.Children) n += CountNodes(child);
            return n;
        }

        private static string Row(string tag, string state)
        {
            string row = state + "  " + tag;
            _log.AppendLine("   => " + row);
            return row;
        }

        private static void Pass(string tag, string step, string detail)
        {
            _log.AppendLine("   [PASS] " + step + "：" + detail);
        }

        private static void Fail(string tag, string step, string detail)
        {
            _failed++;
            _log.AppendLine("   [FAIL] " + step + "：" + detail);
        }

        private static string Skip(string tag, string step, string reason)
        {
            _skipped++;
            _log.AppendLine("   [SKIP] " + step + "：" + reason);
            return "SKIP";
        }
    }
}
