using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePress.LispDebugger.Core
{
    /// <summary>一次增量更新的结果统计。</summary>
    public sealed class LispIndexUpdateReport
    {
        public int TotalFiles;        // 当前存在的源文件数
        public int Parsed;            // 变化/新增、被重新解析的文件数
        public int LoadedFromCache;   // 未变化、直接读库恢复的文件数
        public int Removed;           // 已消失、从库与索引剔除的文件数
        public long ElapsedMs;

        /// <summary>本次被重新解析的文件（用于诊断/日志）。</summary>
        public List<string> ParsedFiles { get; private set; }
        /// <summary>本次被剔除的文件（用于诊断/日志）。</summary>
        public List<string> RemovedFiles { get; private set; }

        public LispIndexUpdateReport()
        {
            ParsedFiles = new List<string>();
            RemovedFiles = new List<string>();
        }
    }

    /// <summary>
    /// 工作区用户函数索引的增量更新器。
    /// 配合 LispIndexDatabase 使用：启动时只对“变化过”的 .lsp 重新解析，
    /// 其余直接读库恢复，从而消除每次启动全量同步解析的卡顿。
    /// 纯 Core 逻辑，不依赖 UI，可被 SelfTest / CLI 无头调用。
    /// </summary>
    public sealed class LispIndexUpdater
    {
        /// <summary>枚举时跳过的重/生成目录（按目录名小写匹配）。</summary>
        private static readonly string[] HeavySegments =
            new string[]
            {
                ".git", ".svn", ".vs", ".hg",
                "bin", "obj", "packages", "node_modules",
                ".workbuddy", "backup", "confuserex", ".sessions", ".lispide"
            };

        private static readonly HashSet<string> Heavy =
            new HashSet<string>(HeavySegments, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 扫描 workFolder 下的 LISP 源文件，增量更新索引库 db，并填充内存索引 target。
        /// 与 LispWorkspaceIndex.ScanFolder 的语义一致（只收 .lsp/.lisp/.mnl），
        /// 额外跳过 bin/obj/packages/.git 等生成或重型目录以加快启动。
        /// </summary>
        public LispIndexUpdateReport Update(string workFolder, LispWorkspaceIndex target,
            LispIndexDatabase db, bool recursive)
        {
            List<string> folders = new List<string>();
            if (!string.IsNullOrEmpty(workFolder))
            {
                folders.Add(workFolder);
            }
            return UpdateFolders(folders, null, target, db, recursive);
        }

        /// <summary>
        /// 多目录版：同时扫描多个用户函数目录，并支持排除通配（目录/文件）。
        /// excludes 中的条目支持 * 与 ? 通配，匹配对象为文件的完整路径（大小写不敏感）：
        ///   - "obj"          排除任意层级名为 obj 的目录
        ///   - "*.bak.lsp"    排除所有以 .bak.lsp 结尾的文件
        ///   - "test\*.lsp"   排除 test 目录（任意层级）下的 .lsp
        /// </summary>
        public LispIndexUpdateReport UpdateFolders(IList<string> folders, IList<string> excludes,
            LispWorkspaceIndex target, LispIndexDatabase db, bool recursive)
        {
            LispIndexUpdateReport report = new LispIndexUpdateReport();
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

            List<string> current = new List<string>();
            if (folders != null)
            {
                for (int f = 0; f < folders.Count; f++)
                {
                    EnumerateSourceFiles(folders[f], recursive, excludes, current);
                }
            }
            current.Sort(StringComparer.OrdinalIgnoreCase);

            Dictionary<string, LispFileIndexMeta> dbMeta = db.LoadAllMeta();

            // 只预取“当前仍存在”的路径的定义，避免为已消失文件白白查库。
            HashSet<string> existSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < current.Count; i++)
            {
                existSet.Add(current[i]);
            }
            List<string> existingInDb = new List<string>();
            foreach (KeyValuePair<string, LispFileIndexMeta> kv in dbMeta)
            {
                if (existSet.Contains(kv.Key))
                {
                    existingInDb.Add(kv.Key);
                }
            }
            Dictionary<string, List<LispFunctionDefinition>> cachedDefs =
                db.LoadDefinitions(existingInDb);

            for (int i = 0; i < current.Count; i++)
            {
                string file = current[i];
                LispFileIndexMeta meta = Stat(file);
                if (meta == null)
                {
                    continue;
                }

                LispFileIndexMeta old;
                bool unchanged = dbMeta.TryGetValue(file, out old)
                    && old != null
                    && old.Size == meta.Size
                    && old.LastWriteTicks == meta.LastWriteTicks;

                if (unchanged)
                {
                    List<LispFunctionDefinition> defs;
                    if (cachedDefs.TryGetValue(file, out defs) && defs != null)
                    {
                        target.AddCached(file, defs);
                        report.LoadedFromCache++;
                        continue;
                    }
                    // 库里没有定义（旧库异常）则落入重新解析分支补齐。
                }

                // 变化或缓存缺失：重新解析并写库。
                TextFileContent content = ReadFileSafe(file);
                if (content == null)
                {
                    target.AddCached(file, null);
                    report.LoadedFromCache++;
                    continue;
                }

                LispAnalysisResult analysis = LispAnalyzer.Analyze(content.Text, null, false);
                meta.Hash = ComputeHash(content.Text);
                db.SaveFile(file, meta, analysis.Functions);
                target.AddOrUpdate(file, content.Text);
                report.Parsed++;
                report.ParsedFiles.Add(file);
            }

            // 剔除已消失文件。
            foreach (KeyValuePair<string, LispFileIndexMeta> kv in dbMeta)
            {
                if (!existSet.Contains(kv.Key))
                {
                    db.RemoveFile(kv.Key);
                    target.RemoveFile(kv.Key);
                    report.Removed++;
                    report.RemovedFiles.Add(kv.Key);
                }
            }

            report.TotalFiles = current.Count;
            sw.Stop();
            report.ElapsedMs = sw.ElapsedMilliseconds;
            return report;
        }

        /// <summary>只 stat，不读文件内容；返回 null 表示不可读（忽略该文件）。</summary>
        private static LispFileIndexMeta Stat(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    return null;
                }
                return new LispFileIndexMeta
                {
                    Path = Normalize(path),
                    LastWriteTicks = fi.LastWriteTimeUtc.Ticks,
                    Size = fi.Length
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static TextFileContent ReadFileSafe(string path)
        {
            try
            {
                return TextFileReader.Read(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string ComputeHash(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using (SHA1Managed sha = new SHA1Managed())
            {
                byte[] hash = sha.ComputeHash(bytes);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static string Normalize(string path)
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

        private static void EnumerateSourceFiles(string folder, bool recursive,
            IList<string> excludes, List<string> result)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }

            try
            {
                string[] files = Directory.GetFiles(folder);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    if (LispWorkspaceIndex.IsSourceFile(files[i])
                        && !IsExcluded(files[i], excludes))
                    {
                        result.Add(Normalize(files[i]));
                    }
                }

                if (!recursive)
                {
                    return;
                }

                string[] dirs = Directory.GetDirectories(folder);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string name = Path.GetFileName(dirs[i]);
                    if (string.IsNullOrEmpty(name) || Heavy.Contains(name)
                        || IsExcluded(dirs[i], excludes))
                    {
                        continue;
                    }
                    EnumerateSourceFiles(dirs[i], true, excludes, result);
                }
            }
            catch (Exception)
            {
                // 权限不足或目录正在变化时忽略。
            }
        }

        /// <summary>路径是否命中任一排除通配（大小写不敏感）。</summary>
        private static bool IsExcluded(string path, IList<string> excludes)
        {
            if (excludes == null || excludes.Count == 0 || string.IsNullOrEmpty(path))
            {
                return false;
            }
            string normalized = Normalize(path);
            for (int i = 0; i < excludes.Count; i++)
            {
                string pattern = (excludes[i] ?? string.Empty).Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }
                if (WildcardMatch(pattern, normalized))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 把用户通配（* / ?）匹配到完整路径上。
        /// 三种候选：整路径匹配、路径末尾匹配（文件/结尾子串）、路径中间目录段匹配（任意层级的目录名）。
        /// </summary>
        private static bool WildcardMatch(string pattern, string path)
        {
            string p = pattern.Replace('\\', Path.DirectorySeparatorChar);
            string dir = Path.DirectorySeparatorChar.ToString();
            string escaped = Regex.Escape(p)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".");
            try
            {
                if (Regex.IsMatch(path, "^" + escaped + "$", RegexOptions.IgnoreCase))
                {
                    return true;
                }
                if (Regex.IsMatch(path, "^.*" + Regex.Escape(dir) + escaped + "$", RegexOptions.IgnoreCase))
                {
                    return true;
                }
                if (Regex.IsMatch(path, "^.*" + Regex.Escape(dir) + escaped + Regex.Escape(dir), RegexOptions.IgnoreCase))
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // 非法通配忽略。
                return false;
            }
            return false;
        }
    }
}
