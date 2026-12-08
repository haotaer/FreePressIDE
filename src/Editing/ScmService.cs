﻿﻿﻿﻿﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FreePressIde.Features;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  521. SCM Service — 源代码管理服务
    //     参考: VS Code Source Control Management
    // ════════════════════════════════════════════════════════════════

    public enum ScmChangeType { Modified, Added, Deleted, Renamed, Untracked, Conflicted }

    public sealed class ScmChange
    {
        public string FilePath { get; set; }
        public string OldPath { get; set; }
        public ScmChangeType ChangeType { get; set; }
        public string Status { get; set; }
        public string Decoration => ChangeType switch
        {
            ScmChangeType.Modified => "M",
            ScmChangeType.Added => "A",
            ScmChangeType.Deleted => "D",
            ScmChangeType.Renamed => "R",
            ScmChangeType.Untracked => "U",
            ScmChangeType.Conflicted => "C",
            _ => "?"
        };
        public string Color => ChangeType switch
        {
            ScmChangeType.Modified => "#E2C08D",
            ScmChangeType.Added => "#73C991",
            ScmChangeType.Deleted => "#C74E39",
            ScmChangeType.Renamed => "#69A4FF",
            ScmChangeType.Untracked => "#73C991",
            ScmChangeType.Conflicted => "#E2C08D",
            _ => "#888"
        };
    }

    public sealed class ScmRepository
    {
        public string RootPath { get; set; }
        public string Branch { get; set; }
        public string Remote { get; set; }
        public List<ScmChange> Changes { get; set; } = new List<ScmChange>();
        public int Ahead { get; set; }
        public int Behind { get; set; }
        public bool HasMergeConflict => Changes.Any(c => c.ChangeType == ScmChangeType.Conflicted);
    }

    public sealed class ScmService
    {
        private static readonly Lazy<ScmService> _instance = new Lazy<ScmService>(() => new ScmService());
        public static ScmService Instance => _instance.Value;
        public ScmRepository Repository { get; private set; }
        public Action<ScmRepository> OnRepositoryChanged { get; set; }
        private ScmService() { }

        public ScmRepository Refresh(string workspaceDir)
        {
            Repository = DetectRepository(workspaceDir);
            OnRepositoryChanged?.Invoke(Repository);
            return Repository;
        }

        private ScmRepository DetectRepository(string dir)
        {
            var repo = new ScmRepository { RootPath = dir };
            var gitDir = FindGitRoot(dir);
            if (gitDir == null) return repo;

            repo.RootPath = gitDir;
            repo.Branch = RunGit(gitDir, "rev-parse --abbrev-ref HEAD")?.Trim();
            repo.Remote = RunGit(gitDir, "config --get remote.origin.url")?.Trim();

            var status = RunGit(gitDir, "status --porcelain=v1");
            if (status != null)
            {
                foreach (var line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.Length < 3) continue;
                    var xy = line.Substring(0, 2);
                    var path = line.Substring(3).Trim().Trim('"');
                    var change = new ScmChange { FilePath = path };
                    change.ChangeType = ClassifyGitStatus(xy);
                    change.Status = xy;
                    repo.Changes.Add(change);
                }
            }

            var tracking = RunGit(gitDir, "rev-list --left-right --count HEAD...@{u}");
            if (tracking != null)
            {
                var parts = tracking.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.TryParse(parts[0], out var ahead)) repo.Ahead = ahead;
                if (parts.Length >= 2 && int.TryParse(parts[1], out var behind)) repo.Behind = behind;
            }
            return repo;
        }

        private ScmChangeType ClassifyGitStatus(string xy)
        {
            if (xy.Contains("??")) return ScmChangeType.Untracked;
            if (xy.Contains("UU") || xy.Contains("AA") || xy.Contains("DD")) return ScmChangeType.Conflicted;
            if (xy.Contains("A")) return ScmChangeType.Added;
            if (xy.Contains("D")) return ScmChangeType.Deleted;
            if (xy.Contains("R")) return ScmChangeType.Renamed;
            return ScmChangeType.Modified;
        }

        private string FindGitRoot(string dir)
        {
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git"))) return dir;
                var parent = Path.GetDirectoryName(dir);
                if (parent == dir) break;
                dir = parent;
            }
            return null;
        }

        private string RunGit(string workDir, string args)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = args,
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using var p = Process.Start(psi);
                if (p == null) return null;
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                return output;
            }
            catch { return null; }
        }

        public bool Stage(string file)
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "add \"" + file + "\"") != null;
        }

        public bool StageAll()
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "add -A") != null;
        }

        public bool Unstage(string file)
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "reset HEAD \"" + file + "\"") != null;
        }

        public bool Commit(string message)
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "commit -m \"" + message.Replace("\"", "\\\"") + "\"") != null;
        }

        public bool Push()
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "push") != null;
        }

        public bool Pull()
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "pull") != null;
        }

        public bool Checkout(string branch)
        {
            if (Repository == null) return false;
            return RunGit(Repository.RootPath, "checkout " + branch) != null;
        }

        public List<string> GetBranches()
        {
            if (Repository == null) return new List<string>();
            var output = RunGit(Repository.RootPath, "branch --list");
            if (output == null) return new List<string>();
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                         .Select(b => b.Trim().TrimStart('*').Trim())
                         .Where(b => !string.IsNullOrEmpty(b))
                         .ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  522. Diff Service — 差异对比服务
    //     参考: VS Code diff editor
    // ════════════════════════════════════════════════════════════════

    public enum DiffOperation { Equal, Insert, Delete, Modify }

    public sealed class DiffLine
    {
        public DiffOperation Operation { get; set; }
        public int OldLineNumber { get; set; }
        public int NewLineNumber { get; set; }
        public string Content { get; set; }
        public string Color => Operation switch
        {
            DiffOperation.Insert => "#73C991",
            DiffOperation.Delete => "#C74E39",
            DiffOperation.Modify => "#E2C08D",
            _ => "#CCC"
        };
    }

    public sealed class DiffService
    {
        private static readonly Lazy<DiffService> _instance = new Lazy<DiffService>(() => new DiffService());
        public static DiffService Instance => _instance.Value;
        private DiffService() { }

        public List<DiffLine> ComputeDiff(string oldText, string newText)
        {
            var result = new List<DiffLine>();
            var oldLines = string.IsNullOrEmpty(oldText) ? Array.Empty<string>() : oldText.Split('\n');
            var newLines = string.IsNullOrEmpty(newText) ? Array.Empty<string>() : newText.Split('\n');
            int oi = 0, ni = 0;

            while (oi < oldLines.Length && ni < newLines.Length)
            {
                if (oldLines[oi] == newLines[ni])
                {
                    result.Add(new DiffLine { Operation = DiffOperation.Equal, OldLineNumber = oi + 1, NewLineNumber = ni + 1, Content = oldLines[oi] });
                    oi++; ni++;
                }
                else
                {
                    int matchOld = FindNextMatch(oldLines, oi, newLines, ni);
                    int matchNew = FindNextMatch(newLines, ni, oldLines, oi);

                    if (matchOld >= 0 && (matchOld - oi) <= (matchNew < 0 ? int.MaxValue : matchNew - ni))
                    {
                        for (int k = oi; k < matchOld; k++)
                            result.Add(new DiffLine { Operation = DiffOperation.Delete, OldLineNumber = k + 1, NewLineNumber = 0, Content = oldLines[k] });
                        oi = matchOld;
                    }
                    else if (matchNew >= 0)
                    {
                        for (int k = ni; k < matchNew; k++)
                            result.Add(new DiffLine { Operation = DiffOperation.Insert, OldLineNumber = 0, NewLineNumber = k + 1, Content = newLines[k] });
                        ni = matchNew;
                    }
                    else
                    {
                        result.Add(new DiffLine { Operation = DiffOperation.Modify, OldLineNumber = oi + 1, NewLineNumber = ni + 1, Content = "- " + oldLines[oi] });
                        result.Add(new DiffLine { Operation = DiffOperation.Modify, OldLineNumber = 0, NewLineNumber = ni + 1, Content = "+ " + newLines[ni] });
                        oi++; ni++;
                    }
                }
            }
            while (oi < oldLines.Length)
            {
                result.Add(new DiffLine { Operation = DiffOperation.Delete, OldLineNumber = oi + 1, NewLineNumber = 0, Content = oldLines[oi] });
                oi++;
            }
            while (ni < newLines.Length)
            {
                result.Add(new DiffLine { Operation = DiffOperation.Insert, OldLineNumber = 0, NewLineNumber = ni + 1, Content = newLines[ni] });
                ni++;
            }
            return result;
        }

        private int FindNextMatch(string[] arr1, int start1, string[] arr2, int start2)
        {
            for (int i = start1; i < Math.Min(start1 + 20, arr1.Length); i++)
                for (int j = start2; j < Math.Min(start2 + 20, arr2.Length); j++)
                    if (arr1[i] == arr2[j]) return i;
            return -1;
        }

        public string GenerateUnifiedDiff(string oldPath, string newPath, string oldText, string newText)
        {
            var sb = new StringBuilder();
            sb.AppendLine("--- " + oldPath);
            sb.AppendLine("+++ " + newPath);
            var diff = ComputeDiff(oldText, newText);
            int adds = diff.Count(d => d.Operation == DiffOperation.Insert);
            int dels = diff.Count(d => d.Operation == DiffOperation.Delete);
            sb.AppendLine("@@ -1," + (dels + adds) + " +1," + (adds + dels) + " @@");
            foreach (var line in diff)
            {
                var prefix = line.Operation switch
                {
                    DiffOperation.Equal => " ",
                    DiffOperation.Insert => "+",
                    DiffOperation.Delete => "-",
                    DiffOperation.Modify => "!",
                    _ => " "
                };
                sb.AppendLine(prefix + line.Content);
            }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  523. ScmSnippet Service — 代码片段管理器
    //     参考: VS Code User Snippets
    // ════════════════════════════════════════════════════════════════

    public sealed class ScmSnippet
    {
        public string Prefix { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }
        public string Language { get; set; } = "global";
    }

    public sealed class SnippetService
    {
        private static readonly Lazy<SnippetService> _instance = new Lazy<SnippetService>(() => new SnippetService());
        public static SnippetService Instance => _instance.Value;
        private readonly List<ScmSnippet> _snippets = new List<ScmSnippet>();
        private SnippetService() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string prefix, string body, string desc, string lang) =>
                _snippets.Add(new ScmSnippet { Prefix = prefix, Body = body, Description = desc, Language = lang });

            // C# snippets
            Add("prop", "public ${1:Type} ${2:Name} { get; set; }", "属性", "csharp");
            Add("ctor", "public ${1:ClassName}(${2:params})\n{\n    ${3:// TODO}\n}", "构造函数", "csharp");
            Add("method", "public ${1:void} ${2:MethodName}(${3:params})\n{\n    ${4:// TODO}\n}", "方法", "csharp");
            Add("tryc", "try\n{\n    ${1:// code}\n}\ncatch (${2:Exception} ex)\n{\n    ${3:// handle}\n}", "try-catch", "csharp");
            Add("using", "using ${1:Namespace};", "using", "csharp");
            Add("class", "public class ${1:ClassName}\n{\n    ${2:// members}\n}", "类", "csharp");
            Add("if", "if (${1:condition})\n{\n    ${2:// body}\n}", "if", "csharp");
            Add("for", "for (int i = 0; i < ${1:count}; i++)\n{\n    ${2:// body}\n}", "for", "csharp");
            Add("foreach", "foreach (var ${1:item} in ${2:collection})\n{\n    ${3:// body}\n}", "foreach", "csharp");

            // LISP snippets
            Add("defun", "(defun c:${1:cmdname} ( / ${2:vars})\n  ${3;; body}\n)", "定义命令", "lisp");
            Add("defun-priv", "(defun ${1:name} (${2:args} / ${3:vars})\n  ${4;; body}\n)", "私有函数", "lisp");
            Add("if-lisp", "(if ${1:test}\n  (progn\n    ${2;; then}\n  )\n  (progn\n    ${3;; else}\n  )\n)", "if 语句", "lisp");
            Add("foreach-lisp", "(foreach ${1:item} ${2:list}\n  ${3;; body}\n)", "foreach", "lisp");
            Add("while", "(while ${1:test}\n  ${2;; body}\n)", "while 循环", "lisp");
            Add("ssget", "(setq ${1:ss} (ssget '((0 . \"${2:INSERT}\"))))", "选择集", "lisp");

            // C++ / ARX snippets
            Add("arx-cmd", "static void ${1:cmdname}()\n{\n    ${2:// TODO}\n}", "ARX 命令", "cpp");
            Add("arx-regcmd", "acedRegCmds->addCommand(_T(\"${1:GROUP}\"),\n    _T(\"${2:CMD}\"), _T(\"${2:CMD}\"),\n    ACRX_CMD_MODAL, ${3:cmdname});", "注册命令", "cpp");
            Add("arx-entry", "extern \"C\" AcRx::AppRetCode\nacrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)\n{\n    switch (msg)\n    {\n    case AcRx::kInitAppMsg:\n        acrxUnlockApplication(pkt);\n        break;\n    case AcRx::kUnloadAppMsg:\n        break;\n    }\n    return AcRx::kRetOK;\n}", "ARX 入口", "cpp");

            // NXOpen snippets
            Add("nx-session", "theSession = Session.GetSession();\ntheUfSession = UFSession.GetUFSession();", "获取 NX 会话", "csharp");
            Add("nx-msgbox", "UI.GetUI().NXMessageBox.Show(\n    \"${1:Title}\",\n    NXMessageBox.DialogType.Information,\n    \"${2:Message}\");", "NX 消息框", "csharp");
        }

        public List<ScmSnippet> GetSnippets(string language = null)
        {
            return string.IsNullOrEmpty(language)
                ? _snippets.ToList()
                : _snippets.Where(s => s.Language == language || s.Language == "global").ToList();
        }

        public List<ScmSnippet> FindByPrefix(string prefix, string language = null)
        {
            return GetSnippets(language).Where(s => s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public string ExpandSnippet(ScmSnippet snippet)
        {
            if (snippet == null) return string.Empty;
            var body = snippet.Body;
            var matches = Regex.Matches(body, @"\$\{(\d+):([^}]+)\}");
            foreach (Match m in matches)
                body = body.Replace(m.Value, m.Groups[2].Value);
            body = Regex.Replace(body, @"\$\d+", "");
            return body;
        }

        public void AddSnippet(ScmSnippet snippet) { _snippets.Add(snippet); }
        public void RemoveSnippet(string prefix, string language) { _snippets.RemoveAll(s => s.Prefix == prefix && s.Language == language); }

        public string ExportToJson(string language = null)
        {
            var snippets = GetSnippets(language);
            var sb = new StringBuilder();
            sb.AppendLine("{");
            for (int i = 0; i < snippets.Count; i++)
            {
                var s = snippets[i];
                sb.AppendLine("  \"" + s.Prefix + "\": {");
                sb.AppendLine("    \"prefix\": \"" + s.Prefix + "\",");
                sb.AppendLine("    \"body\": " + JsonSerializer.Serialize(s.Body) + ",");
                sb.AppendLine("    \"description\": \"" + s.Description + "\"");
                sb.Append("  }" + (i < snippets.Count - 1 ? "," : ""));
                sb.AppendLine();
            }
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  524. Extension Marketplace — 扩展市场
    //     参考: VS Code Marketplace
    // ════════════════════════════════════════════════════════════════

    public sealed class MarketplaceExtension
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string LatestVersion { get; set; }
        public int Downloads { get; set; }
        public double Rating { get; set; }
        public string[] Categories { get; set; }
        public string IconUrl { get; set; }
        public string RepositoryUrl { get; set; }
        public bool IsInstalled { get; set; }
        public DateTime LastUpdated { get; set; }
    }

    public sealed class ExtensionMarketplace
    {
        private static readonly Lazy<ExtensionMarketplace> _instance = new Lazy<ExtensionMarketplace>(() => new ExtensionMarketplace());
        public static ExtensionMarketplace Instance => _instance.Value;
        private readonly List<MarketplaceExtension> _extensions = new List<MarketplaceExtension>();
        public Action<MarketplaceExtension> OnExtensionInstalled { get; set; }
        private ExtensionMarketplace() { LoadCatalog(); }

        private void LoadCatalog()
        {
            void Add(string name, string display, string desc, string pub, string ver, string cat, int dl, double rating) =>
                _extensions.Add(new MarketplaceExtension
                {
                    Name = name,
                    DisplayName = display,
                    Description = desc,
                    Publisher = pub,
                    Version = ver,
                    LatestVersion = ver,
                    Categories = new[] { cat },
                    Downloads = dl,
                    Rating = rating,
                    IsInstalled = false,
                    LastUpdated = DateTime.Now
                });

            Add("freepress.cad-tools", "CAD 开发工具包", "AutoCAD .NET/ARX 开发增强", "FreePress", "1.2.0", "CAD", 15000, 4.8);
            Add("freepress.lisp-pro", "AutoLISP 专业版", "LISP 语法高亮/补全/调试/格式化", "FreePress", "2.1.0", "LISP", 22000, 4.9);
            Add("freepress.nx-dev", "UG(NX) 开发套件", "NXOpen C#/C++ 项目向导与调试", "FreePress", "1.0.5", "UG(NX)", 5000, 4.5);
            Add("freepress.dcl-designer", "DCL/FDCL 设计器", "对话框设计器与预览", "FreePress", "3.0.0", "Designer", 18000, 4.7);
            Add("freepress.ai-coder", "AI 代码助手", "GPT 代码补全/审查/重构", "FreePress", "1.5.0", "AI", 30000, 4.6);
            Add("freepress.arx-builder", "ARX C++ 构建器", "ObjectARX C++ 项目模板/编译/调试", "FreePress", "1.1.0", "C++", 8000, 4.4);
            Add("freepress.multi-cad", "多版本 CAD 编译", "一次开发多版本 CAD 输出", "FreePress", "1.3.0", "Build", 12000, 4.8);
            Add("freepress.lisp-debugger", "LISP 调试器", "AutoLISP 断点/单步/变量监视", "FreePress", "2.0.0", "Debug", 10000, 4.7);
            Add("freepress.theme-pack", "主题包", "多套 IDE 主题", "FreePress", "1.0.0", "Theme", 25000, 4.5);
            Add("freepress.git-plus", "Git 增强工具", "分支图/合并/变基/子模块", "FreePress", "1.4.0", "Git", 20000, 4.6);
        }

        public List<MarketplaceExtension> GetExtensions(string category = null, string query = null)
        {
            var result = _extensions.AsEnumerable();
            if (!string.IsNullOrEmpty(category))
                result = result.Where(e => e.Categories != null && e.Categories.Any(c => c.IndexOf(category, StringComparison.OrdinalIgnoreCase) >= 0));
            if (!string.IsNullOrEmpty(query))
            {
                var q = query.ToLower();
                result = result.Where(e => e.DisplayName != null && e.DisplayName.ToLower().Contains(q) || (e.Description != null && e.Description.ToLower().Contains(q)) || (e.Name != null && e.Name.ToLower().Contains(q)));
            }
            return result.ToList();
        }

        public List<string> GetCategories() => _extensions.SelectMany(e => e.Categories ?? Array.Empty<string>()).Distinct().OrderBy(c => c).ToList();

        public bool Install(string name)
        {
            var ext = _extensions.FirstOrDefault(e => e.Name == name);
            if (ext == null) return false;
            ext.IsInstalled = true;
            ext.Version = ext.LatestVersion;
            OnExtensionInstalled?.Invoke(ext);
            return true;
        }

        public bool Uninstall(string name)
        {
            var ext = _extensions.FirstOrDefault(e => e.Name == name);
            if (ext == null) return false;
            ext.IsInstalled = false;
            return true;
        }

        public bool Update(string name)
        {
            var ext = _extensions.FirstOrDefault(e => e.Name == name);
            if (ext == null || ext.Version == ext.LatestVersion) return false;
            ext.Version = ext.LatestVersion;
            return true;
        }

        public List<MarketplaceExtension> GetInstalled() => _extensions.Where(e => e.IsInstalled).ToList();

        public List<MarketplaceExtension> GetRecommended()
        {
            return _extensions.OrderByDescending(e => e.Rating).ThenByDescending(e => e.Downloads).Take(5).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  525. Timeline Service — 时间线服务
    //     参考: VS Code Timeline
    // ════════════════════════════════════════════════════════════════

    public sealed class TimelineEntry
    {
        public string FilePath { get; set; }
        public string Label { get; set; }
        public string Source { get; set; }
        public DateTime Timestamp { get; set; }
        public string Content { get; set; }
        public string Description { get; set; }
    }

    public sealed class TimelineService
    {
        private static readonly Lazy<TimelineService> _instance = new Lazy<TimelineService>(() => new TimelineService());
        public static TimelineService Instance => _instance.Value;
        private readonly Dictionary<string, List<TimelineEntry>> _fileHistory = new Dictionary<string, List<TimelineEntry>>();
        private readonly List<TimelineEntry> _globalTimeline = new List<TimelineEntry>();
        private const int MaxEntriesPerFile = 100;
        private TimelineService() { }

        public void RecordSave(string filePath, string content)
        {
            var entry = new TimelineEntry
            {
                FilePath = filePath,
                Label = "保存",
                Source = "file",
                Timestamp = DateTime.Now,
                Content = content,
                Description = Path.GetFileName(filePath) + " 已保存"
            };
            if (!_fileHistory.ContainsKey(filePath))
                _fileHistory[filePath] = new List<TimelineEntry>();
            _fileHistory[filePath].Add(entry);
            if (_fileHistory[filePath].Count > MaxEntriesPerFile)
                _fileHistory[filePath].RemoveAt(0);
            _globalTimeline.Add(entry);
        }

        public List<TimelineEntry> GetTimeline(string filePath)
        {
            if (!_fileHistory.TryGetValue(filePath, out var entries)) return new List<TimelineEntry>();
            return entries.OrderByDescending(e => e.Timestamp).ToList();
        }

        public List<TimelineEntry> GetGlobalTimeline(int max = 50)
        {
            return _globalTimeline.OrderByDescending(e => e.Timestamp).Take(max).ToList();
        }

        public string RestoreFromEntry(TimelineEntry entry)
        {
            return entry?.Content;
        }

        public void ClearHistory(string filePath)
        {
            _fileHistory.Remove(filePath);
        }

        public List<string> GetTrackedFiles() => _fileHistory.Keys.OrderBy(k => k).ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  526. Call Hierarchy Service — 调用层次结构
    //     参考: VS Code Call Hierarchy
    // ════════════════════════════════════════════════════════════════

    public sealed class CallHierarchyItem
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Detail { get; set; }
        public List<CallHierarchyItem> IncomingCalls { get; set; } = new List<CallHierarchyItem>();
        public List<CallHierarchyItem> OutgoingCalls { get; set; } = new List<CallHierarchyItem>();
        public List<CallHierarchyItem> Callers { get => IncomingCalls; set => IncomingCalls = value; }
        public List<CallHierarchyItem> Callees { get => OutgoingCalls; set => OutgoingCalls = value; }
    }

    public sealed class CallHierarchyService
    {
        private static readonly Lazy<CallHierarchyService> _instance = new Lazy<CallHierarchyService>(() => new CallHierarchyService());
        public static CallHierarchyService Instance => _instance.Value;
        private CallHierarchyService() { }

        public CallHierarchyItem GetIncomingCalls(string rootDir, string symbolName, string sourceFile = null)
        {
            var item = new CallHierarchyItem { Name = symbolName, Kind = "method" };
            var files = string.IsNullOrEmpty(sourceFile)
                ? Directory.EnumerateFiles(rootDir, "*.cs", SearchOption.AllDirectories).ToArray()
                : new[] { sourceFile };
            foreach (var file in files)
            {
                if (IsInBinObj(file)) continue;
                try
                {
                    var lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(symbolName + "(") && !Regex.IsMatch(lines[i], @"^\s*(public|private|protected|internal|static).*\b" + Regex.Escape(symbolName) + @"\s*\("))
                        {
                            var caller = ExtractCaller(lines, i);
                            if (caller != null)
                            {
                                caller.FilePath = file;
                                caller.Line = i;
                                item.IncomingCalls.Add(caller);
                            }
                        }
                    }
                }
                catch { }
            }
            return item;
        }

        public CallHierarchyItem GetOutgoingCalls(string sourceFile, int startLine = 0)
        {
            if (!File.Exists(sourceFile)) return null;
            var lines = File.ReadAllLines(sourceFile);
            var item = new CallHierarchyItem { FilePath = sourceFile };

            for (int i = startLine; i < lines.Length; i++)
            {
                var defMatch = Regex.Match(lines[i], @"(public|private|protected|internal|static).*\b(\w+)\s*\(");
                if (defMatch.Success && (i == startLine || startLine == 0))
                {
                    item.Name = defMatch.Groups[2].Value;
                    item.Kind = "method";
                    item.Line = i;
                }
                var callMatch = Regex.Match(lines[i], @"\b(\w+)\s*\(");
                if (callMatch.Success)
                {
                    var callee = callMatch.Groups[1].Value;
                    if (!IsKeyword(callee) && callee != item.Name)
                        item.OutgoingCalls.Add(new CallHierarchyItem { Name = callee, Kind = "call", FilePath = sourceFile, Line = i });
                }
            }
            return item;
        }

        private CallHierarchyItem ExtractCaller(string[] lines, int callLine)
        {
            for (int i = callLine; i >= 0; i--)
            {
                var m = Regex.Match(lines[i], @"(public|private|protected|internal|static).*\b(\w+)\s*\(");
                if (m.Success) return new CallHierarchyItem { Name = m.Groups[2].Value, Kind = "method", Line = i };
            }
            return null;
        }

        private bool IsKeyword(string word)
        {
            var keywords = new HashSet<string> { "if", "for", "while", "switch", "foreach", "using", "lock", "try", "catch", "new", "return", "throw" };
            return keywords.Contains(word);
        }

        private bool IsInBinObj(string path)
        {
            var parts = path.Split(Path.DirectorySeparatorChar);
            return parts.Any(p => p == "bin" || p == "obj");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  527. Type Hierarchy Service — 类型层次结构
    //     参考: VS Code Type Hierarchy
    // ════════════════════════════════════════════════════════════════

    public sealed class TypeHierarchyItem
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public string Detail { get; set; }
        public List<TypeHierarchyItem> SuperTypes { get; set; } = new List<TypeHierarchyItem>();
        public List<TypeHierarchyItem> SubTypes { get; set; } = new List<TypeHierarchyItem>();
    }

    public sealed class TypeHierarchyService
    {
        private static readonly Lazy<TypeHierarchyService> _instance = new Lazy<TypeHierarchyService>(() => new TypeHierarchyService());
        public static TypeHierarchyService Instance => _instance.Value;
        private TypeHierarchyService() { }

        public TypeHierarchyItem GetTypeHierarchy(string rootDir, string typeName, string sourceFile = null)
        {
            var item = new TypeHierarchyItem { Name = typeName, Kind = "class" };
            var files = string.IsNullOrEmpty(sourceFile)
                ? Directory.EnumerateFiles(rootDir, "*.cs", SearchOption.AllDirectories).ToArray()
                : new[] { sourceFile };
            foreach (var file in files)
            {
                if (IsInBinObj(file)) continue;
                try
                {
                    var lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        var classMatch = Regex.Match(lines[i], @"(class|struct|interface|record)\s+(\w+)(?:\s*:\s*([^{]+))?");
                        if (classMatch.Success)
                        {
                            var className = classMatch.Groups[2].Value;
                            if (className == typeName)
                            {
                                item.FilePath = file;
                                item.Line = i;
                                item.Kind = classMatch.Groups[1].Value;
                                if (classMatch.Groups[3].Success)
                                {
                                    var bases = classMatch.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
                                    foreach (var b in bases)
                                        item.SuperTypes.Add(new TypeHierarchyItem { Name = b.Trim(), Kind = "base" });
                                }
                            }
                            else if (classMatch.Groups[3].Success)
                            {
                                var bases = classMatch.Groups[3].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
                                if (bases.Any(b => b.Trim() == typeName))
                                    item.SubTypes.Add(new TypeHierarchyItem { Name = className, Kind = classMatch.Groups[1].Value, FilePath = file, Line = i });
                            }
                        }
                    }
                }
                catch { }
            }
            return item;
        }

        private bool IsInBinObj(string path)
        {
            var parts = path.Split(Path.DirectorySeparatorChar);
            return parts.Any(p => p == "bin" || p == "obj");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  528. Webview Panel — Webview 面板
    //     参考: VS Code Webview API
    // ════════════════════════════════════════════════════════════════

    public sealed class WebviewPanel : Window
    {
        private readonly System.Windows.Controls.WebBrowser _browser;
        public string ViewType { get; set; }
        public string HtmlContent { get; set; }
        public bool PreserveFocus { get; set; }
        public Action<string> OnMessageReceived { get; set; }

        public WebviewPanel(string viewType = "default", string title = "Webview")
        {
            ViewType = viewType;
            Title = title;
            Width = 800;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);

            _browser = new System.Windows.Controls.WebBrowser { Margin = new Thickness(0) };
            Content = _browser;
        }

        public void SetHtml(string html)
        {
            HtmlContent = html;
            _browser.NavigateToString(html);
        }

        public void SetContent(string markdown)
        {
            var html = "<!DOCTYPE html><html><head><meta charset='utf-8'>";
            html += "<style>body{font-family:'Segoe UI',sans-serif;padding:16px;color:#333;background:#fff;}";
            html += "pre{background:#f5f5f5;padding:12px;border-radius:4px;overflow-x:auto;}";
            html += "code{font-family:Consolas,monospace;}";
            html += "h1,h2,h3{color:#007acc;}";
            html += "table{border-collapse:collapse;width:100%;}td,th{border:1px solid #ddd;padding:8px;}</style>";
            html += "</head><body>";
            html += ConvertMarkdownToHtml(markdown);
            html += "</body></html>";
            SetHtml(html);
        }

        private string ConvertMarkdownToHtml(string md)
        {
            if (string.IsNullOrEmpty(md)) return string.Empty;
            var lines = md.Split('\n');
            var sb = new StringBuilder();
            bool inCodeBlock = false;
            foreach (var line in lines)
            {
                if (line.Trim().StartsWith("```"))
                {
                    if (inCodeBlock) { sb.AppendLine("</pre>"); inCodeBlock = false; }
                    else { sb.AppendLine("<pre><code>"); inCodeBlock = true; }
                    continue;
                }
                if (inCodeBlock) { sb.AppendLine(line); continue; }
                var l = line.Trim();
                if (l.StartsWith("# ")) sb.AppendLine("<h1>" + l.Substring(2) + "</h1>");
                else if (l.StartsWith("## ")) sb.AppendLine("<h2>" + l.Substring(3) + "</h2>");
                else if (l.StartsWith("### ")) sb.AppendLine("<h3>" + l.Substring(4) + "</h3>");
                else if (l.StartsWith("- ") || l.StartsWith("* ")) sb.AppendLine("<li>" + l.Substring(2) + "</li>");
                else if (string.IsNullOrEmpty(l)) sb.AppendLine("<br/>");
                else sb.AppendLine("<p>" + l + "</p>");
            }
            if (inCodeBlock) sb.AppendLine("</pre>");
            return sb.ToString();
        }

        public void SendMessage(string message)
        {
            OnMessageReceived?.Invoke(message);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  529. Debug Status Bar — 调试状态栏
    //     参考: VS Code Debug Status Bar
    // ════════════════════════════════════════════════════════════════

    public sealed class DebugStatusBar
    {
        private static readonly Lazy<DebugStatusBar> _instance = new Lazy<DebugStatusBar>(() => new DebugStatusBar());
        public static DebugStatusBar Instance => _instance.Value;
        public DebugState CurrentState { get; private set; } = DebugState.Inactive;
        public string CurrentConfiguration { get; set; }
        public Action<DebugState> OnStateChanged { get; set; }
        private DebugStatusBar() { }

        public void SetState(DebugState state)
        {
            CurrentState = state;
            OnStateChanged?.Invoke(state);
            UpdateStatusBar();
        }

        public string GetStatusText()
        {
            return CurrentState switch
            {
                DebugState.Inactive => "",
                DebugState.Launching => "正在启动调试...",
                DebugState.Running => "正在运行: " + (CurrentConfiguration ?? ""),
                DebugState.Paused => "已暂停: " + (CurrentConfiguration ?? ""),
                DebugState.Stopped => "调试已停止",
                _ => ""
            };
        }

        public string GetStatusColor()
        {
            return CurrentState switch
            {
                DebugState.Running => "#CC6633",
                DebugState.Paused => "#A1260D",
                DebugState.Launching => "#007ACC",
                _ => "#888"
            };
        }

        private void UpdateStatusBar()
        {
            StatusBarItemService.Instance.SetItem("debug", GetStatusText(), "调试状态", "left", 2);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  530. Editor Group Manager — 编辑器分组管理
    //     参考: VS Code Editor Groups (Split Editor)
    // ════════════════════════════════════════════════════════════════

    public enum EditorGroupLayout { Single, Horizontal, Vertical, Grid }

    public sealed class EditorGroup
    {
        public int Id { get; set; }
        public string ActiveFile { get; set; }
        public List<string> OpenFiles { get; set; } = new List<string>();
        public List<EditorTab> Tabs { get; set; } = new List<EditorTab>();
        public bool IsActive { get; set; }
        public bool IsPinned { get; set; }
        public EditorGroupLayout Layout { get; set; } = EditorGroupLayout.Single;
        public EditorGroup Parent { get; set; }
        public List<EditorGroup> Children { get; set; } = new List<EditorGroup>();
        public EditorGroup Split(System.Windows.Controls.Orientation orientation)
        {
            var child = new EditorGroup { Id = Id + 1, Parent = this };
            Children.Add(child);
            Layout = orientation == System.Windows.Controls.Orientation.Horizontal ? EditorGroupLayout.Horizontal : EditorGroupLayout.Vertical;
            return child;
        }
    }

    public sealed class EditorGroupManager
    {
        private static readonly Lazy<EditorGroupManager> _instance = new Lazy<EditorGroupManager>(() => new EditorGroupManager());
        public static EditorGroupManager Instance => _instance.Value;
        private readonly List<EditorGroup> _groups = new List<EditorGroup>();
        public EditorGroup ActiveGroup { get; private set; }
        public EditorGroupLayout CurrentLayout { get; set; } = EditorGroupLayout.Single;
        public Action<EditorGroup> OnActiveGroupChanged { get; set; }
        public Action OnLayoutChanged { get; set; }
        private int _nextId = 1;
        private EditorGroupManager() { _groups.Add(new EditorGroup { Id = 0, IsActive = true }); ActiveGroup = _groups[0]; }

        public List<EditorGroup> GetGroups() => _groups.ToList();

        public EditorGroup Split(EditorGroupLayout layout)
        {
            CurrentLayout = layout;
            var group = new EditorGroup { Id = _nextId++, IsActive = true };
            ActiveGroup.IsActive = false;
            _groups.Add(group);
            ActiveGroup = group;
            OnLayoutChanged?.Invoke();
            OnActiveGroupChanged?.Invoke(group);
            return group;
        }

        public void SetActiveGroup(int groupId)
        {
            foreach (var g in _groups) g.IsActive = g.Id == groupId;
            ActiveGroup = _groups.FirstOrDefault(g => g.Id == groupId);
            OnActiveGroupChanged?.Invoke(ActiveGroup);
        }

        public void CloseGroup(int groupId)
        {
            if (_groups.Count <= 1) return;
            var group = _groups.FirstOrDefault(g => g.Id == groupId);
            if (group == null) return;
            _groups.Remove(group);
            if (ActiveGroup == group)
            {
                ActiveGroup = _groups[0];
                ActiveGroup.IsActive = true;
                OnActiveGroupChanged?.Invoke(ActiveGroup);
            }
            OnLayoutChanged?.Invoke();
        }

        public void OpenFile(int groupId, string filePath)
        {
            var group = _groups.FirstOrDefault(g => g.Id == groupId);
            if (group == null) return;
            if (!group.OpenFiles.Contains(filePath))
                group.OpenFiles.Add(filePath);
            group.ActiveFile = filePath;
        }

        public void CloseFile(int groupId, string filePath)
        {
            var group = _groups.FirstOrDefault(g => g.Id == groupId);
            if (group == null) return;
            group.OpenFiles.Remove(filePath);
            if (group.ActiveFile == filePath)
                group.ActiveFile = group.OpenFiles.LastOrDefault();
        }

        public List<string> GetAllOpenFiles() => _groups.SelectMany(g => g.OpenFiles).Distinct().ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  531. Symbol Provider — 符号提供器
    //     参考: VS Code DocumentSymbolProvider / WorkspaceSymbolProvider
    // ════════════════════════════════════════════════════════════════

    public enum SymbolKind { File, Module, Namespace, Package, Class, Method, Property, Field, Constructor, Enum, Interface, Function, Variable, Constant, String, Number, Boolean, Array, Object, Key, Null, EnumMember, Struct, Event, Operator, TypeParameter }

    public sealed class SymbolInfo
    {
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public SymbolKind Kind { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int EndLine { get; set; }
        public int Column { get; set; }
        public string ContainerName { get; set; }
        public string Detail { get; set; }
        public List<SymbolInfo> Children { get; set; } = new List<SymbolInfo>();
    }

    public sealed class SymbolProvider
    {
        private static readonly Lazy<SymbolProvider> _instance = new Lazy<SymbolProvider>(() => new SymbolProvider());
        public static SymbolProvider Instance => _instance.Value;
        private SymbolProvider() { }

        public List<SymbolInfo> GetDocumentSymbols(string filePath)
        {
            if (!File.Exists(filePath)) return new List<SymbolInfo>();
            var ext = Path.GetExtension(filePath).ToLower();
            var lines = File.ReadAllLines(filePath);
            return ext switch
            {
                ".cs" => GetCSharpSymbols(lines, filePath),
                ".lsp" or ".lisp" => GetLispSymbols(lines, filePath),
                ".cpp" or ".h" or ".hpp" => GetCppSymbols(lines, filePath),
                _ => new List<SymbolInfo>()
            };
        }

        private List<SymbolInfo> GetCSharpSymbols(string[] lines, string filePath)
        {
            var result = new List<SymbolInfo>();
            SymbolInfo currentNs = null, currentCls = null;

            for (int i = 0; i < lines.Length; i++)
            {
                var ns = Regex.Match(lines[i], @"namespace\s+([\w.]+)");
                if (ns.Success)
                {
                    currentNs = new SymbolInfo { Name = ns.Groups[1].Value, DisplayName = ns.Groups[1].Value, Kind = SymbolKind.Namespace, FilePath = filePath, Line = i, ContainerName = null };
                    result.Add(currentNs);
                    continue;
                }

                var typeMatch = Regex.Match(lines[i], @"(class|struct|interface|enum|record)\s+(\w+)");
                if (typeMatch.Success)
                {
                    var kind = typeMatch.Groups[1].Value switch
                    {
                        "class" => SymbolKind.Class,
                        "struct" => SymbolKind.Struct,
                        "interface" => SymbolKind.Interface,
                        "enum" => SymbolKind.Enum,
                        "record" => SymbolKind.Class,
                        _ => SymbolKind.Class
                    };
                    currentCls = new SymbolInfo
                    {
                        Name = typeMatch.Groups[2].Value,
                        DisplayName = typeMatch.Groups[2].Value,
                        Kind = kind,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = currentNs?.Name,
                        Detail = lines[i].Trim()
                    };
                    if (currentNs != null) currentNs.Children.Add(currentCls);
                    else result.Add(currentCls);
                    continue;
                }

                var methodMatch = Regex.Match(lines[i], @"(public|private|protected|internal|static|virtual|override|async|sealed|abstract|new)\s+.*?\b(\w+)\s*\(");
                if (methodMatch.Success)
                {
                    var symbol = new SymbolInfo
                    {
                        Name = methodMatch.Groups[2].Value,
                        DisplayName = methodMatch.Groups[2].Value,
                        Kind = SymbolKind.Method,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = currentCls?.Name ?? currentNs?.Name,
                        Detail = lines[i].Trim()
                    };
                    if (currentCls != null) currentCls.Children.Add(symbol);
                    else if (currentNs != null) currentNs.Children.Add(symbol);
                    else result.Add(symbol);
                }

                var propMatch = Regex.Match(lines[i], @"(public|private|protected|internal|static)\s+.*?\b(\w+)\s*\{");
                if (propMatch.Success)
                {
                    var symbol = new SymbolInfo
                    {
                        Name = propMatch.Groups[2].Value,
                        DisplayName = propMatch.Groups[2].Value,
                        Kind = SymbolKind.Property,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = currentCls?.Name
                    };
                    if (currentCls != null) currentCls.Children.Add(symbol);
                }
            }
            return result;
        }

        private List<SymbolInfo> GetLispSymbols(string[] lines, string filePath)
        {
            var result = new List<SymbolInfo>();
            for (int i = 0; i < lines.Length; i++)
            {
                var defMatch = Regex.Match(lines[i], @"\(defun\s+(c:)?(\S+)");
                if (defMatch.Success)
                {
                    var isCommand = defMatch.Groups[1].Success;
                    result.Add(new SymbolInfo
                    {
                        Name = defMatch.Groups[2].Value,
                        DisplayName = defMatch.Groups[2].Value,
                        Kind = isCommand ? SymbolKind.Function : SymbolKind.Function,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = null,
                        Detail = lines[i].Trim()
                    });
                }

                var varMatch = Regex.Match(lines[i], @"\(setq\s+(\w+)");
                if (varMatch.Success)
                {
                    result.Add(new SymbolInfo
                    {
                        Name = varMatch.Groups[1].Value,
                        DisplayName = varMatch.Groups[1].Value,
                        Kind = SymbolKind.Variable,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = null
                    });
                }
            }
            return result;
        }

        private List<SymbolInfo> GetCppSymbols(string[] lines, string filePath)
        {
            var result = new List<SymbolInfo>();
            SymbolInfo currentCls = null;

            for (int i = 0; i < lines.Length; i++)
            {
                var clsMatch = Regex.Match(lines[i], @"(class|struct)\s+(\w+)");
                if (clsMatch.Success)
                {
                    currentCls = new SymbolInfo
                    {
                        Name = clsMatch.Groups[2].Value,
                        DisplayName = clsMatch.Groups[2].Value,
                        Kind = clsMatch.Groups[1].Value == "class" ? SymbolKind.Class : SymbolKind.Struct,
                        FilePath = filePath,
                        Line = i,
                        Detail = lines[i].Trim()
                    };
                    result.Add(currentCls);
                    continue;
                }

                var fnMatch = Regex.Match(lines[i], @"\b(\w+(?:\s*::\s*\w+)?)\s+(\w+)\s*\(");
                if (fnMatch.Success && !lines[i].TrimStart().StartsWith("//"))
                {
                    result.Add(new SymbolInfo
                    {
                        Name = fnMatch.Groups[2].Value,
                        DisplayName = fnMatch.Groups[2].Value,
                        Kind = SymbolKind.Function,
                        FilePath = filePath,
                        Line = i,
                        ContainerName = currentCls?.Name,
                        Detail = lines[i].Trim()
                    });
                }
            }
            return result;
        }

        public List<SymbolInfo> GetWorkspaceSymbols(string rootDir, string query)
        {
            var result = new List<SymbolInfo>();
            if (string.IsNullOrEmpty(query)) return result;
            var extensions = new[] { "*.cs", "*.lsp", "*.lisp", "*.cpp", "*.h", "*.hpp" };
            foreach (var ext in extensions)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(rootDir, ext, SearchOption.AllDirectories))
                    {
                        if (IsInBinObj(file)) continue;
                        var symbols = GetDocumentSymbols(file);
                        result.AddRange(symbols.Where(s => s.Name != null && s.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0));
                    }
                }
                catch { }
            }
            return result;
        }

        public SymbolInfo FindSymbol(string rootDir, string symbolName)
        {
            var extensions = new[] { "*.cs", "*.lsp", "*.lisp", "*.cpp", "*.h" };
            foreach (var ext in extensions)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(rootDir, ext, SearchOption.AllDirectories))
                    {
                        if (IsInBinObj(file)) continue;
                        var symbols = GetDocumentSymbols(file);
                        var found = FindInTree(symbols, symbolName);
                        if (found != null) return found;
                    }
                }
                catch { }
            }
            return null;
        }

        private SymbolInfo FindInTree(List<SymbolInfo> symbols, string name)
        {
            foreach (var s in symbols)
            {
                if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
                if (s.Children != null && s.Children.Count > 0)
                {
                    var found = FindInTree(s.Children, name);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private bool IsInBinObj(string path)
        {
            var parts = path.Split(Path.DirectorySeparatorChar);
            return parts.Any(p => p == "bin" || p == "obj");
        }
    }
}
