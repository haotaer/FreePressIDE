using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace FreePressIde.Editing
{
    /// <summary>
    /// Roslyn 编译用的引用装配。
    ///
    /// 以前是"扫 AppDomain 里已加载的、名字在白名单里的程序集"——这条路的致命问题是
    /// IDE 进程根本没加载 AcMgd/AcDbMgd/NXOpen，于是 CAD / NX 插件代码在编辑器里全是大红波浪，
    /// 连带 Go to Definition / Hover / 补全一起失灵（它们用的是同一份引用）。
    ///
    /// 现在按"真实编译时的来源"装配：
    ///   1. 核心库：AppContext 的 TRUSTED_PLATFORM_ASSEMBLIES（net9 下这是唯一可靠来源）；
    ///   2. 工程文件：&lt;Reference HintPath&gt; / &lt;ProjectReference&gt; / NuGet 的 obj/project.assets.json；
    ///   3. CAD：CadHosts 枚举出的 AutoCAD 安装目录里的 AcMgd/AcDbMgd/AcCoreMgd…；
    ///   4. NX：UGII_BASE_DIR 或 Program Files\Siemens\NX* 的 NXBIN\NXOpen*.dll。
    /// </summary>
    public static class RoslynReferences
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, MetadataReference> FileCache =
            new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        private static List<MetadataReference> _core;
        private static List<MetadataReference> _cad;
        private static List<MetadataReference> _nx;
        private static string _cadNote = string.Empty;
        private static string _nxNote = string.Empty;

        /// <summary>核心库引用（TPA 全量，只取一次）。</summary>
        public static IReadOnlyList<MetadataReference> Core
        {
            get
            {
                lock (Gate)
                {
                    if (_core != null)
                    {
                        return _core;
                    }
                    var list = new List<MetadataReference>();
                    string tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
                    if (!string.IsNullOrEmpty(tpa))
                    {
                        foreach (string path in tpa.Split(Path.PathSeparator))
                        {
                            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                            {
                                AddPath(list, path);
                            }
                        }
                    }
                    if (list.Count == 0)
                    {
                        // 极端兜底：宿主已加载的程序集
                        foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            try
                            {
                                if (!string.IsNullOrEmpty(asm.Location))
                                {
                                    AddPath(list, asm.Location);
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                    _core = list;
                    return _core;
                }
            }
        }

        /// <summary>按文件装配引用：核心库 + 工程引用 +（用到时才加）CAD / NX 程序集。</summary>
        public static IReadOnlyList<MetadataReference> ForFile(string filePath)
        {
            var result = new List<MetadataReference>(Core);
            var seen = new HashSet<string>(result.OfType<PortableExecutableReference>()
                .Select(r => r.FilePath ?? string.Empty), StringComparer.OrdinalIgnoreCase);

            string projectDir = null;
            string projectFile = FindProjectFile(filePath, out projectDir);
            if (!string.IsNullOrEmpty(projectFile))
            {
                foreach (string path in ReadProjectReferences(projectFile, projectDir))
                {
                    AddPath(result, path, seen);
                }
            }

            // CAD / NX 程序集：只有当工程确实引用了它们，或文件里写了 using 时才加载，
            // 避免每开一个普通 .cs 都去扫磁盘。
            bool wantsCad = MentionsCad(filePath, projectFile, projectDir);
            bool wantsNx = MentionsNx(filePath, projectFile, projectDir);
            if (wantsCad)
            {
                foreach (MetadataReference reference in CadAssemblies())
                {
                    AddReference(result, reference, seen);
                }
            }
            if (wantsNx)
            {
                foreach (MetadataReference reference in NxAssemblies())
                {
                    AddReference(result, reference, seen);
                }
            }
            return result;
        }

        /// <summary>引用装配情况的可读说明（自测与"环境诊断"用）。</summary>
        public static string Describe(string filePath)
        {
            IReadOnlyList<MetadataReference> refs = ForFile(filePath);
            string projectFile = FindProjectFile(filePath, out _);
            var sb = new StringBuilder();
            sb.Append("引用 ").Append(refs.Count).Append(" 个");
            sb.Append("（核心 ").Append(Core.Count);
            sb.Append(" / CAD ").Append(CadAssemblies().Count);
            sb.Append(" / NX ").Append(NxAssemblies().Count).Append("）");
            sb.Append("；工程 ").Append(string.IsNullOrEmpty(projectFile) ? "未识别" : Path.GetFileName(projectFile));
            if (!string.IsNullOrEmpty(_cadNote))
            {
                sb.Append("；CAD: ").Append(_cadNote);
            }
            if (!string.IsNullOrEmpty(_nxNote))
            {
                sb.Append("；NX: ").Append(_nxNote);
            }
            return sb.ToString();
        }

        // ────────────────────────────── 工程文件 ──────────────────────────────

        /// <summary>从文件所在目录往上找最近的 .csproj。</summary>
        public static string FindProjectFile(string filePath, out string projectDir)
        {
            projectDir = null;
            if (string.IsNullOrEmpty(filePath))
            {
                return null;
            }
            try
            {
                string dir;
                if (File.Exists(filePath))
                {
                    dir = Path.GetDirectoryName(filePath);
                }
                else if (Directory.Exists(filePath))
                {
                    dir = filePath;
                }
                else
                {
                    // 还没落盘的新文件（"另存前"的编辑）：按它将来所在的目录算
                    dir = Path.GetDirectoryName(filePath);
                }
                for (int i = 0; i < 12 && !string.IsNullOrEmpty(dir); i++)
                {
                    string[] found = Directory.GetFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly);
                    if (found.Length > 0)
                    {
                        projectDir = dir;
                        return found[0];
                    }
                    DirectoryInfo parent = Directory.GetParent(dir);
                    if (parent == null)
                    {
                        break;
                    }
                    dir = parent.FullName;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>读出工程里所有能落地的引用路径（HintPath / ProjectReference 产物 / NuGet 资产）。</summary>
        public static List<string> ReadProjectReferences(string projectFile, string projectDir)
        {
            var paths = new List<string>();
            if (string.IsNullOrEmpty(projectFile) || !File.Exists(projectFile))
            {
                return paths;
            }
            try
            {
                XDocument doc = XDocument.Load(projectFile);
                foreach (XElement reference in doc.Descendants().Where(e => e.Name.LocalName == "Reference"))
                {
                    XElement hint = reference.Elements().FirstOrDefault(e => e.Name.LocalName == "HintPath");
                    if (hint != null && !string.IsNullOrWhiteSpace(hint.Value))
                    {
                        string path = Path.GetFullPath(Path.Combine(projectDir, hint.Value.Trim()));
                        if (File.Exists(path))
                        {
                            paths.Add(path);
                        }
                    }
                }

                // ProjectReference：拿对方 bin 下的产物（数量少，够用；真编译还是靠 dotnet build）
                foreach (XElement pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    string include = (string)pr.Attribute("Include");
                    if (string.IsNullOrWhiteSpace(include))
                    {
                        continue;
                    }
                    string otherProject = Path.GetFullPath(Path.Combine(projectDir, include.Trim()));
                    string name = Path.GetFileNameWithoutExtension(otherProject);
                    string otherDir = Path.GetDirectoryName(otherProject);
                    foreach (string candidate in FindOutputs(otherDir, name))
                    {
                        paths.Add(candidate);
                    }
                }
            }
            catch
            {
            }
            paths.AddRange(ReadNuGetAssets(projectDir));
            return paths;
        }

        private static IEnumerable<string> FindOutputs(string projectDir, string assemblyName)
        {
            var outputs = new List<string>();
            try
            {
                string bin = Path.Combine(projectDir, "bin");
                if (!Directory.Exists(bin))
                {
                    return outputs;
                }
                // 只认 bin 下三层，避免深扫
                foreach (string file in Directory.GetFiles(bin, assemblyName + ".dll", SearchOption.AllDirectories))
                {
                    outputs.Add(file);
                }
                outputs.Sort((a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
                if (outputs.Count > 1)
                {
                    outputs.RemoveRange(1, outputs.Count - 1);
                }
            }
            catch
            {
            }
            return outputs;
        }

        /// <summary>obj/project.assets.json 里的 compile 资产（NuGet 包引用的真实程序集）。</summary>
        private static List<string> ReadNuGetAssets(string projectDir)
        {
            var paths = new List<string>();
            if (string.IsNullOrEmpty(projectDir))
            {
                return paths;
            }
            string assets = Path.Combine(projectDir, "obj", "project.assets.json");
            if (!File.Exists(assets))
            {
                return paths;
            }
            try
            {
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(assets)))
                {
                    JsonElement root = doc.RootElement;
                    var folders = new List<string>();
                    if (root.TryGetProperty("packageFolders", out JsonElement pf))
                    {
                        foreach (JsonProperty p in pf.EnumerateObject())
                        {
                            folders.Add(p.Name);
                        }
                    }
                    var libraries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (root.TryGetProperty("libraries", out JsonElement libs))
                    {
                        foreach (JsonProperty lib in libs.EnumerateObject())
                        {
                            if (lib.Value.TryGetProperty("path", out JsonElement pathEl))
                            {
                                libraries[lib.Name] = pathEl.GetString() ?? string.Empty;
                            }
                        }
                    }
                    if (root.TryGetProperty("targets", out JsonElement targets))
                    {
                        foreach (JsonProperty target in targets.EnumerateObject())
                        {
                            foreach (JsonProperty pkg in target.Value.EnumerateObject())
                            {
                                if (!pkg.Value.TryGetProperty("compile", out JsonElement compile))
                                {
                                    continue;
                                }
                                string libPath;
                                if (!libraries.TryGetValue(pkg.Name, out libPath))
                                {
                                    continue;
                                }
                                foreach (JsonProperty asset in compile.EnumerateObject())
                                {
                                    if (!asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                                    {
                                        continue;
                                    }
                                    foreach (string folder in folders)
                                    {
                                        string full = Path.Combine(folder, libPath.Replace('/', Path.DirectorySeparatorChar),
                                            asset.Name.Replace('/', Path.DirectorySeparatorChar));
                                        if (File.Exists(full))
                                        {
                                            paths.Add(full);
                                            break;
                                        }
                                    }
                                }
                            }
                            break;   // 只取第一个 TFM，多目标只会互相污染
                        }
                    }
                }
            }
            catch
            {
            }
            return paths;
        }

        // ────────────────────────────── CAD / NX ──────────────────────────────

        /// <summary>AutoCAD 托管程序集（AcMgd / AcDbMgd / AcCoreMgd / AcWindows / AdWindows）。</summary>
        public static List<MetadataReference> CadAssemblies()
        {
            lock (Gate)
            {
                if (_cad != null)
                {
                    return _cad;
                }
                _cad = new List<MetadataReference>();
                string dir = FindCadAssemblyDir();
                if (string.IsNullOrEmpty(dir))
                {
                    _cadNote = "未找到已安装的 AutoCAD 托管程序集目录";
                    return _cad;
                }
                var names = new[] { "AcCoreMgd.dll", "AcDbMgd.dll", "AcMgd.dll", "AcWindows.dll", "AdWindows.dll", "AcCui.dll" };
                foreach (string name in names)
                {
                    string full = Path.Combine(dir, name);
                    if (File.Exists(full))
                    {
                        AddPath(_cad, full);
                    }
                }
                _cadNote = dir + "（" + _cad.Count + " 个）";
                return _cad;
            }
        }

        private static string FindCadAssemblyDir()
        {
            try
            {
                foreach (Lisp.CadProduct product in Lisp.CadHosts.DiscoverInstalled())
                {
                    if (product.Kind != Lisp.CadProductKind.AutoCAD || string.IsNullOrEmpty(product.ExePath))
                    {
                        continue;
                    }
                    string dir = Path.GetDirectoryName(product.ExePath);
                    if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "AcMgd.dll")))
                    {
                        return dir;
                    }
                }
            }
            catch
            {
            }
            // 兜底：常见安装目录（不递归全盘）
            foreach (string root in new[] { @"C:\Program Files\Autodesk", @"D:\Program Files\Autodesk" })
            {
                try
                {
                    if (!Directory.Exists(root))
                    {
                        continue;
                    }
                    foreach (string dir in Directory.GetDirectories(root, "AutoCAD*"))
                    {
                        if (File.Exists(Path.Combine(dir, "AcMgd.dll")))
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

        /// <summary>NX Open 托管程序集（NXOpen / NXOpen.UF / NXOpenUI / NXOpen.Utilities）。</summary>
        public static List<MetadataReference> NxAssemblies()
        {
            lock (Gate)
            {
                if (_nx != null)
                {
                    return _nx;
                }
                _nx = new List<MetadataReference>();
                string dir = FindNxBinDir();
                if (string.IsNullOrEmpty(dir))
                {
                    _nxNote = "未找到 NX 安装（UGII_BASE_DIR 与 Program Files\\Siemens 都没有）";
                    return _nx;
                }
                var names = new[] { "NXOpen.dll", "NXOpen.UF.dll", "NXOpen.Utilities.dll", "NXOpenUI.dll", "NXOpen.NXOpenUI.dll" };
                foreach (string name in names)
                {
                    string full = Path.Combine(dir, name);
                    if (File.Exists(full))
                    {
                        AddPath(_nx, full);
                    }
                }
                _nxNote = dir + "（" + _nx.Count + " 个）";
                return _nx;
            }
        }

        private static string FindNxBinDir()
        {
            try
            {
                string baseDir = Environment.GetEnvironmentVariable("UGII_BASE_DIR");
                if (!string.IsNullOrEmpty(baseDir))
                {
                    string bin = ProbeNxManaged(Path.Combine(baseDir, "NXBIN"));
                    if (bin != null)
                    {
                        return bin;
                    }
                }
                foreach (string root in new[] { @"C:\Program Files\Siemens", @"D:\Program Files\Siemens" })
                {
                    if (!Directory.Exists(root))
                    {
                        continue;
                    }
                    foreach (string dir in Directory.GetDirectories(root, "NX*"))
                    {
                        string bin = ProbeNxManaged(Path.Combine(dir, "NXBIN"));
                        if (bin != null)
                        {
                            return bin;
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>
        /// NX 的托管程序集不在 NXBIN 根上，而是在 NXBIN\managed（或 managed_core）里；
        /// 只找 NXBIN\NXOpen.dll 会得出"没装 NX"的错误结论（本机 NX2406 就是这么漏掉的）。
        /// </summary>
        private static string ProbeNxManaged(string nxBin)
        {
            if (string.IsNullOrEmpty(nxBin) || !Directory.Exists(nxBin))
            {
                return null;
            }
            if (File.Exists(Path.Combine(nxBin, "NXOpen.dll")))
            {
                return nxBin;
            }
            foreach (string sub in new[] { "managed", "managed_core" })
            {
                string dir = Path.Combine(nxBin, sub);
                if (File.Exists(Path.Combine(dir, "NXOpen.dll")))
                {
                    return dir;
                }
            }
            return null;
        }

        private static bool MentionsCad(string filePath, string projectFile, string projectDir)
        {
            if (ProjectTextContains(projectFile, "AcMgd") || ProjectTextContains(projectFile, "AcDbMgd")
                || ProjectTextContains(projectFile, "AutoCAD"))
            {
                return true;
            }
            return FileMentions(filePath, "Autodesk.");
        }

        private static bool MentionsNx(string filePath, string projectFile, string projectDir)
        {
            if (ProjectTextContains(projectFile, "NXOpen") || ProjectTextContains(projectFile, "Siemens"))
            {
                return true;
            }
            return FileMentions(filePath, "NXOpen");
        }

        private static bool ProjectTextContains(string projectFile, string token)
        {
            if (string.IsNullOrEmpty(projectFile) || !File.Exists(projectFile))
            {
                return false;
            }
            try
            {
                return File.ReadAllText(projectFile).IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool FileMentions(string filePath, string token)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return false;
            }
            try
            {
                // 只读前 64KB，够看到 using 区
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    char[] buffer = new char[64 * 1024];
                    int read = reader.Read(buffer, 0, buffer.Length);
                    return new string(buffer, 0, read).IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        // ────────────────────────────── 工具 ──────────────────────────────

        private static void AddPath(List<MetadataReference> list, string path, HashSet<string> seen = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }
            if (seen != null && !seen.Add(path))
            {
                return;
            }
            MetadataReference reference = GetOrCreate(path);
            if (reference != null)
            {
                list.Add(reference);
            }
        }

        private static void AddReference(List<MetadataReference> list, MetadataReference reference, HashSet<string> seen)
        {
            var portable = reference as PortableExecutableReference;
            string path = portable != null ? portable.FilePath : null;
            if (path == null || seen == null || seen.Add(path))
            {
                if (reference != null)
                {
                    list.Add(reference);
                }
            }
        }

        private static MetadataReference GetOrCreate(string path)
        {
            lock (Gate)
            {
                MetadataReference cached;
                if (FileCache.TryGetValue(path, out cached))
                {
                    return cached;
                }
                try
                {
                    cached = MetadataReference.CreateFromFile(path);
                    FileCache[path] = cached;
                    return cached;
                }
                catch
                {
                    FileCache[path] = null;
                    return null;
                }
            }
        }
    }
}
