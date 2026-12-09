using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FreePressIde.Project
{
    /// <summary>
    /// 构建配置：Debug 或 Release。
    /// Release 模式可额外控制混淆加密（.NET 用 ConfuserEx，LISP 用 LispPacker）。
    /// </summary>
    public enum BuildConfiguration
    {
        Debug,
        Release
    }

    /// <summary>
    /// 每个项目的属性设置（独立持久化，和 IdeSettings 分开存）。
    /// 存到 项目目录/.freepress/project.json，随项目走，不污染全局配置。
    /// </summary>
    public sealed class ProjectProperties
    {
        /// <summary>构建配置：Debug / Release。</summary>
        public BuildConfiguration Configuration = BuildConfiguration.Debug;

        /// <summary>Release 模式下是否启用 .NET 混淆（ConfuserEx）。</summary>
        public bool EnableObfuscation = true;

        /// <summary>混淆强度：1=Light, 2=Normal, 3=Strong。</summary>
        public int ObfuscationLevel = 2;

        /// <summary>LISP 保护等级：1=去注释, 2=压缩, 3=形参改名。</summary>
        public int LispProtectionLevel = 2;

        /// <summary>LISP 文件加载顺序（相对路径列表，空则用工程声明顺序）。</summary>
        public List<string> LispLoadOrder = new List<string>();

        /// <summary>LISP 启动命令（如 c:free-cmdx 或 (free:main)）。</summary>
        public string StartupCommand = string.Empty;

        /// <summary>构建后是否自动复制到目标目录。</summary>
        public bool AutoCopyOutput;

        /// <summary>构建后复制目标目录路径。</summary>
        public string CopyTargetDir = string.Empty;

        /// <summary>额外传给 dotnet build 的参数（如 -p:Version=1.0.0）。</summary>
        public string ExtraBuildArgs = string.Empty;

        // ── CAD 多版本编译 ──────────────────────────────────────────

        /// <summary>是否启用 CAD 多版本一次编译。</summary>
        public bool EnableMultiCadBuild = false;

        /// <summary>CAD 版本目标列表（每个目标可独立编译）。</summary>
        public List<CadVersionTarget> CadTargets = new List<CadVersionTarget>();

        /// <summary>ObjectARX SDK 路径（全局，可被单个目标覆盖）。</summary>
        public string ArxSdkPath = string.Empty;

        /// <summary>构建后是否自动 NETLOAD 到 AutoCAD。</summary>
        public bool AutoNetLoad = false;

        /// <summary>NETLOAD 时的 AutoCAD 可执行路径。</summary>
        public string AutoCadExePath = string.Empty;

        // ── 工程调试（CAD / UG 联动） ───────────────────────────────

        /// <summary>调试宿主类型：Auto / AutoCAD / NX。</summary>
        public string DebugHostKind = "Auto";

        /// <summary>调试宿主 exe 路径（留空自动探测，已停用的 CAD 不会被选）。</summary>
        public string DebugHostPath = string.Empty;

        /// <summary>宿主起来后要执行的命令（NETLOAD/插件命令/LISP 启动命令）。</summary>
        public string DebugCommand = string.Empty;

        /// <summary>随工程一起加载的 FDCL 文件（.fdcl / .fdb，留空不加载）。</summary>
        public string DebugFdclPath = string.Empty;

        /// <summary>FDCL 项目键（留空用文件名）。</summary>
        public string DebugFdclKey = string.Empty;

        /// <summary>调试宿主工作目录（留空用宿主目录 / 工程目录）。</summary>
        public string DebugWorkingDir = string.Empty;

        /// <summary>调试环境变量（NAME=VALUE;NAME=VALUE）。</summary>
        public string DebugEnvironment = string.Empty;

        /// <summary>传给宿主的启动参数（如 acad.exe /b script.scr）。</summary>
        public string DebugArguments = string.Empty;

        // ── UG(NX) 二次开发 ─────────────────────────────────────────

        /// <summary>NX 开发配置。</summary>
        public NxDevConfig NxConfig;

        /// <summary>是否是 UG(NX) 项目。</summary>
        public bool IsNxProject = false;

        // ── C++ / ARX 编译 ──────────────────────────────────────────

        /// <summary>是否使用 C++ (ARX) 编译（而非 .NET）。</summary>
        public bool UseCppArx = false;

        /// <summary>MSVC 工具集版本（如 v143）。</summary>
        public string VcToolsetVersion = "v143";

        /// <summary>C++ 编译器架构 (x64/x86)。</summary>
        public string CppArch = "x64";

        // ── 工具链 ──────────────────────────────────────────────────

        /// <summary>首选 MSBuild 路径（留空自动搜索）。</summary>
        public string PreferredMsbuildPath = string.Empty;

        /// <summary>vcvarsall.bat 路径（留空自动搜索）。</summary>
        public string VcVarsPath = string.Empty;

        // ── Lisp 编译/打包 ──────────────────────────────────────────

        /// <summary>是否编译 LISP 为 FAS（需 VLISP 编译器）。</summary>
        public bool CompileLispToFas = false;

        /// <summary>是否打包 LISP 为 VLX。</summary>
        public bool PackLispToVlx = false;

        // ------------------------------------------------------------------
        // 持久化
        // ------------------------------------------------------------------

        private static string GetPropsPath(string projectPath)
        {
            if (string.IsNullOrEmpty(projectPath)) return null;
            string dir = Directory.Exists(projectPath) ? projectPath : Path.GetDirectoryName(projectPath);
            if (string.IsNullOrEmpty(dir)) return null;
            string propsDir = Path.Combine(dir, ".freepress");
            return Path.Combine(propsDir, "project.json");
        }

        public static ProjectProperties Load(string projectPath)
        {
            ProjectProperties props = new ProjectProperties();
            if (string.IsNullOrEmpty(projectPath)) return props;
            try
            {
                string path = GetPropsPath(projectPath);
                if (path == null || !File.Exists(path)) return props;
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) return props;
                    string cfg = ReadString(root, "configuration", "Debug");
                    props.Configuration = string.Equals(cfg, "Release", StringComparison.OrdinalIgnoreCase)
                        ? BuildConfiguration.Release : BuildConfiguration.Debug;
                    props.EnableObfuscation = ReadBool(root, "enableObfuscation", true);
                    props.ObfuscationLevel = ReadInt(root, "obfuscationLevel", 2);
                    props.LispProtectionLevel = ReadInt(root, "lispProtectionLevel", 2);
                    props.LispLoadOrder = ReadStringList(root, "lispLoadOrder");
                    props.StartupCommand = ReadString(root, "startupCommand", string.Empty);
                    props.AutoCopyOutput = ReadBool(root, "autoCopyOutput", false);
                    props.CopyTargetDir = ReadString(root, "copyTargetDir", string.Empty);
                    props.ExtraBuildArgs = ReadString(root, "extraBuildArgs", string.Empty);
                    props.EnableMultiCadBuild = ReadBool(root, "enableMultiCadBuild", false);
                    props.ArxSdkPath = ReadString(root, "arxSdkPath", string.Empty);
                    props.AutoNetLoad = ReadBool(root, "autoNetLoad", false);
                    props.AutoCadExePath = ReadString(root, "autoCadExePath", string.Empty);
                    props.DebugHostKind = ReadString(root, "debugHostKind", "Auto");
                    props.DebugHostPath = ReadString(root, "debugHostPath", string.Empty);
                    props.DebugCommand = ReadString(root, "debugCommand", string.Empty);
                    props.DebugFdclPath = ReadString(root, "debugFdclPath", string.Empty);
                    props.DebugFdclKey = ReadString(root, "debugFdclKey", string.Empty);
                    props.DebugWorkingDir = ReadString(root, "debugWorkingDir", string.Empty);
                    props.DebugEnvironment = ReadString(root, "debugEnvironment", string.Empty);
                    props.DebugArguments = ReadString(root, "debugArguments", string.Empty);
                    props.IsNxProject = ReadBool(root, "isNxProject", false);
                    props.UseCppArx = ReadBool(root, "useCppArx", false);
                    props.VcToolsetVersion = ReadString(root, "vcToolsetVersion", "v143");
                    props.CppArch = ReadString(root, "cppArch", "x64");
                    props.PreferredMsbuildPath = ReadString(root, "preferredMsbuildPath", string.Empty);
                    props.VcVarsPath = ReadString(root, "vcVarsPath", string.Empty);
                    props.CompileLispToFas = ReadBool(root, "compileLispToFas", false);
                    props.PackLispToVlx = ReadBool(root, "packLispToVlx", false);
                    // CAD 版本目标
                    if (root.TryGetProperty("cadTargets", out var targetsEl) && targetsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in targetsEl.EnumerateArray())
                        {
                            var target = new CadVersionTarget();
                            if (t.ValueKind == JsonValueKind.Object)
                            {
                                target.CadName = ReadString(t, "cadName", "AutoCAD");
                                target.CadVersion = ReadString(t, "cadVersion", "2024");
                                target.TargetFramework = ReadString(t, "targetFramework", "net48");
                                target.ObjectArxIncDir = ReadString(t, "objectArxIncDir", string.Empty);
                                target.ObjectArxLibDir = ReadString(t, "objectArxLibDir", string.Empty);
                                target.OutputSubDir = ReadString(t, "outputSubDir", string.Empty);
                                target.IsEnabled = ReadBool(t, "isEnabled", true);
                                target.AdditionalIncludeDirs = ReadString(t, "additionalIncludeDirs", string.Empty);
                                target.AdditionalLibDirs = ReadString(t, "additionalLibDirs", string.Empty);
                                target.DefineConstants = ReadString(t, "defineConstants", string.Empty);
                            }
                            props.CadTargets.Add(target);
                        }
                    }
                    // NX 配置
                    if (root.TryGetProperty("nxConfig", out var nxEl) && nxEl.ValueKind == JsonValueKind.Object)
                    {
                        props.NxConfig = new NxDevConfig
                        {
                            NxInstallDir = ReadString(nxEl, "nxInstallDir", string.Empty),
                            NxUgOpenDir = ReadString(nxEl, "nxUgOpenDir", string.Empty),
                            NxVersion = ReadString(nxEl, "nxVersion", string.Empty),
                            ApiType = ReadString(nxEl, "apiType", "NXOpen"),
                            Language = ReadString(nxEl, "language", "C#"),
                            TargetFramework = ReadString(nxEl, "targetFramework", "net48"),
                            OutputDir = ReadString(nxEl, "outputDir", string.Empty),
                            EnableJournal = ReadBool(nxEl, "enableJournal", true),
                            EnableUiStyler = ReadBool(nxEl, "enableUiStyler", true)
                        };
                    }
                }
            }
            catch { }
            return props;
        }

        public void Save(string projectPath)
        {
            try
            {
                string path = GetPropsPath(projectPath);
                if (path == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var payload = new Dictionary<string, object>
                {
                    { "configuration", Configuration.ToString() },
                    { "enableObfuscation", EnableObfuscation },
                    { "obfuscationLevel", ObfuscationLevel },
                    { "lispProtectionLevel", LispProtectionLevel },
                    { "lispLoadOrder", LispLoadOrder ?? new List<string>() },
                    { "startupCommand", StartupCommand ?? string.Empty },
                    { "autoCopyOutput", AutoCopyOutput },
                    { "copyTargetDir", CopyTargetDir ?? string.Empty },
                    { "extraBuildArgs", ExtraBuildArgs ?? string.Empty },
                    { "enableMultiCadBuild", EnableMultiCadBuild },
                    { "arxSdkPath", ArxSdkPath ?? string.Empty },
                    { "autoNetLoad", AutoNetLoad },
                    { "autoCadExePath", AutoCadExePath ?? string.Empty },
                    { "debugHostKind", DebugHostKind ?? "Auto" },
                    { "debugHostPath", DebugHostPath ?? string.Empty },
                    { "debugCommand", DebugCommand ?? string.Empty },
                    { "debugFdclPath", DebugFdclPath ?? string.Empty },
                    { "debugFdclKey", DebugFdclKey ?? string.Empty },
                    { "debugWorkingDir", DebugWorkingDir ?? string.Empty },
                    { "debugEnvironment", DebugEnvironment ?? string.Empty },
                    { "debugArguments", DebugArguments ?? string.Empty },
                    { "isNxProject", IsNxProject },
                    { "useCppArx", UseCppArx },
                    { "vcToolsetVersion", VcToolsetVersion ?? "v143" },
                    { "cppArch", CppArch ?? "x64" },
                    { "preferredMsbuildPath", PreferredMsbuildPath ?? string.Empty },
                    { "vcVarsPath", VcVarsPath ?? string.Empty },
                    { "compileLispToFas", CompileLispToFas },
                    { "packLispToVlx", PackLispToVlx },
                    { "cadTargets", CadTargets?.Select(t => new Dictionary<string, object>
                    {
                        { "cadName", t.CadName ?? "AutoCAD" },
                        { "cadVersion", t.CadVersion ?? "2024" },
                        { "targetFramework", t.TargetFramework ?? "net48" },
                        { "objectArxIncDir", t.ObjectArxIncDir ?? string.Empty },
                        { "objectArxLibDir", t.ObjectArxLibDir ?? string.Empty },
                        { "outputSubDir", t.OutputSubDir ?? string.Empty },
                        { "isEnabled", t.IsEnabled },
                        { "additionalIncludeDirs", t.AdditionalIncludeDirs ?? string.Empty },
                        { "additionalLibDirs", t.AdditionalLibDirs ?? string.Empty },
                        { "defineConstants", t.DefineConstants ?? string.Empty }
                    }).ToList() ?? new List<Dictionary<string, object>>() },
                    { "nxConfig", NxConfig != null ? new Dictionary<string, object>
                    {
                        { "nxInstallDir", NxConfig.NxInstallDir ?? string.Empty },
                        { "nxUgOpenDir", NxConfig.NxUgOpenDir ?? string.Empty },
                        { "nxVersion", NxConfig.NxVersion ?? string.Empty },
                        { "apiType", NxConfig.ApiType ?? "NXOpen" },
                        { "language", NxConfig.Language ?? "C#" },
                        { "targetFramework", NxConfig.TargetFramework ?? "net48" },
                        { "outputDir", NxConfig.OutputDir ?? string.Empty },
                        { "enableJournal", NxConfig.EnableJournal },
                        { "enableUiStyler", NxConfig.EnableUiStyler }
                    } : null }
                };
                string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>把 LispLoadOrder 里的相对路径解析为绝对路径（相对项目根目录）。</summary>
        public List<string> ResolveLispOrder(IdeProjectInfo project)
        {
            if (LispLoadOrder == null || LispLoadOrder.Count == 0 || project == null)
                return project != null ? project.LispFiles : new List<string>();
            string root = project.RootDirectory ?? string.Empty;
            var result = new List<string>();
            var known = new HashSet<string>(project.LispFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string rel in LispLoadOrder)
            {
                string full;
                try
                {
                    full = Path.IsPathRooted(rel) ? rel : Path.GetFullPath(Path.Combine(root, rel));
                }
                catch { continue; }
                if (File.Exists(full))
                    result.Add(full);
            }
            // 追加不在加载顺序里的文件
            foreach (string f in project.LispFiles)
            {
                if (!result.Any(r => string.Equals(r, f, StringComparison.OrdinalIgnoreCase)))
                    result.Add(f);
            }
            return result;
        }

        // ------------------------------------------------------------------
        // JSON 辅助
        // ------------------------------------------------------------------

        private static string ReadString(JsonElement root, string name, string fallback)
        {
            if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? fallback;
            return fallback;
        }

        private static bool ReadBool(JsonElement root, string name, bool fallback)
        {
            if (root.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
                return v.GetBoolean();
            return fallback;
        }

        private static int ReadInt(JsonElement root, string name, int fallback)
        {
            if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n))
                return n;
            return fallback;
        }

        private static List<string> ReadStringList(JsonElement root, string name)
        {
            var list = new List<string>();
            if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in v.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string s = item.GetString();
                        if (!string.IsNullOrEmpty(s)) list.Add(s);
                    }
                }
            }
            return list;
        }
    }
}
