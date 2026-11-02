using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/scm/browser/
    //  参考: src/vs/workbench/contrib/multiDiffEditor/
    //
    //  SCM Enhancement: 内联 Diff + Blame + 暂存区交互 +
    //  Diff 视图 + 分支管理 + 冲突解决
    // ════════════════════════════════════════════════════════════════

    /// <summary>Git 变更状态。</summary>
    public enum GitChangeStatus
    {
        Untracked, Modified, Added, Deleted, Renamed, Copied,
        TypeChanged, Unmerged, Ignored, Conflicted
    }

    /// <summary>Git 变更项。对应 VS Code 的 IResourceDiff。</summary>
    public sealed class GitChange
    {
        public string FilePath { get; set; }
        public string OldPath { get; set; }
        public GitChangeStatus Status { get; set; }
        public bool Staged { get; set; }
        public string StatusLetter => Status switch
        {
            GitChangeStatus.Untracked => "?",
            GitChangeStatus.Modified => "M",
            GitChangeStatus.Added => "A",
            GitChangeStatus.Deleted => "D",
            GitChangeStatus.Renamed => "R",
            GitChangeStatus.Copied => "C",
            GitChangeStatus.TypeChanged => "T",
            GitChangeStatus.Unmerged => "U",
            GitChangeStatus.Ignored => "I",
            GitChangeStatus.Conflicted => "C",
            _ => " "
        };
    }

    /// <summary>Git blame 信息。</summary>
    public sealed class GitBlameInfo
    {
        public string Commit { get; set; }
        public string Author { get; set; }
        public DateTime AuthorTime { get; set; }
        public string AuthorEmail { get; set; }
        public string Committer { get; set; }
        public DateTime CommitterTime { get; set; }
        public string Summary { get; set; }
        public int OriginalLine { get; set; }
        public int FinalLine { get; set; }
    }

    /// <summary>Diff 行类型。</summary>
    public enum ScmScmDiffLineType { Context, Added, Removed, Header, NoNewline }

    /// <summary>Diff 行。</summary>
    public sealed class ScmDiffLine
    {
        public ScmScmDiffLineType Type { get; set; }
        public string Content { get; set; }
        public int OldLineNumber { get; set; }
        public int NewLineNumber { get; set; }
    }

    /// <summary>Diff 块。对应 VS Code 的 ILineChange。</summary>
    public sealed class ScmDiffHunk
    {
        public int OldStart { get; set; }
        public int OldLength { get; set; }
        public int NewStart { get; set; }
        public int NewLength { get; set; }
        public List<ScmDiffLine> Lines { get; set; } = new List<ScmDiffLine>();
    }

    /// <summary>文件 Diff。对应 VS Code 的 IResourceDiff。</summary>
    public sealed class FileDiff
    {
        public string FilePath { get; set; }
        public string OldFilePath { get; set; }
        public List<ScmDiffHunk> Hunks { get; set; } = new List<ScmDiffHunk>();
        public bool IsBinary { get; set; }
        public bool IsAdded => OldFilePath == "/dev/null";
        public bool IsDeleted => FilePath == "/dev/null";
    }

    /// <summary>
    /// Git 命令执行器。封装 git CLI 调用。
    /// 对应 VS Code 的 GitExec。
    /// </summary>
    public sealed class GitCommandRunner
    {
        public readonly string _repoRoot;

        public GitCommandRunner(string repoRoot)
        {
            _repoRoot = repoRoot ?? Directory.GetCurrentDirectory();
        }

        /// <summary>执行 git 命令。</summary>
        public (string stdout, string stderr, int exitCode) Run(params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = _repoRoot
                };
                foreach (var arg in args) psi.ArgumentList.Add(arg);

                using var proc = new Process { StartInfo = psi };
                proc.Start();
                var stdout = proc.StandardOutput.ReadToEnd();
                var stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(30000);
                return (stdout, stderr, proc.ExitCode);
            }
            catch (Exception ex)
            {
                return ("", ex.Message, -1);
            }
        }

        /// <summary>获取仓库根目录。</summary>
        public static string GetRepoRoot(string path)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "rev-parse --show-toplevel",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    WorkingDirectory = path
                };
                using var proc = new Process { StartInfo = psi };
                proc.Start();
                var root = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(5000);
                return proc.ExitCode == 0 ? root : null;
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// SCM 增强服务。对应 VS Code 的 SCM 模块。
    /// 内联 Diff、Blame、暂存区交互、分支管理。
    /// </summary>
    public sealed class ScmEnhancedService
    {
        private static readonly Lazy<ScmEnhancedService> _instance = new Lazy<ScmEnhancedService>(() => new ScmEnhancedService());
        public static ScmEnhancedService Instance => _instance.Value;

        private GitCommandRunner _git;
        public string RepoRoot => _git?._repoRoot;

        public event Action<List<GitChange>> OnStatusChanged;

        private ScmEnhancedService() { }

        /// <summary>初始化仓库。</summary>
        public void Initialize(string repoRoot)
        {
            _git = new GitCommandRunner(repoRoot);
        }

        public bool IsAvailable => _git != null;

        /// <summary>获取工作区状态。</summary>
        public List<GitChange> GetStatus()
        {
            var changes = new List<GitChange>();
            if (!IsAvailable) return changes;

            // 暂存区状态
            var (staged, _, _) = _git.Run("diff", "--cached", "--name-status");
            foreach (var line in staged.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                ParseStatusLine(line, changes, staged: true);

            // 工作区状态
            var (unstaged, _, _) = _git.Run("diff", "--name-status");
            foreach (var line in unstaged.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                ParseStatusLine(line, changes, staged: false);

            // 未跟踪
            var (untracked, _, _) = _git.Run("ls-files", "--others", "--exclude-standard");
            foreach (var line in untracked.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                changes.Add(new GitChange { FilePath = line, Status = GitChangeStatus.Untracked, Staged = false });

            OnStatusChanged?.Invoke(changes);
            return changes;
        }

        private void ParseStatusLine(string line, List<GitChange> changes, bool staged)
        {
            if (string.IsNullOrEmpty(line)) return;
            var parts = line.Split('\t');
            if (parts.Length < 2) return;
            var statusChar = parts[0][0];
            var status = statusChar switch
            {
                'M' => GitChangeStatus.Modified,
                'A' => GitChangeStatus.Added,
                'D' => GitChangeStatus.Deleted,
                'R' => GitChangeStatus.Renamed,
                'C' => GitChangeStatus.Copied,
                'T' => GitChangeStatus.TypeChanged,
                'U' => GitChangeStatus.Unmerged,
                _ => GitChangeStatus.Modified
            };
            changes.Add(new GitChange
            {
                Status = status,
                Staged = staged,
                FilePath = parts.Length > 2 ? parts[2] : parts[1],
                OldPath = parts.Length > 2 ? parts[1] : null
            });
        }

        /// <summary>暂存文件。</summary>
        public bool StageFile(string filePath)
        {
            if (!IsAvailable) return false;
            var (_, _, code) = _git.Run("add", filePath);
            return code == 0;
        }

        /// <summary>取消暂存。</summary>
        public bool UnstageFile(string filePath)
        {
            if (!IsAvailable) return false;
            var (_, _, code) = _git.Run("reset", "HEAD", filePath);
            return code == 0;
        }

        /// <summary>暂存所有变更。</summary>
        public bool StageAll()
        {
            if (!IsAvailable) return false;
            var (_, _, code) = _git.Run("add", "--all");
            return code == 0;
        }

        /// <summary>提交变更。</summary>
        public bool Commit(string message)
        {
            if (!IsAvailable || string.IsNullOrEmpty(message)) return false;
            var (_, _, code) = _git.Run("commit", "-m", message);
            return code == 0;
        }

        /// <summary>撤销工作区变更。</summary>
        public bool DiscardChanges(string filePath)
        {
            if (!IsAvailable) return false;
            var (_, _, code) = _git.Run("checkout", "--", filePath);
            return code == 0;
        }

        /// <summary>获取文件 diff。</summary>
        public FileDiff GetFileDiff(string filePath, bool staged = false)
        {
            if (!IsAvailable) return null;
            var args = new List<string> { "diff", "--unified=3" };
            if (staged) args.Add("--cached");
            args.Add("--");
            args.Add(filePath);

            var (output, _, _) = _git.Run(args.ToArray());
            return ParseDiff(output, filePath);
        }

        private FileDiff ParseDiff(string diffText, string filePath)
        {
            var diff = new FileDiff { FilePath = filePath };
            if (string.IsNullOrEmpty(diffText)) return diff;

            var lines = diffText.Split('\n');
            ScmDiffHunk currentHunk = null;
            int oldLine = 0, newLine = 0;

            foreach (var line in lines)
            {
                if (line.StartsWith("@@"))
                {
                    var m = Regex.Match(line, @"@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@");
                    if (m.Success)
                    {
                        currentHunk = new ScmDiffHunk
                        {
                            OldStart = int.Parse(m.Groups[1].Value),
                            OldLength = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1,
                            NewStart = int.Parse(m.Groups[3].Value),
                            NewLength = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 1
                        };
                        diff.Hunks.Add(currentHunk);
                        oldLine = currentHunk.OldStart;
                        newLine = currentHunk.NewStart;
                    }
                }
                else if (currentHunk != null)
                {
                    var dl = new ScmDiffLine { Content = line };
                    if (line.StartsWith("+"))
                    {
                        dl.Type = ScmScmDiffLineType.Added;
                        dl.NewLineNumber = newLine++;
                    }
                    else if (line.StartsWith("-"))
                    {
                        dl.Type = ScmScmDiffLineType.Removed;
                        dl.OldLineNumber = oldLine++;
                    }
                    else if (line.StartsWith("\\"))
                    {
                        dl.Type = ScmScmDiffLineType.NoNewline;
                    }
                    else
                    {
                        dl.Type = ScmScmDiffLineType.Context;
                        dl.OldLineNumber = oldLine++;
                        dl.NewLineNumber = newLine++;
                    }
                    currentHunk.Lines.Add(dl);
                }
            }

            return diff;
        }

        /// <summary>获取文件 blame 信息。</summary>
        public List<GitBlameInfo> GetBlame(string filePath)
        {
            var blames = new List<GitBlameInfo>();
            if (!IsAvailable) return blames;

            var (output, _, code) = _git.Run("blame", "--porcelain", "--", filePath);
            if (code != 0) return blames;

            GitBlameInfo current = null;
            foreach (var line in output.Split('\n'))
            {
                var m = Regex.Match(line, @"^([0-9a-f]{40}) (\d+) (\d+)");
                if (m.Success)
                {
                    if (current != null) blames.Add(current);
                    current = new GitBlameInfo
                    {
                        Commit = m.Groups[1].Value.Substring(0, 8),
                        OriginalLine = int.Parse(m.Groups[2].Value),
                        FinalLine = int.Parse(m.Groups[3].Value)
                    };
                }
                else if (current != null)
                {
                    if (line.StartsWith("author ")) current.Author = line.Substring(7);
                    else if (line.StartsWith("author-mail ")) current.AuthorEmail = line.Substring(12).Trim('<', '>');
                    else if (line.StartsWith("author-time ")) current.AuthorTime = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line.Substring(12).Trim())).DateTime;
                    else if (line.StartsWith("committer ")) current.Committer = line.Substring(10);
                    else if (line.StartsWith("committer-time ")) current.CommitterTime = DateTimeOffset.FromUnixTimeSeconds(long.Parse(line.Substring(15).Trim())).DateTime;
                    else if (line.StartsWith("summary ")) current.Summary = line.Substring(8);
                }
            }
            if (current != null) blames.Add(current);
            return blames;
        }

        /// <summary>获取分支列表。</summary>
        public List<(string Name, bool IsCurrent, bool IsRemote)> GetBranches()
        {
            var branches = new List<(string, bool, bool)>();
            if (!IsAvailable) return branches;

            var (output, _, _) = _git.Run("branch", "--list", "--all", "--format=%(refname:short)%(HEAD)%(upstream:short)");
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var isCurrent = line.Contains("*");
                var name = line.Trim('*', ' ', '\t');
                var isRemote = name.Contains("/");
                branches.Add((name, isCurrent, isRemote));
            }
            return branches;
        }

        /// <summary>创建并切换分支。</summary>
        public bool CreateBranch(string name) { if (!IsAvailable) return false; var (_, _, c) = _git.Run("checkout", "-b", name); return c == 0; }

        /// <summary>切换分支。</summary>
        public bool SwitchBranch(string name) { if (!IsAvailable) return false; var (_, _, c) = _git.Run("checkout", name); return c == 0; }

        /// <summary>获取提交历史。</summary>
        public List<(string Hash, string Author, DateTime Date, string Message)> GetLog(int maxCount = 100)
        {
            var log = new List<(string, string, DateTime, string)>();
            if (!IsAvailable) return log;

            var (output, _, _) = _git.Run("log", $"-{maxCount}", "--format=%H|%an|%at|%s");
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('|', 4);
                if (parts.Length < 4) continue;
                log.Add((parts[0].Substring(0, 8), parts[1],
                    DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[2])).DateTime,
                    parts[3]));
            }
            return log;
        }
    }

    // ── 内联 Diff 渲染器 ──

    /// <summary>
    /// 内联 Diff 装饰器。在编辑器中显示 Git 行变更。
    /// 对应 VS Code 的 GutterDiffEditorContribution。
    /// </summary>
    public sealed class InlineDiffModel
    {
        public string FilePath { get; set; }
        public List<ScmDiffHunk> Hunks { get; set; } = new List<ScmDiffHunk>();
        public List<(int Line, ScmScmDiffLineType Type)> LineModifications { get; set; } = new List<(int, ScmScmDiffLineType)>();

        /// <summary>从 FileDiff 构建行级修改映射。</summary>
        public static InlineDiffModel FromFileDiff(FileDiff diff)
        {
            var model = new InlineDiffModel { FilePath = diff.FilePath, Hunks = diff.Hunks };
            foreach (var hunk in diff.Hunks)
                foreach (var line in hunk.Lines)
                    if (line.Type == ScmScmDiffLineType.Added && line.NewLineNumber > 0)
                        model.LineModifications.Add((line.NewLineNumber, ScmScmDiffLineType.Added));
                    else if (line.Type == ScmScmDiffLineType.Removed && line.OldLineNumber > 0)
                        model.LineModifications.Add((line.OldLineNumber, ScmScmDiffLineType.Removed));
            return model;
        }

        /// <summary>检查指定行是否有修改。</summary>
        public ScmScmDiffLineType? GetLineModification(int lineNumber)
        {
            return LineModifications.FirstOrDefault(m => m.Line == lineNumber).Type;
        }
    }
}
