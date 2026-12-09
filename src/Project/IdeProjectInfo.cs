using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FreePressIde.Project
{
    /// <summary>工程类型：C#/.NET 工程、AutoLISP 工程，或两者混合的解决方案/目录。</summary>
    public enum ProjectKind
    {
        CSharp = 0,
        Lisp = 1,
        Mixed = 2,
        /// <summary>C++ 工程（.vcxproj）：ObjectARX / NX Open 二次开发。</summary>
        Cpp = 3,
        /// <summary>不由 IDE 直接编译的二次开发工程：DCL / OpenDCL / FDCL / BlockStyler / GRIP。</summary>
        Other = 4,
        /// <summary>同一解决方案里同时含 C++(ARX/NXOpen) 与 C# 工程。</summary>
        MixedCpp = 5
    }

    /// <summary>
    /// 统一工程模型：同一个 IDE 里同时容纳
    ///   · C#/.NET 工程：*.sln / *.csproj（dotnet build / dotnet run / netcoredbg）
    ///   · AutoLISP 工程：*.fplisp / *.prj（Visual LISP 格式）/ 纯目录（语法检查 / 解释执行 / 断点调试）
    ///   · 混合：一个 sln 或一个目录里同时有上面两类
    /// 管理/编辑/调试三条链路都从这里取"当前工程是什么"，不再靠扩展名临时猜。
    /// </summary>
    public sealed class IdeProjectInfo
    {
        public const string LispProjectExtension = ".fplisp";

        public static readonly string[] LispProjectExtensions = { ".fplisp", ".prj" };
        public static readonly string[] CSharpProjectExtensions = { ".csproj", ".vbproj", ".fsproj" };
        public static readonly string[] CppProjectExtensions = { ".vcxproj", ".vcproj" };
        public static readonly string[] LispSourceExtensions = { ".lsp", ".lisp", ".mnl" };

        /// <summary>对话框资源：DCL / OpenDCL / FDCL / BlockStyler。它们不是编译目标，但要跟着工程树走。</summary>
        public static readonly string[] DialogSourceExtensions = { ".dcl", ".odcl", ".fdcl", ".fdb", ".dlx" };

        /// <summary>GRIP 源码与编译产物。</summary>
        public static readonly string[] GripExtensions = { ".grip", ".grx" };

        /// <summary>工程文件路径；目录工程时为目录绝对路径。</summary>
        public string Path { get; set; }
        public string Name { get; set; }
        public ProjectKind Kind { get; set; }

        /// <summary>
        /// 细分类型（Kind=Other 时必填，例如「GRIP / GRX」「BlockStyler 对话框」）；
        /// LISP 工程里带对话框资源时也会写成「AutoLISP + FDCL」，只用于显示与诊断。
        /// </summary>
        public string Flavor { get; set; }

        /// <summary>工程根目录（sln 所在目录 / csproj 所在目录 / lisp 工程文件所在目录 / 目录工程本身）。</summary>
        public string RootDirectory { get; set; }

        /// <summary>C# 工程文件（sln 时为第一个 csproj 的解析目标，运行/调试用）。</summary>
        public string CsprojPath { get; set; }

        /// <summary>C++ 工程文件（.vcxproj，ObjectARX / NX Open）。</summary>
        public string CppProjectPath { get; set; }

        /// <summary>LISP 工程的文件列表，已按工程声明顺序排列（依赖顺序即加载顺序）。</summary>
        public List<string> LispFiles { get; private set; }

        /// <summary>调试/运行时最后执行的入口表达式，例如 <c>c:free-cmdx</c> 或 <c>(free:main)</c>。</summary>
        public string StartupCommand { get; set; }

        public IdeProjectInfo()
        {
            LispFiles = new List<string>();
            Kind = ProjectKind.CSharp;
        }

        public bool HasLisp
        {
            get { return Kind == ProjectKind.Lisp || Kind == ProjectKind.Mixed; }
        }

        public bool HasCSharp
        {
            get { return Kind == ProjectKind.CSharp || Kind == ProjectKind.Mixed || Kind == ProjectKind.MixedCpp; }
        }

        public bool HasCpp
        {
            get
            {
                return Kind == ProjectKind.Cpp || Kind == ProjectKind.MixedCpp
                    || (Kind == ProjectKind.Mixed && !string.IsNullOrEmpty(CppProjectPath));
            }
        }

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case ProjectKind.Lisp:
                        return string.IsNullOrEmpty(Flavor) ? "AutoLISP 工程" : Flavor;
                    case ProjectKind.Mixed: return "混合工程 (LISP + C#)";
                    case ProjectKind.Cpp: return "C++ 工程 (ObjectARX / NX Open)";
                    case ProjectKind.MixedCpp: return "混合工程 (C++ + C#)";
                    case ProjectKind.Other:
                        return string.IsNullOrEmpty(Flavor) ? "二次开发工程" : Flavor;
                    default: return "C#/.NET 工程";
                }
            }
        }

        /// <summary>状态栏/日志用的简短描述。</summary>
        public string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(KindText);
            if (HasLisp)
            {
                sb.Append("，LISP 文件 ").Append(LispFiles.Count).Append(" 个");
            }
            if (HasCSharp && !string.IsNullOrEmpty(CsprojPath))
            {
                sb.Append("，").Append(System.IO.Path.GetFileName(CsprojPath));
            }
            if (HasCpp && !string.IsNullOrEmpty(CppProjectPath))
            {
                sb.Append("，").Append(System.IO.Path.GetFileName(CppProjectPath));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 类型判定
        // ------------------------------------------------------------------

        public static bool IsLispProjectFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return System.Array.IndexOf(LispProjectExtensions, ext) >= 0;
        }

        public static bool IsCSharpProjectFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return System.Array.IndexOf(CSharpProjectExtensions, ext) >= 0;
        }

        public static bool IsCppProjectFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return System.Array.IndexOf(CppProjectExtensions, ext) >= 0;
        }

        public static bool IsLispSource(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return System.Array.IndexOf(LispSourceExtensions, ext) >= 0;
        }

        // ------------------------------------------------------------------
        // 识别
        // ------------------------------------------------------------------

        /// <summary>按路径识别工程；失败返回 null 并给出 error。</summary>
        public static IdeProjectInfo Detect(string path, out string error)
        {
            error = null;
            path = PathUtil.Normalize(path);
            if (string.IsNullOrWhiteSpace(path))
            {
                error = "路径为空。";
                return null;
            }
            try
            {
                if (Directory.Exists(path))
                {
                    return DetectFolder(System.IO.Path.GetFullPath(path));
                }
                if (!File.Exists(path))
                {
                    error = "路径不存在: " + path;
                    return null;
                }
                string full = System.IO.Path.GetFullPath(path);
                string ext = System.IO.Path.GetExtension(full).ToLowerInvariant();
                if (ext == ".sln")
                {
                    return DetectSolution(full);
                }
                if (IsCSharpProjectFile(full))
                {
                    return new IdeProjectInfo
                    {
                        Path = full,
                        Name = System.IO.Path.GetFileNameWithoutExtension(full),
                        Kind = ProjectKind.CSharp,
                        RootDirectory = System.IO.Path.GetDirectoryName(full),
                        CsprojPath = full
                    };
                }
                if (IsLispProjectFile(full))
                {
                    return DetectLispProject(full);
                }
                if (IsCppProjectFile(full))
                {
                    return new IdeProjectInfo
                    {
                        Path = full,
                        Name = System.IO.Path.GetFileNameWithoutExtension(full),
                        Kind = ProjectKind.Cpp,
                        RootDirectory = System.IO.Path.GetDirectoryName(full),
                        CppProjectPath = full
                    };
                }
                error = "不支持的工程文件类型: " + ext;
                return null;
            }
            catch (Exception ex)
            {
                error = "识别工程失败: " + ex.Message;
                return null;
            }
        }

        private static IdeProjectInfo DetectLispProject(string projectFile)
        {
            IdeProjectInfo info = new IdeProjectInfo
            {
                Path = projectFile,
                Name = System.IO.Path.GetFileNameWithoutExtension(projectFile),
                Kind = ProjectKind.Lisp,
                RootDirectory = System.IO.Path.GetDirectoryName(projectFile)
            };
            foreach (string f in ReadLispProjectFiles(projectFile))
            {
                if (!info.LispFiles.Contains(f, StringComparer.OrdinalIgnoreCase))
                {
                    info.LispFiles.Add(f);
                }
            }
            return info;
        }

        private static IdeProjectInfo DetectSolution(string slnPath)
        {
            IdeProjectInfo info = new IdeProjectInfo
            {
                Path = slnPath,
                Name = System.IO.Path.GetFileNameWithoutExtension(slnPath),
                RootDirectory = System.IO.Path.GetDirectoryName(slnPath)
            };
            string dir = info.RootDirectory;
            bool cs = false;
            bool lisp = false;
            bool cpp = false;
            foreach (string rel in ReadSolutionProjects(slnPath))
            {
                string full;
                try
                {
                    full = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, rel));
                }
                catch
                {
                    continue;
                }
                if (IsLispProjectFile(full))
                {
                    lisp = true;
                    if (File.Exists(full))
                    {
                        foreach (string f in ReadLispProjectFiles(full))
                        {
                            if (!info.LispFiles.Contains(f, StringComparer.OrdinalIgnoreCase))
                            {
                                info.LispFiles.Add(f);
                            }
                        }
                    }
                }
                else if (IsCSharpProjectFile(full))
                {
                    cs = true;
                    if (info.CsprojPath == null)
                    {
                        info.CsprojPath = full;
                    }
                }
                else if (IsCppProjectFile(full))
                {
                    cpp = true;
                    if (info.CppProjectPath == null)
                    {
                        info.CppProjectPath = full;
                    }
                }
            }
            info.Kind = cs && lisp ? ProjectKind.Mixed
                : lisp ? ProjectKind.Lisp
                : cpp && cs ? ProjectKind.MixedCpp
                : cpp ? ProjectKind.Cpp
                : ProjectKind.CSharp;
            if (info.Kind == ProjectKind.Lisp)
            {
                info.Flavor = DescribeLispDialogFlavor(
                    HasTopLevelFile(dir, "*.fdcl") || HasTopLevelFile(dir, "*.fdb"),
                    HasTopLevelFile(dir, "*.odcl"),
                    HasTopLevelFile(dir, "*.dcl"),
                    HasTopLevelFile(dir, "*.dlx"));
            }
            return info;
        }

        private static IdeProjectInfo DetectFolder(string folder)
        {
            IdeProjectInfo info = new IdeProjectInfo
            {
                Path = folder,
                Name = System.IO.Path.GetFileName(folder.TrimEnd('\\', '/')),
                RootDirectory = folder
            };
            // 目录里若有 LISP 工程文件，用它的声明顺序（依赖顺序）
            string projectFile = Directory.GetFiles(folder, "*.fplisp", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(folder, "*.prj", SearchOption.TopDirectoryOnly))
                .FirstOrDefault();
            if (projectFile != null)
            {
                foreach (string f in ReadLispProjectFiles(projectFile))
                {
                    info.LispFiles.Add(f);
                }
                info.Path = projectFile;
                info.Name = System.IO.Path.GetFileNameWithoutExtension(projectFile);
            }
            else
            {
                foreach (string f in ScanLispFiles(folder))
                {
                    info.LispFiles.Add(f);
                }
            }
            bool cs = Directory.GetFiles(folder, "*.csproj", SearchOption.TopDirectoryOnly).Length > 0;
            if (cs)
            {
                info.CsprojPath = Directory.GetFiles(folder, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
            }
            string cppProj = Directory.GetFiles(folder, "*.vcxproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (cppProj != null)
            {
                info.CppProjectPath = cppProj;
            }

            // 对话框 / GRIP 资源：这些目录以前会被误判成"空的 AutoLISP 工程"
            bool hasFdcl = HasTopLevelFile(folder, "*.fdcl") || HasTopLevelFile(folder, "*.fdb");
            bool hasOdcl = HasTopLevelFile(folder, "*.odcl");
            bool hasDcl = HasTopLevelFile(folder, "*.dcl");
            bool hasDlx = HasTopLevelFile(folder, "*.dlx");
            bool hasGrip = HasTopLevelFile(folder, "*.grip") || HasTopLevelFile(folder, "*.grx");

            if (info.LispFiles.Count > 0 && cs)
            {
                info.Kind = ProjectKind.Mixed;
            }
            else if (info.LispFiles.Count > 0)
            {
                info.Kind = ProjectKind.Lisp;
                info.Flavor = DescribeLispDialogFlavor(hasFdcl, hasOdcl, hasDcl, hasDlx);
            }
            else if (cs && cppProj != null)
            {
                info.Kind = ProjectKind.MixedCpp;
            }
            else if (cs)
            {
                info.Kind = ProjectKind.CSharp;
            }
            else if (cppProj != null)
            {
                info.Kind = ProjectKind.Cpp;
            }
            else if (hasGrip)
            {
                info.Kind = ProjectKind.Other;
                info.Flavor = "GRIP / GRX 工程";
            }
            else if (hasFdcl)
            {
                info.Kind = ProjectKind.Other;
                info.Flavor = "FDCL 界面工程";
            }
            else if (hasOdcl)
            {
                info.Kind = ProjectKind.Other;
                info.Flavor = "OpenDCL 界面工程";
            }
            else if (hasDlx)
            {
                info.Kind = ProjectKind.Other;
                info.Flavor = "BlockStyler 对话框工程";
            }
            else if (hasDcl)
            {
                info.Kind = ProjectKind.Other;
                info.Flavor = "DCL 对话框工程";
            }
            else
            {
                // 空目录仍按 LISP 处理（保持旧行为：可以直接在目录里新建 .lsp）
                info.Kind = ProjectKind.Lisp;
            }
            return info;
        }

        private static bool HasTopLevelFile(string folder, string pattern)
        {
            try
            {
                return Directory.GetFiles(folder, pattern, SearchOption.TopDirectoryOnly).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static string DescribeLispDialogFlavor(bool fdcl, bool odcl, bool dcl, bool dlx)
        {
            if (fdcl) return "AutoLISP + FDCL 工程";
            if (odcl) return "AutoLISP + OpenDCL 工程";
            if (dlx) return "AutoLISP + BlockStyler 工程";
            if (dcl) return "AutoLISP + DCL 工程";
            return null;
        }

        /// <summary>递归扫描目录中的 LISP 源码（跳过 bin/obj/.git 等）。</summary>
        public static List<string> ScanLispFiles(string folder)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return list;
            }
            foreach (string f in Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories))
            {
                if (!IsLispSource(f))
                {
                    continue;
                }
                if (IsExcludedPath(f))
                {
                    continue;
                }
                list.Add(f);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        private static bool IsExcludedPath(string path)
        {
            string p = path.Replace('/', '\\');
            return p.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\.git\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\.vs\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ------------------------------------------------------------------
        // LISP 工程文件读写（兼容 Visual LISP .prj 与 FreeLisp 键值格式）
        // ------------------------------------------------------------------

        /// <summary>
        /// 读取 LISP 工程文件里的源码列表，保持声明顺序。
        /// 支持两种写法：
        ///   · FreeLisp 键值：<c>file=D:\path\a.lsp</c>
        ///   · Visual LISP （:OWN-LIST "D:/x/Free_Block" 无扩展名）——按 +.lsp 补全后再验证存在
        /// </summary>
        public static List<string> ReadLispProjectFiles(string projectFile)
        {
            List<string> files = new List<string>();
            if (string.IsNullOrEmpty(projectFile) || !File.Exists(projectFile))
            {
                return files;
            }
            string baseDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectFile)) ?? string.Empty;
            string text;
            try
            {
                text = File.ReadAllText(projectFile, Encoding.UTF8);
            }
            catch
            {
                return files;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> tryAdd = delegate(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return;
                }
                string value = raw.Trim().Trim('"').Trim('\'');
                if (value.Length == 0 || value.StartsWith("#", StringComparison.Ordinal) || value.StartsWith(";", StringComparison.Ordinal))
                {
                    return;
                }
                int eq = value.LastIndexOf('=');
                if (eq >= 0)
                {
                    value = value.Substring(eq + 1).Trim().Trim('"');
                }
                string resolved = ResolveLispPath(value, baseDir);
                if (resolved != null && seen.Add(resolved))
                {
                    files.Add(resolved);
                }
            };

            // 1) 键值行 / 带引号的路径（两种格式都覆盖）
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string line in lines)
            {
                string t = line.Trim();
                if (t.Length == 0)
                {
                    continue;
                }
                if (t.StartsWith("file", StringComparison.OrdinalIgnoreCase) && t.IndexOf('=') > 0)
                {
                    tryAdd(t);
                }
                else if (t.IndexOf('"') >= 0)
                {
                    // 同行可能有多个引号串
                    int i = 0;
                    while (i < t.Length)
                    {
                        int q1 = t.IndexOf('"', i);
                        if (q1 < 0)
                        {
                            break;
                        }
                        int q2 = t.IndexOf('"', q1 + 1);
                        if (q2 < 0)
                        {
                            break;
                        }
                        tryAdd(t.Substring(q1 + 1, q2 - q1 - 1));
                        i = q2 + 1;
                    }
                }
            }

            // 2) 裸路径（部分 .prj 写成 (setq x "..." ) 之外的 token）
            if (files.Count == 0)
            {
                foreach (string token in text.Split(new[] { ' ', '\t', '\r', '\n', '(', ')', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string v = token.Trim().Trim('"');
                    if (IsLispSource(v) || (System.IO.Path.GetExtension(v).Length == 0 && ResolveLispPath(v, baseDir) != null))
                    {
                        tryAdd(v);
                    }
                }
            }
            return files;
        }

        private static string ResolveLispPath(string value, string baseDir)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            string candidate = value.Replace('/', '\\');
            try
            {
                if (!System.IO.Path.IsPathRooted(candidate))
                {
                    if (baseDir.Length == 0)
                    {
                        return null;
                    }
                    candidate = System.IO.Path.Combine(baseDir, candidate);
                }
                candidate = System.IO.Path.GetFullPath(candidate);
            }
            catch
            {
                return null;
            }
            if (File.Exists(candidate))
            {
                return candidate;
            }
            // Visual LISP 的 OWN-LIST 不带扩展名
            foreach (string ext in LispSourceExtensions)
            {
                if (File.Exists(candidate + ext))
                {
                    return candidate + ext;
                }
            }
            return null;
        }

        /// <summary>把工程写成 FreeLisp 键值格式（可被 LispProject.Load 直接读取）。</summary>
        public void SaveLispProject(string projectFilePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# FreeLisp Project");
            sb.AppendLine("name=" + (Name ?? string.Empty));
            sb.AppendLine("created=" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("active=" + (LispFiles.Count > 0 ? LispFiles[0] : string.Empty));
            if (!string.IsNullOrEmpty(StartupCommand))
            {
                sb.AppendLine("startup=" + StartupCommand);
            }
            foreach (string f in LispFiles)
            {
                sb.AppendLine("file=" + f);
            }
            File.WriteAllText(projectFilePath, sb.ToString(), new UTF8Encoding(false));
            Path = projectFilePath;
        }

        /// <summary>从解决方案文本中读出所有工程条目（相对路径，任意扩展名）。</summary>
        public static List<string> ReadSolutionProjects(string slnPath)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(slnPath) || !File.Exists(slnPath))
            {
                return list;
            }
            foreach (string raw in File.ReadAllLines(slnPath))
            {
                string line = raw.Trim();
                if (!line.StartsWith("Project(\"", StringComparison.Ordinal))
                {
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq < 0)
                {
                    continue;
                }
                string right = line.Substring(eq + 1).Trim();
                int q1 = right.IndexOf('"');
                if (q1 < 0)
                {
                    continue;
                }
                int q2 = right.IndexOf('"', q1 + 1);
                int q3 = q2 < 0 ? -1 : right.IndexOf('"', q2 + 1);
                int q4 = q3 < 0 ? -1 : right.IndexOf('"', q3 + 1);
                if (q4 < 0)
                {
                    continue;
                }
                string rel = right.Substring(q3 + 1, q4 - q3 - 1).Trim();
                if (rel.Length > 0)
                {
                    list.Add(rel);
                }
            }
            return list;
        }
    }
}
