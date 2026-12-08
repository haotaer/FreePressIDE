using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FreePressIde.Cpp
{
    /// <summary>
    /// C++ 调试接入：生成 .vcxproj.user（让 VS 直接拿 CAD 当宿主进程启动调试），
    /// 以及启动 / 附加到 acad.exe、ugraf.exe。
    /// 用的是 VS 自己的调试引擎（WindowsLocalDebugger），和 VS2022 里按 F5 等价。
    /// </summary>
    public static class CppDebugService
    {
        public sealed class Result
        {
            public bool Success;
            public string Message;
            public string Command;
        }

        /// <summary>生成/更新 .vcxproj.user：宿主进程、参数、工作目录、环境变量。</summary>
        public static Result WriteUserFile(CppProjectInfo project, string hostExe, string arguments, string workingDir, string environment)
        {
            Result r = new Result();
            if (project == null)
            {
                r.Message = "没有活动的 C++ 工程。";
                return r;
            }
            try
            {
                string userFile = project.Path + ".user";
                string[] configs = project.Configs.Count > 0
                    ? project.Configs.Select(c => c.Key).Distinct().ToArray()
                    : new[] { "Debug|x64", "Release|x64" };
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(@"<?xml version=""1.0"" encoding=""utf-8""?>");
                sb.AppendLine(@"<Project ToolsVersion=""Current"" xmlns=""http://schemas.microsoft.com/developer/msbuild/2003"">");
                foreach (string key in configs)
                {
                    sb.AppendLine(@"  <PropertyGroup Condition=""'$(Configuration)|$(Platform)'=='" + key + @"'"">");
                    sb.AppendLine(@"    <DebuggerFlavor>WindowsLocalDebugger</DebuggerFlavor>");
                    if (!string.IsNullOrEmpty(hostExe))
                    {
                        sb.AppendLine(@"    <LocalDebuggerCommand>" + Xml(hostExe) + @"</LocalDebuggerCommand>");
                    }
                    if (!string.IsNullOrEmpty(arguments))
                    {
                        sb.AppendLine(@"    <LocalDebuggerCommandArguments>" + Xml(arguments) + @"</LocalDebuggerCommandArguments>");
                    }
                    if (!string.IsNullOrEmpty(workingDir))
                    {
                        sb.AppendLine(@"    <LocalDebuggerWorkingDirectory>" + Xml(workingDir) + @"</LocalDebuggerWorkingDirectory>");
                    }
                    if (!string.IsNullOrEmpty(environment))
                    {
                        sb.AppendLine(@"    <LocalDebuggerEnvironment>" + Xml(environment) + @"</LocalDebuggerEnvironment>");
                        sb.AppendLine(@"    <LocalDebuggerMergeEnvironment>true</LocalDebuggerMergeEnvironment>");
                    }
                    sb.AppendLine(@"  </PropertyGroup>");
                }
                sb.AppendLine(@"</Project>");
                File.WriteAllText(userFile, sb.ToString(), new UTF8Encoding(true));
                r.Success = true;
                r.Message = "已写入调试配置：" + userFile;
                return r;
            }
            catch (Exception ex)
            {
                r.Message = "写调试配置失败：" + ex.Message;
                return r;
            }
        }

        /// <summary>为 CAD 插件工程生成标准调试配置：宿主 = acad.exe / ugraf.exe。</summary>
        public static Result ConfigureForCad(CppProjectInfo project)
        {
            if (project == null)
            {
                return new Result { Message = "没有活动的 C++ 工程。" };
            }
            if (project.Kind == "NX Open")
            {
                string nx = CppApiCatalog.DetectNxRoot();
                string exe = null;
                if (!string.IsNullOrEmpty(nx))
                {
                    foreach (string sub in new[] { @"NXBIN\ugraf.exe", @"UGII\ugraf.exe" })
                    {
                        string cand = Path.Combine(nx, sub);
                        if (File.Exists(cand)) { exe = cand; break; }
                    }
                }
                if (exe == null)
                {
                    return new Result { Message = "没有找到 ugraf.exe，请设置 UGII_BASE_DIR。" };
                }
                // UGII_USER_DIR 必须是 NX 根目录（NXBIN 的上一层），不是 NX 的父目录：
                // exe 在 <NX>\NXBIN\ugraf.exe，往上两级就是 NX 根。
                string nxRoot = CppApiCatalog.DetectNxRoot();
                if (string.IsNullOrEmpty(nxRoot))
                {
                    string binDir = Path.GetDirectoryName(exe);
                    nxRoot = Path.GetDirectoryName(binDir);
                }
                string env = "UGII_USER_DIR=" + nxRoot;
                return WriteUserFile(project, exe, string.Empty, Path.GetDirectoryName(exe), env);
            }
            string acad = CppBuildService.FindAutoCadExe();
            if (acad == null)
            {
                return new Result { Message = "没有找到 acad.exe（AutoCAD 未安装或注册表里没有记录）。" };
            }
            return WriteUserFile(project, acad, string.Empty, Path.GetDirectoryName(acad), null);
        }

        /// <summary>用 VS 打开工程并启动调试（devenv /Command Debug.Start）。</summary>
        public static Result StartDebug(CppProjectInfo project)
        {
            Result r = new Result();
            if (project == null)
            {
                r.Message = "没有活动的 C++ 工程。";
                return r;
            }
            VsInstallInfo vs = CppBuildService.FindVs();
            if (vs == null || string.IsNullOrEmpty(vs.Devenv) || !File.Exists(vs.Devenv))
            {
                r.Message = "没有找到 devenv.exe（Visual Studio IDE）。已生成 .vcxproj.user，可手动用 VS 打开工程按 F5。";
                return r;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = vs.Devenv,
                    Arguments = "\"" + project.Path + "\" /Command \"Debug.Start\"",
                    UseShellExecute = false
                };
                Process.Start(psi);
                r.Success = true;
                r.Command = vs.Devenv + " \"" + project.Path + "\" /Command \"Debug.Start\"";
                r.Message = "已用 Visual Studio 启动调试（宿主进程见 .vcxproj.user）。";
                return r;
            }
            catch (Exception ex)
            {
                r.Message = "启动调试失败：" + ex.Message;
                return r;
            }
        }

        /// <summary>附加到已运行的 CAD 进程。</summary>
        public static Result AttachToCad(bool nx)
        {
            Result r = new Result();
            Process target = FindCadProcess(nx);
            if (target == null)
            {
                r.Message = nx ? "没有运行中的 ugraf.exe，请先启动 NX。" : "没有运行中的 acad.exe，请先启动 AutoCAD。";
                return r;
            }
            // VS 从 2019 起没有独立的 vsjitdebugger.exe，但有 DebuggerProxy；命令行可用 devenv /Command
            string jit = FindVsJitDebugger();
            try
            {
                if (!string.IsNullOrEmpty(jit))
                {
                    Process.Start(new ProcessStartInfo(jit, "-p " + target.Id) { UseShellExecute = false });
                    r.Success = true;
                    r.Command = jit + " -p " + target.Id;
                    r.Message = "已请求附加到 " + target.ProcessName + " (pid " + target.Id + ")。";
                    return r;
                }
                VsInstallInfo vs = CppBuildService.FindVs();
                if (vs != null && File.Exists(vs.Devenv))
                {
                    Process.Start(new ProcessStartInfo(vs.Devenv, "/Command \"Debug.AttachToProcess\"")
                    {
                        UseShellExecute = false
                    });
                    r.Success = true;
                    r.Command = vs.Devenv + " /Command \"Debug.AttachToProcess\"";
                    r.Message = "已在 VS 里打开「附加到进程」窗口，请选 " + target.ProcessName + " (pid " + target.Id + ")。";
                    return r;
                }
                r.Message = "没有可用的调试器（VS 未安装）。目标进程 " + target.ProcessName + " pid=" + target.Id + "。";
                return r;
            }
            catch (Exception ex)
            {
                r.Message = "附加失败：" + ex.Message;
                return r;
            }
        }

        public static Process FindCadProcess(bool nx)
        {
            string name = nx ? "ugraf" : "acad";
            try
            {
                return Process.GetProcesses()
                    .Where(p => p.ProcessName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderByDescending(SafeStartTime)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static DateTime SafeStartTime(Process p)
        {
            try { return p.StartTime; } catch { return DateTime.MinValue; }
        }

        private static string FindVsJitDebugger()
        {
            foreach (string baseDir in new[]
            {
                @"D:\Program Files\Microsoft Visual Studio",
                @"C:\Program Files\Microsoft Visual Studio",
                @"C:\Program Files (x86)\Microsoft Visual Studio"
            })
            {
                if (!Directory.Exists(baseDir)) continue;
                foreach (string f in Directory.GetFiles(baseDir, "vsjitdebugger.exe", SearchOption.AllDirectories))
                {
                    return f;
                }
            }
            return null;
        }

        /// <summary>调试前置检查：给出人能看懂的问题清单。</summary>
        public static List<string> DiagnoseEnvironment(string kind)
        {
            List<string> notes = new List<string>();
            VsInstallInfo vs = CppBuildService.FindVs();
            if (vs == null || !vs.IsUsable)
            {
                notes.Add("✗ 未找到 MSBuild.exe：无法编译 C++，请安装 VS 的「使用 C++ 的桌面开发」工作负载。");
            }
            else
            {
                notes.Add("✓ MSBuild：" + vs.MsBuild);
                notes.Add("✓ 工具集：" + string.Join(", ", vs.Toolsets.Distinct()) + "（默认用 " + vs.LatestToolset + "）");
                notes.Add((File.Exists(vs.Devenv) ? "✓" : "✗") + " devenv.exe：" + (vs.Devenv ?? "未找到"));
            }
            if (kind == "NX Open")
            {
                string nx = CppApiCatalog.DetectNxRoot();
                notes.Add((nx != null ? "✓" : "✗") + " NX 根目录：" + (nx ?? "未找到（需 UGII_BASE_DIR）"));
                if (nx != null)
                {
                    notes.Add((File.Exists(Path.Combine(nx, "UGOPEN", "libufun.lib")) ? "✓" : "✗") + " libufun.lib");
                    notes.Add((Directory.Exists(Path.Combine(nx, "UGOPEN", "NXOpen")) ? "✓" : "✗") + " NXOpen C++ 头文件");
                }
            }
            else
            {
                string arx = CppApiCatalog.DetectObjectArxRoot();
                notes.Add((arx != null ? "✓" : "✗") + " ObjectARX SDK：" + (arx ?? "未找到"));
                if (arx != null)
                {
                    int ver = CppProjectInfo.DetectArxVersion(arx);
                    int cad = CppProjectInfo.DetectInstalledAcadVersion();
                    string sdkYears = string.Empty;
                    int from = 0, to = 0;
                    for (int y = 2013; y <= 2030; y++)
                    {
                        if (CppProjectInfo.AcadArxMajorOfYear(y) != ver) continue;
                        if (from == 0) from = y;
                        to = y;
                    }
                    if (from > 0)
                    {
                        sdkYears = from == to ? from.ToString() : from + "–" + to;
                    }
                    notes.Add("  SDK 版本：acdb" + ver + ".lib"
                        + (sdkYears.Length > 0 ? "（对应 AutoCAD " + sdkYears + "）" : string.Empty));
                    notes.Add("  已装 AutoCAD：" + (cad > 0 ? cad.ToString() : "未检测到"));
                    if (ver > 0 && cad > 0 && !CppProjectInfo.ArxCompatible(ver, cad))
                    {
                        notes.Add("  ⚠ 版本不匹配：ARX 必须与 CAD 主版本一致（acdb" + ver
                            + " 对不上 " + cad + "），否则 .arx 无法加载。");
                    }
                }
            }
            return notes;
        }

        private static string Xml(string s)
        {
            return string.IsNullOrEmpty(s) ? s : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
