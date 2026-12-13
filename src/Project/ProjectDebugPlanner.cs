using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FreePressIde.Cpp;
using FreePressIde.Lisp;

namespace FreePressIde.Project
{
    /// <summary>一个工程“怎么调”的完整方案：宿主、构建、加载命令、FDCL 联动、环境变量。</summary>
    public sealed class DebugProjectPlan
    {
        public string ProjectPath = string.Empty;
        public string Kind = string.Empty;          // AutoLISP / CAD .NET / CAD C++ / NX .NET / NX C++ / GRIP / .NET
        public string HostKind = string.Empty;      // AutoCAD / NX / 无
        public string HostName = string.Empty;
        public string HostExe = string.Empty;
        public string HostArguments = string.Empty;
        public string WorkingDir = string.Empty;
        public string Environment = string.Empty;
        public string BuildTarget = string.Empty;
        public bool NeedsBuild = true;
        public bool CanLaunchHost => !string.IsNullOrEmpty(HostExe) && File.Exists(HostExe);
        public readonly List<string> Steps = new List<string>();
        public readonly List<string> LoadCommands = new List<string>();
        public readonly List<string> Warnings = new List<string>();

        public string Summary()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("工程：" + ProjectPath);
            sb.AppendLine("类型：" + Kind);
            sb.AppendLine("宿主：" + (string.IsNullOrEmpty(HostName) ? "（无）" : HostName));
            if (!string.IsNullOrEmpty(HostExe)) sb.AppendLine("路径：" + HostExe);
            if (!string.IsNullOrEmpty(WorkingDir)) sb.AppendLine("工作目录：" + WorkingDir);
            if (!string.IsNullOrEmpty(Environment)) sb.AppendLine("环境变量：" + Environment);
            sb.AppendLine();
            sb.AppendLine("步骤：");
            for (int i = 0; i < Steps.Count; i++) sb.AppendLine("  " + (i + 1) + ". " + Steps[i]);
            if (LoadCommands.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("宿主起来后执行：");
                foreach (string cmd in LoadCommands) sb.AppendLine("  " + cmd);
            }
            if (Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("注意：");
                foreach (string w in Warnings) sb.AppendLine("  - " + w);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 把“当前工程 + 工程属性”翻译成可执行的调试方案。
    /// 覆盖 AutoLISP、CAD .NET、ARX C++、NXOpen C#/C++、GRIP，并把 FDCL 的加载命令一起排进去。
    /// 这里只做决策与命令生成；真正启动宿主在 Launch，构建由 IDE 的 Build 负责。
    /// </summary>
    public static class ProjectDebugPlanner
    {
        /// <summary>目录里挑一个最能代表工程的工程文件（sln > vcxproj > csproj > prj）。</summary>
        private static string FindProjectFileIn(string folder)
        {
            try
            {
                string[] order = { "*.sln", "*.vcxproj", "*.csproj", "*.prj", "*.fplisp", "*.grip", "*.grx" };
                foreach (string pattern in order)
                {
                    string[] hits = Directory.GetFiles(folder, pattern);
                    if (hits.Length > 0)
                    {
                        Array.Sort(hits, StringComparer.OrdinalIgnoreCase);
                        return hits[0];
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        public static DebugProjectPlan Plan(string projectPath, ProjectProperties props)
        {
            props = props ?? new ProjectProperties();
            DebugProjectPlan plan = new DebugProjectPlan { ProjectPath = projectPath ?? string.Empty };
            if (string.IsNullOrEmpty(projectPath))
            {
                plan.Kind = "未打开工程";
                plan.Warnings.Add("先打开一个工程（.prj / .csproj / .vcxproj）。");
                return plan;
            }

            string ext = Path.GetExtension(projectPath).ToLowerInvariant();
            bool isPrj = ext == ".prj" || ext == ".fplisp";
            bool isCsproj = ext == ".csproj";
            bool isVcxproj = ext == ".vcxproj";
            bool isGrip = ext == ".grip" || ext == ".grx";

            // 目录工程：目录里要是有 sln / csproj / vcxproj / prj，就按真正的工程文件排方案。
            // 以前一律按 "AutoLISP" 处理，导致打开一个含 csproj 的文件夹时给出的宿主和加载命令全不对。
            if (Directory.Exists(projectPath))
            {
                string resolved = FindProjectFileIn(projectPath);
                if (!string.IsNullOrEmpty(resolved))
                {
                    DebugProjectPlan inner = Plan(resolved, props);
                    inner.ProjectPath = projectPath;
                    inner.Steps.Insert(0, "工程文件：" + Path.GetFileName(resolved) + "（目录工程自动采用）");
                    return inner;
                }
            }

            if (isPrj || Directory.Exists(projectPath))
            {
                plan.Kind = "AutoLISP";
                plan.BuildTarget = projectPath;
                plan.NeedsBuild = false;
                plan.Steps.Add("Ctrl+B 做全工程 LISP 语法检查（不产生二进制）。");
                plan.Steps.Add("启动 AutoCAD，NETLOAD FreePressIde.Fdcl.dll（要 FDCL 时）。");
                plan.Steps.Add("加载工程 LISP 并执行启动命令；断点在 IDE 里下，运行到断点会回传。");
                AddLispCommands(plan, projectPath, props);
            }
            else if (isGrip)
            {
                plan.Kind = "GRIP";
                plan.BuildTarget = projectPath;
                plan.NeedsBuild = false;
                plan.Steps.Add("用 gripnc 编译 .grip（本机没有编译器时只做语法/模板检查）。");
                plan.Steps.Add("在 NX 里 File > Execute > GRIP 运行 .grx。");
                plan.HostKind = "NX";
                plan.HostName = "NX（GRIP 无调试器，只能看 NX 输出窗口）";
                plan.Warnings.Add("GRIP 没有源码级断点，调试靠 NX 的 Listing/消息窗口。");
            }
            else if (isCsproj || isVcxproj)
            {
                ProjectTargetInfo info = ProjectTargetInfo.Read(projectPath);
                bool nx = info != null && info.IsNxPlugin;
                bool cad = info != null && info.IsCadPlugin;
                if (!nx && !cad)
                {
                    // 没识别出引用时按工程文本再兜底一次
                    string text = SafeRead(projectPath);
                    nx = text.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0
                         || text.IndexOf("UGOPEN", StringComparison.OrdinalIgnoreCase) >= 0;
                    cad = text.IndexOf("AcMgd", StringComparison.OrdinalIgnoreCase) >= 0
                          || text.IndexOf("AcadSdkRoot", StringComparison.OrdinalIgnoreCase) >= 0
                          || text.IndexOf("ObjectARX", StringComparison.OrdinalIgnoreCase) >= 0;
                }

                plan.BuildTarget = projectPath;
                plan.NeedsBuild = true;
                if (nx)
                {
                    plan.Kind = isVcxproj ? "NX C++" : "NX .NET";
                    plan.Steps.Add("构建工程（Debug 配置），产出 DLL。");
                    plan.Steps.Add("启动 ugraf.exe；设置 UGII_USER_DIR 指向工程目录。");
                    plan.Steps.Add("NX 里 File > Execute > NX Open，选构建出的 DLL。");
                    plan.Steps.Add("要断点：VS 附加到 ugraf.exe，或在 IDE 里用插件调试。");
                }
                else if (cad)
                {
                    plan.Kind = isVcxproj ? "CAD C++" : "CAD .NET";
                    plan.Steps.Add("构建工程（Debug 配置），产出 DLL/ARX。");
                    plan.Steps.Add("启动 AutoCAD（已停用的版本不会被选）。");
                    plan.Steps.Add("NETLOAD 构建产物；命令由 DebugCommand 指定。");
                    plan.Steps.Add("要断点：VS 附加到 acad.exe，或用 IDE 的插件调试写 .csproj.user。");
                }
                else
                {
                    plan.Kind = ".NET";
                    plan.Steps.Add("普通 .NET 工程可直接 F5 由 IDE 调试；类库请指定宿主。");
                }
                AddHost(plan, props, nx ? "NX" : (cad ? "AutoCAD" : "Auto"));
                AddBuildProductCommand(plan, projectPath, props);
            }
            else
            {
                plan.Kind = "未知工程";
                plan.Warnings.Add("不支持按工程调试的扩展名：" + ext);
            }

            AddFdclCommands(plan, projectPath, props);
            if (!string.IsNullOrEmpty(props.DebugCommand)
                && !plan.LoadCommands.Any(c => c.IndexOf(props.DebugCommand, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                plan.LoadCommands.Add(props.DebugCommand);
            }
            if (plan.CanLaunchHost)
            {
                plan.Steps.Add("点“启动宿主”后，把上面的命令逐条粘到宿主命令行。");
            }
            else if (!string.IsNullOrEmpty(plan.HostKind) && plan.HostKind != "无")
            {
                plan.Warnings.Add("没有找到可用的 " + plan.HostKind + " 宿主，可到工程属性里手工指定 DebugHostPath。");
            }
            return plan;
        }

        /// <summary>
        /// 生成 AutoCAD 启动脚本（.scr）：关掉文件对话框，依次 NETLOAD/ARXLOAD/加载 LISP/FDCL，
        /// 最后写一份“脚本跑到了”的报告文件，便于无人值守自测。
        /// 这是给 acad.exe /b script.scr 用的，不依赖手点。
        /// </summary>
        public static string BuildAutoCadScript(DebugProjectPlan plan, string reportPath)
        {
            if (plan == null) return string.Empty;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("; FreePressIDE 调试脚本 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("; 工程：" + plan.ProjectPath);
            sb.AppendLine("FILEDIA");
            sb.AppendLine("0");
            sb.AppendLine("CMDDIA");
            sb.AppendLine("0");
            sb.AppendLine("EXPERT");
            sb.AppendLine("5");
            sb.AppendLine("(setvar \"CMDECHO\" 0)");
            foreach (string command in plan.LoadCommands)
            {
                string line = ToScriptLine(command);
                if (!string.IsNullOrEmpty(line)) sb.AppendLine(line);
            }
            if (!string.IsNullOrEmpty(reportPath))
            {
                string escaped = reportPath.Replace("\\", "\\\\").Replace("\"", "\\\"");
                sb.AppendLine("(progn (setq __fp_f (open \"" + escaped + "\" \"w\")) (write-line \"FREEPRESS-SCRIPT-OK\" __fp_f) (close __fp_f) (princ))");
            }
            sb.AppendLine("(princ \"\\nFREEPRESS-SCRIPT-DONE\\n\")");
            sb.AppendLine("(princ)");
            return sb.ToString();
        }

        public static string WriteAutoCadScript(DebugProjectPlan plan, string scriptPath, string reportPath)
        {
            if (plan == null) return "没有调试方案。";
            if (string.IsNullOrEmpty(scriptPath)) return "脚本路径为空。";
            if (!string.Equals(plan.HostKind, "AutoCAD", StringComparison.OrdinalIgnoreCase))
                return "当前工程的宿主不是 AutoCAD（" + plan.HostKind + "），不生成 .scr。";
            try
            {
                string dir = Path.GetDirectoryName(scriptPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(scriptPath, BuildAutoCadScript(plan, reportPath), new System.Text.UTF8Encoding(false));
                return null;
            }
            catch (Exception ex)
            {
                return "写脚本失败：" + ex.Message;
            }
        }

        /// <summary>acad.exe /b 的命令行，供界面显示或直接启动。</summary>
        public static string BuildAutoCadCommandLine(DebugProjectPlan plan, string scriptPath)
        {
            if (plan == null || string.IsNullOrEmpty(plan.HostExe) || string.IsNullOrEmpty(scriptPath)) return string.Empty;
            return "\"" + plan.HostExe + "\" /b \"" + scriptPath + "\"";
        }

        private static string ToScriptLine(string command)
        {
            if (string.IsNullOrEmpty(command)) return string.Empty;
            string trimmed = command.Trim();
            if (trimmed.StartsWith("(", StringComparison.Ordinal)) return trimmed;
            if (trimmed.StartsWith("NX:", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (trimmed.StartsWith("NETLOAD", StringComparison.OrdinalIgnoreCase))
            {
                string path = trimmed.Substring("NETLOAD".Length).Trim().Trim('"');
                return "(command \"_.NETLOAD\" \"" + path.Replace("\\", "\\\\") + "\")";
            }
            if (trimmed.StartsWith("arxload", StringComparison.OrdinalIgnoreCase)) return trimmed;
            if (trimmed.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return "(command \"_.NETLOAD\" \"" + trimmed.Trim('"') + "\")";
            return trimmed;
        }

        /// <summary>启动宿主（带环境变量/参数），返回 pid；失败返回 0 并给出原因。</summary>
        public static int Launch(DebugProjectPlan plan, Action<string> log, out string message)
        {
            message = string.Empty;
            if (plan == null || !plan.CanLaunchHost)
            {
                message = "没有可启动的宿主（路径不存在）。";
                return 0;
            }
            try
            {
                var psi = new ProcessStartInfo(plan.HostExe)
                {
                    UseShellExecute = false,
                    WorkingDirectory = string.IsNullOrEmpty(plan.WorkingDir)
                        ? Path.GetDirectoryName(plan.HostExe) ?? string.Empty
                        : plan.WorkingDir,
                    Arguments = plan.HostArguments ?? string.Empty
                };
                foreach (string pair in (plan.Environment ?? string.Empty).Split(';'))
                {
                    int eq = pair.IndexOf('=');
                    if (eq > 0)
                    {
                        psi.Environment[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
                    }
                }
                Process p = Process.Start(psi);
                if (p == null)
                {
                    message = "宿主进程没有启动。";
                    return 0;
                }
                message = "已启动 " + plan.HostName + "（pid " + p.Id + "）。";
                log?.Invoke(message);
                return p.Id;
            }
            catch (Exception ex)
            {
                message = "启动宿主失败：" + ex.Message;
                log?.Invoke(message);
                return 0;
            }
        }

        private static void AddHost(DebugProjectPlan plan, ProjectProperties props, string defaultKind)
        {
            string kind = string.IsNullOrEmpty(props.DebugHostKind) ? "Auto" : props.DebugHostKind;
            if (string.Equals(kind, "Auto", StringComparison.OrdinalIgnoreCase)) kind = defaultKind;

            string exe = props.DebugHostPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                exe = string.Equals(kind, "NX", StringComparison.OrdinalIgnoreCase)
                    ? FindNxHost()
                    : CadHosts.PickAutoCadExe();
            }
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                plan.HostKind = kind;
                return;
            }

            plan.HostKind = kind;
            plan.HostExe = exe;
            plan.HostName = DisplayName(kind, exe);
            plan.HostArguments = props.DebugArguments ?? string.Empty;
            plan.WorkingDir = !string.IsNullOrEmpty(props.DebugWorkingDir)
                ? props.DebugWorkingDir
                : Path.GetDirectoryName(exe);
            plan.Environment = props.DebugEnvironment ?? string.Empty;
            if (string.Equals(kind, "NX", StringComparison.OrdinalIgnoreCase)
                && plan.Environment.IndexOf("UGII_USER_DIR", StringComparison.OrdinalIgnoreCase) < 0
                && !string.IsNullOrEmpty(plan.ProjectPath))
            {
                string dir = Directory.Exists(plan.ProjectPath)
                    ? plan.ProjectPath
                    : Path.GetDirectoryName(plan.ProjectPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    plan.Environment = AppendEnv(plan.Environment, "UGII_USER_DIR", dir);
                }
            }
        }

        private static string FindNxHost()
        {
            string root = CppApiCatalog.DetectNxRoot();
            if (string.IsNullOrEmpty(root)) return string.Empty;
            foreach (string sub in new[] { @"NXBIN\ugraf.exe", @"UGII\ugraf.exe" })
            {
                string exe = Path.Combine(root, sub);
                if (File.Exists(exe)) return exe;
            }
            return string.Empty;
        }

        private static string DisplayName(string kind, string exe)
        {
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exe);
                string version = fvi.ProductMajorPart > 0
                    ? fvi.ProductMajorPart + "." + fvi.ProductMinorPart
                    : string.Empty;
                return string.IsNullOrEmpty(version) ? kind : kind + " " + version;
            }
            catch
            {
                return kind;
            }
        }

        private static void AddLispCommands(DebugProjectPlan plan, string projectPath, ProjectProperties props)
        {
            var files = new List<string>();
            if (File.Exists(projectPath) && (projectPath.EndsWith(".prj", StringComparison.OrdinalIgnoreCase)
                                             || projectPath.EndsWith(".fplisp", StringComparison.OrdinalIgnoreCase)))
            {
                string error;
                IdeProjectInfo info = IdeProjectInfo.Detect(projectPath, out error);
                if (info != null) files.AddRange(info.LispFiles);
            }
            if (files.Count == 0)
            {
                string dir = Directory.Exists(projectPath) ? projectPath : Path.GetDirectoryName(projectPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    files.AddRange(Directory.GetFiles(dir, "*.lsp", SearchOption.TopDirectoryOnly).Take(50));
                }
            }
            foreach (string file in files.Take(3))
            {
                plan.LoadCommands.Add("(load \"" + file.Replace("\\", "\\\\") + "\")");
            }
            if (!string.IsNullOrEmpty(props.StartupCommand))
            {
                plan.LoadCommands.Add(props.StartupCommand);
            }
            plan.HostKind = "AutoCAD";
            AddHost(plan, props, "AutoCAD");
        }

        private static void AddBuildProductCommand(DebugProjectPlan plan, string projectPath, ProjectProperties props)
        {
            string dir = Path.GetDirectoryName(projectPath) ?? string.Empty;
            string product = FindProduct(dir, Path.GetFileNameWithoutExtension(projectPath));
            bool nx = plan.Kind.StartsWith("NX", StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(product))
            {
                if (nx)
                {
                    plan.LoadCommands.Add("NX: File > Execute > NX Open -> " + product);
                }
                else if (product.EndsWith(".arx", StringComparison.OrdinalIgnoreCase))
                {
                    plan.LoadCommands.Add("(arxload \"" + product.Replace("\\", "\\\\") + "\")");
                }
                else if (product.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    plan.LoadCommands.Add("NETLOAD \"" + product + "\"");
                }
            }
            else
            {
                plan.Warnings.Add("还没找到构建产物，先构建再刷新本方案。");
            }
            if (!string.IsNullOrEmpty(props.StartupCommand))
            {
                plan.LoadCommands.Add(props.StartupCommand);
            }
        }

        private static string FindProduct(string projectDir, string assemblyName)
        {
            try
            {
                if (string.IsNullOrEmpty(projectDir) || !Directory.Exists(projectDir)) return string.Empty;
                string[] patterns = { assemblyName + ".dll", assemblyName + ".arx" };
                var candidates = new List<string>();
                foreach (string pattern in patterns)
                {
                    candidates.AddRange(Directory.GetFiles(projectDir, pattern, SearchOption.AllDirectories)
                        .Where(f => f.IndexOf(@"\obj\", StringComparison.OrdinalIgnoreCase) < 0));
                }
                return candidates.OrderByDescending(f =>
                {
                    try { return File.GetLastWriteTimeUtc(f); } catch { return DateTime.MinValue; }
                }).FirstOrDefault();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void AddFdclCommands(DebugProjectPlan plan, string projectPath, ProjectProperties props)
        {
            if (string.IsNullOrEmpty(props.DebugFdclPath)) return;
            string path = props.DebugFdclPath;
            if (!Path.IsPathRooted(path))
            {
                string dir = Directory.Exists(projectPath) ? projectPath : Path.GetDirectoryName(projectPath);
                if (!string.IsNullOrEmpty(dir)) path = Path.GetFullPath(Path.Combine(dir, path));
            }
            if (!File.Exists(path))
            {
                plan.Warnings.Add("DebugFdclPath 指向的文件不存在：" + path);
                return;
            }

            string key = string.IsNullOrEmpty(props.DebugFdclKey)
                ? Path.GetFileNameWithoutExtension(path)
                : props.DebugFdclKey;
            string form = string.Empty;
            try
            {
                Fdcl.FdclDocument doc = Fdcl.FdclSerializer.Load(path);
                if (doc.Dialogs.Count > 0)
                {
                    form = doc.Dialogs[0].Name;
                    if (string.IsNullOrEmpty(form))
                    {
                        form = doc.Dialogs[0].GetText("Title") ?? doc.Dialogs[0].GetText("label") ?? "Dialog";
                    }
                }
            }
            catch
            {
            }
            if (path.EndsWith(".fdb", StringComparison.OrdinalIgnoreCase))
            {
                plan.Warnings.Add("FDCL 是二进制/加密文件，加载前请设置 FREEPRESS_FDCL_KEY。");
            }
            plan.LoadCommands.Add("(fdcl:project-load \"" + path.Replace("\\", "\\\\") + "\" \"" + key + "\")");
            if (!string.IsNullOrEmpty(form))
            {
                plan.LoadCommands.Add("(fdcl:form-show \"" + key + "/" + form + "\")");
            }
        }

        private static string AppendEnv(string environment, string name, string value)
        {
            string pair = name + "=" + value;
            if (string.IsNullOrEmpty(environment)) return pair;
            return environment.TrimEnd(';') + ";" + pair;
        }

        private static string SafeRead(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : string.Empty; }
            catch { return string.Empty; }
        }
    }
}
