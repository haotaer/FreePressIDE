using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// 一个 LISP 项目：一组 .lsp 文件 + 当前文件。
    ///
    /// 项目文件用纯文本保存（*.fplisp / *.prj），避免为了几个字段引入 JSON 解析：
    ///   # FreeLisp Project
    ///   name=...
    ///   created=...
    ///   active=...
    ///   file=...
    ///
    /// .prj 同时兼容其他工具（Visual LISP 等）保存的项目：没有 file= 条目时，
    /// 从文本中提取所有 LISP 源码路径作为项目文件。
    /// </summary>
    public sealed class LispProject
    {
        public const string Extension = ".fplisp";

        /// <summary>Visual LISP 等工具常用的项目扩展名。</summary>
        public const string PrjExtension = ".prj";

        public static readonly string[] SupportedExtensions = new string[] { Extension, PrjExtension };

        public string Name { get; set; }
        public string ProjectPath { get; set; }
        public string ActiveFile { get; set; }
        public DateTime CreatedUtc { get; set; }
        public List<string> Files { get; private set; }

        public LispProject()
        {
            Name = "未命名项目";
            ProjectPath = string.Empty;
            ActiveFile = string.Empty;
            CreatedUtc = DateTime.UtcNow;
            Files = new List<string>();
        }

        /// <summary>项目所在目录；没有保存过时返回空。</summary>
        public string Directory
        {
            get
            {
                return string.IsNullOrEmpty(ProjectPath)
                    ? string.Empty
                    : (Path.GetDirectoryName(ProjectPath) ?? string.Empty);
            }
        }

        public void AddFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return;
            }

            for (int i = 0; i < Files.Count; i++)
            {
                if (string.Equals(Files[i], full, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            Files.Add(full);
        }

        public void RemoveFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            for (int i = Files.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Files[i], path, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileName(Files[i]), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
                {
                    Files.RemoveAt(i);
                }
            }
        }

        public bool Contains(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            for (int i = 0; i < Files.Count; i++)
            {
                if (string.Equals(Files[i], path, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void Save()
        {
            string path = ProjectPath;
            if (string.IsNullOrEmpty(path))
            {
                throw new InvalidOperationException("项目还没有保存路径。");
            }

            SaveAs(path);
        }

        public void SaveAs(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new InvalidOperationException("项目保存路径为空。");
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }
            if (!IsProjectFile(path))
            {
                path += Extension;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# FreeLisp Project");
            sb.AppendLine("name=" + LispBridge.Escape(Name));
            sb.AppendLine("created=" + CreatedUtc.Ticks.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("active=" + LispBridge.Escape(ActiveFile));
            for (int i = 0; i < Files.Count; i++)
            {
                sb.AppendLine("file=" + LispBridge.Escape(Files[i]));
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            ProjectPath = path;
        }

        /// <summary>判断路径是否是受支持的项目文件（.fplisp / .prj）。</summary>
        public static bool IsProjectFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            for (int i = 0; i < SupportedExtensions.Length; i++)
            {
                if (path.EndsWith(SupportedExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>读取项目文件。文件损坏时抛出异常，由界面提示。</summary>
        public static LispProject Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("项目文件不存在：" + path, path);
            }

            LispProject project = new LispProject();
            project.ProjectPath = Path.GetFullPath(path);
            project.Name = Path.GetFileNameWithoutExtension(path);
            // 相对路径必须相对工程文件所在目录解析，不能靠进程当前目录 ——
            // 从命令行 / 关联双击打开时 CWD 往往不是工程目录，会把文件解析到别处。
            string projectDir = Path.GetDirectoryName(project.ProjectPath) ?? string.Empty;

            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, eq).Trim();
                string value = LispBridge.Unescape(line.Substring(eq + 1));
                if (string.Equals(key, "name", StringComparison.OrdinalIgnoreCase))
                {
                    if (value.Length > 0)
                    {
                        project.Name = value;
                    }
                }
                else if (string.Equals(key, "created", StringComparison.OrdinalIgnoreCase))
                {
                    long ticks;
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks))
                    {
                        project.CreatedUtc = new DateTime(ticks, DateTimeKind.Utc);
                    }
                }
                else if (string.Equals(key, "active", StringComparison.OrdinalIgnoreCase))
                {
                    project.ActiveFile = value;
                }
                else if (string.Equals(key, "file", StringComparison.OrdinalIgnoreCase))
                {
                    project.AddFile(ResolveProjectPath(value, projectDir));
                }
            }

            if (project.Files.Count == 0)
            {
                // 其他工具保存的 .prj 不是本项目的键值格式，按文本里的源码路径导入。
                ImportForeignProject(path, project);
            }

            return project;
        }

        /// <summary>工程文件里的路径：绝对路径原样，相对路径相对工程目录。</summary>
        private static string ResolveProjectPath(string value, string projectDir)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
            try
            {
                string v = value.Trim();
                if (Path.IsPathRooted(v) || string.IsNullOrEmpty(projectDir))
                {
                    return v;
                }
                return Path.Combine(projectDir, v);
            }
            catch
            {
                return value;
            }
        }

        /// <summary>
        /// 兼容 Visual LISP 等工具保存的 .prj：从文本中提取所有以 LISP 源码扩展名
        /// 结尾的路径（支持引号包裹、file= 前缀、相对路径）。
        /// </summary>
        private static void ImportForeignProject(string path, LispProject project)
        {
            string baseDir;
            string text;
            try
            {
                baseDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
                text = DecodeText(File.ReadAllBytes(path));
            }
            catch (Exception)
            {
                return;
            }

            List<string> candidates = new List<string>();
            StringBuilder token = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    if (quoted)
                    {
                        AddSourceCandidate(candidates, token.ToString());
                        token.Length = 0;
                    }
                    quoted = !quoted;
                    continue;
                }

                if (quoted)
                {
                    token.Append(c);
                    continue;
                }

                if (c == ' ' || c == '\t' || c == '\r' || c == '\n'
                    || c == '(' || c == ')' || c == ',')
                {
                    AddSourceCandidate(candidates, token.ToString());
                    token.Length = 0;
                    continue;
                }

                token.Append(c);
            }
            AddSourceCandidate(candidates, token.ToString());

            for (int i = 0; i < candidates.Count; i++)
            {
                string full;
                try
                {
                    full = Path.IsPathRooted(candidates[i])
                        ? candidates[i]
                        : Path.Combine(baseDir, candidates[i]);
                    full = Path.GetFullPath(full);
                }
                catch (Exception)
                {
                    continue;
                }

                if (File.Exists(full))
                {
                    project.AddFile(full);
                }
            }
        }

        private static void AddSourceCandidate(List<string> candidates, string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return;
            }

            string value = token.Trim().Trim('"');
            int eq = value.LastIndexOf('=');
            if (eq >= 0 && eq + 1 < value.Length)
            {
                value = value.Substring(eq + 1).Trim().Trim('"');
            }

            if (value.Length == 0)
            {
                return;
            }

            string extension = Path.GetExtension(value);
            if (!string.Equals(extension, ".lsp", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".lisp", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".mnl", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".fas", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(extension, ".vlx", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(candidates[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            candidates.Add(value);
        }

        private static string DecodeText(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (Exception)
            {
                return Encoding.Default.GetString(bytes);
            }
        }

        /// <summary>从文件夹创建项目：递归收集 .lsp/.lisp/.mnl。</summary>
        public static LispProject CreateFromFolder(string folder, string name)
        {
            LispProject project = new LispProject();
            project.Name = string.IsNullOrEmpty(name) ? Path.GetFileName(folder.TrimEnd('\\', '/')) : name;

            if (string.IsNullOrEmpty(folder) || !System.IO.Directory.Exists(folder))
            {
                return project;
            }

            string[] files;
            try
            {
                files = System.IO.Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories);
            }
            catch (Exception)
            {
                return project;
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                if (LispWorkspaceIndex.IsSourceFile(files[i]))
                {
                    project.AddFile(files[i]);
                }
            }

            return project;
        }
    }
}
