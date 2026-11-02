using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FreePressIde.Project
{
    // ════════════════════════════════════════════════════════════════
    //  Toolchain Discovery — 自动搜索 Visual Studio 编译器
    //     自动发现 MSBuild / cl.exe / vcvarsall.bat / dotnet
    //     支持 CAD 多版本编译目标管理和 UG(NX) 二次开发
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 编译工具链类型
    /// </summary>
    public enum ToolchainType
    {
        DotNet,         // dotnet SDK (NET 5+)
        MSBuild,        // MSBuild (VS 附带)
        VCToolset,      // MSVC cl.exe (C++ 编译器)
        Arduino,        // Arduino CLI
        Unknown
    }

    /// <summary>
    /// 单个工具链的描述信息
    /// </summary>
    public sealed class ToolchainInfo
    {
        public string DisplayName { get; set; }
        public ToolchainType Type { get; set; }
        public string ExecutablePath { get; set; }
        public string Version { get; set; }
        public string Arch { get; set; } = "x64";
        public string VcVarsPath { get; set; }
        public string VsInstallDir { get; set; }
        public string VsEdition { get; set; }
        public bool IsAvailable { get; set; }
        public DateTime LastVerified { get; set; }
    }

    /// <summary>
    /// CAD 版本目标（一次开发多版本编译）
    /// </summary>
    public sealed class CadVersionTarget
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string CadName { get; set; } = "AutoCAD";
        public string CadVersion { get; set; } = "2024";
        public string TargetFramework { get; set; } = "net48";
        public string ArxSdkPath { get; set; }
        public string ObjectArxIncDir { get; set; }
        public string ObjectArxLibDir { get; set; }
        public string OutputSubDir { get; set; }
        public bool IsEnabled { get; set; } = true;
        public string AdditionalIncludeDirs { get; set; }
        public string AdditionalLibDirs { get; set; }
        public string DefineConstants { get; set; }
    }

    /// <summary>
    /// UG(NX) 开发配置
    /// </summary>
    public sealed class NxDevConfig
    {
        public string NxInstallDir { get; set; }
        public string NxUgOpenDir { get; set; }
        public string NxVersion { get; set; }
        public string ApiType { get; set; } = "NXOpen"; // NXOpen, UFUNC, GRIP
        public string Language { get; set; } = "C#";   // C#, C++, Java
        public string TargetFramework { get; set; } = "net48";
        public string OutputDir { get; set; }
        public bool EnableJournal { get; set; } = true;
        public bool EnableUiStyler { get; set; } = true;
    }

    /// <summary>
    /// 编译工具链发现与管理服务
    /// 自动搜索本机安装的 Visual Studio / MSBuild / cl.exe / dotnet
    /// </summary>
    public sealed class ToolchainDiscoveryService
    {
        private static readonly Lazy<ToolchainDiscoveryService> _instance =
            new Lazy<ToolchainDiscoveryService>(() => new ToolchainDiscoveryService());
        public static ToolchainDiscoveryService Instance => _instance.Value;

        private readonly List<ToolchainInfo> _toolchains = new List<ToolchainInfo>();
        private ToolchainInfo _preferred;
        public ToolchainInfo Preferred => _preferred;
        public List<ToolchainInfo> AllToolchains => _toolchains.ToList();

        private ToolchainDiscoveryService() { }

        // ───────────────────────────────────────────────────────────
        //  自动搜索
        // ───────────────────────────────────────────────────────────

        /// <summary>
        /// 扫描本机所有可用编译器工具链
        /// </summary>
        public List<ToolchainInfo> DiscoverAll()
        {
            _toolchains.Clear();

            // 1. dotnet SDK
            DiscoverDotNet();

            // 2. Visual Studio 安装目录（vswhere）
            DiscoverVisualStudio();

            // 3. 独立 MSBuild
            DiscoverStandaloneMSBuild();

            // 4. MSVC C++ 编译器
            DiscoverVCToolset();

            // 选择首选工具链
            SelectPreferred();

            return _toolchains.ToList();
        }

        private void DiscoverDotNet()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using var proc = Process.Start(psi);
                if (proc == null) return;
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(5000);
                if (!string.IsNullOrEmpty(output))
                {
                    _toolchains.Add(new ToolchainInfo
                    {
                        DisplayName = ".NET SDK " + output,
                        Type = ToolchainType.DotNet,
                        ExecutablePath = "dotnet",
                        Version = output,
                        IsAvailable = true,
                        LastVerified = DateTime.Now
                    });
                }
            }
            catch { }
        }

        private void DiscoverVisualStudio()
        {
            // vswhere.exe 通常在 ProgramData
            string vswhere = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft Visual Studio", "Installer", "vswhere.exe");

            if (!File.Exists(vswhere))
            {
                // 尝试 32 位路径
                vswhere = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "Microsoft Visual Studio", "Installer", "vswhere.exe");
            }

            if (File.Exists(vswhere))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = vswhere,
                        Arguments = "-all -format json -products *",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        StandardOutputEncoding = Encoding.UTF8
                    };
                    using var proc = Process.Start(psi);
                    if (proc == null) return;
                    string json = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(5000);

                    // 解析 JSON 中的安装路径
                    var matches = Regex.Matches(json, @"""installationPath""\s*:\s*""([^""]+)""");
                    var verMatches = Regex.Matches(json, @"""installationVersion""\s*:\s*""([^""]+)""");
                    var dispMatches = Regex.Matches(json, @"""displayName""\s*:\s*""([^""]+)""");

                    for (int i = 0; i < matches.Count; i++)
                    {
                        string installDir = matches[i].Groups[1].Value;
                        string version = i < verMatches.Count ? verMatches[i].Groups[1].Value : "";
                        string display = i < dispMatches.Count ? dispMatches[i].Groups[1].Value : "Visual Studio";
                        string edition = Regex.Match(display, @"\b(Enterprise|Professional|Community|BuildTools)\b").Groups[1].Value;

                        // MSBuild 路径
                        string msbuild = Path.Combine(installDir, "MSBuild", "Current", "Bin", "MSBuild.exe");
                        if (!File.Exists(msbuild))
                            msbuild = Path.Combine(installDir, "MSBuild", "15.0", "Bin", "MSBuild.exe");

                        string vcvars = Path.Combine(installDir, "VC", "Auxiliary", "Build", "vcvarsall.bat");
                        string clExe = Path.Combine(installDir, "VC", "Tools", "MSVC");

                        _toolchains.Add(new ToolchainInfo
                        {
                            DisplayName = display + " " + version,
                            Type = ToolchainType.MSBuild,
                            ExecutablePath = File.Exists(msbuild) ? msbuild : installDir,
                            Version = version,
                            VsInstallDir = installDir,
                            VsEdition = edition,
                            VcVarsPath = File.Exists(vcvars) ? vcvars : null,
                            IsAvailable = true,
                            LastVerified = DateTime.Now
                        });

                        // 搜索 MSVC 编译器版本目录
                        if (Directory.Exists(clExe))
                        {
                            foreach (var dir in Directory.GetDirectories(clExe))
                            {
                                string cl = Path.Combine(dir, "bin", "Hostx64", "x64", "cl.exe");
                                if (File.Exists(cl))
                                {
                                    string ver = Path.GetFileName(dir);
                                    _toolchains.Add(new ToolchainInfo
                                    {
                                        DisplayName = "MSVC " + ver + " (x64)",
                                        Type = ToolchainType.VCToolset,
                                        ExecutablePath = cl,
                                        Version = ver,
                                        Arch = "x64",
                                        VcVarsPath = File.Exists(vcvars) ? vcvars : null,
                                        VsInstallDir = installDir,
                                        VsEdition = edition,
                                        IsAvailable = true,
                                        LastVerified = DateTime.Now
                                    });
                                }

                                string cl86 = Path.Combine(dir, "bin", "Hostx64", "x86", "cl.exe");
                                if (File.Exists(cl86))
                                {
                                    string ver = Path.GetFileName(dir);
                                    _toolchains.Add(new ToolchainInfo
                                    {
                                        DisplayName = "MSVC " + ver + " (x86)",
                                        Type = ToolchainType.VCToolset,
                                        ExecutablePath = cl86,
                                        Version = ver,
                                        Arch = "x86",
                                        VcVarsPath = File.Exists(vcvars) ? vcvars : null,
                                        VsInstallDir = installDir,
                                        VsEdition = edition,
                                        IsAvailable = true,
                                        LastVerified = DateTime.Now
                                    });
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // 如果 vswhere 没找到，尝试常见路径
            if (!_toolchains.Any(t => t.Type == ToolchainType.MSBuild))
            {
                string[] knownPaths =
                {
                    @"C:\Program Files\Microsoft Visual Studio\2022\Community",
                    @"C:\Program Files\Microsoft Visual Studio\2022\Professional",
                    @"C:\Program Files\Microsoft Visual Studio\2022\Enterprise",
                    @"C:\Program Files\Microsoft Visual Studio\2022\BuildTools",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Community",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Professional",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2019\Enterprise",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2017\Community",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2017\Professional",
                    @"C:\Program Files (x86)\Microsoft Visual Studio\2017\Enterprise",
                };

                foreach (var dir in knownPaths)
                {
                    if (Directory.Exists(dir))
                    {
                        string msbuild = Path.Combine(dir, "MSBuild", "Current", "Bin", "MSBuild.exe");
                        if (!File.Exists(msbuild))
                            msbuild = Path.Combine(dir, "MSBuild", "15.0", "Bin", "MSBuild.exe");

                        string vcvars = Path.Combine(dir, "VC", "Auxiliary", "Build", "vcvarsall.bat");

                        _toolchains.Add(new ToolchainInfo
                        {
                            DisplayName = "Visual Studio " + new DirectoryInfo(dir).Parent?.Name + " " + new DirectoryInfo(dir).Name,
                            Type = ToolchainType.MSBuild,
                            ExecutablePath = File.Exists(msbuild) ? msbuild : dir,
                            Version = new DirectoryInfo(dir).Parent?.Name,
                            VsInstallDir = dir,
                            VsEdition = new DirectoryInfo(dir).Name,
                            VcVarsPath = File.Exists(vcvars) ? vcvars : null,
                            IsAvailable = true,
                            LastVerified = DateTime.Now
                        });
                    }
                }
            }
        }

        private void DiscoverStandaloneMSBuild()
        {
            // .NET Framework 自带的 MSBuild (v4.x)
            string[] frameworkMsbuild =
            {
                @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe",
                @"C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe",
            };

            foreach (var path in frameworkMsbuild)
            {
                if (File.Exists(path) && !_toolchains.Any(t => t.ExecutablePath == path))
                {
                    _toolchains.Add(new ToolchainInfo
                    {
                        DisplayName = "MSBuild .NET Framework",
                        Type = ToolchainType.MSBuild,
                        ExecutablePath = path,
                        Version = "4.0",
                        IsAvailable = true,
                        LastVerified = DateTime.Now
                    });
                }
            }
        }

        private void DiscoverVCToolset()
        {
            // 如果已经通过 VS 发现了 MSVC 编译器，跳过
            if (_toolchains.Any(t => t.Type == ToolchainType.VCToolset)) return;

            // 尝试 Windows SDK 中的 cl.exe
            string[] sdkPaths =
            {
                @"C:\Program Files (x86)\Windows Kits\10\bin",
                @"C:\Program Files\Windows Kits\10\bin",
            };

            foreach (var sdkPath in sdkPaths)
            {
                if (!Directory.Exists(sdkPath)) continue;
                foreach (var dir in Directory.GetDirectories(sdkPath))
                {
                    string cl = Path.Combine(dir, "x64", "cl.exe");
                    if (File.Exists(cl))
                    {
                        _toolchains.Add(new ToolchainInfo
                        {
                            DisplayName = "Windows SDK cl.exe " + Path.GetFileName(dir),
                            Type = ToolchainType.VCToolset,
                            ExecutablePath = cl,
                            Version = Path.GetFileName(dir),
                            Arch = "x64",
                            IsAvailable = true,
                            LastVerified = DateTime.Now
                        });
                    }
                }
            }
        }

        private void SelectPreferred()
        {
            // 优先级：dotnet > VS MSBuild > Framework MSBuild > VC
            _preferred = _toolchains.FirstOrDefault(t => t.Type == ToolchainType.DotNet)
                      ?? _toolchains.FirstOrDefault(t => t.Type == ToolchainType.MSBuild && t.VsInstallDir != null)
                      ?? _toolchains.FirstOrDefault(t => t.Type == ToolchainType.MSBuild)
                      ?? _toolchains.FirstOrDefault(t => t.Type == ToolchainType.VCToolset)
                      ?? _toolchains.FirstOrDefault();
        }

        // ───────────────────────────────────────────────────────────
        //  CAD 多版本目标管理
        // ───────────────────────────────────────────────────────────

        /// <summary>
        /// 自动搜索 ObjectARX SDK 安装路径
        /// </summary>
        public List<CadVersionTarget> AutoDetectCadVersions()
        {
            var targets = new List<CadVersionTarget>();
            // 搜索常见 ObjectARX SDK 路径
            string[] searchDirs =
            {
                @"C:\ObjectARX",
                @"C:\ObjectARX 20XX",
                @"D:\ObjectARX",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Autodesk"),
            };

            foreach (var baseDir in searchDirs)
            {
                if (!Directory.Exists(baseDir)) continue;
                foreach (var dir in Directory.GetDirectories(baseDir))
                {
                    string name = Path.GetFileName(dir);
                    var verMatch = Regex.Match(name, @"(\d{4})|inc-r(\d+)|arx(\d+)", RegexOptions.IgnoreCase);
                    if (verMatch.Success)
                    {
                        string version = verMatch.Groups[1].Success ? verMatch.Groups[1].Value :
                                         verMatch.Groups[2].Success ? "20" + verMatch.Groups[2].Value :
                                         verMatch.Groups[3].Value;
                        string incDir = Path.Combine(dir, "inc");
                        string libDir = Path.Combine(dir, "lib-x64");
                        if (!Directory.Exists(incDir)) incDir = Path.Combine(dir, "include");
                        if (!Directory.Exists(libDir)) libDir = Path.Combine(dir, "lib");

                        targets.Add(new CadVersionTarget
                        {
                            CadName = "AutoCAD",
                            CadVersion = version,
                            TargetFramework = int.TryParse(version, out int yr) && yr >= 2025 ? "net8.0" : "net48",
                            ArxSdkPath = dir,
                            ObjectArxIncDir = Directory.Exists(incDir) ? incDir : null,
                            ObjectArxLibDir = Directory.Exists(libDir) ? libDir : null,
                            OutputSubDir = "CAD" + version,
                            IsEnabled = true
                        });
                    }
                }
            }

            // 如果没找到，添加默认目标
            if (targets.Count == 0)
            {
                targets.Add(new CadVersionTarget
                {
                    CadName = "AutoCAD",
                    CadVersion = "2024",
                    TargetFramework = "net48",
                    OutputSubDir = "CAD2024",
                    IsEnabled = true
                });
            }

            return targets;
        }

        /// <summary>
        /// 自动检测本机安装的 AutoCAD 版本
        /// </summary>
        public List<string> AutoDetectInstalledAutoCAD()
        {
            var versions = new List<string>();
            string[] regKeys =
            {
                @"SOFTWARE\Autodesk\AutoCAD",
                @"SOFTWARE\Autodesk\AutoCAD\R24.0",
                @"SOFTWARE\Autodesk\AutoCAD\R23.1",
                @"SOFTWARE\Autodesk\AutoCAD\R23.0",
            };

            foreach (var key in regKeys)
            {
                try
                {
                    using var rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
                    if (rk != null)
                    {
                        foreach (var sub in rk.GetSubKeyNames())
                        {
                            using var sk = rk.OpenSubKey(sub);
                            if (sk?.GetValue("ProductName") is string prod && !versions.Contains(prod))
                                versions.Add(prod);
                        }
                    }
                }
                catch { }
            }

            // 搜索安装目录
            string[] installPaths =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Autodesk"),
            };
            foreach (var p in installPaths)
            {
                if (!Directory.Exists(p)) continue;
                foreach (var dir in Directory.GetDirectories(p))
                {
                    string name = Path.GetFileName(dir);
                    if (name.Contains("AutoCAD") || name.Contains("acad"))
                        if (!versions.Contains(name)) versions.Add(name);
                }
            }
            return versions;
        }

        /// <summary>
        /// 自动检测 NX 安装路径
        /// </summary>
        public NxDevConfig AutoDetectNx()
        {
            var config = new NxDevConfig();

            // 搜索常见 NX 安装路径
            string[] nxPaths =
            {
                @"C:\Program Files\Siemens\NX",
                @"C:\Program Files\UGS\NX",
                @"D:\Program Files\Siemens\NX",
                @"D:\UGS\NX",
                @"C:\Siemens\NX",
            };

            foreach (var baseDir in nxPaths)
            {
                if (!Directory.Exists(baseDir)) continue;
                foreach (var dir in Directory.GetDirectories(baseDir))
                {
                    string name = Path.GetFileName(dir);
                    var verMatch = Regex.Match(name, @"(\d+(?:\.\d+)?)");
                    if (verMatch.Success)
                    {
                        config.NxInstallDir = dir;
                        config.NxVersion = verMatch.Groups[1].Value;
                        config.NxUgOpenDir = Path.Combine(dir, "ugopen");
                        if (!Directory.Exists(config.NxUgOpenDir))
                            config.NxUgOpenDir = Path.Combine(dir, "UGOPEN");
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(config.NxInstallDir)) break;
            }

            // 搜索注册表
            if (string.IsNullOrEmpty(config.NxInstallDir))
            {
                try
                {
                    using var rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Unigraphics Solutions\NX");
                    if (rk?.GetValue("UGII_BASE_DIR") is string baseDir && Directory.Exists(baseDir))
                    {
                        config.NxInstallDir = baseDir;
                        config.NxUgOpenDir = Path.Combine(baseDir, "ugopen");
                        var dirs = Directory.GetDirectories(baseDir);
                        foreach (var d in dirs)
                        {
                            var m = Regex.Match(Path.GetFileName(d), @"(\d+(?:\.\d+)?)");
                            if (m.Success) { config.NxVersion = m.Groups[1].Value; break; }
                        }
                    }
                }
                catch { }
            }

            config.OutputDir = Path.Combine(config.NxInstallDir ?? "", "UGII", "USERPATH");
            return config;
        }

        /// <summary>
        /// 生成 MSBuild 调用命令
        /// </summary>
        public string BuildMSBuildCommand(string projectPath, BuildConfiguration config,
            CadVersionTarget cadTarget = null, string extraArgs = null)
        {
            var tc = Preferred?.Type == ToolchainType.MSBuild ? Preferred : AllToolchains.FirstOrDefault(t => t.Type == ToolchainType.MSBuild);
            if (tc == null) return null;

            var sb = new StringBuilder();
            sb.Append("\"" + tc.ExecutablePath + "\"");
            sb.Append(" \"" + projectPath + "\"");
            sb.Append(" /p:Configuration=" + (config == BuildConfiguration.Release ? "Release" : "Debug"));

            if (cadTarget != null)
            {
                sb.Append(" /p:CADVersion=" + cadTarget.CadVersion);
                sb.Append(" /p:TargetFramework=" + cadTarget.TargetFramework);
                if (!string.IsNullOrEmpty(cadTarget.ObjectArxIncDir))
                    sb.Append(" /p:ObjectArxIncDir=\"" + cadTarget.ObjectArxIncDir + "\"");
                if (!string.IsNullOrEmpty(cadTarget.ObjectArxLibDir))
                    sb.Append(" /p:ObjectArxLibDir=\"" + cadTarget.ObjectArxLibDir + "\"");
                if (!string.IsNullOrEmpty(cadTarget.DefineConstants))
                    sb.Append(" /p:DefineConstants=\"" + cadTarget.DefineConstants + "\"");
            }

            if (!string.IsNullOrEmpty(extraArgs)) sb.Append(" " + extraArgs);
            sb.Append(" /m /v:minimal");
            return sb.ToString();
        }

        /// <summary>
        /// 生成 C++ ARX 编译命令 (vcvarsall + cl)
        /// </summary>
        public string BuildArxCompileCommand(string sourceFile, CadVersionTarget cadTarget,
            string outputDir = null, string extraIncludes = null)
        {
            var vcToolset = AllToolchains.FirstOrDefault(t => t.Type == ToolchainType.VCToolset);
            if (vcToolset == null || string.IsNullOrEmpty(vcToolset.VcVarsPath)) return null;

            var sb = new StringBuilder();
            sb.Append("call \"" + vcToolset.VcVarsPath + "\" " + vcToolset.Arch);
            sb.Append(" && cl /c /MD /EHsc");
            sb.Append(" /D_WIN64 /D_AFXEXT /D_AFXDLL");

            if (cadTarget != null)
            {
                if (!string.IsNullOrEmpty(cadTarget.ObjectArxIncDir))
                    sb.Append(" /I\"" + cadTarget.ObjectArxIncDir + "\"");
                sb.Append(" /D_ADRX_" + cadTarget.CadVersion);
                if (!string.IsNullOrEmpty(cadTarget.DefineConstants))
                    foreach (var d in cadTarget.DefineConstants.Split(';', StringSplitOptions.RemoveEmptyEntries))
                        sb.Append(" /D" + d.Trim());
            }

            if (!string.IsNullOrEmpty(extraIncludes))
                foreach (var inc in extraIncludes.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    sb.Append(" /I\"" + inc.Trim() + "\"");

            sb.Append(" \"" + sourceFile + "\"");

            if (!string.IsNullOrEmpty(outputDir))
                sb.Append(" /Fo\"" + outputDir + "\\\"");

            if (cadTarget != null && !string.IsNullOrEmpty(cadTarget.ObjectArxLibDir))
                sb.Append(" /link /LIBPATH:\"" + cadTarget.ObjectArxLibDir + "\"");

            return sb.ToString();
        }

        /// <summary>
        /// 批量编译多个 CAD 版本
        /// </summary>
        public List<BatchBuildResult> BatchBuildForMultipleCadVersions(
            string projectPath, BuildConfiguration config, List<CadVersionTarget> targets,
            Action<string> onOutput = null)
        {
            var results = new List<BatchBuildResult>();
            foreach (var target in targets.Where(t => t.IsEnabled))
            {
                onOutput?.Invoke(">>> 编译 " + target.CadName + " " + target.CadVersion + " ...");
                var result = new BatchBuildResult { CadTarget = target };
                try
                {
                    string cmd = BuildMSBuildCommand(projectPath, config, target);
                    if (cmd == null)
                    {
                        result.Success = false;
                        result.Output = "未找到可用的 MSBuild 工具链";
                        results.Add(result);
                        continue;
                    }

                    var psi = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c " + cmd,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                        WorkingDirectory = Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory
                    };

                    using var proc = Process.Start(psi);
                    if (proc == null)
                    {
                        result.Success = false;
                        result.Output = "无法启动进程";
                        results.Add(result);
                        continue;
                    }

                    var sb = new StringBuilder();
                    while (!proc.StandardOutput.EndOfStream)
                    {
                        string line = proc.StandardOutput.ReadLine();
                        sb.AppendLine(line);
                        onOutput?.Invoke(line);
                    }
                    string err = proc.StandardError.ReadToEnd();
                    if (!string.IsNullOrEmpty(err)) { sb.AppendLine(err); onOutput?.Invoke(err); }
                    proc.WaitForExit();

                    result.Success = proc.ExitCode == 0;
                    result.ExitCode = proc.ExitCode;
                    result.Output = sb.ToString();
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.Output = ex.Message;
                }
                results.Add(result);
            }
            return results;
        }

        /// <summary>
        /// 生成 vcvarsall 环境变量
        /// </summary>
        public Dictionary<string, string> GetVcVarsEnvironment(string arch = "x64")
        {
            var env = new Dictionary<string, string>();
            var vcToolset = AllToolchains.FirstOrDefault(t => t.Type == ToolchainType.VCToolset && t.Arch == arch);
            if (vcToolset == null || string.IsNullOrEmpty(vcToolset.VcVarsPath)) return env;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c call \"" + vcToolset.VcVarsPath + "\" " + arch + " && set",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using var proc = Process.Start(psi);
                if (proc == null) return env;
                string output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(10000);

                foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var idx = line.IndexOf('=');
                    if (idx > 0)
                    {
                        string key = line.Substring(0, idx).Trim();
                        string val = line.Substring(idx + 1).Trim();
                        env[key] = val;
                    }
                }
            }
            catch { }
            return env;
        }

        /// <summary>
        /// 生成 NX Open C# 项目模板
        /// </summary>
        public string GenerateNxOpenCsproj(NxDevConfig config, string projectName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
            sb.AppendLine("  <PropertyGroup>");
            sb.AppendLine("    <OutputType>Library</OutputType>");
            sb.AppendLine("    <TargetFramework>" + (config.TargetFramework ?? "net48") + "</TargetFramework>");
            sb.AppendLine("    <AssemblyName>" + projectName + "</AssemblyName>");
            sb.AppendLine("    <UseWindowsForms>true</UseWindowsForms>");
            sb.AppendLine("  </PropertyGroup>");
            if (!string.IsNullOrEmpty(config.NxUgOpenDir))
            {
                sb.AppendLine("  <ItemGroup>");
                sb.AppendLine("    <Reference Include=\"NXOpen\">");
                sb.AppendLine("      <HintPath>" + Path.Combine(config.NxUgOpenDir, "NXOpen.dll") + "</HintPath>");
                sb.AppendLine("    </Reference>");
                sb.AppendLine("    <Reference Include=\"NXOpen.UF\">");
                sb.AppendLine("      <HintPath>" + Path.Combine(config.NxUgOpenDir, "NXOpen.UF.dll") + "</HintPath>");
                sb.AppendLine("    </Reference>");
                sb.AppendLine("    <Reference Include=\"NXOpen.Utilities\">");
                sb.AppendLine("      <HintPath>" + Path.Combine(config.NxUgOpenDir, "NXOpen.Utilities.dll") + "</HintPath>");
                sb.AppendLine("    </Reference>");
                sb.AppendLine("  </ItemGroup>");
            }
            sb.AppendLine("  <ItemGroup>");
            sb.AppendLine("    <PackageReference Include=\"System.Data.SQLite\" Version=\"1.0.118\" />");
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine("</Project>");
            return sb.ToString();
        }

        /// <summary>
        /// 生成 ARX C++ 项目模板 (vcxproj)
        /// </summary>
        public string GenerateArxVcxproj(string projectName, CadVersionTarget cadTarget, ToolchainInfo vcToolset)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<Project DefaultTargets=\"Build\" ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">");
            sb.AppendLine("  <ItemGroup Label=\"ProjectConfigurations\">");
            sb.AppendLine("    <ProjectConfiguration Include=\"Debug|x64\">");
            sb.AppendLine("      <Configuration>Debug</Configuration>");
            sb.AppendLine("      <Platform>x64</Platform>");
            sb.AppendLine("    </ProjectConfiguration>");
            sb.AppendLine("    <ProjectConfiguration Include=\"Release|x64\">");
            sb.AppendLine("      <Configuration>Release</Configuration>");
            sb.AppendLine("      <Platform>x64</Platform>");
            sb.AppendLine("    </ProjectConfiguration>");
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine("  <PropertyGroup Label=\"Globals\">");
            sb.AppendLine("    <VCProjectVersion>" + (vcToolset?.Version ?? "14.3") + "</VCProjectVersion>");
            sb.AppendLine("    <ProjectGuid>{" + Guid.NewGuid().ToString().ToUpper() + "}</ProjectGuid>");
            sb.AppendLine("    <Keyword>Win32Proj</Keyword>");
            sb.AppendLine("    <RootNamespace>" + projectName + "</RootNamespace>");
            sb.AppendLine("    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>");
            sb.AppendLine("  </PropertyGroup>");
            sb.AppendLine("  <Import Project=\"$(VCToolsPath)\\Microsoft.Cpp.default.props\" />");
            sb.AppendLine("  <PropertyGroup Label=\"Configuration\">");
            sb.AppendLine("    <ConfigurationType>DynamicLibrary</ConfigurationType>");
            sb.AppendLine("    <UseDebugLibraries>false</UseDebugLibraries>");
            sb.AppendLine("    <PlatformToolset>v143</PlatformToolset>");
            sb.AppendLine("  </PropertyGroup>");
            sb.AppendLine("  <Import Project=\"$(VCToolsPath)\\Microsoft.Cpp.props\" />");
            sb.AppendLine("  <ItemDefinitionGroup>");
            sb.AppendLine("    <ClCompile>");
            if (!string.IsNullOrEmpty(cadTarget.ObjectArxIncDir))
                sb.AppendLine("      <AdditionalIncludeDirectories>" + cadTarget.ObjectArxIncDir + ";%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories>");
            sb.AppendLine("      <PreprocessorDefinitions>_WIN64;_AFXEXT;_AFXDLL;_ADRX_" + cadTarget.CadVersion + ";%(PreprocessorDefinitions)</PreprocessorDefinitions>");
            sb.AppendLine("      <LanguageStandard>stdcpp17</LanguageStandard>");
            sb.AppendLine("    </ClCompile>");
            sb.AppendLine("    <Link>");
            if (!string.IsNullOrEmpty(cadTarget.ObjectArxLibDir))
                sb.AppendLine("      <AdditionalLibraryDirectories>" + cadTarget.ObjectArxLibDir + ";%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>");
            sb.AppendLine("      <SubSystem>Windows</SubSystem>");
            sb.AppendLine("    </Link>");
            sb.AppendLine("  </ItemDefinitionGroup>");
            sb.AppendLine("  <ItemGroup>");
            sb.AppendLine("    <ClCompile Include=\"" + projectName + ".cpp\" />");
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine("  <Import Project=\"$(VCToolsPath)\\Microsoft.Cpp.targets\" />");
            sb.AppendLine("</Project>");
            return sb.ToString();
        }

        /// <summary>
        /// 生成 ARX 入口文件模板
        /// </summary>
        public string GenerateArxEntryPoint(string projectName)
        {
            var safeName = projectName.Replace("-", "_");
            var upperName = projectName.Replace("-", "").ToUpper();
            var sb = new StringBuilder();
            sb.AppendLine("#include \"aced.h\"");
            sb.AppendLine("#include \"rxregsvc.h\"");
            sb.AppendLine();
            sb.AppendLine("// " + projectName + " — AutoCAD ARX 入口");
            sb.AppendLine();
            sb.AppendLine("static void " + safeName + "_cmd()");
            sb.AppendLine("{");
            sb.AppendLine("    acutPrintf(_T(\"\\n" + projectName + " loaded.\\n\"));");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("extern \"C\" AcRx::AppRetCode");
            sb.AppendLine("acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)");
            sb.AppendLine("{");
            sb.AppendLine("    switch (msg)");
            sb.AppendLine("    {");
            sb.AppendLine("    case AcRx::kInitAppMsg:");
            sb.AppendLine("        acrxUnlockApplication(pkt);");
            sb.AppendLine("        acrxRegisterAppMDIAware(pkt);");
            sb.AppendLine("        acedRegCmds->addCommand(_T(\"" + upperName + "_GROUP\"),");
            sb.AppendLine("            _T(\"" + upperName + "\"),");
            sb.AppendLine("            _T(\"" + upperName + "\"),");
            sb.AppendLine("            ACRX_CMD_MODAL, " + safeName + "_cmd);");
            sb.AppendLine("        break;");
            sb.AppendLine("    case AcRx::kUnloadAppMsg:");
            sb.AppendLine("        acedRegCmds->removeGroup(_T(\"" + upperName + "_GROUP\"));");
            sb.AppendLine("        break;");
            sb.AppendLine("    }");
            sb.AppendLine("    return AcRx::kRetOK;");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// 生成 NX Open C# 入口文件模板
        /// </summary>
        public string GenerateNxOpenEntryPoint(string projectName)
        {
            var nxVer = AutoDetectNx().NxVersion ?? "XX";
            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using NXOpen;");
            sb.AppendLine("using NXOpen.UF;");
            sb.AppendLine();
            sb.AppendLine("namespace " + projectName);
            sb.AppendLine("{");
            sb.AppendLine("    public class Program");
            sb.AppendLine("    {");
            sb.AppendLine("        private static Session theSession;");
            sb.AppendLine("        private static UFSession theUfSession;");
            sb.AppendLine();
            sb.AppendLine("        public static int Main(string[] args)");
            sb.AppendLine("        {");
            sb.AppendLine("            int retCode = 0;");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine("                theSession = Session.GetSession();");
            sb.AppendLine("                theUfSession = UFSession.GetUFSession();");
            sb.AppendLine();
            sb.AppendLine("                UI.GetUI().NXMessageBox.Show(");
            sb.AppendLine("                    \"" + projectName + "\",");
            sb.AppendLine("                    NXMessageBox.DialogType.Information,");
            sb.AppendLine("                    \"" + projectName + " \u5df2\u52a0\u8f7d \u2014 NX " + nxVer + "\");");
            sb.AppendLine();
            sb.AppendLine("                // TODO: \u6dfb\u52a0\u4f60\u7684 NX Open \u903b\u8f91");
            sb.AppendLine("            }");
            sb.AppendLine("            catch (NXOpen.NXException ex)");
            sb.AppendLine("            {");
            sb.AppendLine("                UI.GetUI().NXMessageBox.Show(\"Error\", NXMessageBox.DialogType.Error, ex.Message);");
            sb.AppendLine("                retCode = 1;");
            sb.AppendLine("            }");
            sb.AppendLine("            return retCode;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    /// <summary>
    /// 批量编译结果
    /// </summary>
    public sealed class BatchBuildResult
    {
        public CadVersionTarget CadTarget { get; set; }
        public bool Success { get; set; }
        public int ExitCode { get; set; }
        public string Output { get; set; }
        public DateTime CompletedAt { get; set; } = DateTime.Now;
    }
}
