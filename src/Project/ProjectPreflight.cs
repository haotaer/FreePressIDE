using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace FreePressIde.Project
{
    public enum PreflightSeverity
    {
        Info,
        Warning,
        Error
    }

    /// <summary>一条工程体检结果。FixId 非空表示可以一键修复。</summary>
    public sealed class PreflightIssue
    {
        public PreflightSeverity Severity;
        public string Code = string.Empty;
        public string Title = string.Empty;
        public string Detail = string.Empty;
        public string FixId = string.Empty;
        public string FixLabel = string.Empty;

        public string Icon
        {
            get
            {
                switch (Severity)
                {
                    case PreflightSeverity.Error: return "✘";
                    case PreflightSeverity.Warning: return "!";
                    default: return "i";
                }
            }
        }

        public override string ToString()
        {
            return Icon + " " + Title + (string.IsNullOrEmpty(Detail) ? string.Empty : " — " + Detail);
        }
    }

    /// <summary>
    /// 工程体检：在建工程 / 打开工程 / 构建前，把"要用的 SDK、工具链、工程引用"先查一遍。
    ///
    /// 以前这些只能等 MSBuild 报 MSB4019 / LNK1104，用户看不出该改哪里。
    /// 这里把可判定的问题提前找出来，能自动修的给 FixId（一键修复）。
    /// </summary>
    public static class ProjectPreflight
    {
        // ─────────────────────────────────────────────────────────────
        //  入口
        // ─────────────────────────────────────────────────────────────

        public static List<PreflightIssue> Check(string projectPath)
        {
            List<PreflightIssue> issues = new List<PreflightIssue>();
            if (string.IsNullOrWhiteSpace(projectPath) || (!File.Exists(projectPath) && !Directory.Exists(projectPath)))
            {
                issues.Add(Error("PATH", "工程路径不存在", projectPath ?? "(空)", null));
                return issues;
            }

            string error;
            IdeProjectInfo info = IdeProjectInfo.Detect(projectPath, out error);
            if (info == null)
            {
                issues.Add(Error("DETECT", "无法识别工程类型", error ?? projectPath, null));
                return issues;
            }

            ProjectProperties props = ProjectProperties.Load(projectPath);

            // 1) 工程文件里指向不存在文件的引用（重命名/外部删除后的典型坏状态）
            foreach (string projectFile in ProjectFilesOf(info))
            {
                List<string> missing = ProjectFileEditor.FindMissingReferences(projectFile);
                if (missing.Count > 0)
                {
                    PreflightIssue issue = Error("REFS",
                        "工程文件引用了不存在的文件（" + missing.Count + " 个）",
                        string.Join("；", missing.Take(4).Select(Path.GetFileName))
                            + (missing.Count > 4 ? " …" : string.Empty),
                        "refs:prune");
                    issue.FixLabel = "清理失效引用";
                    issues.Add(issue);
                }
            }

            // 2) LISP 工程没有源码
            if (info.HasLisp && info.LispFiles.Count == 0 && (info.Kind == ProjectKind.Lisp))
            {
                issues.Add(Warning("LISP-EMPTY", "LISP 工程里没有源码文件",
                    "检查 .prj 的 file= 行是否写错，或改用「打开文件夹」。", null));
            }

            // 3) CAD（.NET / ARX）
            string csproj = ResolveCsproj(info);
            string vcxproj = ResolveVcxproj(info);
            if (csproj != null && IsCadCsproj(csproj))
            {
                CheckCadDotNet(csproj, props, issues);
            }
            if (vcxproj != null && IsArxVcxproj(vcxproj))
            {
                CheckArxCpp(vcxproj, props, issues);
            }

            // 4) UG / NX
            if (csproj != null && IsNxCsproj(csproj))
            {
                CheckNxDotNet(csproj, props, issues);
            }
            if (vcxproj != null && IsNxCpp(vcxproj))
            {
                CheckNxCpp(vcxproj, props, issues);
            }

            // 5) GRIP
            if (info.Kind == ProjectKind.Other && !string.IsNullOrEmpty(info.Flavor)
                && info.Flavor.IndexOf("GRIP", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string gripnc = FindGripCompiler(props);
                if (gripnc == null)
                {
                    issues.Add(Warning("GRIP-NOCC", "本机没有 GRIP 编译器（gripnc.exe）",
                        "NX 2306 起 Siemens 已移除 GRIP；只能校验模板与脚本，无法编译 .grx。", null));
                }
            }

            // 6) C++ 工程需要的 MSBuild
            if (vcxproj != null && FindMsBuild() == null)
            {
                issues.Add(Warning("MSBUILD", "没有找到 MSBuild",
                    "安装 Visual Studio（含 C++ 工作负载），或在工程属性里指定 MSBuild 路径。", null));
            }

            if (issues.Count == 0)
            {
                issues.Add(new PreflightIssue
                {
                    Severity = PreflightSeverity.Info,
                    Code = "OK",
                    Title = "工程体检通过",
                    Detail = info.KindText + " · " + (info.RootDirectory ?? projectPath)
                });
            }
            return issues;
        }

        /// <summary>应用一条一键修复，返回给用户看的结果说明。</summary>
        public static string ApplyFix(PreflightIssue issue, string projectPath)
        {
            if (issue == null || string.IsNullOrEmpty(issue.FixId))
            {
                return "这条问题没有自动修复。";
            }
            try
            {
                ProjectProperties props = ProjectProperties.Load(projectPath);
                string infoError;
                IdeProjectInfo info = IdeProjectInfo.Detect(projectPath, out infoError);
                string csproj = info != null ? ResolveCsproj(info) : null;
                string vcxproj = info != null ? ResolveVcxproj(info) : null;

                switch (issue.FixId)
                {
                    case "refs:prune":
                    {
                        List<string> messages = new List<string>();
                        foreach (string projectFile in ProjectFilesOf(info))
                        {
                            ProjectEditResult r = ProjectFileEditor.RemoveMissingReferences(projectFile);
                            if (r.Changed)
                            {
                                messages.Add(Path.GetFileName(projectFile) + "：" + r.Message);
                            }
                        }
                        return messages.Count > 0 ? string.Join("\n", messages) : "没有可清理的失效引用。";
                    }
                    case "cad:switch":
                    {
                        string best = FindInstalledCadVersions().LastOrDefault();
                        if (best == null)
                        {
                            return "本机没有检测到任何 ObjectARX SDK，无法自动切换版本。";
                        }
                        string sdk = FindCadSdk(best);
                        if (csproj != null)
                        {
                            MsBuildProjectFile.SetProperty(csproj, "AcadVersion", best);
                            MsBuildProjectFile.SetProperty(csproj, "AcadSdkRoot", sdk);
                        }
                        props.ArxSdkPath = sdk;
                        if (props.CadTargets.Count == 0)
                        {
                            props.CadTargets.Add(new CadVersionTarget
                            {
                                CadVersion = best,
                                ArxSdkPath = sdk,
                                TargetFramework = "net48",
                                IsEnabled = true
                            });
                        }
                        foreach (CadVersionTarget t in props.CadTargets)
                        {
                            if (string.IsNullOrEmpty(t.ArxSdkPath) && t.CadVersion == best)
                            {
                                t.ArxSdkPath = sdk;
                            }
                        }
                        props.Save(projectPath);
                        return "已改用 AutoCAD " + best + "（SDK：" + sdk + "）。";
                    }
                    case "cad:sdk":
                    {
                        string version = ReadCadVersion(csproj, vcxproj, props);
                        string sdk = FindCadSdk(version);
                        if (sdk == null)
                        {
                            return "没有找到 AutoCAD " + version + " 的 ObjectARX SDK。";
                        }
                        if (csproj != null)
                        {
                            MsBuildProjectFile.SetProperty(csproj, "AcadSdkRoot", sdk);
                        }
                        if (vcxproj != null)
                        {
                            MsBuildProjectFile.SetProperty(vcxproj, "AcadSdkRoot", sdk);
                        }
                        props.ArxSdkPath = sdk;
                        foreach (CadVersionTarget t in props.CadTargets)
                        {
                            if (t.CadVersion == version)
                            {
                                t.ArxSdkPath = sdk;
                            }
                        }
                        props.Save(projectPath);
                        return "已写入 SDK 路径：" + sdk;
                    }
                    case "cad:patch-sdk":
                    {
                        string version = ReadCadVersion(csproj, vcxproj, props);
                        string sdk = FindCadSdk(version);
                        if (sdk == null)
                        {
                            return "没有找到 AutoCAD " + version + " 的 ObjectARX SDK。";
                        }
                        if (csproj != null)
                        {
                            MsBuildProjectFile.SetProperty(csproj, "AcadSdkRoot", sdk);
                        }
                        if (vcxproj != null)
                        {
                            MsBuildProjectFile.SetProperty(vcxproj, "AcadSdkRoot", sdk);
                        }
                        return "已修正工程文件里的 AcadSdkRoot：" + sdk;
                    }
                    case "nx:auto":
                    {
                        string nx = FindNxInstall();
                        if (nx == null)
                        {
                            return "没有检测到 NX 安装目录。";
                        }
                        string managed = FindNxManaged(nx);
                        if (csproj != null && managed != null)
                        {
                            MsBuildProjectFile.SetProperty(csproj, "NxManagedDir", managed);
                        }
                        if (props.NxConfig == null)
                        {
                            props.NxConfig = new NxDevConfig();
                        }
                        props.NxConfig.NxInstallDir = nx;
                        props.NxConfig.NxUgOpenDir = Path.Combine(nx, "UGOPEN");
                        props.IsNxProject = true;
                        props.Save(projectPath);
                        return "已写入 NX 安装目录：" + nx;
                    }
                }
                return "未知的修复项：" + issue.FixId;
            }
            catch (Exception ex)
            {
                return "修复失败：" + ex.Message;
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  CAD .NET
        // ─────────────────────────────────────────────────────────────

        private static void CheckCadDotNet(string csproj, ProjectProperties props, List<PreflightIssue> issues)
        {
            List<CadVersionTarget> targets = props.CadTargets.Where(t => t.IsEnabled).ToList();
            string defaultVersion = ReadProperty(csproj, "AcadVersion");
            if (string.IsNullOrEmpty(defaultVersion))
            {
                defaultVersion = "2024";
            }
            if (targets.Count == 0)
            {
                targets.Add(new CadVersionTarget { CadVersion = defaultVersion, IsEnabled = true });
            }

            List<string> installed = FindInstalledCadVersions();
            foreach (CadVersionTarget target in targets)
            {
                string sdk = ResolveCadSdk(target, props);
                string inc = sdk != null ? Path.Combine(sdk, "inc", "AcMgd.dll") : null;
                if (sdk == null || !File.Exists(inc))
                {
                    PreflightIssue issue = Error("CAD-SDK",
                        "AutoCAD " + target.CadVersion + " 的 ObjectARX SDK 不可用",
                        sdk == null ? "没有找到 SDK 目录" : ("缺少 " + inc),
                        installed.Count > 0 ? "cad:switch" : "cad:sdk");
                    issue.FixLabel = installed.Count > 0
                        ? "改用本机已安装的 " + installed.Last()
                        : "重新检测 SDK";
                    issues.Add(issue);
                }
            }

            string declared = ReadProperty(csproj, "AcadSdkRoot");
            if (!string.IsNullOrEmpty(declared) && !Directory.Exists(declared))
            {
                PreflightIssue issue = Warning("CAD-DECL",
                    "工程文件里的 AcadSdkRoot 指向不存在的目录",
                    declared, "cad:patch-sdk");
                issue.FixLabel = "改成实际 SDK 路径";
                issues.Add(issue);
            }

            if (targets.Count == 1 && props.CadTargets.Count <= 1)
            {
                issues.Add(Info("CAD-SINGLE", "只配置了一个 CAD 版本",
                    "工程属性里勾选多个版本后，构建会逐版本产出并分别输出到 bin\\<配置>\\<版本>\\。", null));
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  ARX C++
        // ─────────────────────────────────────────────────────────────

        private static void CheckArxCpp(string vcxproj, ProjectProperties props, List<PreflightIssue> issues)
        {
            string version = ReadProperty(vcxproj, "AcadVersion");
            if (string.IsNullOrEmpty(version))
            {
                version = ReadCadVersion(null, vcxproj, props);
            }
            string sdk = !string.IsNullOrEmpty(props.ArxSdkPath) && Directory.Exists(props.ArxSdkPath)
                ? props.ArxSdkPath
                : ReadProperty(vcxproj, "AcadSdkRoot");
            if (string.IsNullOrEmpty(sdk) || !Directory.Exists(sdk))
            {
                sdk = FindCadSdk(version);
            }
            if (sdk == null)
            {
                PreflightIssue issue = Error("ARX-SDK", "没有找到 ObjectARX SDK（AutoCAD " + version + "）",
                    "工程需要 inc\\acad.h 与 lib-x64 下的 acdb/acge/ac1st/accore 库。",
                    FindInstalledCadVersions().Count > 0 ? "cad:switch" : "cad:sdk");
                issue.FixLabel = "使用检测到的 SDK";
                issues.Add(issue);
                return;
            }
            if (!Directory.Exists(Path.Combine(sdk, "inc")))
            {
                issues.Add(Error("ARX-INC", "SDK 缺少 inc 目录", sdk, "cad:sdk"));
            }
            string lib = Path.Combine(sdk, "lib-x64");
            if (!Directory.Exists(lib))
            {
                lib = Path.Combine(sdk, "lib-x86");
            }
            if (!Directory.Exists(lib))
            {
                issues.Add(Error("ARX-LIB", "SDK 缺少库目录（lib-x64 / lib-x86）", sdk, "cad:sdk"));
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  UG / NX
        // ─────────────────────────────────────────────────────────────

        private static void CheckNxDotNet(string csproj, ProjectProperties props, List<PreflightIssue> issues)
        {
            string nx = props.NxConfig != null && Directory.Exists(props.NxConfig.NxInstallDir)
                ? props.NxConfig.NxInstallDir
                : FindNxInstall();
            string managed = nx != null ? FindNxManaged(nx) : null;
            if (managed == null)
            {
                PreflightIssue issue = Error("NX-MANAGED", "没有找到 NXOpen 托管程序集",
                    "需要 NXBIN\\managed\\NXOpen.dll（NX 12+）或 UGII\\managed\\NXOpen.dll（NX 8~11）。",
                    "nx:auto");
                issue.FixLabel = "自动填入 NX 目录";
                issues.Add(issue);
            }
            string declared = ReadProperty(csproj, "NxManagedDir");
            if (!string.IsNullOrEmpty(declared) && !File.Exists(Path.Combine(declared, "NXOpen.dll")))
            {
                PreflightIssue issue = Warning("NX-DECL", "工程文件里的 NxManagedDir 不可用", declared, "nx:auto");
                issue.FixLabel = "改成实际路径";
                issues.Add(issue);
            }
        }

        private static void CheckNxCpp(string vcxproj, ProjectProperties props, List<PreflightIssue> issues)
        {
            // 有多个 NX 时先挑"带 UGOPEN\uf.h"的那个：只装 NX 本体、没装 NX Open C++ 的版本
            // 排在最前会让用户看到"缺 uf.h"，而另一台已装好开发包的 NX 明明可用。
            string nx = props.NxConfig != null && Directory.Exists(props.NxConfig.NxInstallDir)
                ? props.NxConfig.NxInstallDir
                : FindNxInstallWithUfOpen();
            if (nx == null)
            {
                PreflightIssue issue = Error("NX-DIR", "没有找到 NX 安装目录", "需要 UGOPEN\\uf.h 与 libufun/libnxopencpp/libugopenint。", "nx:auto");
                issue.FixLabel = "自动填入 NX 目录";
                issues.Add(issue);
                return;
            }
            string uf = Path.Combine(nx, "UGOPEN", "uf.h");
            if (!File.Exists(uf))
            {
                issues.Add(Error("NX-UGOPEN", "NX 安装目录里没有 UGOPEN\\uf.h", uf, "nx:auto"));
            }
        }

        /// <summary>在所有 NX 安装里挑一个带 UGOPEN\uf.h 的（NX Open C++ 开发包）。</summary>
        public static string FindNxInstallWithUfOpen()
        {
            List<string> candidates = new List<string>();
            foreach (string root in NxRoots())
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        if (!Path.GetFileName(dir).StartsWith("NX", StringComparison.OrdinalIgnoreCase)) continue;
                        if (File.Exists(Path.Combine(dir, "UGOPEN", "uf.h")))
                        {
                            candidates.Add(dir);
                        }
                    }
                }
                catch
                {
                }
            }
            return candidates.OrderByDescending(d => NxVersionScore(Path.GetFileName(d))).FirstOrDefault();
        }

        private static string[] NxRoots()
        {
            return new[]
            {
                @"D:\Program Files\Siemens",
                @"C:\Program Files\Siemens",
                @"D:\Program Files\Siemens PLM Software",
                @"C:\Program Files\Siemens PLM Software"
            };
        }

        // ─────────────────────────────────────────────────────────────
        //  文件 / 项目定位
        // ─────────────────────────────────────────────────────────────

        private static IEnumerable<string> ProjectFilesOf(IdeProjectInfo info)
        {
            if (info == null)
            {
                yield break;
            }
            string path = info.Path;
            if (path != null && (path.EndsWith(".prj", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".fplisp", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase)))
            {
                yield return path;
            }
            if (!string.IsNullOrEmpty(info.CsprojPath))
            {
                yield return info.CsprojPath;
            }
            if (!string.IsNullOrEmpty(info.CppProjectPath))
            {
                yield return info.CppProjectPath;
            }
        }

        private static string ResolveCsproj(IdeProjectInfo info)
        {
            if (info == null)
            {
                return null;
            }
            if (!string.IsNullOrEmpty(info.CsprojPath) && File.Exists(info.CsprojPath))
            {
                return info.CsprojPath;
            }
            if (info.Path != null && info.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                return info.Path;
            }
            return null;
        }

        private static string ResolveVcxproj(IdeProjectInfo info)
        {
            if (info == null)
            {
                return null;
            }
            if (!string.IsNullOrEmpty(info.CppProjectPath) && File.Exists(info.CppProjectPath))
            {
                return info.CppProjectPath;
            }
            if (info.Path != null && info.Path.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))
            {
                return info.Path;
            }
            return null;
        }

        // ─────────────────────────────────────────────────────────────
        //  判定（读少量文本即可，不解析完整工程）
        // ─────────────────────────────────────────────────────────────

        public static bool IsCadCsproj(string csproj)
        {
            string text = ReadText(csproj);
            return text.IndexOf("AcMgd", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("AcDbMgd", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("AcadSdkRoot", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("ObjectARX", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("AcadVersion", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsArxVcxproj(string vcxproj)
        {
            string text = ReadText(vcxproj);
            return text.IndexOf("AcadIncDir", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("acdb", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("acrx", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsNxCsproj(string csproj)
        {
            string text = ReadText(csproj);
            return text.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("NxManagedDir", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsNxCpp(string vcxproj)
        {
            string text = ReadText(vcxproj);
            return text.IndexOf("libufun", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("UGOPEN", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ─────────────────────────────────────────────────────────────
        //  SDK / NX 探测（与模板、构建脚本保持同一套优先级）
        // ─────────────────────────────────────────────────────────────

        public static string ResolveCadSdk(CadVersionTarget target, ProjectProperties props)
        {
            if (target != null && !string.IsNullOrEmpty(target.ArxSdkPath) && Directory.Exists(target.ArxSdkPath))
            {
                return target.ArxSdkPath;
            }
            if (props != null && !string.IsNullOrEmpty(props.ArxSdkPath) && Directory.Exists(props.ArxSdkPath))
            {
                return props.ArxSdkPath;
            }
            return FindCadSdk(target != null ? target.CadVersion : null);
        }

        /// <summary>按 2015 风格查找 ObjectARX：D:\ObjectARX\ObjectARX 2015 等。</summary>
        public static string FindCadSdk(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                version = "2024";
            }
            List<string> roots = new List<string>
            {
                @"D:\ObjectARX",
                @"C:\ObjectARX",
                @"D:\Program Files\Autodesk",
                @"C:\Program Files\Autodesk",
                @"D:\Program Files\ObjectARX",
                @"C:\Program Files\ObjectARX"
            };
            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }
                string direct = Path.Combine(root, "ObjectARX " + version);
                if (Directory.Exists(direct))
                {
                    return direct;
                }
                string flat = Path.Combine(root, version);
                if (Directory.Exists(flat))
                {
                    return flat;
                }
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        string name = Path.GetFileName(dir);
                        if (name.IndexOf(version, StringComparison.OrdinalIgnoreCase) >= 0
                            && Directory.Exists(Path.Combine(dir, "inc")))
                        {
                            return dir;
                        }
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        /// <summary>本机所有可用的 ObjectARX 年份（升序），用于"改用已安装版本"。</summary>
        public static List<string> FindInstalledCadVersions()
        {
            List<string> years = new List<string>();
            string[] roots = { @"D:\ObjectARX", @"C:\ObjectARX" };
            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        if (!Directory.Exists(Path.Combine(dir, "inc")))
                        {
                            continue;
                        }
                        foreach (string token in Path.GetFileName(dir).Split(' ', '_', '-'))
                        {
                            int year;
                            if (token.Length == 4 && int.TryParse(token, out year) && year >= 2010 && year <= 2035)
                            {
                                if (!years.Contains(token))
                                {
                                    years.Add(token);
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            years.Sort(StringComparer.Ordinal);
            return years;
        }

        public static string FindNxInstall()
        {
            List<string> candidates = new List<string>();
            foreach (string root in NxRoots())
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        string name = Path.GetFileName(dir);
                        if (name.StartsWith("NX", StringComparison.OrdinalIgnoreCase)
                            && FindNxManaged(dir) != null)
                        {
                            candidates.Add(dir);
                        }
                    }
                }
                catch
                {
                }
            }
            return candidates
                .OrderByDescending(d => NxVersionScore(Path.GetFileName(d)))
                .FirstOrDefault();
        }

        private static int NxVersionScore(string name)
        {
            // "NX 12.0" → 12，"NX2406" → 2406：取第一段连续数字。
            // 以前按分隔符切 token 再 TryParse，"NX2406" 整个 token 不是数字，分数是 0，
            // 结果新装的 NX2406 反而排在 NX 12.0 后面。
            string s = name ?? string.Empty;
            int i = 0;
            while (i < s.Length && !char.IsDigit(s[i])) i++;
            int start = i;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            int score;
            if (i > start && int.TryParse(s.Substring(start, i - start), out score))
            {
                return score;
            }
            return 0;
        }

        public static string FindNxManaged(string nxRoot)
        {
            if (string.IsNullOrEmpty(nxRoot))
            {
                return null;
            }
            string[] probes =
            {
                Path.Combine(nxRoot, "NXBIN", "managed"),
                Path.Combine(nxRoot, "UGII", "managed"),
                Path.Combine(nxRoot, "managed")
            };
            foreach (string dir in probes)
            {
                if (File.Exists(Path.Combine(dir, "NXOpen.dll")))
                {
                    return dir;
                }
            }
            return null;
        }

        private static string _msbuildCache;

        public static string FindMsBuild()
        {
            if (_msbuildCache != null)
            {
                return _msbuildCache.Length == 0 ? null : _msbuildCache;
            }
            // 1) 工具链发现服务里记录的
            try
            {
                foreach (ToolchainInfo tc in ToolchainDiscoveryService.Instance.AllToolchains)
                {
                    if (tc != null && !string.IsNullOrEmpty(tc.ExecutablePath)
                        && File.Exists(tc.ExecutablePath)
                        && Path.GetFileName(tc.ExecutablePath).IndexOf("MSBuild", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _msbuildCache = tc.ExecutablePath;
                        return _msbuildCache;
                    }
                }
            }
            catch
            {
            }

            // 2) vswhere 直接问一遍：VS 2022/2026 预览版、非默认安装路径都靠它才找得到。
            try
            {
                string vswhere = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    @"Microsoft Visual Studio\Installer\vswhere.exe");
                if (File.Exists(vswhere))
                {
                    var startInfo = new System.Diagnostics.ProcessStartInfo(vswhere,
                        "-latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\\**\\Bin\\MSBuild.exe")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        RedirectStandardOutput = true
                    };
                    using (var process = System.Diagnostics.Process.Start(startInfo))
                    {
                        string output = process.StandardOutput.ReadToEnd();
                        process.WaitForExit(15000);
                        foreach (string line in output.Split('\n'))
                        {
                            string path = line.Trim();
                            if (path.Length > 0 && File.Exists(path))
                            {
                                _msbuildCache = path;
                                return path;
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            // 3) 固定路径兜底
            string[] probes =
            {
                @"Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe",
                @"Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
                @"Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
                @"Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe",
                @"Microsoft Visual Studio\2019\Professional\MSBuild\Current\Bin\MSBuild.exe"
            };
            foreach (string relative in probes)
            {
                foreach (string programFiles in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                                          Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                {
                    string path = Path.Combine(programFiles, relative);
                    if (File.Exists(path))
                    {
                        _msbuildCache = path;
                        return path;
                    }
                }
            }

            _msbuildCache = string.Empty;
            return null;
        }

        public static string FindGripCompiler(ProjectProperties props)
        {
            List<string> roots = new List<string>();
            if (props != null && props.NxConfig != null && Directory.Exists(props.NxConfig.NxInstallDir))
            {
                roots.Add(props.NxConfig.NxInstallDir);
            }
            else
            {
                roots.AddRange(AllNxInstalls());
            }
            // GRIP 编译器可能只在旧版本里：逐个 NX 安装探，别只看默认那个。
            foreach (string nx in roots)
            {
                string[] probes =
                {
                    Path.Combine(nx, "UGOPEN", "gripnc.exe"),
                    Path.Combine(nx, "UGII", "gripnc.exe"),
                    Path.Combine(nx, "NXBIN", "gripnc.exe")
                };
                foreach (string p in probes)
                {
                    if (File.Exists(p))
                    {
                        return p;
                    }
                }
            }
            return null;
        }

        /// <summary>本机所有 NX 安装目录（去重、按版本号从新到旧）。</summary>
        public static List<string> AllNxInstalls()
        {
            List<string> list = new List<string>();
            foreach (string root in NxRoots())
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string dir in Directory.EnumerateDirectories(root))
                    {
                        string name = Path.GetFileName(dir);
                        if (!name.StartsWith("NX", StringComparison.OrdinalIgnoreCase)) continue;
                        if (FindNxManaged(dir) != null || Directory.Exists(Path.Combine(dir, "UGOPEN")))
                        {
                            if (!list.Contains(dir)) list.Add(dir);
                        }
                    }
                }
                catch
                {
                }
            }
            return list.OrderByDescending(d => NxVersionScore(Path.GetFileName(d))).ToList();
        }

        // ─────────────────────────────────────────────────────────────
        //  小工具
        // ─────────────────────────────────────────────────────────────

        public static string ReadCadVersion(string csproj, string vcxproj, ProjectProperties props)
        {
            string version = null;
            if (csproj != null)
            {
                version = ReadProperty(csproj, "AcadVersion");
            }
            if (string.IsNullOrEmpty(version) && vcxproj != null)
            {
                version = ReadProperty(vcxproj, "AcadVersion");
            }
            if (string.IsNullOrEmpty(version) && props != null)
            {
                CadVersionTarget t = props.CadTargets.FirstOrDefault(x => x.IsEnabled) ?? props.CadTargets.FirstOrDefault();
                if (t != null)
                {
                    version = t.CadVersion;
                }
            }
            return string.IsNullOrEmpty(version) ? "2024" : version;
        }

        public static string ReadProperty(string projectPath, string name)
        {
            try
            {
                XDocument doc = XDocument.Load(projectPath, LoadOptions.PreserveWhitespace);
                XElement element = doc.Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == name);
                return element != null ? element.Value.Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        private static string ReadText(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static PreflightIssue Error(string code, string title, string detail, string fixId)
        {
            return new PreflightIssue
            {
                Severity = PreflightSeverity.Error,
                Code = code,
                Title = title,
                Detail = detail ?? string.Empty,
                FixId = fixId ?? string.Empty
            };
        }

        private static PreflightIssue Warning(string code, string title, string detail, string fixId)
        {
            return new PreflightIssue
            {
                Severity = PreflightSeverity.Warning,
                Code = code,
                Title = title,
                Detail = detail ?? string.Empty,
                FixId = fixId ?? string.Empty
            };
        }

        private static PreflightIssue Info(string code, string title, string detail, string fixId)
        {
            return new PreflightIssue
            {
                Severity = PreflightSeverity.Info,
                Code = code,
                Title = title,
                Detail = detail ?? string.Empty,
                FixId = fixId ?? string.Empty
            };
        }
    }

    /// <summary>极简 MSBuild 工程属性读写（只改一个属性，保留其它 XML）。</summary>
    public static class MsBuildProjectFile
    {
        public static bool SetProperty(string projectPath, string name, string value)
        {
            try
            {
                if (!File.Exists(projectPath) || string.IsNullOrEmpty(name))
                {
                    return false;
                }
                XDocument doc = XDocument.Load(projectPath, LoadOptions.PreserveWhitespace);
                XElement project = doc.Root;
                if (project == null)
                {
                    return false;
                }
                XName propertyName = XName.Get(name, project.Name.NamespaceName);
                XElement existing = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
                if (existing != null)
                {
                    existing.Value = value ?? string.Empty;
                }
                else
                {
                    XName groupName = XName.Get("PropertyGroup", project.Name.NamespaceName);
                    XElement group = project.Elements(groupName).FirstOrDefault()
                        ?? new XElement(groupName);
                    if (group.Parent == null)
                    {
                        project.AddFirst(group);
                    }
                    group.Add(new XElement(propertyName, value ?? string.Empty));
                }
                doc.Save(projectPath, SaveOptions.DisableFormatting);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
