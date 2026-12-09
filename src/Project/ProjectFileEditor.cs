using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using FreePress.Debugger.Core;

namespace FreePressIde.Project
{
    /// <summary>工程文件编辑结果（加入 / 移除 / 重命名 / 规范路径）。</summary>
    public sealed class ProjectEditResult
    {
        public bool Changed;
        public string Message = string.Empty;
        public readonly List<string> Details = new List<string>();

        public static ProjectEditResult NoChange(string message)
        {
            return new ProjectEditResult { Changed = false, Message = message ?? string.Empty };
        }

        public static ProjectEditResult Done(string message)
        {
            return new ProjectEditResult { Changed = true, Message = message ?? string.Empty };
        }

        public static ProjectEditResult Fail(string message)
        {
            ProjectEditResult r = new ProjectEditResult { Changed = false, Message = message ?? string.Empty };
            r.Details.Add(message ?? string.Empty);
            return r;
        }
    }

    /// <summary>
    /// **工程文件引用编辑层**：把"磁盘上的文件"和"工程文件里声明的文件"当成一件事。
    ///
    /// 以前 IDE 只在 LISP 工程上支持加入/移除，重命名/删除只动磁盘，
    /// `.prj` 的 `file=`、`.vcxproj` 的 `&lt;ClCompile Include&gt;`、老式 `.csproj` 的
    /// `&lt;Compile Include&gt;` 全部指向旧名字 —— 下次构建就少文件或直接报错。
    /// 所有入口（工程树右键、新建文件、命令面板、AI 工具）都应该走这里。
    ///
    /// 支持的工程文件：
    ///   · `.prj` / `.fplisp` —— 键值行（file=...），写相对路径，可迁移；
    ///   · `.csproj` —— SDK 风格（默认隐式包含）与老式（显式 Compile Include）都处理；
    ///   · `.vcxproj` —— ClCompile / ClInclude / None。
    /// 目录型工程（AutoLISP 文件夹、GRIP 目录）没有工程文件，调用方应只做磁盘操作。
    /// </summary>
    public static class ProjectFileEditor
    {
        // ─────────────────────────────────────────────────────────────
        //  能力判断
        // ─────────────────────────────────────────────────────────────

        public static bool IsSupported(string projectPath)
        {
            string ext = Ext(projectPath);
            return ext == ".prj" || ext == ".fplisp" || ext == ".csproj" || ext == ".vcxproj";
        }

        /// <summary>工程是否按目录自动包含文件（目录工程 / SDK 风格 csproj 默认项）。</summary>
        public static bool IsImplicitInclude(string projectPath)
        {
            string ext = Ext(projectPath);
            if (ext == ".csproj")
            {
                try
                {
                    XDocument doc = LoadXml(projectPath);
                    if (doc == null)
                    {
                        return false;
                    }
                    if (doc.Root == null || doc.Root.Attribute("Sdk") == null)
                    {
                        return false;
                    }
                    // 显式关掉默认项时不隐式包含
                    XElement flag = doc.Descendants()
                        .FirstOrDefault(e => e.Name.LocalName == "EnableDefaultCompileItems");
                    return flag == null || !string.Equals(flag.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        // ─────────────────────────────────────────────────────────────
        //  加入 / 移除
        // ─────────────────────────────────────────────────────────────

        public static ProjectEditResult AddFile(string projectPath, string file)
        {
            return AddFiles(projectPath, new[] { file });
        }

        public static ProjectEditResult AddFiles(string projectPath, IEnumerable<string> files)
        {
            if (!IsSupported(projectPath))
            {
                return ProjectEditResult.Fail("这个工程没有可编辑的工程文件（目录工程按目录自动包含，无需手动加入）。");
            }
            List<string> list = (files ?? Enumerable.Empty<string>())
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(SafeFullPath)
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (list.Count == 0)
            {
                return ProjectEditResult.Fail("没有可加入的文件（文件不存在或路径为空）。");
            }

            try
            {
                string ext = Ext(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    return EditKeyValue(projectPath, list, true);
                }
                if (IsImplicitInclude(projectPath))
                {
                    return ProjectEditResult.NoChange("SDK 风格工程会自动包含目录里的源码，无需手动加入。");
                }
                ProjectEditResult result = new ProjectEditResult();
                XDocument doc = LoadXml(projectPath);
                if (doc == null || doc.Root == null)
                {
                    return ProjectEditResult.Fail("工程文件无法解析：" + projectPath);
                }
                string baseDir = BaseDir(projectPath);
                foreach (string file in list)
                {
                    string rel = Relative(baseDir, file);
                    if (ContainsReference(doc, baseDir, file))
                    {
                        result.Details.Add("已存在：" + rel);
                        continue;
                    }
                    if (ext == ".csproj")
                    {
                        AddCsprojItem(doc, rel);
                    }
                    else
                    {
                        AddVcxItem(doc, rel, Path.GetExtension(file));
                    }
                    result.Changed = true;
                    result.Details.Add("已加入：" + rel);
                }
                if (result.Changed)
                {
                    SaveXml(doc, projectPath);
                    result.Message = "已加入 " + result.Details.Count(d => d.StartsWith("已加入", StringComparison.Ordinal)) + " 个文件";
                }
                else
                {
                    result.Message = "工程里已经包含这些文件。";
                }
                return result;
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("加入工程失败：" + ex.Message);
            }
        }

        public static ProjectEditResult RemoveFile(string projectPath, string file)
        {
            return RemoveFiles(projectPath, new[] { file });
        }

        public static ProjectEditResult RemoveFiles(string projectPath, IEnumerable<string> files)
        {
            if (!IsSupported(projectPath))
            {
                return ProjectEditResult.Fail("目录工程无法移除单个文件（文件在目录里就会被包含）。");
            }
            List<string> list = (files ?? Enumerable.Empty<string>())
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(SafeFullPath)
                .ToList();
            if (list.Count == 0)
            {
                return ProjectEditResult.Fail("没有要移除的文件。");
            }

            try
            {
                string ext = Ext(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    return EditKeyValue(projectPath, list, false);
                }
                ProjectEditResult result = new ProjectEditResult();
                XDocument doc = LoadXml(projectPath);
                if (doc == null || doc.Root == null)
                {
                    return ProjectEditResult.Fail("工程文件无法解析：" + projectPath);
                }
                string baseDir = BaseDir(projectPath);
                bool implicitInclude = IsImplicitInclude(projectPath);
                foreach (string file in list)
                {
                    string rel = Relative(baseDir, file);
                    int removed = RemoveItems(doc, baseDir, file);
                    if (removed > 0)
                    {
                        result.Changed = true;
                        result.Details.Add("已移除：" + rel);
                        continue;
                    }
                    if (implicitInclude && ext == ".csproj")
                    {
                        // SDK 风格默认包含：必须写 Remove 才排得掉
                        if (!HasRemoveEntry(doc, baseDir, file))
                        {
                            AddCsprojRemove(doc, rel);
                            result.Changed = true;
                            result.Details.Add("已排除：" + rel);
                        }
                        else
                        {
                            result.Details.Add("已在排除列表：" + rel);
                        }
                    }
                    else
                    {
                        result.Details.Add("工程里本来就没有：" + rel);
                    }
                }
                if (result.Changed)
                {
                    SaveXml(doc, projectPath);
                    result.Message = "已从工程移除 " + result.Details.Count(d => d.StartsWith("已移除", StringComparison.Ordinal) || d.StartsWith("已排除", StringComparison.Ordinal)) + " 个文件（磁盘文件保留）";
                }
                else
                {
                    result.Message = "工程里没有这些文件，未做修改。";
                }
                return result;
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("从工程移除失败：" + ex.Message);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  重命名 / 移动
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 把工程里对 oldPath 的引用改写成 newPath。只改引用，不动磁盘文件。
        /// 返回 Changed 表示确实改到了东西；调用方通常先移动文件再调用（或反过来，都支持）。
        /// </summary>
        public static ProjectEditResult ReplacePath(string projectPath, string oldPath, string newPath)
        {
            if (!IsSupported(projectPath))
            {
                return ProjectEditResult.NoChange("目录工程按目录自动包含，无需改工程文件。");
            }
            string oldFull = SafeFullPath(oldPath);
            string newFull = SafeFullPath(newPath);
            if (string.IsNullOrEmpty(oldFull) || string.IsNullOrEmpty(newFull))
            {
                return ProjectEditResult.Fail("路径为空。");
            }

            try
            {
                string ext = Ext(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    bool changed = false;
                    List<string> lines = ReadLines(projectPath);
                    string baseDir = BaseDir(projectPath);
                    for (int i = 0; i < lines.Count; i++)
                    {
                        string value;
                        if (!TryReadDeclaration(lines[i], out value))
                        {
                            continue;
                        }
                        if (!PathEquals(Resolve(baseDir, value), oldFull))
                        {
                            continue;
                        }
                        lines[i] = RewriteDeclaration(lines[i], Relative(baseDir, newFull));
                        changed = true;
                    }
                    if (changed)
                    {
                        WriteLines(projectPath, lines);
                        return ProjectEditResult.Done("已更新工程引用：" + Relative(BaseDir(projectPath), newFull));
                    }
                    return ProjectEditResult.NoChange("工程里没有引用这个文件。");
                }

                XDocument doc = LoadXml(projectPath);
                if (doc == null || doc.Root == null)
                {
                    return ProjectEditResult.Fail("工程文件无法解析：" + projectPath);
                }
                string dir = BaseDir(projectPath);
                string relNew = Relative(dir, newFull);
                int count = 0;
                foreach (XElement element in doc.Descendants().ToList())
                {
                    foreach (XAttribute attribute in element.Attributes().ToList())
                    {
                        if (!IsPathAttribute(attribute.Name.LocalName))
                        {
                            continue;
                        }
                        string value = attribute.Value ?? string.Empty;
                        if (value.IndexOf('*') >= 0 || value.IndexOf('?') >= 0)
                        {
                            continue;
                        }
                        if (!PathEquals(Resolve(dir, value), oldFull))
                        {
                            continue;
                        }
                        attribute.Value = relNew;
                        count++;
                    }
                }
                if (count == 0)
                {
                    return ProjectEditResult.NoChange("工程文件里没有引用这个文件。");
                }
                SaveXml(doc, projectPath);
                return ProjectEditResult.Done("已更新工程引用：" + relNew + "（" + count + " 处）");
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("更新工程引用失败：" + ex.Message);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  规范路径 / 清理失效引用
        // ─────────────────────────────────────────────────────────────

        /// <summary>把工程文件里的路径统一改成相对路径（同盘且工程目录内），让工程可整体迁移。</summary>
        public static ProjectEditResult NormalizePaths(string projectPath)
        {
            if (!IsSupported(projectPath))
            {
                return ProjectEditResult.NoChange("目录工程没有工程文件路径可规范。");
            }
            try
            {
                string ext = Ext(projectPath);
                string baseDir = BaseDir(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    List<string> lines = ReadLines(projectPath);
                    bool changed = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        string value;
                        if (!TryReadDeclaration(lines[i], out value))
                        {
                            continue;
                        }
                        string full = Resolve(baseDir, value);
                        if (string.IsNullOrEmpty(full))
                        {
                            continue;
                        }
                        string rel = Relative(baseDir, full);
                        if (!string.Equals(rel, value, StringComparison.Ordinal))
                        {
                            lines[i] = RewriteDeclaration(lines[i], rel);
                            changed = true;
                        }
                    }
                    if (changed)
                    {
                        WriteLines(projectPath, lines);
                        return ProjectEditResult.Done("已把工程文件里的路径改成相对路径。");
                    }
                    return ProjectEditResult.NoChange("工程文件里的路径本来就是规范的。");
                }

                XDocument doc = LoadXml(projectPath);
                if (doc == null || doc.Root == null)
                {
                    return ProjectEditResult.Fail("工程文件无法解析：" + projectPath);
                }
                int count = 0;
                foreach (XElement element in doc.Descendants())
                {
                    foreach (XAttribute attribute in element.Attributes())
                    {
                        if (!IsPathAttribute(attribute.Name.LocalName))
                        {
                            continue;
                        }
                        string value = attribute.Value ?? string.Empty;
                        if (value.Length == 0 || value.IndexOf('$') >= 0 || value.IndexOf('*') >= 0 || value.IndexOf('?') >= 0)
                        {
                            continue;
                        }
                        string full = Resolve(baseDir, value);
                        string rel = Relative(baseDir, full);
                        if (!string.Equals(rel, value, StringComparison.Ordinal))
                        {
                            attribute.Value = rel;
                            count++;
                        }
                    }
                }
                if (count == 0)
                {
                    return ProjectEditResult.NoChange("工程文件里的路径本来就是规范的。");
                }
                SaveXml(doc, projectPath);
                return ProjectEditResult.Done("已把 " + count + " 处路径改成相对路径。");
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("规范路径失败：" + ex.Message);
            }
        }

        /// <summary>删除工程文件里指向不存在文件的引用（文件被外部删掉 / 改名后最常见的坏状态）。</summary>
        public static ProjectEditResult RemoveMissingReferences(string projectPath)
        {
            if (!IsSupported(projectPath))
            {
                return ProjectEditResult.NoChange("目录工程没有工程文件引用。");
            }
            try
            {
                string ext = Ext(projectPath);
                string baseDir = BaseDir(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    List<string> lines = ReadLines(projectPath);
                    List<string> kept = new List<string>();
                    List<string> removed = new List<string>();
                    foreach (string line in lines)
                    {
                        string value;
                        if (TryReadDeclaration(line, out value))
                        {
                            string full = Resolve(baseDir, value);
                            if (!string.IsNullOrEmpty(full) && !File.Exists(full))
                            {
                                removed.Add(value);
                                continue;
                            }
                        }
                        kept.Add(line);
                    }
                    if (removed.Count == 0)
                    {
                        return ProjectEditResult.NoChange("没有失效的工程引用。");
                    }
                    WriteLines(projectPath, kept);
                    ProjectEditResult r = ProjectEditResult.Done("已清理 " + removed.Count + " 条失效引用");
                    r.Details.AddRange(removed);
                    return r;
                }

                XDocument doc = LoadXml(projectPath);
                if (doc == null || doc.Root == null)
                {
                    return ProjectEditResult.Fail("工程文件无法解析：" + projectPath);
                }
                List<XElement> dead = new List<XElement>();
                foreach (XElement element in doc.Descendants())
                {
                    if (!IsFileItem(element))
                    {
                        continue;
                    }
                    XAttribute include = element.Attribute("Include");
                    if (include == null)
                    {
                        continue;
                    }
                    string value = include.Value ?? string.Empty;
                    if (value.Length == 0 || value.IndexOf('$') >= 0 || value.IndexOf('*') >= 0 || value.IndexOf('?') >= 0)
                    {
                        continue;
                    }
                    string full = Resolve(baseDir, value);
                    if (full != null && !File.Exists(full) && !Directory.Exists(full))
                    {
                        dead.Add(element);
                    }
                }
                if (dead.Count == 0)
                {
                    return ProjectEditResult.NoChange("没有失效的工程引用。");
                }
                foreach (XElement element in dead)
                {
                    element.Remove();
                }
                SaveXml(doc, projectPath);
                ProjectEditResult result = ProjectEditResult.Done("已清理 " + dead.Count + " 条失效引用");
                foreach (XElement element in dead)
                {
                    result.Details.Add(element.Name.LocalName + ": " + (string)element.Attribute("Include"));
                }
                return result;
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("清理失效引用失败：" + ex.Message);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  .prj / .fplisp：键值文件
        // ─────────────────────────────────────────────────────────────

        private static ProjectEditResult EditKeyValue(string projectPath, List<string> files, bool add)
        {
            string baseDir = BaseDir(projectPath);
            List<string> lines = ReadLines(projectPath);
            int changes = 0;
            List<string> details = new List<string>();

            if (add)
            {
                HashSet<string> existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines)
                {
                    string value;
                    if (TryReadDeclaration(line, out value))
                    {
                        string full = Resolve(baseDir, value);
                        if (full != null)
                        {
                            existing.Add(full);
                        }
                    }
                }
                foreach (string file in files)
                {
                    if (!existing.Add(file))
                    {
                        details.Add("已存在：" + Relative(baseDir, file));
                        continue;
                    }
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length != 0)
                    {
                        lines.Add(string.Empty);
                    }
                    lines.Add("file=" + Quote(Relative(baseDir, file)));
                    changes++;
                    details.Add("已加入：" + Relative(baseDir, file));
                }
            }
            else
            {
                HashSet<string> targets = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                List<string> kept = new List<string>();
                foreach (string line in lines)
                {
                    string value;
                    if (TryReadDeclaration(line, out value))
                    {
                        string full = Resolve(baseDir, value);
                        if (full != null && targets.Contains(full))
                        {
                            changes++;
                            details.Add("已移除：" + Relative(baseDir, full));
                            continue;
                        }
                    }
                    kept.Add(line);
                }
                if (changes > 0)
                {
                    lines = kept;
                }
            }

            if (changes == 0)
            {
                ProjectEditResult none = ProjectEditResult.NoChange(add ? "工程里已经包含这些文件。" : "工程里没有这些文件。");
                none.Details.AddRange(details);
                return none;
            }
            WriteLines(projectPath, lines);
            ProjectEditResult result = ProjectEditResult.Done(add
                ? "已加入 " + changes + " 个文件"
                : "已从工程移除 " + changes + " 个文件（磁盘文件保留）");
            result.Details.AddRange(details);
            return result;
        }

        /// <summary>判断一行是不是文件声明，并取出原始值（去引号）。</summary>
        private static bool TryReadDeclaration(string line, out string value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }
            string trimmed = line.Trim();
            if (trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith(";", StringComparison.Ordinal))
            {
                return false;
            }
            if (!trimmed.StartsWith("file", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string rest = trimmed.Substring(4).Trim();
            if (rest.StartsWith("=", StringComparison.Ordinal))
            {
                rest = rest.Substring(1).Trim();
            }
            else if (rest.StartsWith("\"", StringComparison.Ordinal) || rest.StartsWith("'", StringComparison.Ordinal))
            {
                // file "x.lsp"
            }
            else if (rest.Length > 0 && !char.IsWhiteSpace(trimmed[4]))
            {
                return false;   // files=... 之类的其他键
            }
            value = rest.Trim().Trim('"').Trim('\'');
            return value.Length > 0;
        }

        private static string RewriteDeclaration(string line, string newValue)
        {
            int eq = line.IndexOf('=');
            if (eq > 0)
            {
                return line.Substring(0, eq + 1) + Quote(newValue);
            }
            // file "x.lsp" / file x.lsp
            int quote = line.IndexOf('"');
            if (quote >= 0)
            {
                return line.Substring(0, quote) + Quote(newValue);
            }
            return "file=" + Quote(newValue);
        }

        private static string Quote(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            return value.IndexOf(' ') >= 0 ? "\"" + value + "\"" : value;
        }

        // ─────────────────────────────────────────────────────────────
        //  csproj / vcxproj：MSBuild XML
        // ─────────────────────────────────────────────────────────────

        private static void AddCsprojItem(XDocument doc, string rel)
        {
            XElement project = doc.Root;
            XNamespace ns = project.Name.Namespace;
            XElement group = project.Elements(ns + "ItemGroup")
                .FirstOrDefault(g => g.Elements(ns + "Compile").Any())
                ?? project.Elements(ns + "ItemGroup").FirstOrDefault()
                ?? new XElement(ns + "ItemGroup");
            if (group.Parent == null)
            {
                project.Add(group);
            }
            group.Add(new XElement(ns + "Compile", new XAttribute("Include", rel)));
        }

        private static void AddCsprojRemove(XDocument doc, string rel)
        {
            XElement project = doc.Root;
            XNamespace ns = project.Name.Namespace;
            XElement group = project.Elements(ns + "ItemGroup")
                .FirstOrDefault(g => g.Elements(ns + "Compile").Any())
                ?? new XElement(ns + "ItemGroup");
            if (group.Parent == null)
            {
                project.Add(group);
            }
            group.Add(new XElement(ns + "Compile", new XAttribute("Remove", rel)));
        }

        private static bool HasRemoveEntry(XDocument doc, string baseDir, string file)
        {
            foreach (XElement element in doc.Descendants())
            {
                XAttribute remove = element.Attribute("Remove");
                if (remove != null && PathEquals(Resolve(baseDir, remove.Value), file))
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddVcxItem(XDocument doc, string rel, string extension)
        {
            string ext = (extension ?? string.Empty).ToLowerInvariant();
            string itemType = ext == ".h" || ext == ".hpp" || ext == ".hxx" ? "ClInclude"
                : ext == ".cpp" || ext == ".c" || ext == ".cc" || ext == ".cxx" ? "ClCompile"
                : "None";
            XElement project = doc.Root;
            XNamespace ns = project.Name.Namespace;
            XElement group = project.Elements(ns + "ItemGroup")
                .FirstOrDefault(g => g.Elements(ns + itemType).Any());
            if (group == null)
            {
                group = new XElement(ns + "ItemGroup");
                project.Add(group);
            }
            group.Add(new XElement(ns + itemType, new XAttribute("Include", rel)));
        }

        private static int RemoveItems(XDocument doc, string baseDir, string file)
        {
            int count = 0;
            foreach (XElement element in doc.Descendants().ToList())
            {
                XAttribute include = element.Attribute("Include");
                if (include == null || element.Parent == null)
                {
                    continue;
                }
                if (!PathEquals(Resolve(baseDir, include.Value), file))
                {
                    continue;
                }
                string name = element.Name.LocalName;
                if (name != "Compile" && name != "ClCompile" && name != "ClInclude" && name != "None"
                    && name != "Content" && name != "ResourceCompile")
                {
                    continue;
                }
                element.Remove();
                count++;
            }
            return count;
        }

        private static bool ContainsReference(XDocument doc, string baseDir, string file)
        {
            foreach (XElement element in doc.Descendants())
            {
                XAttribute include = element.Attribute("Include");
                if (include == null)
                {
                    continue;
                }
                if (PathEquals(Resolve(baseDir, include.Value), file))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsFileItem(XElement element)
        {
            string name = element.Name.LocalName;
            return name == "Compile" || name == "ClCompile" || name == "ClInclude" || name == "None"
                || name == "Content" || name == "ResourceCompile" || name == "Image" || name == "Text"
                || name == "Page" || name == "ApplicationDefinition" || name == "EmbeddedResource"
                || name == "Natvis" || name == "MASM" || name == "CustomBuild" || name == "Midl"
                || name == "Link" || name == "ProjectReference" || name == "CopyFileToFolders";
        }

        private static bool IsPathAttribute(string name)
        {
            return string.Equals(name, "Include", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Exclude", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Remove", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Update", StringComparison.OrdinalIgnoreCase);
        }

        // ─────────────────────────────────────────────────────────────
        //  诊断：找出指向不存在文件的引用
        // ─────────────────────────────────────────────────────────────

        public static List<string> FindMissingReferences(string projectPath)
        {
            List<string> missing = new List<string>();
            if (!IsSupported(projectPath))
            {
                return missing;
            }
            try
            {
                string ext = Ext(projectPath);
                string baseDir = BaseDir(projectPath);
                if (ext == ".prj" || ext == ".fplisp")
                {
                    foreach (string line in ReadLines(projectPath))
                    {
                        string value;
                        if (!TryReadDeclaration(line, out value))
                        {
                            continue;
                        }
                        string full = Resolve(baseDir, value);
                        if (!string.IsNullOrEmpty(full) && !File.Exists(full))
                        {
                            missing.Add(full);
                        }
                    }
                }
                else
                {
                    XDocument doc = LoadXml(projectPath);
                    if (doc == null)
                    {
                        return missing;
                    }
                    foreach (XElement element in doc.Descendants())
                    {
                        // 只检查真正的“文件项”。vcxproj 里 <ProjectConfiguration Include="Debug|x64">
                        // 也带 Include，但它不是文件，误判会报出“Debug|x64 不存在”。
                        if (!IsFileItem(element))
                        {
                            continue;
                        }
                        XAttribute include = element.Attribute("Include");
                        if (include == null)
                        {
                            continue;
                        }
                        string value = include.Value ?? string.Empty;
                        if (value.Length == 0 || value.IndexOf('$') >= 0 || value.IndexOf('*') >= 0 || value.IndexOf('?') >= 0)
                        {
                            continue;
                        }
                        string full = Resolve(baseDir, value);
                        if (full != null && !File.Exists(full) && !Directory.Exists(full))
                        {
                            missing.Add(full);
                        }
                    }
                }
            }
            catch
            {
            }
            return missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ─────────────────────────────────────────────────────────────
        //  路径工具
        // ─────────────────────────────────────────────────────────────

        public static string BaseDir(string projectPath)
        {
            try
            {
                if (string.IsNullOrEmpty(projectPath))
                {
                    return string.Empty;
                }
                return Directory.Exists(projectPath)
                    ? Path.GetFullPath(projectPath)
                    : Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>同盘时返回相对路径，跨盘保持绝对路径。</summary>
        public static string Relative(string baseDir, string file)
        {
            try
            {
                if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(file))
                {
                    return file ?? string.Empty;
                }
                string rel = Path.GetRelativePath(baseDir, file);
                if (rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || rel == "..")
                {
                    return file;
                }
                return rel;
            }
            catch
            {
                return file ?? string.Empty;
            }
        }

        public static string Resolve(string baseDir, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            try
            {
                string v = value.Trim().Trim('"').Trim('\'');
                if (v.IndexOf('$') >= 0 || v.IndexOf('%') >= 0)
                {
                    return null;
                }
                if (Path.IsPathRooted(v))
                {
                    return Path.GetFullPath(v);
                }
                if (string.IsNullOrEmpty(baseDir))
                {
                    return Path.GetFullPath(v);
                }
                return Path.GetFullPath(Path.Combine(baseDir, v));
            }
            catch
            {
                return null;
            }
        }

        private static bool PathEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static string SafeFullPath(string path)
        {
            try
            {
                return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Trim().Trim('"'));
            }
            catch
            {
                return path;
            }
        }

        private static string Ext(string path)
        {
            try
            {
                return string.IsNullOrEmpty(path) ? string.Empty : Path.GetExtension(path).ToLowerInvariant();
            }
            catch
            {
                return string.Empty;
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  读写
        // ─────────────────────────────────────────────────────────────

        private static List<string> ReadLines(string path)
        {
            if (!File.Exists(path))
            {
                return new List<string>();
            }
            return new List<string>(File.ReadAllLines(path, Encoding.UTF8));
        }

        private static void WriteLines(string path, List<string> lines)
        {
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        private static XDocument LoadXml(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }
            return XDocument.Load(path, LoadOptions.PreserveWhitespace);
        }

        private static void SaveXml(XDocument doc, string path)
        {
            doc.Save(path, SaveOptions.DisableFormatting);
        }

        /// <summary>
        /// 直接用 LispProject 做加入/移除（保证 .fplisp 的其它键不丢），
        /// 但写入前把文件列表规范成相对路径。
        /// </summary>
        public static ProjectEditResult EditLispProject(string projectPath, IEnumerable<string> add, IEnumerable<string> remove)
        {
            try
            {
                LispProject project = LispProject.Load(projectPath);
                string baseDir = BaseDir(projectPath);
                int changes = 0;
                foreach (string file in add ?? Enumerable.Empty<string>())
                {
                    string full = SafeFullPath(file);
                    if (full != null && File.Exists(full) && !project.Contains(full))
                    {
                        project.AddFile(full);
                        changes++;
                    }
                }
                foreach (string file in remove ?? Enumerable.Empty<string>())
                {
                    string full = SafeFullPath(file);
                    if (full != null && project.Contains(full))
                    {
                        project.RemoveFile(full);
                        changes++;
                    }
                }
                if (changes == 0)
                {
                    return ProjectEditResult.NoChange("工程文件没有变化。");
                }
                for (int i = 0; i < project.Files.Count; i++)
                {
                    project.Files[i] = Relative(baseDir, project.Files[i]);
                }
                project.Save();
                return ProjectEditResult.Done("已更新 LISP 工程（" + changes + " 项）");
            }
            catch (Exception ex)
            {
                return ProjectEditResult.Fail("更新 LISP 工程失败：" + ex.Message);
            }
        }
    }
}
