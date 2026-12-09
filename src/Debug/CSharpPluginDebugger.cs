using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FreePressIde.Cpp;
using FreePressIde.Lisp;
using FreePressIde.Project;

namespace FreePressIde.Debug
{
    /// <summary>插件调试用的宿主（AutoCAD / NX）。</summary>
    public sealed class PluginHost
    {
        public string Kind = string.Empty;        // AutoCAD / NX
        public string Exe = string.Empty;
        public string WorkingDir = string.Empty;
        public string Environment = string.Empty; // NAME=VALUE;NAME=VALUE
        public string Name = string.Empty;

        public string DisplayName
        {
            get { return (string.IsNullOrEmpty(Name) ? Kind : Name) + "  " + Exe; }
        }
    }

    public sealed class PluginDebugResult
    {
        public bool Success;
        public string Message = string.Empty;
        public string UserFile = string.Empty;
        public string Command = string.Empty;
    }

    /// <summary>
    /// .NET Framework（net48 这类）C# 插件工程的调试链路。
    /// 这类工程是类库，没有入口点：netcoredbg 只能调 .NET Core，dotnet run 也不认 net48。
    /// 真正能调的办法只有一个 —— 让 CAD/NX 当宿主进程，把 DLL 加载进去再下断点：
    ///   1) 写 &lt;工程&gt;.csproj.user（StartAction=Program + StartProgram=宿主 exe）
    ///   2) 用 Visual Studio 打开工程执行 Debug.Start，宿主由 VS 拉起、断点直接生效
    ///   3) 没有 VS 时退化为：自己启动宿主 + 给出 NETLOAD 命令
    /// </summary>
    public static class CSharpPluginDebugger
    {
        /// <summary>这个工程能不能走"宿主进程调试"。</summary>
        public static bool IsHostedPlugin(ProjectTargetInfo info)
        {
            if (info == null || info.IsSolution)
            {
                return false;
            }
            if (info.IsCadPlugin || info.IsNxPlugin)
            {
                return true;
            }
            return false;
        }

        /// <summary>按工程引用挑宿主：NX 优先看是不是 NX 插件，否则 Autodesk CAD。</summary>
        public static PluginHost PickHost(ProjectTargetInfo info)
        {
            if (info == null)
            {
                return null;
            }
            if (info.IsNxPlugin)
            {
                string nxRoot = CppApiCatalog.DetectNxRoot();
                if (!string.IsNullOrEmpty(nxRoot))
                {
                    foreach (string sub in new[] { @"NXBIN\ugraf.exe", @"UGII\ugraf.exe" })
                    {
                        string exe = Path.Combine(nxRoot, sub);
                        if (File.Exists(exe))
                        {
                            return new PluginHost
                            {
                                Kind = "NX",
                                Name = "NX",
                                Exe = exe,
                                WorkingDir = Path.GetDirectoryName(exe),
                                Environment = "UGII_USER_DIR=" + nxRoot
                            };
                        }
                    }
                }
                return null;
            }

            string acad = CadHosts.PickAutoCadExe();
            if (string.IsNullOrEmpty(acad))
            {
                return null;
            }
            string version = string.Empty;
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(acad);
                if (fvi.ProductMajorPart > 0)
                {
                    version = fvi.ProductMajorPart + "." + fvi.ProductMinorPart;
                }
            }
            catch
            {
            }
            return new PluginHost
            {
                Kind = "AutoCAD",
                Name = string.IsNullOrEmpty(version) ? "AutoCAD" : "AutoCAD " + version,
                Exe = acad,
                WorkingDir = Path.GetDirectoryName(acad)
            };
        }

        /// <summary>写 &lt;工程&gt;.csproj.user，让 VS 拿宿主进程当启动目标。</summary>
        public static string WriteProjectUserFile(string csprojPath, PluginHost host, out string message)
        {
            message = string.Empty;
            if (string.IsNullOrEmpty(csprojPath) || !File.Exists(csprojPath))
            {
                message = "工程文件不存在：" + csprojPath;
                return null;
            }
            if (host == null || string.IsNullOrEmpty(host.Exe))
            {
                message = "没有可用的宿主进程。";
                return null;
            }
            string userFile = csprojPath + ".user";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<Project ToolsVersion=\"Current\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");
            sb.AppendLine("  <PropertyGroup>");
            sb.AppendLine("    <StartAction>Program</StartAction>");
            sb.AppendLine("    <StartProgram>" + Xml(host.Exe) + "</StartProgram>");
            if (!string.IsNullOrEmpty(host.WorkingDir))
            {
                sb.AppendLine("    <StartWorkingDirectory>" + Xml(host.WorkingDir) + "</StartWorkingDirectory>");
            }
            sb.AppendLine("    <StartArguments></StartArguments>");
            if (!string.IsNullOrEmpty(host.Environment))
            {
                sb.AppendLine("    <StartEnvironmentVariables>" + Xml(host.Environment) + "</StartEnvironmentVariables>");
            }
            sb.AppendLine("  </PropertyGroup>");
            sb.AppendLine("</Project>");
            try
            {
                File.WriteAllText(userFile, sb.ToString(), new UTF8Encoding(true));
                message = "已写 " + Path.GetFileName(userFile) + "（宿主 " + host.DisplayName + "）";
                return userFile;
            }
            catch (Exception ex)
            {
                message = "写 " + Path.GetFileName(userFile) + " 失败：" + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 走一次完整的插件调试启动：写 .csproj.user → VS 打开工程并 Debug.Start。
        /// 没有 VS 时（或关掉 preferVs）自己起宿主，并返回需要手工 NETLOAD 的说明。
        /// </summary>
        public static PluginDebugResult Start(ProjectTargetInfo info, bool preferVs, Action<string> log)
        {
            return Start(info, preferVs, log, null, null, null);
        }

        /// <summary>
        /// 带工程调试属性的启动：hostExe 覆盖自动探测，environment/workingDir 一并写进 csproj.user 与进程。
        /// 这样工程属性里选的宿主、FREEPRESS_FDCL_KEY 等环境变量在 F5 时真的生效，而不是只存不用。
        /// </summary>
        public static PluginDebugResult Start(ProjectTargetInfo info, bool preferVs, Action<string> log,
            string hostExe, string environment, string workingDir)
        {
            PluginDebugResult r = new PluginDebugResult();
            Action<string> write = log ?? (_ => { });

            if (!IsHostedPlugin(info))
            {
                r.Message = "这不是 CAD/NX 插件工程，不能按宿主进程调试。";
                return r;
            }

            PluginHost host = null;
            if (!string.IsNullOrEmpty(hostExe) && File.Exists(hostExe))
            {
                host = new PluginHost
                {
                    Kind = info.IsNxPlugin ? "NX" : "AutoCAD",
                    Exe = hostExe,
                    WorkingDir = !string.IsNullOrEmpty(workingDir) ? workingDir : Path.GetDirectoryName(hostExe),
                    Environment = environment ?? string.Empty,
                    Name = info.IsNxPlugin ? "NX（工程属性指定）" : "AutoCAD（工程属性指定）"
                };
                write("使用工程属性指定的宿主：" + hostExe);
            }
            else
            {
                host = PickHost(info);
            }
            if (host == null)
            {
                r.Message = info.IsNxPlugin
                    ? "没有找到 NX（ugraf.exe）。请确认 UGII_BASE_DIR 指向 NX 安装根目录。"
                    : "没有找到可用的 AutoCAD（acad.exe）。已停用的 2016 不会被启动。";
                write(r.Message);
                return r;
            }

            string note;
            r.UserFile = WriteProjectUserFile(info.Path, host, out note);
            if (!string.IsNullOrEmpty(note))
            {
                write(note);
            }

            VsInstallInfo vs = preferVs ? CppBuildService.FindVs() : null;
            if (vs != null && !string.IsNullOrEmpty(vs.Devenv) && File.Exists(vs.Devenv))
            {
                string args = "\"" + info.Path + "\" /Command \"Debug.Start\"";
                try
                {
                    Process.Start(new ProcessStartInfo(vs.Devenv, args) { UseShellExecute = false });
                    r.Success = true;
                    r.Command = vs.Devenv + " " + args;
                    r.Message = "已在 Visual Studio 里以 " + host.Name + " 为宿主启动调试；断点在 VS 里下，DLL 一加载就命中。";
                    write(r.Message);
                    return r;
                }
                catch (Exception ex)
                {
                    write("VS 启动失败：" + ex.Message + "，改走手工流程。");
                }
            }

            // 没有 VS：起宿主，剩下的靠 NETLOAD。
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(host.Exe)
                {
                    UseShellExecute = true,
                    WorkingDirectory = host.WorkingDir
                };
                if (!string.IsNullOrEmpty(host.Environment))
                {
                    foreach (string pair in host.Environment.Split(';'))
                    {
                        int eq = pair.IndexOf('=');
                        if (eq > 0)
                        {
                            psi.Environment[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
                        }
                    }
                }
                Process p = Process.Start(psi);
                r.Success = p != null;
                r.Message = r.Success
                    ? "已启动 " + host.Name + "（pid " + (p != null ? p.Id.ToString() : "?") + "）。"
                        + "把 DLL 拖进图形窗口或执行 NETLOAD 加载，插件命令就能跑；要断点请用 VS「附加到进程」选 " + Path.GetFileNameWithoutExtension(host.Exe) + "。"
                    : "启动 " + host.Name + " 失败。";
            }
            catch (Exception ex)
            {
                r.Message = "启动 " + host.Name + " 失败：" + ex.Message;
            }
            write(r.Message);
            return r;
        }

        /// <summary>宿主是否已经在跑（用进程名对，不看窗口标题）。</summary>
        public static int FindRunningHostPid(PluginHost host)
        {
            if (host == null || string.IsNullOrEmpty(host.Exe))
            {
                return 0;
            }
            string name = Path.GetFileNameWithoutExtension(host.Exe);
            try
            {
                Process p = Process.GetProcesses()
                    .Where(x => string.Equals(x.ProcessName, name, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x =>
                    {
                        try { return x.StartTime; } catch { return DateTime.MinValue; }
                    })
                    .FirstOrDefault();
                return p == null ? 0 : p.Id;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>等宿主窗口起来（最多 timeoutMs），供"启动后自动 NETLOAD"用。</summary>
        public static bool WaitForHostWindow(PluginHost host, int timeoutMs, Action<string> log)
        {
            if (host == null)
            {
                return false;
            }
            string name = Path.GetFileNameWithoutExtension(host.Exe);
            int waited = 0;
            while (waited < timeoutMs)
            {
                try
                {
                    Process p = Process.GetProcessesByName(name)
                        .FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
                    if (p != null)
                    {
                        return true;
                    }
                }
                catch
                {
                }
                Thread.Sleep(500);
                waited += 500;
            }
            if (log != null)
            {
                log("等了 " + (timeoutMs / 1000) + " 秒没看到 " + name + " 的主窗口，继续按已启动处理。");
            }
            return false;
        }

        private static string Xml(string s)
        {
            return string.IsNullOrEmpty(s) ? s : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
