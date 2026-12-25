using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Cpp
{
    /// <summary>一条 C++ 编译诊断（MSVC / MSBuild 输出解析结果）。</summary>
    public sealed class CppBuildIssue
    {
        public string File;
        public int Line;
        public int Column;
        public bool IsError;
        public string Code;
        public string Message;
        public string Raw;

        public bool HasLocation
        {
            get { return !string.IsNullOrEmpty(File) && Line > 0; }
        }

        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(File))
            {
                sb.Append(File);
                if (Line > 0)
                {
                    sb.Append('(').Append(Line);
                    if (Column > 0) sb.Append(',').Append(Column);
                    sb.Append(')');
                }
                sb.Append(": ");
            }
            sb.Append(IsError ? "error " : "warning ");
            if (!string.IsNullOrEmpty(Code)) sb.Append(Code).Append(": ");
            sb.Append(Message);
            return sb.ToString();
        }
    }

    /// <summary>Visual Studio 安装信息。</summary>
    public sealed class VsInstallInfo
    {
        public string Root;
        public string MsBuild;
        public string Devenv;
        public string DisplayName;
        public List<string> Toolsets = new List<string>();

        public bool IsUsable
        {
            get { return !string.IsNullOrEmpty(MsBuild) && File.Exists(MsBuild); }
        }

        public string LatestToolset
        {
            get { return Toolsets.Count > 0 ? Toolsets[Toolsets.Count - 1] : "v143"; }
        }
    }

    /// <summary>
    /// C++ 构建服务：找 VS → 调 MSBuild 编 .vcxproj → 解析 MSVC 错误 → 定位产物 → 部署到 CAD。
    /// 不依赖 dotnet CLI，走的是 VS 原生 C++ 工具链，和 VS2022 里按 F7 是同一条链路。
    /// </summary>
    public static class CppBuildService
    {
        private static VsInstallInfo _cachedVs;

        private static readonly Regex MsErrorRegex = new Regex(
            @"^(?:\d+>)?\s*(?<file>[^()]+?)\((?<line>\d+)(?:,(?<col>\d+))?\)\s*:\s*(?<sev>fatal error|error|warning)\s*(?<code>[A-Z]+\d+)?\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled);

        private static readonly Regex MsNoFileRegex = new Regex(
            @"^(?:\d+>)?\s*(?:(?<tool>[A-Za-z_][\w\.]*)\s*:\s*)?(?<sev>fatal error|error|warning)\s+(?<code>[A-Z]+\d+)\s*:\s*(?<msg>.*)$",
            RegexOptions.Compiled);

        // ---------------- VS 探测 ----------------

        public static VsInstallInfo FindVs(bool refresh = false)
        {
            if (!refresh && _cachedVs != null)
            {
                return _cachedVs;
            }
            VsInstallInfo best = null;
            string vswhere = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (File.Exists(vswhere))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = vswhere,
                        Arguments = "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true
                    };
                    using (Process p = Process.Start(psi))
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(15000);
                        // vswhere -latest 只给最新的一个；这里不带 -latest 时多行按"新→旧"排列
                        foreach (string line in output.Split('\n'))
                        {
                            string root = line.Trim();
                            if (root.Length == 0 || !Directory.Exists(root))
                            {
                                continue;
                            }
                            VsInstallInfo info = Inspect(root);
                            if (info.IsUsable)
                            {
                                best = info;
                                break;
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            if (best == null)
            {
                // 兜底：扫常见安装位置
                foreach (string baseDir in new[]
                {
                    @"D:\Program Files\Microsoft Visual Studio",
                    @"C:\Program Files\Microsoft Visual Studio",
                    @"C:\Program Files (x86)\Microsoft Visual Studio"
                })
                {
                    if (!Directory.Exists(baseDir)) continue;
                    foreach (string year in Directory.GetDirectories(baseDir))
                    {
                        foreach (string edition in Directory.GetDirectories(year))
                        {
                            VsInstallInfo info = Inspect(edition);
                            if (info.IsUsable && (best == null || VersionOf(info) > VersionOf(best)))
                            {
                                best = info;
                            }
                        }
                    }
                }
            }
            _cachedVs = best;
            return best;
        }

        private static int VersionOf(VsInstallInfo info)
        {
            int v = 0;
            foreach (char c in (info.Root ?? string.Empty))
            {
                if (char.IsDigit(c)) v = v * 10 + (c - '0');
            }
            return v;
        }

        private static VsInstallInfo Inspect(string root)
        {
            VsInstallInfo info = new VsInstallInfo { Root = root };
            string msbuild = Path.Combine(root, "MSBuild", "Current", "Bin", "MSBuild.exe");
            if (File.Exists(msbuild))
            {
                info.MsBuild = msbuild;
            }
            string devenv = Path.Combine(root, "Common7", "IDE", "devenv.exe");
            if (File.Exists(devenv))
            {
                info.Devenv = devenv;
            }
            info.DisplayName = Path.GetFileName(root);
            string msvc = Path.Combine(root, "VC", "Tools", "MSVC");
            if (Directory.Exists(msvc))
            {
                foreach (string dir in Directory.GetDirectories(msvc).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    string ver = Path.GetFileName(dir);
                    string toolset = MapToolset(ver);
                    if (toolset != null)
                    {
                        info.Toolsets.Add(toolset);
                    }
                }
            }
            return info;
        }

        private static string MapToolset(string msvcVersion)
        {
            int major = 0;
            int minor = 0;
            string[] parts = msvcVersion.Split('.');
            if (parts.Length >= 2)
            {
                int.TryParse(parts[0], out major);
                int.TryParse(parts[1], out minor);
            }
            if (major != 14) return null;
            if (minor >= 50) return "v145";   // VS2026
            if (minor >= 40) return "v143";   // VS2022 17.10+
            if (minor >= 30) return "v143";
            if (minor >= 20) return "v142";
            if (minor >= 10) return "v141";
            return "v140";
        }

        // ---------------- 编译 ----------------

        /// <summary>启动 MSBuild 编译 .vcxproj。返回进程（调用方负责读流与退出）。</summary>
        public static Process Build(CppProjectInfo project, CppProjectConfig config, Action<string> onLine,
            string extraArgs = null, string target = "Build", string logFile = null)
        {
            if (project == null)
            {
                throw new ArgumentNullException("project");
            }
            VsInstallInfo vs = FindVs();
            if (vs == null || !vs.IsUsable)
            {
                throw new InvalidOperationException(
                    "没有找到可用的 Visual Studio C++ 工具链（MSBuild.exe）。请安装 VS2022/2026 并勾选「使用 C++ 的桌面开发」。");
            }
            string cfg = config != null && !string.IsNullOrEmpty(config.Name) ? config.Name : "Debug";
            string plat = config != null && !string.IsNullOrEmpty(config.Platform) ? config.Platform : "x64";
            StringBuilder args = new StringBuilder();
            args.Append('"').Append(project.Path).Append('"');
            args.Append(" /t:").Append(string.IsNullOrEmpty(target) ? "Build" : target);
            args.Append(" /m /nologo /v:m");
            args.Append(" /p:Configuration=").Append(cfg);
            args.Append(" /p:Platform=").Append(plat);
            string wtpv = project.WindowsTargetPlatformVersion;
            if (string.IsNullOrWhiteSpace(wtpv) || string.Equals(wtpv.Trim(), "10.0", StringComparison.OrdinalIgnoreCase))
            {
                string concreteSdk = CppProjectTemplates.DetectWindowsSdkVersion();
                if (!string.IsNullOrEmpty(concreteSdk) && !string.Equals(concreteSdk, "10.0", StringComparison.OrdinalIgnoreCase))
                {
                    args.Append(" /p:WindowsTargetPlatformVersion=").Append(concreteSdk);
                }
            }
            if (string.Equals(project.Kind, "ObjectARX", StringComparison.OrdinalIgnoreCase))
            {
                args.Append(" /p:TargetExt=.arx");
            }
            if (string.IsNullOrWhiteSpace(logFile))
            {
                logFile = Path.Combine(project.Dir, "build.log");
            }
            string logDir = Path.GetDirectoryName(logFile);
            if (!string.IsNullOrEmpty(logDir))
            {
                Directory.CreateDirectory(logDir);
            }
            args.Append(" /flp:LogFile=\"").Append(logFile).Append("\";Verbosity=normal");
            if (!string.IsNullOrWhiteSpace(extraArgs))
            {
                args.Append(' ').Append(extraArgs.Trim());
            }
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = vs.MsBuild,
                Arguments = args.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = project.Dir,
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding = Encoding.Default
            };
            psi.EnvironmentVariables["VSLANG"] = "1033";
            Process p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return p;
        }

        /// <summary>解析一行 MSBuild/MSVC 输出。</summary>
        public static CppBuildIssue ParseLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return null;
            }
            string s = line.Trim();
            Match m = MsErrorRegex.Match(s);
            if (m.Success)
            {
                return new CppBuildIssue
                {
                    File = m.Groups["file"].Value.Trim(),
                    Line = int.Parse(m.Groups["line"].Value),
                    Column = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value) : 0,
                    IsError = m.Groups["sev"].Value.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0,
                    Code = m.Groups["code"].Value,
                    Message = m.Groups["msg"].Value.Trim(),
                    Raw = line
                };
            }
            Match m2 = MsNoFileRegex.Match(s);
            if (m2.Success)
            {
                return new CppBuildIssue
                {
                    IsError = m2.Groups["sev"].Value.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0,
                    Code = m2.Groups["code"].Value,
                    Message = m2.Groups["msg"].Value.Trim(),
                    Raw = line
                };
            }
            return null;
        }

        /// <summary>编译后找产物 DLL/EXE。</summary>
        public static string FindOutput(CppProjectInfo project, CppProjectConfig config)
        {
            if (project == null)
            {
                return null;
            }
            string name = string.IsNullOrEmpty(project.TargetName) ? project.Name : project.TargetName;
            string cfg = config != null && !string.IsNullOrEmpty(config.Name) ? config.Name : "Debug";
            string plat = config != null && !string.IsNullOrEmpty(config.Platform) ? config.Platform : "x64";
            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(config != null ? config.OutDir : null))
            {
                string outDir = config.OutDir;
                candidates.Add(Path.Combine(outDir, name + ".dll"));
                candidates.Add(Path.Combine(outDir, name + ".arx"));
                candidates.Add(Path.Combine(outDir, name + ".exe"));
                candidates.Add(Path.Combine(outDir, plat, cfg, name + ".dll"));
                candidates.Add(Path.Combine(outDir, plat, cfg, name + ".arx"));
            }
            candidates.Add(Path.Combine(project.Dir, plat, cfg, name + ".dll"));
            candidates.Add(Path.Combine(project.Dir, plat, cfg, name + ".arx"));
            candidates.Add(Path.Combine(project.Dir, plat, cfg, name + ".exe"));
            candidates.Add(Path.Combine(project.Dir, cfg, name + ".dll"));
            candidates.Add(Path.Combine(project.Dir, cfg, name + ".arx"));
            candidates.Add(Path.Combine(project.Dir, "bin", plat, cfg, name + ".dll"));
            candidates.Add(Path.Combine(project.Dir, "bin", plat, cfg, name + ".arx"));
            candidates.Add(Path.Combine(project.Dir, "bin", cfg, name + ".dll"));
            candidates.Add(Path.Combine(project.Dir, "bin", cfg, name + ".arx"));
            candidates.Add(Path.Combine(project.Dir, "x64", cfg, name + ".dll"));
            candidates.Add(Path.Combine(project.Dir, "x64", cfg, name + ".arx"));
            foreach (string c in candidates)
            {
                if (File.Exists(c))
                {
                    return c;
                }
            }
            // 兜底：只在"当前配置"的目录里找（路径里必须带 x64\Release 或 Release 这一段）。
            // 以前是"整个工程目录按修改时间取最新同名文件"——Release 编失败时会把上次
            // Debug 的 DLL 当成产物部署/加载，表现就是"编译成功但行为没变"。
            try
            {
                string cfgSeg = "\\" + cfg.ToLowerInvariant() + "\\";
                string platSeg = "\\" + plat.ToLowerInvariant() + cfgSeg;
                return Directory.GetFiles(project.Dir, name + ".*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".arx", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .Where(f =>
                    {
                        string lf = f.ToLowerInvariant();
                        return lf.Contains(platSeg) || lf.Contains(cfgSeg);
                    })
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>没找到产物时给人看的原因（供 UI 直接显示）。</summary>
        public static string ExplainMissingOutput(CppProjectInfo project, CppProjectConfig config)
        {
            if (project == null)
            {
                return "没有活动的 C++ 工程。";
            }
            string name = string.IsNullOrEmpty(project.TargetName) ? project.Name : project.TargetName;
            string cfg = config != null && !string.IsNullOrEmpty(config.Name) ? config.Name : "Debug";
            string plat = config != null && !string.IsNullOrEmpty(config.Platform) ? config.Platform : "x64";
            string outDir = config != null ? config.OutDir : null;
            return "没找到 " + name + ".dll/.arx/.exe 的产物。当前配置 " + cfg + "|" + plat
                + (string.IsNullOrEmpty(outDir) ? "，工程里也没有可用的 OutDir。" : "，OutDir = " + outDir + "。")
                + " 可能是编译目标没写对（Link→OutputFile）、或者产物落在了别的配置目录里——请确认后再部署。";
        }

        // ---------------- 部署 ----------------

        public sealed class DeployResult
        {
            public bool Success;
            public string Message;
            public string DeployedPath;
            public string LoadCommand;   // ARX: (arxload "...")；NX: 说明
            public string TargetDir;
        }

        /// <summary>部署产物：ARX → 工程 deploy 目录 + 生成 load .lsp；NX → UGII_USER_DIR\startup。</summary>
        public static DeployResult Deploy(CppProjectInfo project, string dllPath)
        {
            DeployResult r = new DeployResult();
            if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath))
            {
                r.Message = "没有找到编译产物，请先编译。";
                return r;
            }
            try
            {
                string targetDir;
                if (project.Kind == "NX Open")
                {
                    string userDir = Environment.GetEnvironmentVariable("UGII_USER_DIR");
                    targetDir = !string.IsNullOrEmpty(userDir)
                        ? Path.Combine(userDir, "startup")
                        : Path.Combine(project.Dir, "deploy");
                    Directory.CreateDirectory(targetDir);
                }
                else
                {
                    targetDir = Path.Combine(project.Dir, "deploy");
                    Directory.CreateDirectory(targetDir);
                }
                string target = Path.Combine(targetDir, Path.GetFileName(dllPath));
                File.Copy(dllPath, target, true);
                r.DeployedPath = target;
                r.TargetDir = targetDir;

                if (project.Kind == "NX Open")
                {
                    r.LoadCommand = "NX 启动时自动加载：" + target +
                        "\n（放在 %UGII_USER_DIR%\\startup；若没有 UGII_USER_DIR，手动复制到 NX 的 startup 目录）";
                }
                else
                {
                    string lsp = Path.Combine(targetDir, Path.GetFileNameWithoutExtension(target) + "-load.lsp");
                    string forLisp = target.Replace('\\', '/');
                    File.WriteAllText(lsp,
                        ";; FreePress IDE 生成：在 AutoCAD 命令行输入 (load \"" + forLisp.Replace(".arx", "-load.lsp") + "\")\r\n" +
                        "(arxload \"" + forLisp + "\")\r\n", new UTF8Encoding(false));
                    r.LoadCommand = "(arxload \"" + forLisp + "\")";
                }
                r.Success = true;
                r.Message = "已部署到 " + target;
                return r;
            }
            catch (Exception ex)
            {
                r.Message = "部署失败：" + ex.Message;
                return r;
            }
        }

        // ---------------- 启动 CAD ----------------

        /// <summary>启动 AutoCAD（acad.exe），返回进程或 null。</summary>
        public static Process StartAutoCad()
        {
            string exe = FindAutoCadExe();
            if (string.IsNullOrEmpty(exe))
            {
                return null;
            }
            return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }

        public static string FindAutoCadExe()
        {
            // 统一走 CadHosts：注册表 + 常见路径 + 版本号，且跳过已被停用的 2016。
            string exe = FreePressIde.Lisp.CadHosts.PickAutoCadExe();
            if (!string.IsNullOrEmpty(exe))
            {
                return exe;
            }
            List<string> candidates = new List<string>();
            try
            {
                using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.Registry.LocalMachine
                    .OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD"))
                {
                    if (root != null)
                    {
                        foreach (string sub in root.GetSubKeyNames().OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                        {
                            if (!Regex.IsMatch(sub, @"^R\d+\.\d+$")) continue;
                            using (Microsoft.Win32.RegistryKey ver = root.OpenSubKey(sub))
                            {
                                if (ver == null) continue;
                                foreach (string prod in ver.GetSubKeyNames())
                                {
                                    using (Microsoft.Win32.RegistryKey pk = ver.OpenSubKey(prod))
                                    {
                                        if (pk == null) continue;
                                        string loc = pk.GetValue("AcadLocation") as string;
                                        if (!string.IsNullOrEmpty(loc))
                                        {
                                            candidates.Add(Path.Combine(loc, "acad.exe"));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            foreach (string drive in new[] { "D:", "C:" })
            {
                foreach (string year in new[] { "2025", "2024", "2023", "2022", "2021" })
                {
                    candidates.Add(Path.Combine(drive + "\\", "Program Files", "Autodesk", "AutoCAD " + year, "acad.exe"));
                }
            }
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && !IsRetiredAutoCadExe(c) && File.Exists(c))
                {
                    return c;
                }
            }
            return null;
        }

        /// <summary>
        /// AutoCAD 2016（内部版本 20.1）已被 Autodesk 停用，本机也不允许再启动：
        /// 老注册表里可能还留着记录，兜底路径必须主动跳过。
        /// </summary>
        public static bool IsRetiredAutoCadExe(string exePath)
        {
            if (string.IsNullOrEmpty(exePath))
            {
                return false;
            }
            if (exePath.IndexOf("AutoCAD 2016", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);
                return info.ProductMajorPart == 20 && info.ProductMinorPart == 1;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>启动 NX（ugraf.exe）。</summary>
        public static Process StartNx()
        {
            string root = CppApiCatalog.DetectNxRoot();
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }
            foreach (string sub in new[] { @"NXBIN\ugraf.exe", @"UGII\ugraf.exe" })
            {
                string exe = Path.Combine(root, sub);
                if (File.Exists(exe))
                {
                    return Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(exe)
                    });
                }
            }
            return null;
        }
    }
}
