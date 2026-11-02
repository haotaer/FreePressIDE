using System;
using System.Collections.Generic;
using System.IO;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// 工作区索引：扫描目录内的 .lsp 文件，收集所有 defun 定义，
    /// 供“转到定义”“按工作区校验未知函数”“补全用户函数”使用。
    /// </summary>
    public sealed class LispWorkspaceIndex
    {
        private static readonly string[] SourceExtensions = new string[] { ".lsp", ".lisp", ".mnl" };

        private readonly Dictionary<string, List<LispFunctionDefinition>> _byFile =
            new Dictionary<string, List<LispFunctionDefinition>>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, List<string>> _pathLookup =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _fileOrder = new List<string>();

        public int FileCount { get { return _byFile.Count; } }

        public int DefinitionCount
        {
            get
            {
                int n = 0;
                foreach (List<LispFunctionDefinition> list in _byFile.Values)
                {
                    n += list.Count;
                }
                return n;
            }
        }

        public IList<string> Files { get { return _fileOrder.AsReadOnly(); } }

        public IEnumerable<LispFunctionDefinition> AllDefinitions
        {
            get
            {
                for (int i = 0; i < _fileOrder.Count; i++)
                {
                    List<LispFunctionDefinition> list;
                    if (!_byFile.TryGetValue(_fileOrder[i], out list))
                    {
                        continue;
                    }
                    for (int j = 0; j < list.Count; j++)
                    {
                        yield return list[j];
                    }
                }
            }
        }

        /// <summary>把一份源码加入（或更新）索引（重新解析该文件）。</summary>
        public void AddOrUpdate(string path, string text)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string full = NormalizePath(path);
            RemoveFile(full);

            List<LispFunctionDefinition> definitions = new List<LispFunctionDefinition>();
            if (!string.IsNullOrEmpty(text))
            {
                LispAnalysisResult analysis = LispAnalyzer.Analyze(text, null, false);
                for (int i = 0; i < analysis.Functions.Count; i++)
                {
                    LispFunctionDefinition source = analysis.Functions[i];
                    if (source == null || string.IsNullOrEmpty(source.Name))
                    {
                        continue;
                    }

                    LispFunctionDefinition copy = new LispFunctionDefinition
                    {
                        Name = source.Name,
                        FilePath = full,
                        Line = source.Line,
                        Column = source.Column,
                        EndLine = source.EndLine,
                        IsCommand = source.IsCommand,
                        Signature = source.Signature
                    };
                    copy.Parameters.AddRange(source.Parameters);
                    copy.Locals.AddRange(source.Locals);
                    definitions.Add(copy);
                }
            }

            Register(full, definitions);
        }

        /// <summary>
        /// 把一份已经解析好的定义（例如来自索引库缓存）加入索引，不重新解析源码。
        /// 用于增量更新：文件未变化时直接从缓存恢复，避免启动时全量重解析。
        /// </summary>
        public void AddCached(string path, IList<LispFunctionDefinition> definitions)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string full = NormalizePath(path);
            RemoveFile(full);

            List<LispFunctionDefinition> copy = new List<LispFunctionDefinition>();
            if (definitions != null)
            {
                for (int i = 0; i < definitions.Count; i++)
                {
                    LispFunctionDefinition source = definitions[i];
                    if (source == null || string.IsNullOrEmpty(source.Name))
                    {
                        continue;
                    }

                    LispFunctionDefinition d = new LispFunctionDefinition
                    {
                        Name = source.Name,
                        FilePath = full,
                        Line = source.Line,
                        Column = source.Column,
                        EndLine = source.EndLine,
                        IsCommand = source.IsCommand,
                        Signature = source.Signature
                    };
                    d.Parameters.AddRange(source.Parameters);
                    d.Locals.AddRange(source.Locals);
                    copy.Add(d);
                }
            }

            Register(full, copy);
        }

        private void Register(string full, List<LispFunctionDefinition> definitions)
        {
            _byFile[full] = definitions;
            _fileOrder.Add(full);

            for (int i = 0; i < definitions.Count; i++)
            {
                string key = definitions[i].Name;
                List<string> paths;
                if (!_pathLookup.TryGetValue(key, out paths))
                {
                    paths = new List<string>();
                    _pathLookup[key] = paths;
                }
                if (!paths.Contains(full))
                {
                    paths.Add(full);
                }
            }
        }

        /// <summary>读取并索引一个文件。返回 false 表示读取失败。</summary>
        public bool AddFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            try
            {
                TextFileContent content = TextFileReader.Read(path);
                AddOrUpdate(path, content.Text);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool RemoveFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            string full = NormalizePath(path);
            List<LispFunctionDefinition> definitions;
            if (!_byFile.TryGetValue(full, out definitions))
            {
                return false;
            }

            _byFile.Remove(full);
            _fileOrder.RemoveAll(delegate(string item)
            {
                return string.Equals(item, full, StringComparison.OrdinalIgnoreCase);
            });

            for (int i = 0; i < definitions.Count; i++)
            {
                List<string> paths;
                if (_pathLookup.TryGetValue(definitions[i].Name, out paths))
                {
                    paths.RemoveAll(delegate(string item)
                    {
                        return string.Equals(item, full, StringComparison.OrdinalIgnoreCase);
                    });
                    if (paths.Count == 0)
                    {
                        _pathLookup.Remove(definitions[i].Name);
                    }
                }
            }

            return true;
        }

        public void Clear()
        {
            _byFile.Clear();
            _pathLookup.Clear();
            _fileOrder.Clear();
        }

        /// <summary>递归（或仅顶层）扫描目录下的 LISP 源码并加入索引。</summary>
        public int ScanFolder(string folder, bool recursive)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return 0;
            }

            int added = 0;
            try
            {
                IEnumerable<string> files = Directory.EnumerateFiles(folder, "*.*",
                    recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                foreach (string file in files)
                {
                    if (!IsSourceFile(file))
                    {
                        continue;
                    }
                    if (AddFile(file))
                    {
                        added++;
                    }
                }
            }
            catch (Exception)
            {
                // 权限不足或目录正在变化时，忽略扫描失败。
            }
            return added;
        }

        public static bool IsSourceFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            string ext = Path.GetExtension(path);
            for (int i = 0; i < SourceExtensions.Length; i++)
            {
                if (string.Equals(ext, SourceExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public IEnumerable<LispFunctionDefinition> FindDefinitions(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                yield break;
            }

            List<string> paths;
            if (!_pathLookup.TryGetValue(name, out paths))
            {
                yield break;
            }

            for (int i = 0; i < paths.Count; i++)
            {
                List<LispFunctionDefinition> definitions;
                if (!_byFile.TryGetValue(paths[i], out definitions))
                {
                    continue;
                }
                for (int j = 0; j < definitions.Count; j++)
                {
                    if (string.Equals(definitions[j].Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return definitions[j];
                    }
                }
            }
        }

        public LispFunctionDefinition FindDefinition(string name)
        {
            foreach (LispFunctionDefinition definition in FindDefinitions(name))
            {
                return definition;
            }
            return null;
        }

        public bool ContainsDefinition(string name)
        {
            return !string.IsNullOrEmpty(name) && _pathLookup.ContainsKey(name);
        }

        /// <summary>同名定义出现在多个文件时的提示文本。</summary>
        public string DescribeDuplicates(string name)
        {
            List<string> paths;
            if (string.IsNullOrEmpty(name) || !_pathLookup.TryGetValue(name, out paths) || paths.Count < 2)
            {
                return string.Empty;
            }

            return string.Format("函数 {0} 在 {1} 个文件中重复定义：{2}",
                name, paths.Count, string.Join("，", paths.ToArray()));
        }

        private static string NormalizePath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return path;
            }
        }
    }
}
