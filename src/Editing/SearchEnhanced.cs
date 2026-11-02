using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/search/browser/searchTreeModel/
    //  参考: src/vs/workbench/contrib/search/browser/replace.ts
    //  参考: src/vs/workbench/contrib/search/common/searchHistoryService.ts
    //
    //  Search Enhancement: 多模式过滤 + 替换预览 + 搜索历史 +
    //  文件包含/排除 Glob + 正则/大小写/全词匹配
    // ════════════════════════════════════════════════════════════════

    /// <summary>搜索匹配模式类型。</summary>
    public enum SearchMatchKind { Plain, Regex, Wildcard }

    /// <summary>搜索查询参数。对应 VS Code 的 IPatternInfo。</summary>
    public sealed class SearchQuery
    {
        public string Pattern { get; set; } = "";
        public string ReplacePattern { get; set; } = "";
        public bool IsRegex { get; set; }
        public bool IsCaseSensitive { get; set; }
        public bool MatchWholeWord { get; set; }
        public bool IncludeHiddenFiles { get; set; }
        public string IncludePattern { get; set; } = ""; // Glob: *.cs,*.lsp
        public string ExcludePattern { get; set; } = ""; // Glob: node_modules,*bin*
        public bool UseIncludeExcludeSettings { get; set; } = true;
        public int MaxResults { get; set; } = 10000;
        public int MaxResultsPerFile { get; set; } = 1000;
    }

    /// <summary>单条搜索匹配。对应 VS Code 的 ITextSearchMatch。</summary>
    public sealed class SearchMatch
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
        public int Length { get; set; }
        public string LineText { get; set; }
        public string MatchText { get; set; }
        public string PreviewBefore { get; set; }
        public string PreviewMatch { get; set; }
        public string PreviewAfter { get; set; }
        public string ReplacePreview { get; set; }
    }

    /// <summary>文件级搜索结果。对应 VS Code 的 IFileMatch。</summary>
    public sealed class FileSearchResult
    {
        public string FilePath { get; set; }
        public int MatchCount { get; set; }
        public List<SearchMatch> Matches { get; set; } = new List<SearchMatch>();
    }

    /// <summary>搜索结果集。对应 VS Code 的 ISearchResult。</summary>
    public sealed class SearchResultSet
    {
        public List<FileSearchResult> Files { get; set; } = new List<FileSearchResult>();
        public int TotalMatchCount => Files.Sum(f => f.MatchCount);
        public int FileCount => Files.Count;
        public TimeSpan Duration { get; set; }
        public bool Cancelled { get; set; }
        public string Summary => $"{TotalMatchCount} 个结果，{FileCount} 个文件（{Duration.TotalMilliseconds:F0}ms）";
    }

    /// <summary>
    /// 多模式搜索引擎。对应 VS Code 的 SearchService + TextSearchEngine。
    /// 支持：正则/纯文本/通配符、大小写敏感、全词匹配、文件包含/排除 Glob、替换预览。
    /// </summary>
    public sealed class EnhancedSearchService
    {
        private static readonly Lazy<EnhancedSearchService> _instance = new Lazy<EnhancedSearchService>(() => new EnhancedSearchService());
        public static EnhancedSearchService Instance => _instance.Value;

        public event Action<FileSearchResult> OnFileResult;
        public event Action<SearchResultSet> OnSearchComplete;

        private EnhancedSearchService() { }

        /// <summary>
        /// 执行文件搜索。
        /// </summary>
        public async Task<SearchResultSet> SearchAsync(SearchQuery query, string rootPath,
            CancellationToken ct = default, Action<string> progress = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var result = new SearchResultSet();

            if (string.IsNullOrEmpty(query?.Pattern) || string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                sw.Stop(); result.Duration = sw.Elapsed;
                return result;
            }

            // 构建正则
            var regex = BuildRegex(query);
            if (regex == null)
            {
                sw.Stop(); result.Duration = sw.Elapsed;
                return result;
            }

            // 构建替换正则（如果有）
            var replaceRegex = new Regex(Regex.Escape(query.Pattern));
            var hasReplace = !string.IsNullOrEmpty(query.ReplacePattern);

            // 收集文件
            var files = EnumerateFiles(rootPath, query, ct);
            progress?.Invoke($"搜索 {files.Count} 个文件…");

            var maxResults = query.MaxResults;
            var totalMatches = 0;

            await Task.Run(() =>
            {
                foreach (var file in files)
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                    if (totalMatches >= maxResults) break;

                    var fileResult = SearchInFile(file, regex, query, replaceRegex, hasReplace, maxResults - totalMatches);
                    if (fileResult != null && fileResult.MatchCount > 0)
                    {
                        result.Files.Add(fileResult);
                        totalMatches += fileResult.MatchCount;
                        OnFileResult?.Invoke(fileResult);
                        progress?.Invoke($"{fileResult.FilePath}: {fileResult.MatchCount} 个匹配");
                    }
                }
            }, ct);

            sw.Stop();
            result.Duration = sw.Elapsed;
            OnSearchComplete?.Invoke(result);
            return result;
        }

        /// <summary>
        /// 同步搜索。
        /// </summary>
        public SearchResultSet Search(SearchQuery query, string rootPath,
            CancellationToken ct = default, Action<string> progress = null)
        {
            return SearchAsync(query, rootPath, ct, progress).GetAwaiter().GetResult();
        }

        private Regex BuildRegex(SearchQuery query)
        {
            try
            {
                var pattern = query.IsRegex ? query.Pattern : Regex.Escape(query.Pattern);
                if (query.MatchWholeWord) pattern = @"\b" + pattern + @"\b";
                var options = query.IsCaseSensitive ? RegexOptions.Compiled : RegexOptions.Compiled | RegexOptions.IgnoreCase;
                return new Regex(pattern, options);
            }
            catch { return null; }
        }

        private List<string> EnumerateFiles(string rootPath, SearchQuery query, CancellationToken ct)
        {
            var files = new List<string>();
            var includeGlobs = ParseGlobs(query.IncludePattern);
            var excludeGlobs = ParseGlobs(query.ExcludePattern);

            // 默认排除
            if (query.UseIncludeExcludeSettings)
            {
                excludeGlobs.AddRange(new[] { "node_modules", ".git", "bin", "obj", "*.dll", "*.exe", "*.pdb", "*.fas", "*.vlx" });
            }

            try
            {
                var allFiles = Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories);
                foreach (var file in allFiles)
                {
                    if (ct.IsCancellationRequested) break;

                    var relPath = Path.GetRelativePath(rootPath, file);
                    var fileName = Path.GetFileName(file);

                    // 隐藏文件
                    if (!query.IncludeHiddenFiles && (fileName.StartsWith(".") || HasHiddenAttribute(file)))
                        continue;

                    // 包含过滤
                    if (includeGlobs.Count > 0 && !includeGlobs.Any(g => GlobMatch(g, relPath) || GlobMatch(g, fileName)))
                        continue;

                    // 排除过滤
                    if (excludeGlobs.Any(g => GlobMatch(g, relPath) || GlobMatch(g, fileName)))
                        continue;

                    files.Add(file);
                }
            }
            catch { }

            return files;
        }

        private FileSearchResult SearchInFile(string filePath, Regex regex, SearchQuery query,
            Regex replaceRegex, bool hasReplace, int maxMatches)
        {
            FileSearchResult result = null;
            try
            {
                var lines = File.ReadAllLines(filePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (result != null && result.MatchCount >= maxMatches) break;
                    if (result != null && result.MatchCount >= query.MaxResultsPerFile) break;

                    var line = lines[i];
                    foreach (Match m in regex.Matches(line))
                    {
                        if (result == null) result = new FileSearchResult { FilePath = filePath };
                        if (result.MatchCount >= maxMatches) break;
                        if (result.MatchCount >= query.MaxResultsPerFile) break;

                        var sm = new SearchMatch
                        {
                            FilePath = filePath,
                            Line = i + 1,
                            Column = m.Index + 1,
                            Length = m.Length,
                            LineText = line,
                            MatchText = m.Value,
                            PreviewBefore = line.Substring(0, m.Index),
                            PreviewMatch = m.Value,
                            PreviewAfter = line.Substring(m.Index + m.Length)
                        };

                        if (hasReplace)
                        {
                            sm.ReplacePreview = ReplaceMatch(line, m, query.ReplacePattern, query.IsRegex);
                        }

                        result.Matches.Add(sm);
                        result.MatchCount++;
                    }
                }
            }
            catch { }
            return result;
        }

        /// <summary>
        /// 执行替换。返回替换后的行文本。
        /// </summary>
        private static string ReplaceMatch(string line, Match m, string replacePattern, bool isRegex)
        {
            if (!isRegex)
            {
                // 简单文本替换
                return line.Substring(0, m.Index) + replacePattern + line.Substring(m.Index + m.Length);
            }
            else
            {
                // 正则替换：支持 $1, $2 等反向引用
                try
                {
                    var regex = new Regex(m.Value);
                    return regex.Replace(line, replacePattern, 1, m.Index);
                }
                catch
                {
                    return line.Substring(0, m.Index) + replacePattern + line.Substring(m.Index + m.Length);
                }
            }
        }

        /// <summary>
        /// 批量替换文件内容。
        /// </summary>
        public int ReplaceAll(SearchResultSet results, SearchQuery query, bool dryRun = false)
        {
            if (results == null || !results.Files.Any()) return 0;
            var regex = BuildRegex(query);
            if (regex == null) return 0;

            int totalReplaced = 0;
            var filesByPath = results.Files.GroupBy(f => f.FilePath);

            foreach (var group in filesByPath)
            {
                var filePath = group.Key;
                if (!File.Exists(filePath)) continue;

                try
                {
                    var lines = File.ReadAllLines(filePath);
                    var modified = false;

                    foreach (var fileResult in group)
                    {
                        foreach (var match in fileResult.Matches)
                        {
                            if (match.Line < 1 || match.Line > lines.Length) continue;
                            var line = lines[match.Line - 1];
                            var newLine = regex.Replace(line, query.ReplacePattern ?? "");
                            if (newLine != line)
                            {
                                lines[match.Line - 1] = newLine;
                                modified = true;
                                totalReplaced++;
                            }
                        }
                    }

                    if (modified && !dryRun)
                        File.WriteAllLines(filePath, lines);
                }
                catch { }
            }

            return totalReplaced;
        }

        // ── Glob 匹配 ──

        private static List<string> ParseGlobs(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return new List<string>();
            return pattern.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();
        }

        private static bool GlobMatch(string glob, string path)
        {
            if (string.IsNullOrEmpty(glob)) return false;
            // 简单 Glob 匹配：* 匹配任意字符（除路径分隔符），? 匹配单个字符
            var regexPattern = "^" + Regex.Escape(glob)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + "$";
            return Regex.IsMatch(path, regexPattern, RegexOptions.IgnoreCase);
        }

        private static bool HasHiddenAttribute(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.Hidden) != 0; }
            catch { return false; }
        }
    }

    // ── 搜索历史服务 ──

    /// <summary>搜索历史项。</summary>
    public sealed class SearchHistoryEntry
    {
        public string Pattern { get; set; }
        public bool IsRegex { get; set; }
        public bool IsCaseSensitive { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public int ResultCount { get; set; }
    }

    /// <summary>搜索历史服务。对应 VS Code 的 SearchHistoryService。</summary>
    public sealed class SearchHistoryService
    {
        private static readonly Lazy<SearchHistoryService> _instance = new Lazy<SearchHistoryService>(() => new SearchHistoryService());
        public static SearchHistoryService Instance => _instance.Value;
        private readonly List<SearchHistoryEntry> _searchHistory = new List<SearchHistoryEntry>();
        private readonly List<string> _includeHistory = new List<string>();
        private readonly List<string> _excludeHistory = new List<string>();
        private readonly List<string> _replaceHistory = new List<string>();
        private readonly int _maxEntries = 50;

        private SearchHistoryService() { }

        public void AddSearch(SearchHistoryEntry entry)
        {
            _searchHistory.RemoveAll(e => e.Pattern == entry.Pattern);
            _searchHistory.Insert(0, entry);
            if (_searchHistory.Count > _maxEntries) _searchHistory.RemoveAt(_searchHistory.Count - 1);
        }

        public void AddInclude(string pattern) { AddToHistory(_includeHistory, pattern); }
        public void AddExclude(string pattern) { AddToHistory(_excludeHistory, pattern); }
        public void AddReplace(string pattern) { AddToHistory(_replaceHistory, pattern); }

        public IReadOnlyList<SearchHistoryEntry> GetSearchHistory() => _searchHistory.ToList();
        public IReadOnlyList<string> GetIncludeHistory() => _includeHistory.ToList();
        public IReadOnlyList<string> GetExcludeHistory() => _excludeHistory.ToList();
        public IReadOnlyList<string> GetReplaceHistory() => _replaceHistory.ToList();

        public void ClearAll()
        {
            _searchHistory.Clear(); _includeHistory.Clear();
            _excludeHistory.Clear(); _replaceHistory.Clear();
        }

        private void AddToHistory(List<string> history, string item)
        {
            if (string.IsNullOrEmpty(item)) return;
            history.RemoveAll(x => x == item);
            history.Insert(0, item);
            if (history.Count > _maxEntries) history.RemoveAt(history.Count - 1);
        }
    }

    // ── 替换预览模型 ──

    /// <summary>替换预览项。对应 VS Code 的 ReplacePattern。</summary>
    public sealed class ReplacePreviewItem
    {
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string OriginalLine { get; set; }
        public string ReplacedLine { get; set; }
        public bool HasChange => OriginalLine != ReplacedLine;
        public int ChangeStart { get; set; }
        public int ChangeLength { get; set; }
    }

    /// <summary>替换预览生成器。</summary>
    public sealed class ReplacePreviewBuilder
    {
        /// <summary>
        /// 为搜索结果生成替换预览。
        /// </summary>
        public List<ReplacePreviewItem> BuildPreview(SearchResultSet results, SearchQuery query)
        {
            var preview = new List<ReplacePreviewItem>();
            if (results == null || string.IsNullOrEmpty(query?.ReplacePattern)) return preview;

            var regex = new Regex(query.IsRegex ? query.Pattern : Regex.Escape(query.Pattern),
                query.IsCaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);

            foreach (var file in results.Files)
            {
                var linesByFile = file.Matches.GroupBy(m => m.Line).OrderBy(g => g.Key);
                foreach (var lineGroup in linesByFile)
                {
                    var match = lineGroup.First();
                    var original = match.LineText;
                    var replaced = regex.Replace(original, query.ReplacePattern);

                    if (original != replaced)
                    {
                        // 找到变化区域
                        int start = 0;
                        while (start < original.Length && start < replaced.Length && original[start] == replaced[start]) start++;
                        int endOrig = original.Length - 1, endRep = replaced.Length - 1;
                        while (endOrig > start && endRep > start && original[endOrig] == replaced[endRep]) { endOrig--; endRep--; }

                        preview.Add(new ReplacePreviewItem
                        {
                            FilePath = file.FilePath,
                            Line = lineGroup.Key,
                            OriginalLine = original,
                            ReplacedLine = replaced,
                            ChangeStart = start,
                            ChangeLength = Math.Max(endOrig - start + 1, endRep - start + 1)
                        });
                    }
                }
            }

            return preview;
        }
    }
}
