using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace FreePressIde.Project
{
    /// <summary>项目树节点。</summary>
    public sealed class ProjectNode
    {
        public string Name;
        public string Path;
        public bool IsFolder;
        public bool IsProject;
        public ProjectNode Parent;
        /// <summary>节点所属工程类型（决定双击打开方式、构建/调试链路）。</summary>
        public ProjectKind Kind = ProjectKind.CSharp;
        /// <summary>LISP 工程的启动文件（树上加标记，调试时优先执行它）。</summary>
        public bool IsStartup;
        public List<ProjectNode> Children = new List<ProjectNode>();
    }

    /// <summary>加载 .sln / .csproj / .fplisp / .prj / 目录为文件树；收集可编译源码文件。</summary>
    public static class ProjectLoader
    {
        /// <summary>打开解决方案、项目或目录：按类型分发。返回根节点（null 表示失败）。</summary>
        public static ProjectNode Open(string path, out string error)
        {
            error = null;
            path = PathUtil.Normalize(path);
            if (string.IsNullOrEmpty(path))
            {
                error = "路径为空。";
                return null;
            }
            if (PathUtil.IsDriveRoot(path))
            {
                error = PathUtil.DescribeMissing(path);
                return null;
            }
            // 目录：LISP / 混合项目，直接扫描建树
            if (Directory.Exists(path))
            {
                IdeProjectInfo info;
                string detectError;
                info = IdeProjectInfo.Detect(path, out detectError);
                ProjectNode dirRoot = new ProjectNode
                {
                    Name = Path.GetFileName(path.TrimEnd('\\', '/')),
                    Path = path,
                    IsFolder = true,
                    IsProject = false,
                    Kind = info != null ? info.Kind : ProjectKind.Lisp
                };
                BuildFolderTree(dirRoot, path);
                MarkLispStartup(dirRoot, info);
                return dirRoot;
            }
            if (!File.Exists(path))
            {
                error = "路径不存在: " + path;
                return null;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (ext == ".sln")
                {
                    return LoadSolution(path);
                }
                if (ext == ".csproj" || ext == ".vbproj" || ext == ".fsproj")
                {
                    return LoadProject(path);
                }
                if (IdeProjectInfo.IsLispProjectFile(path))
                {
                    return LoadLispProject(path);
                }
                if (IdeProjectInfo.IsCppProjectFile(path))
                {
                    return LoadCppProject(path);
                }
                error = "不支持的工程文件类型: " + ext;
                return null;
            }
            catch (Exception ex)
            {
                error = "解析失败: " + ex.Message;
                return null;
            }
        }

        /// <summary>打开 LISP 工程（.fplisp / Visual LISP .prj）：按工程声明的加载顺序建树。</summary>
        private static ProjectNode LoadLispProject(string projectPath)
        {
            string dir = Path.GetDirectoryName(projectPath) ?? string.Empty;
            ProjectNode root = new ProjectNode
            {
                Name = Path.GetFileNameWithoutExtension(projectPath),
                Path = projectPath,
                IsFolder = true,
                IsProject = true,
                Kind = ProjectKind.Lisp
            };
            List<string> files = IdeProjectInfo.ReadLispProjectFiles(projectPath);
            foreach (string file in files)
            {
                AddFileToTree(root, file, dir);
            }
            // 工程声明的 .prj 往往只列 .lsp；DCL / OpenDCL / FDCL / BlockStyler 对话框是同一工程的
            // 资源文件，不列出来用户就只能在资源管理器里找。按目录补齐（已在树上的不重复加）。
            AddSiblingDialogFiles(root, dir);
            AddSupportFiles(root, dir, null);
            if (root.Children.Count > 0)
            {
                // 工程文件本身放最后，便于查看/编辑
                root.Children.Add(new ProjectNode
                {
                    Name = Path.GetFileName(projectPath),
                    Path = projectPath,
                    IsFolder = false,
                    Parent = root,
                    Kind = ProjectKind.Lisp
                });
            }
            else
            {
                BuildFolderTree(root, dir);
            }
            // 首个源码文件视为启动文件
            ProjectNode first = root.Children.FirstOrDefault(c => !c.IsFolder && IdeProjectInfo.IsLispSource(c.Path));
            if (first != null)
            {
                first.IsStartup = true;
            }
            return root;
        }

        /// <summary>把工程目录里的对话框 / GRIP 资源补进树（不做递归，避免把 bin、obj 拉进来）。</summary>
        /// <summary>把工程文件、构建/部署脚本、说明文档挂到树上（顶层，不递归）。</summary>
        private static void AddSupportFiles(ProjectNode root, string dir, string projectFile)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }
            HashSet<string> known = new HashSet<string>(
                EnumerateNodes(root).Where(n => !n.IsFolder && !string.IsNullOrEmpty(n.Path)).Select(n => n.Path),
                StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string f)
            {
                if (File.Exists(f) && known.Add(f))
                {
                    AddFileToTree(root, f, dir);
                }
            };
            if (!string.IsNullOrEmpty(projectFile))
            {
                add(projectFile);
            }
            foreach (string pattern in new[] { "*.ps1", "*.bat", "*.cmd", "*.def", "*.md" })
            {
                try
                {
                    foreach (string f in Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                    {
                        add(f);
                    }
                }
                catch
                {
                }
            }
        }

        private static void AddSiblingDialogFiles(ProjectNode root, string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }
            HashSet<string> known = new HashSet<string>(
                EnumerateNodes(root).Where(n => !n.IsFolder && !string.IsNullOrEmpty(n.Path)).Select(n => n.Path),
                StringComparer.OrdinalIgnoreCase);
            foreach (string ext in IdeProjectInfo.DialogSourceExtensions.Concat(IdeProjectInfo.GripExtensions))
            {
                string[] found;
                try
                {
                    found = Directory.GetFiles(dir, "*" + ext, SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    continue;
                }
                foreach (string f in found)
                {
                    if (known.Add(f))
                    {
                        AddFileToTree(root, f, dir);
                    }
                }
            }
        }

        private static void MarkLispStartup(ProjectNode root, IdeProjectInfo info)
        {
            if (info == null || info.LispFiles.Count == 0)
            {
                return;
            }
            string startup = info.LispFiles[0];
            foreach (ProjectNode n in EnumerateNodes(root))
            {
                if (!n.IsFolder && string.Equals(n.Path, startup, StringComparison.OrdinalIgnoreCase))
                {
                    n.IsStartup = true;
                }
            }
        }

        private static IEnumerable<ProjectNode> EnumerateNodes(ProjectNode node)
        {
            yield return node;
            foreach (ProjectNode child in node.Children)
            {
                foreach (ProjectNode n in EnumerateNodes(child))
                {
                    yield return n;
                }
            }
        }

        /// <summary>从 sln 中解析项目条目：C# 工程与 LISP 工程并列显示（一个解决方案可同时含两类）。</summary>
        private static ProjectNode LoadSolution(string slnPath)
        {
            ProjectNode root = new ProjectNode
            {
                Name = Path.GetFileNameWithoutExtension(slnPath),
                Path = slnPath,
                IsFolder = true,
                IsProject = false,
                Kind = ProjectKind.CSharp
            };
            string dir = Path.GetDirectoryName(slnPath) ?? string.Empty;
            List<string> projectFiles = new List<string>();
            bool hasCSharp = false;
            bool hasLisp = false;
            bool hasCpp = false;

            foreach (string rel in IdeProjectInfo.ReadSolutionProjects(slnPath))
            {
                string full;
                try
                {
                    full = Path.GetFullPath(Path.Combine(dir, rel));
                }
                catch
                {
                    continue;
                }
                string ext = Path.GetExtension(full).ToLowerInvariant();
                bool isCSharp = Array.IndexOf(IdeProjectInfo.CSharpProjectExtensions, ext) >= 0;
                bool isLisp = IdeProjectInfo.IsLispProjectFile(full);
                bool isCpp = IdeProjectInfo.IsCppProjectFile(full);
                if (!isCSharp && !isLisp && !isCpp)
                {
                    continue;
                }
                projectFiles.Add(full);
                ProjectNode node = new ProjectNode
                {
                    Name = Path.GetFileNameWithoutExtension(full),
                    Path = full,
                    IsProject = true,
                    IsFolder = true,
                    Parent = root,
                    Kind = isLisp ? ProjectKind.Lisp : (isCpp ? ProjectKind.Cpp : ProjectKind.CSharp)
                };
                if (isLisp && File.Exists(full))
                {
                    // LISP 工程：把文件按加载顺序挂到该工程节点下
                    foreach (string f in IdeProjectInfo.ReadLispProjectFiles(full))
                    {
                        AddFileToTree(node, f, Path.GetDirectoryName(full) ?? dir);
                    }
                    if (node.Children.Count > 0)
                    {
                        node.Children[0].IsStartup = true;
                    }
                    hasLisp = true;
                }
                else if (isCSharp)
                {
                    hasCSharp = true;
                    if (File.Exists(full))
                    {
                        AddCSharpFiles(node, full);
                    }
                }
                else if (isCpp)
                {
                    hasCpp = true;
                    if (File.Exists(full))
                    {
                        AddCppFiles(node, full);
                    }
                }
                root.Children.Add(node);
            }

            if (hasCSharp && hasLisp)
            {
                root.Kind = ProjectKind.Mixed;
            }
            else if (hasLisp)
            {
                root.Kind = ProjectKind.Lisp;
            }
            else if (hasCpp && hasCSharp)
            {
                root.Kind = ProjectKind.MixedCpp;
            }
            else if (hasCpp)
            {
                root.Kind = ProjectKind.Cpp;
            }

            if (projectFiles.Count == 0)
            {
                // 空 sln 或解析失败：把 sln 所在目录作为文件夹展示
                BuildFolderTree(root, dir);
            }
            return root;
        }

        /// <summary>把 .vcxproj 解析为文件树（源文件 + 头文件 + 工程文件）。</summary>
        private static ProjectNode LoadCppProject(string vcxprojPath)
        {
            ProjectNode root = new ProjectNode
            {
                Name = Path.GetFileNameWithoutExtension(vcxprojPath),
                Path = vcxprojPath,
                IsFolder = true,
                IsProject = true,
                Kind = ProjectKind.Cpp
            };
            AddCppFiles(root, vcxprojPath);
            AddSupportFiles(root, Path.GetDirectoryName(vcxprojPath) ?? string.Empty, null);
            if (root.Children.Count == 0)
            {
                BuildFolderTree(root, Path.GetDirectoryName(vcxprojPath) ?? string.Empty);
            }
            return root;
        }

        /// <summary>读 vcxproj 里的 ClCompile / ClInclude，按相对目录挂到树上。</summary>
        private static void AddCppFiles(ProjectNode node, string vcxprojPath)
        {
            string dir = Path.GetDirectoryName(vcxprojPath) ?? string.Empty;
            FreePressIde.Cpp.CppProjectInfo info = FreePressIde.Cpp.CppProjectInfo.Load(vcxprojPath);
            if (info != null)
            {
                foreach (string f in info.SourceFiles.Where(File.Exists))
                {
                    AddFileToTree(node, f, dir);
                }
                foreach (string f in info.HeaderFiles.Where(File.Exists))
                {
                    AddFileToTree(node, f, dir);
                }
            }
            node.Children.Add(new ProjectNode
            {
                Name = Path.GetFileName(vcxprojPath),
                Path = vcxprojPath,
                IsFolder = false,
                Parent = node,
                Kind = ProjectKind.Cpp
            });
        }

        /// <summary>把 csproj 解析为文件树（源码 + 内容文件 + 子目录）。</summary>
        private static ProjectNode LoadProject(string csprojPath)
        {
            ProjectNode root = new ProjectNode
            {
                Name = Path.GetFileNameWithoutExtension(csprojPath),
                Path = csprojPath,
                IsFolder = true,
                IsProject = true,
                Kind = ProjectKind.CSharp
            };
            AddCSharpFiles(root, csprojPath);
            return root;
        }

        /// <summary>把 csproj 的源码/资源文件挂到给定节点下（sln 里的工程节点与大根节点共用）。</summary>
        private static void AddCSharpFiles(ProjectNode root, string csprojPath)
        {
            string dir = Path.GetDirectoryName(csprojPath) ?? string.Empty;
            List<string> sourceFiles = GetSourceFiles(csprojPath);
            foreach (string file in sourceFiles)
            {
                AddFileToTree(root, file, dir);
            }
            // 工程文件本身与构建/部署脚本也挂到树上：以前 csproj 工程的树里看不到 csproj，
            // 想在 IDE 里改 HintPath 或跑 build.ps1 只能去资源管理器。
            AddSupportFiles(root, dir, csprojPath);
            // 追加资源文件（图片/样式/配置），实现项目资源管理
            string[] resExt = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".xaml", ".resx", ".json", ".ttf", ".svg", ".properties", ".lsp", ".lisp",
                ".dcl", ".odcl", ".fdcl", ".fdb", ".dlx", ".grip", ".grx", ".def", ".md" };
            HashSet<string> known = new HashSet<string>(sourceFiles, StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (IsExcluded(f))
                {
                    continue;
                }
                string fe = Path.GetExtension(f).ToLowerInvariant();
                if (Array.IndexOf(resExt, fe) >= 0 && !known.Contains(f))
                {
                    AddFileToTree(root, f, dir);
                }
            }
        }

        /// <summary>收集 csproj 的可编译源码与内容文件（SDK 格式 glob + 显式 Compile/None Include）。</summary>
        public static List<string> GetSourceFiles(string csprojPath)
        {
            List<string> files = new List<string>();
            string dir = Path.GetDirectoryName(csprojPath) ?? string.Empty;
            XDocument doc;
            try
            {
                doc = XDocument.Load(csprojPath);
            }
            catch
            {
                return files;
            }

            XNamespace ns = doc.Root != null ? doc.Root.Name.Namespace : XNamespace.None;
            string sdkAttr = null;
            if (doc.Root != null)
            {
                sdkAttr = doc.Root.Attribute("Sdk") != null ? doc.Root.Attribute("Sdk").Value : null;
            }

            HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Exclude="a.cs;b\**\*.cs" —— 先收集，再在展开 Include 时过滤
            HashSet<string> excludeFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> excludeWildcards = new List<string>();

            IEnumerable<XElement> items = doc.Descendants(ns + "Compile").Concat(doc.Descendants(ns + "None"));
            foreach (XElement item in items)
            {
                XAttribute exclude = item.Attribute("Exclude");
                if (exclude == null || string.IsNullOrEmpty(exclude.Value))
                {
                    continue;
                }
                foreach (string raw in exclude.Value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string token = raw.Trim().Replace('/', '\\');
                    if (token.Length == 0)
                    {
                        continue;
                    }
                    if (token.Contains("*"))
                    {
                        excludeWildcards.Add(token);
                    }
                    else
                    {
                        try { excludeFiles.Add(Path.GetFullPath(Path.Combine(dir, token))); } catch { }
                    }
                }
            }

            Func<string, bool> isExcludedByItem = delegate(string file)
            {
                if (excludeFiles.Contains(file))
                {
                    return true;
                }
                foreach (string pattern in excludeWildcards)
                {
                    string search = Path.GetFileName(pattern);
                    if (!string.Equals(Path.GetFileName(file), search, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    int star = pattern.IndexOf("**", StringComparison.Ordinal);
                    if (star < 0)
                    {
                        continue;
                    }
                    string prefix = pattern.Substring(0, star).TrimEnd('\\');
                    if (prefix.Length == 0 || file.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
                return false;
            };

            Action<string> addFile = delegate(string pattern)
            {
                if (string.IsNullOrEmpty(pattern))
                {
                    return;
                }
                string normalized = pattern.Trim().Replace('/', '\\');
                if (normalized.Contains("*"))
                {
                    // MSBuild 通配（src\**\*.cs）：取 ** 之前的部分作搜索根，最后一段作文件名模式。
                    bool recursive = normalized.IndexOf("**", StringComparison.Ordinal) >= 0;
                    string search = Path.GetFileName(normalized);
                    string basePart;
                    int star = normalized.IndexOf("**", StringComparison.Ordinal);
                    if (star >= 0)
                    {
                        basePart = normalized.Substring(0, star).TrimEnd('\\');
                    }
                    else
                    {
                        basePart = Path.GetDirectoryName(normalized) ?? string.Empty;
                    }
                    string searchRoot = Path.IsPathRooted(basePart) ? basePart : Path.Combine(dir, basePart);
                    if (!Directory.Exists(searchRoot))
                    {
                        searchRoot = dir;
                    }
                    if (!Directory.Exists(searchRoot) || search.Length == 0)
                    {
                        return;
                    }
                    foreach (string f in Directory.GetFiles(searchRoot, search,
                        recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                    {
                        if (IsExcluded(f) || isExcludedByItem(f) || !added.Add(f))
                        {
                            continue;
                        }
                        files.Add(f);
                    }
                    return;
                }
                string full;
                try { full = Path.GetFullPath(Path.Combine(dir, normalized)); }
                catch { return; }
                if (!File.Exists(full) || isExcludedByItem(full) || !added.Add(full))
                {
                    return;
                }
                files.Add(full);
            };

            // SDK 默认：包含 **/*.cs（排除 obj/bin）
            if (!string.IsNullOrEmpty(sdkAttr))
            {
                foreach (string f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
                {
                    if (IsExcluded(f) || isExcludedByItem(f) || !added.Add(f))
                    {
                        continue;
                    }
                    files.Add(f);
                }
            }

            // 显式 Compile / None Include
            foreach (XElement item in items)
            {
                XAttribute include = item.Attribute("Include");
                if (include != null)
                {
                    addFile(include.Value.Trim());
                }
            }

            // 去重（SDK glob 与显式 Include 可能重叠）
            return files.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f).ToList();
        }

        private static bool IsExcluded(string path)
        {
            string p = path.Replace('/', '\\');
            return p.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\.git\\", StringComparison.OrdinalIgnoreCase) >= 0
                || p.IndexOf("\\.vs\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AddFileToTree(ProjectNode root, string file, string baseDir)
        {
            string rel = GetRelativePath(file, baseDir);
            string[] parts = rel.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            ProjectNode cursor = root;
            for (int i = 0; i < parts.Length; i++)
            {
                if (i == parts.Length - 1)
                {
                    // 叶子：文件
                    cursor.Children.Add(new ProjectNode { Name = parts[i], Path = file, IsFolder = false, Parent = cursor });
                    break;
                }
                ProjectNode folder = cursor.Children.FirstOrDefault(c => c.IsFolder && c.Name == parts[i]);
                if (folder == null)
                {
                    folder = new ProjectNode { Name = parts[i], Path = Path.Combine(Path.GetDirectoryName(cursor.Path) ?? baseDir, parts[i]), IsFolder = true, Parent = cursor };
                    cursor.Children.Add(folder);
                }
                cursor = folder;
            }
        }

        private static string GetRelativePath(string full, string baseDir)
        {
            if (full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(baseDir.Length).TrimStart('\\', '/');
            }
            return Path.GetFileName(full);
        }

        private static void BuildFolderTree(ProjectNode root, string dir)
        {
            foreach (string d in Directory.GetDirectories(dir))
            {
                string dn = Path.GetFileName(d);
                if (dn == "obj" || dn == "bin" || dn == ".git" || dn == ".vs" || dn == "packages" || dn == "node_modules")
                {
                    continue;
                }
                ProjectNode node = new ProjectNode { Name = dn, Path = d, IsFolder = true, Parent = root };
                BuildFolderTree(node, d);
                root.Children.Add(node);
            }
            foreach (string f in Directory.GetFiles(dir))
            {
                root.Children.Add(new ProjectNode
                {
                    Name = Path.GetFileName(f),
                    Path = f,
                    IsFolder = false,
                    Parent = root,
                    Kind = KindOfFile(f)
                });
            }
        }

        /// <summary>按扩展名给树节点定类型：决定双击默认打开方式、右键菜单与构建动作。</summary>
        private static ProjectKind KindOfFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (Array.IndexOf(IdeProjectInfo.LispSourceExtensions, ext) >= 0) return ProjectKind.Lisp;
            if (Array.IndexOf(IdeProjectInfo.CppProjectExtensions, ext) >= 0) return ProjectKind.Cpp;
            switch (ext)
            {
                case ".cpp":
                case ".c":
                case ".cc":
                case ".cxx":
                case ".h":
                case ".hpp":
                case ".hxx":
                    return ProjectKind.Cpp;
                case ".dcl":
                case ".odcl":
                case ".fdcl":
                case ".fdb":
                case ".dlx":
                case ".grip":
                case ".grx":
                    return ProjectKind.Other;
                case ".cs":
                case ".vb":
                case ".fs":
                    return ProjectKind.CSharp;
                default:
                    return ProjectKind.CSharp;
            }
        }
    }
}
