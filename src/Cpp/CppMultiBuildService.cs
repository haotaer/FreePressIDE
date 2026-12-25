using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Cpp
{
    /// <summary>一个可参与跨版本编译的 ObjectARX SDK（R20.0 ~ R25.0 ...）。</summary>
    public sealed class CppArxSdkInfo
    {
        public string Root;
        public string Name;
        public int Major;
        public string LibDir;

        public string VersionLabel
        {
            get { return "R" + Major + ".0"; }
        }

        public string DisplayLabel
        {
            get { return VersionLabel + "（acdb" + Major + ".lib）"; }
        }
    }

    /// <summary>多版本编译队列里的一个编译变体（SDK 版本 × C++ 工具集）。</summary>
    public sealed class CppBuildVariant
    {
        public string Label;
        public string SdkLabel;
        public string Toolset;
        public string TargetName;
        public string TargetExt;
        public string OutputDir;
        public string IntDir;
        public string LogFile;
        public string ExpectedOutput;
        public string ExtraArgs;
        public CppArxSdkInfo Sdk;
    }

    /// <summary>一次「多版本同时编译」的完整计划。</summary>
    public sealed class CppMultiBuildPlan
    {
        public bool IsArx;
        public string ConfigName;
        public string Platform;
        public List<CppBuildVariant> Variants = new List<CppBuildVariant>();
        public List<string> Notes = new List<string>();

        public string SummaryText()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("多版本编译计划：").Append(ConfigName).Append('|').Append(Platform)
                .Append("，共 ").Append(Variants.Count).Append(" 个变体");
            return sb.ToString();
        }
    }

    /// <summary>
    /// C++ 跨版本同时编译服务：把 ARX 项目「一份工程 + 参数化 MSBuild 调用」的做法搬到 IDE 内。
    /// 一次编译可以同时遍历本机所有可用 ObjectARX SDK（R20.0 ~ R25.0 ...）和所有可用 C++ 工具集
    /// （v141/v142/v143/v145 ...），每个变体使用独立的 TargetName / OutDir / IntDir / build.log，
    /// 互不覆盖；任一版本失败不会中断其余版本，最后汇总成功/失败清单。
    /// </summary>
    public static class CppMultiBuildService
    {
        private static readonly string[] ArxRootCandidates =
        {
            @"D:\ObjectARX",
            @"C:\ObjectARX",
            @"D:\Program Files\ObjectARX",
            @"C:\Program Files\ObjectARX"
        };

        // ---------------- SDK / 工具集探测 ----------------

        /// <summary>
        /// 找出本机所有可用 ObjectARX SDK：扫描 ObjectArxRoot 与 D:\ObjectARX、C:\ObjectARX 下
        /// 每个子目录，只要 lib-x64 或 lib-win-x64 下存在 acdbNN.lib 就识别为 RN.0。
        /// 同一主版本只保留一个（环境变量指定的优先）。
        /// </summary>
        public static List<CppArxSdkInfo> FindObjectArxSdks()
        {
            var result = new List<CppArxSdkInfo>();
            var seen = new HashSet<int>();
            string envRoot = Environment.GetEnvironmentVariable("ObjectArxRoot");
            if (!string.IsNullOrWhiteSpace(envRoot))
            {
                string trimmed = envRoot.Trim().Trim('"');
                CppArxSdkInfo envSdk = TryReadSdk(trimmed);
                if (envSdk != null)
                {
                    AddUnique(result, seen, envSdk);
                }
                else if (Directory.Exists(trimmed))
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(trimmed).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                        {
                            AddUnique(result, seen, TryReadSdk(sub));
                        }
                    }
                    catch
                    {
                    }
                }
            }

            foreach (string baseDir in ArxRootCandidates)
            {
                if (!Directory.Exists(baseDir))
                {
                    continue;
                }
                AddUnique(result, seen, TryReadSdk(baseDir));
                try
                {
                    foreach (string sub in Directory.GetDirectories(baseDir))
                    {
                        AddUnique(result, seen, TryReadSdk(sub));
                    }
                }
                catch
                {
                }
            }

            if (result.Count == 0)
            {
                string detected = CppApiCatalog.DetectObjectArxRoot();
                AddUnique(result, seen, TryReadSdk(detected));
            }

            return result.OrderBy(s => s.Major).ToList();
        }

        private static void AddUnique(List<CppArxSdkInfo> list, HashSet<int> seen, CppArxSdkInfo sdk)
        {
            if (sdk == null || sdk.Major <= 0 || seen.Contains(sdk.Major))
            {
                return;
            }
            seen.Add(sdk.Major);
            list.Add(sdk);
        }

        private static CppArxSdkInfo TryReadSdk(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return null;
            }
            string libDir = Path.Combine(root, "lib-x64");
            if (!Directory.Exists(libDir))
            {
                libDir = Path.Combine(root, "lib-win-x64");
            }
            if (!Directory.Exists(libDir))
            {
                return null;
            }
            try
            {
                foreach (string f in Directory.GetFiles(libDir, "acdb*.lib"))
                {
                    Match m = Regex.Match(Path.GetFileNameWithoutExtension(f), @"^acdb(\d+)$", RegexOptions.IgnoreCase);
                    if (!m.Success)
                    {
                        continue;
                    }
                    int major;
                    if (!int.TryParse(m.Groups[1].Value, out major) || major <= 0)
                    {
                        continue;
                    }
                    return new CppArxSdkInfo
                    {
                        Root = root.TrimEnd('\\'),
                        Name = Path.GetFileName(root.TrimEnd('\\')),
                        Major = major,
                        LibDir = libDir
                    };
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>本机实际安装的 C++ 工具集（来自 VC\Tools\MSVC 的实际目录，而不是猜）。</summary>
        public static List<string> FindInstalledToolsets(VsInstallInfo vs)
        {
            var list = new List<string>();
            if (vs == null)
            {
                return list;
            }
            foreach (string t in vs.Toolsets)
            {
                if (!string.IsNullOrWhiteSpace(t) && !list.Contains(t, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(t);
                }
            }
            list.Sort(CompareToolset);
            return list;
        }

        private static int CompareToolset(string a, string b)
        {
            int na, nb;
            if (!int.TryParse((a ?? string.Empty).TrimStart('v', 'V'), out na)) na = 0;
            if (!int.TryParse((b ?? string.Empty).TrimStart('v', 'V'), out nb)) nb = 0;
            return na.CompareTo(nb);
        }

        // ---------------- 构建计划 ----------------

        public static CppMultiBuildPlan CreatePlan(CppProjectInfo project, CppProjectConfig config)
        {
            var plan = new CppMultiBuildPlan();
            if (project == null)
            {
                plan.Notes.Add("没有活动的 C++ 工程。");
                return plan;
            }
            string cfg = config != null && !string.IsNullOrEmpty(config.Name) ? config.Name : "Debug";
            string plat = config != null && !string.IsNullOrEmpty(config.Platform) ? config.Platform : "x64";
            plan.ConfigName = cfg;
            plan.Platform = plat;
            plan.IsArx = string.Equals(project.Kind, "ObjectARX", StringComparison.OrdinalIgnoreCase);

            VsInstallInfo vs = CppBuildService.FindVs();
            List<string> toolsets = FindInstalledToolsets(vs);
            if (toolsets.Count == 0)
            {
                string fallback = !string.IsNullOrEmpty(project.PlatformToolset)
                    ? project.PlatformToolset
                    : (vs != null ? vs.LatestToolset : "v143");
                if (!string.IsNullOrEmpty(fallback))
                {
                    toolsets.Add(fallback);
                }
                plan.Notes.Add("未探测到已安装的完整工具集列表，使用工程工具集：" + fallback);
            }
            else
            {
                plan.Notes.Add("可用 C++ 工具集：" + string.Join(" / ", toolsets));
            }

            List<CppArxSdkInfo> sdks = new List<CppArxSdkInfo>();
            bool parameterized = false;
            if (plan.IsArx)
            {
                try
                {
                    string xml = File.ReadAllText(project.Path);
                    parameterized = xml.IndexOf("$(ArxMajor)", StringComparison.Ordinal) >= 0
                        || xml.IndexOf("$(ArxSdkDir)", StringComparison.Ordinal) >= 0;
                }
                catch
                {
                }
                List<CppArxSdkInfo> allSdks = FindObjectArxSdks();
                if (parameterized)
                {
                    sdks.AddRange(allSdks);
                    plan.Notes.Add(allSdks.Count > 0
                        ? "可用 ObjectARX SDK：" + string.Join(" / ", allSdks.Select(s => s.DisplayLabel))
                        : "未找到任何 ObjectARX SDK。");
                }
                else
                {
                    // 旧工程把 SDK 路径与 acdbNN.lib 写死了，换 SDK 参数不会生效：
                    // 只按当前 SDK 编，再叠加所有工具集。
                    CppArxSdkInfo current = allSdks.FirstOrDefault(s => s.Root.Equals(
                        (CppApiCatalog.DetectObjectArxRoot() ?? string.Empty).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        ?? allSdks.FirstOrDefault()
                        ?? TryReadSdk(CppApiCatalog.DetectObjectArxRoot());
                    if (current != null)
                    {
                        sdks.Add(current);
                    }
                    plan.Notes.Add("当前工程未参数化 $(ArxMajor)/$(ArxSdkDir)：只按当前 SDK " +
                        (current != null ? current.DisplayLabel : "（未找到）") +
                        " 编译；新建或升级到最新工程模板后可一次编出全部 ARX 版本。");
                }
            }
            else
            {
                sdks.Add(null);
                plan.Notes.Add("非 ObjectARX 工程：按全部已安装 C++ 工具集同时编译。");
            }

            if (toolsets.Count == 0 || sdks.Count == 0)
            {
                if (sdks.Count == 0)
                {
                    plan.Notes.Add("没有可用的 SDK/工具集，无法生成编译计划。");
                }
                return plan;
            }

            string baseTarget = string.IsNullOrEmpty(project.TargetName) ? project.Name : project.TargetName;
            string ext = ResolveExtension(project, plan.IsArx);
            bool multipleToolsets = toolsets.Count > 1;

            foreach (CppArxSdkInfo sdk in sdks)
            {
                foreach (string toolset in toolsets)
                {
                    string segment = sdk != null ? sdk.VersionLabel : "Cpp";
                    string sdkTag = sdk != null ? "_" + sdk.VersionLabel : string.Empty;
                    string toolsetTag = multipleToolsets ? "_" + toolset : string.Empty;
                    string targetName = baseTarget + sdkTag + toolsetTag;
                    string outDir = Path.Combine(project.Dir, "bin", "multi", segment, toolset, cfg);
                    string intDir = Path.Combine(project.Dir, "obj", "multi", segment, toolset, cfg) + "\\";
                    outDir = EnsureTrailingSlash(outDir);

                    var variant = new CppBuildVariant
                    {
                        Sdk = sdk,
                        SdkLabel = sdk != null ? sdk.VersionLabel : "当前 SDK",
                        Toolset = toolset,
                        TargetName = targetName,
                        TargetExt = ext,
                        OutputDir = outDir,
                        IntDir = intDir,
                        LogFile = Path.Combine(outDir, "build.log"),
                        ExpectedOutput = Path.Combine(outDir, targetName + ext)
                    };
                    variant.Label = (sdk != null ? sdk.VersionLabel + " × " : string.Empty) +
                        toolset + " × " + cfg + "|" + plat;

                    var args = new StringBuilder();
                    args.Append("/p:PlatformToolset=").Append(toolset);
                    if (sdk != null)
                    {
                        args.Append(" /p:ObjectArxRoot=").Append(QuoteValue(sdk.Root));
                        args.Append(" /p:ArxSdkDir=").Append(QuoteValue(sdk.Root));
                        args.Append(" /p:ArxMajor=").Append(sdk.Major);
                        args.Append(" /p:TargetExt=.arx");
                    }
                    // 旧工程可能写着占位值 "10.0"，v141 等旧工具集解析不了；多版本编译时改为本机实际 SDK 版本。
                    string wtpv = project.WindowsTargetPlatformVersion;
                    if (string.IsNullOrWhiteSpace(wtpv) || string.Equals(wtpv.Trim(), "10.0", StringComparison.OrdinalIgnoreCase))
                    {
                        string concreteSdk = CppProjectTemplates.DetectWindowsSdkVersion();
                        if (!string.IsNullOrEmpty(concreteSdk) && !string.Equals(concreteSdk, "10.0", StringComparison.OrdinalIgnoreCase))
                        {
                            args.Append(" /p:WindowsTargetPlatformVersion=").Append(concreteSdk);
                        }
                    }
                    args.Append(" /p:TargetName=").Append(QuoteValue(targetName));
                    // MSBuild 路径参数以反斜杠结尾：把末尾 \ 写成 \\，避免转义闭合引号。
                    args.Append(" /p:OutDir=").Append(QuoteTrailingSlashPath(outDir));
                    args.Append(" /p:IntDir=").Append(QuoteTrailingSlashPath(intDir));
                    variant.ExtraArgs = args.ToString();
                    plan.Variants.Add(variant);
                }
            }
            return plan;
        }

        private static string ResolveExtension(CppProjectInfo project, bool isArx)
        {
            if (isArx)
            {
                return ".arx";
            }
            string ct = project != null ? project.ConfigurationType : null;
            if (!string.IsNullOrEmpty(ct) && ct.IndexOf("Application", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return ".exe";
            }
            return ".dll";
        }

        // ---------------- 执行 ----------------

        public static Process StartVariantBuild(CppProjectInfo project, CppProjectConfig config, CppBuildVariant variant,
            Action<string> onLine)
        {
            if (project == null)
            {
                throw new ArgumentNullException("project");
            }
            if (variant == null)
            {
                throw new ArgumentNullException("variant");
            }
            Directory.CreateDirectory(variant.OutputDir);
            return CppBuildService.Build(project, config, onLine, variant.ExtraArgs, "Build", variant.LogFile);
        }

        /// <summary>编译结束后找该变体的产物（只认本变体的 TargetName，避免拿到上一次旧文件）。</summary>
        public static string ResolveVariantOutput(CppBuildVariant variant)
        {
            if (variant == null)
            {
                return null;
            }
            if (!string.IsNullOrEmpty(variant.ExpectedOutput) && File.Exists(variant.ExpectedOutput))
            {
                return variant.ExpectedOutput;
            }
            if (string.IsNullOrEmpty(variant.OutputDir) || !Directory.Exists(variant.OutputDir))
            {
                return null;
            }
            try
            {
                return Directory.GetFiles(variant.OutputDir, variant.TargetName + ".*")
                    .Where(f =>
                    {
                        string e = Path.GetExtension(f).ToLowerInvariant();
                        return e == ".arx" || e == ".dll" || e == ".exe";
                    })
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static string EnsureTrailingSlash(string dir)
        {
            if (string.IsNullOrEmpty(dir))
            {
                return dir;
            }
            return dir.EndsWith("\\", StringComparison.Ordinal) ? dir : dir + "\\";
        }

        private static string QuoteValue(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static string QuoteTrailingSlashPath(string pathWithSlash)
        {
            string p = EnsureTrailingSlash(pathWithSlash);
            // 末尾单个反斜杠写成两个，Windows 命令行解析后仍是「一个反斜杠 + 正常闭合引号」。
            return "\"" + p + "\\\"";
        }
    }
}