using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace FreePressIde.Features
{
    /// <summary>一个变更条目（porcelain v1 的两列状态 + 路径）。</summary>
    public sealed class GitFileChange
    {
        /// <summary>暂存区状态（X 列）。' ' 表示无变化。</summary>
        public char Index = ' ';
        /// <summary>工作区状态（Y 列）。</summary>
        public char Worktree = ' ';
        public string Path = string.Empty;
        /// <summary>重命名/复制时的原路径。</summary>
        public string OriginalPath = string.Empty;

        /// <summary>M/A/D/R/U/?/! …</summary>
        public bool IsUntracked
        {
            get { return Index == '?' && Worktree == '?'; }
        }

        public bool IsStaged
        {
            get { return !IsUntracked && Index != ' ' && Index != '?'; }
        }

        public bool HasWorktreeChange
        {
            get { return IsUntracked || (Worktree != ' ' && Worktree != '?'); }
        }

        public string CodeText
        {
            get { return string.Concat(Index == ' ' ? "." : Index.ToString(), Worktree == ' ' ? "." : Worktree.ToString()); }
        }

        public string KindText
        {
            get
            {
                char c = Index != ' ' && Index != '?' ? Index : Worktree;
                char u = char.ToUpperInvariant(c);
                switch (u)
                {
                    case 'M': return "修改";
                    case 'A': return "新增";
                    case 'D': return "删除";
                    case 'R': return "重命名";
                    case 'C': return "复制";
                    case 'U': return "冲突";
                    case '?': return "未跟踪";
                    case '!': return "忽略";
                    default: return c == ' ' ? "无" : c.ToString();
                }
            }
        }

        public string DisplayPath
        {
            get
            {
                return string.IsNullOrEmpty(OriginalPath) ? Path : OriginalPath + " → " + Path;
            }
        }
    }

    /// <summary>git 命令的执行结果。</summary>
    public sealed class GitResult
    {
        public int ExitCode;
        public string StdOut = string.Empty;
        public string StdErr = string.Empty;

        public bool Ok
        {
            get { return ExitCode == 0; }
        }

        public string Combined
        {
            get
            {
                if (Ok)
                {
                    return string.IsNullOrEmpty(StdErr) ? StdOut : StdOut + StdErr;
                }
                string message = (StdErr ?? string.Empty).Trim();
                if (message.Length == 0)
                {
                    message = (StdOut ?? string.Empty).Trim();
                }
                return "[git 失败 exit=" + ExitCode + "] " + message;
            }
        }
    }

    /// <summary>
    /// Git 能力（调用系统 git.exe，不引 LibGit2Sharp —— 少一个 20MB 的原生依赖，
    /// 而且用户机器上本来就有 git；IDE 只是把命令输出整理成结构化数据）。
    ///
    /// 两个关键细节：
    ///   · 一律加 `-c core.quotepath=false`：否则中文文件名会被输出成 \344\270\255 这种八进制；
    ///   · 一律显式 `--` 分隔路径：否则 `git diff -*` 之类的参数注入会把路径当选项。
    /// </summary>
    public static class GitService
    {
        private static string _gitPath;
        private static bool _gitPathResolved;

        /// <summary>找 git.exe；找不到返回 null（UI 上要给明确提示，别让人对着按钮发呆）。</summary>
        public static string GitPath
        {
            get
            {
                if (_gitPathResolved)
                {
                    return _gitPath;
                }
                _gitPathResolved = true;
                List<string> candidates = new List<string>
                {
                    @"C:\Program Files\Git\cmd\git.exe",
                    @"C:\Program Files (x86)\Git\cmd\git.exe",
                    @"C:\Program Files\Git\bin\git.exe"
                };
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    candidates.Add(Path.Combine(localAppData, @"Programs\Git\cmd\git.exe"));
                }
                string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrEmpty(programData))
                {
                    candidates.Add(Path.Combine(programData, @"chocolatey\bin\git.exe"));
                }
                foreach (string candidate in candidates)
                {
                    if (File.Exists(candidate))
                    {
                        _gitPath = candidate;
                        return _gitPath;
                    }
                }
                // 最后试 PATH（不能走 Exec：Exec 本身要读 GitPath，会自锁）
                _gitPath = ProbeVersion("git") ? "git" : null;
                return _gitPath;
            }
        }

        /// <summary>直接起进程探一下某个可执行文件能不能跑（不经过 Exec，避免递归）。</summary>
        private static bool ProbeVersion(string fileName)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = "--version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process process = new Process { StartInfo = info })
                {
                    process.Start();
                    string output = process.StandardOutput.ReadToEnd();
                    process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(10000))
                    {
                        try { process.Kill(); } catch { }
                        return false;
                    }
                    return process.ExitCode == 0 && output.IndexOf("git version", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool Available
        {
            get { return GitPath != null; }
        }

        public static string Version
        {
            get
            {
                if (!Available)
                {
                    return string.Empty;
                }
                return Exec("--version", null).StdOut.Trim();
            }
        }

        /// <summary>从某路径往上找仓库根目录（含 .git 的目录）；不是仓库返回 null。</summary>
        public static string FindRepository(string startPath)
        {
            if (string.IsNullOrEmpty(startPath))
            {
                return null;
            }
            string path;
            try
            {
                path = File.Exists(startPath) ? Path.GetDirectoryName(startPath) : startPath;
                if (path == null)
                {
                    return null;
                }
                path = Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
            while (!string.IsNullOrEmpty(path))
            {
                if (Directory.Exists(Path.Combine(path, ".git")) || File.Exists(Path.Combine(path, ".git")))
                {
                    return path;
                }
                DirectoryInfo parent = Directory.GetParent(path);
                path = parent != null ? parent.FullName : null;
            }
            return null;
        }

        public static bool IsRepository(string path)
        {
            return FindRepository(path) != null;
        }

        // ------------------------------------------------------------------
        // 查询
        // ------------------------------------------------------------------

        /// <summary>工作区状态（未跟踪也列出来，"新增文件看不见"是最容易踩的坑）。</summary>
        public static List<GitFileChange> Status(string repo)
        {
            List<GitFileChange> list = new List<GitFileChange>();
            if (!Available || string.IsNullOrEmpty(repo))
            {
                return list;
            }
            GitResult result = Exec("status --porcelain=v1 -z --untracked-files=all", repo);
            if (!result.Ok)
            {
                return list;
            }
            ParsePorcelainZ(result.StdOut, list);
            return list;
        }

        /// <summary>解析 `-z` 输出：条目之间 \0 分隔，重命名条目后面再跟一个原路径。</summary>
        private static void ParsePorcelainZ(string raw, List<GitFileChange> list)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }
            string[] parts = raw.Split('\0');
            for (int i = 0; i < parts.Length; i++)
            {
                string entry = parts[i];
                if (entry.Length < 4)
                {
                    continue;
                }
                GitFileChange change = new GitFileChange
                {
                    Index = entry[0],
                    Worktree = entry[1],
                    Path = entry.Substring(3)
                };
                if (change.Index == 'R' || change.Index == 'C' || change.Worktree == 'R' || change.Worktree == 'C')
                {
                    // 重命名条目：紧跟下一个 \0 段是原路径
                    if (i + 1 < parts.Length)
                    {
                        change.OriginalPath = parts[i + 1];
                        i++;
                    }
                }
                list.Add(change);
            }
        }

        public static string CurrentBranch(string repo)
        {
            GitResult result = Exec("rev-parse --abbrev-ref HEAD", repo);
            if (!result.Ok)
            {
                // 空仓库还没有 HEAD，但分支名是有的
                GitResult head = Exec("symbolic-ref --short HEAD", repo);
                return head.Ok ? head.StdOut.Trim() : "(无分支)";
            }
            return result.StdOut.Trim();
        }

        public sealed class BranchInfo
        {
            public string Name = string.Empty;
            public bool IsCurrent;
            public string Upstream = string.Empty;
        }

        public static List<BranchInfo> Branches(string repo, out int ahead, out int behind)
        {
            ahead = 0;
            behind = 0;
            List<BranchInfo> list = new List<BranchInfo>();
            if (!Available)
            {
                return list;
            }
            GitResult result = Exec("branch --format=%(refname:short)%00%(HEAD)%00%(upstream:short)", repo);
            if (!result.Ok)
            {
                return list;
            }
            foreach (string line in result.StdOut.Split('\n'))
            {
                if (line.Trim().Length == 0)
                {
                    continue;
                }
                string[] cells = line.TrimEnd('\r').Split('\0');
                list.Add(new BranchInfo
                {
                    Name = cells.Length > 0 ? cells[0] : string.Empty,
                    IsCurrent = cells.Length > 1 && cells[1] == "*",
                    Upstream = cells.Length > 2 ? cells[2] : string.Empty
                });
            }
            GitResult count = Exec("rev-list --left-right --count HEAD...@{u}", repo);
            if (count.Ok)
            {
                string[] cells = count.StdOut.Trim().Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (cells.Length >= 2)
                {
                    int.TryParse(cells[0], out ahead);
                    int.TryParse(cells[1], out behind);
                }
            }
            return list;
        }

        /// <summary>差异文本。staged=true 看暂存区 vs HEAD；否则看工作区 vs 暂存区。</summary>
        public static string Diff(string repo, string path, bool staged, int context = 3)
        {
            if (!Available)
            {
                return "未找到 git.exe。";
            }
            StringBuilder sb = new StringBuilder();
            sb.Append("--unified=").Append(context <= 0 ? 3 : context).Append(' ');
            if (staged)
            {
                sb.Append("--cached ");
            }
            sb.Append("-- ");
            sb.Append(QuotePath(path));
            GitResult result = Exec("diff " + sb, repo);
            string text = result.StdOut;
            if (string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(path))
            {
                // 未跟踪文件没有 diff，直接给内容，不然面板里是一片空白
                string full = Path.Combine(repo, path);
                if (File.Exists(full))
                {
                    string content = ReadTextSafe(full);
                    text = "（未跟踪文件，显示全文）\n" + content;
                }
            }
            if (!result.Ok && !string.IsNullOrEmpty(result.StdErr))
            {
                return result.Combined;
            }
            return string.IsNullOrEmpty(text) ? "（没有差异）" : text;
        }

        public sealed class CommitInfo
        {
            public string Hash = string.Empty;
            public string Author = string.Empty;
            public string Date = string.Empty;
            public string Subject = string.Empty;
        }

        public static List<CommitInfo> Log(string repo, int maxCount, string path)
        {
            List<CommitInfo> list = new List<CommitInfo>();
            if (!Available)
            {
                return list;
            }
            string args = "log --max-count=" + Math.Max(1, Math.Min(500, maxCount))
                + " --pretty=format:%h%x00%an%x00%ad%x00%s --date=short";
            if (!string.IsNullOrEmpty(path))
            {
                args += " -- " + QuotePath(path);
            }
            GitResult result = Exec(args, repo);
            if (!result.Ok)
            {
                return list;
            }
            foreach (string line in result.StdOut.Split('\n'))
            {
                if (line.Trim().Length == 0)
                {
                    continue;
                }
                string[] cells = line.TrimEnd('\r').Split('\0');
                list.Add(new CommitInfo
                {
                    Hash = cells.Length > 0 ? cells[0] : string.Empty,
                    Author = cells.Length > 1 ? cells[1] : string.Empty,
                    Date = cells.Length > 2 ? cells[2] : string.Empty,
                    Subject = cells.Length > 3 ? cells[3] : string.Empty
                });
            }
            return list;
        }

        /// <summary>按行标注最后一次改动人/提交（定位"这行是谁写的"）。</summary>
        public static string Blame(string repo, string path, int fromLine, int toLine)
        {
            if (!Available)
            {
                return "未找到 git.exe。";
            }
            int from = Math.Max(1, fromLine);
            int to = Math.Max(from, toLine);
            GitResult result = Exec("blame --date=short -L " + from + "," + to + " -- " + QuotePath(path), repo);
            return result.Ok ? result.StdOut : result.Combined;
        }

        // ------------------------------------------------------------------
        // 修改类操作
        // ------------------------------------------------------------------

        public static GitResult Stage(string repo, IEnumerable<string> paths, bool all)
        {
            if (all)
            {
                return Exec("add -A", repo);
            }
            List<string> quoted = (paths ?? Enumerable.Empty<string>()).Select(QuotePath).ToList();
            if (quoted.Count == 0)
            {
                return new GitResult { ExitCode = 1, StdErr = "没有指定文件。" };
            }
            return Exec("add -- " + string.Join(" ", quoted), repo);
        }

        public static GitResult Unstage(string repo, IEnumerable<string> paths, bool all)
        {
            if (all)
            {
                return Exec("restore --staged .", repo);
            }
            List<string> quoted = (paths ?? Enumerable.Empty<string>()).Select(QuotePath).ToList();
            if (quoted.Count == 0)
            {
                return new GitResult { ExitCode = 1, StdErr = "没有指定文件。" };
            }
            return Exec("restore --staged -- " + string.Join(" ", quoted), repo);
        }

        public static GitResult Commit(string repo, string message, bool stageAll)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return new GitResult { ExitCode = 1, StdErr = "提交信息不能为空。" };
            }
            // 用 -F - 从标准输入读信息：避免多行提交信息在命令行里被转义坏掉
            return Exec("commit " + (stageAll ? "-a " : string.Empty) + "-F -", repo, message);
        }

        public static GitResult Init(string repo)
        {
            return Exec("init", repo);
        }

        public static GitResult Checkout(string repo, string branch, bool create)
        {
            return create ? Exec("checkout -b " + QuoteArg(branch), repo) : Exec("checkout " + QuoteArg(branch), repo);
        }

        public static GitResult Pull(string repo)
        {
            return Exec("pull --ff-only", repo);
        }

        public static GitResult Push(string repo)
        {
            return Exec("push", repo);
        }

        public static GitResult Stash(string repo, string message, bool pop)
        {
            if (pop)
            {
                return Exec("stash pop", repo);
            }
            string args = "stash push --include-untracked";
            if (!string.IsNullOrWhiteSpace(message))
            {
                args += " -m " + QuoteArg(message);
            }
            return Exec(args, repo);
        }

        /// <summary>某文件的改动历史（跟着重命名走，否则改名后就查不到旧历史）。</summary>
        public static List<CommitInfo> FileHistory(string repo, string path, int maxCount)
        {
            List<CommitInfo> list = new List<CommitInfo>();
            if (!Available)
            {
                return list;
            }
            string args = "log --follow --max-count=" + Math.Max(1, Math.Min(200, maxCount))
                + " --pretty=format:%h%x00%an%x00%ad%x00%s --date=short -- " + QuotePath(path);
            GitResult result = Exec(args, repo);
            if (!result.Ok)
            {
                return list;
            }
            foreach (string line in result.StdOut.Split('\n'))
            {
                if (line.Trim().Length == 0)
                {
                    continue;
                }
                string[] cells = line.TrimEnd('\r').Split('\0');
                list.Add(new CommitInfo
                {
                    Hash = cells.Length > 0 ? cells[0] : string.Empty,
                    Author = cells.Length > 1 ? cells[1] : string.Empty,
                    Date = cells.Length > 2 ? cells[2] : string.Empty,
                    Subject = cells.Length > 3 ? cells[3] : string.Empty
                });
            }
            return list;
        }

        // ------------------------------------------------------------------
        // 执行
        // ------------------------------------------------------------------

        public static GitResult Exec(string arguments, string workingDirectory, string stdin = null)
        {
            GitResult result = new GitResult();
            string git = GitPath;
            if (string.IsNullOrEmpty(git))
            {
                result.ExitCode = -1;
                result.StdErr = "未找到 git.exe（可安装 Git for Windows，或把 git 加入 PATH）。";
                return result;
            }
            ProcessStartInfo info = new ProcessStartInfo
            {
                FileName = git,
                // i18n.* 两个参数是为了中文：不显式指定的话，提交信息会按控制台代码页(936)编码，
                // 之后 git log 读出来就是一堆乱码（"初始提交" 变成 "³õʼÌύ"）。
                Arguments = "-c core.quotepath=false -c color.ui=false"
                    + " -c i18n.commitEncoding=UTF-8 -c i18n.logOutputEncoding=UTF-8 " + arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = stdin != null,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            if (stdin != null)
            {
                // 只有重定向了标准输入才能设它的编码（提交信息里的中文靠这一句才不乱码）
                info.StandardInputEncoding = new UTF8Encoding(false);
            }
            if (!string.IsNullOrEmpty(workingDirectory) && Directory.Exists(workingDirectory))
            {
                info.WorkingDirectory = workingDirectory;
            }
            // git 在非仓库目录会往上级找；这里不需要额外限制
            info.Environment["GIT_PAGER"] = "cat";
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";   // 卡在凭据输入会让 IDE 假死
            try
            {
                using (Process process = new Process { StartInfo = info })
                {
                    process.Start();
                    if (stdin != null)
                    {
                        process.StandardInput.Write(stdin);
                        process.StandardInput.Close();
                    }
                    // 先读空再等退出，避免大输出把管道塞死
                    System.Threading.Tasks.Task<string> outTask = process.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> errTask = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(60000))
                    {
                        try { process.Kill(); } catch { }
                        result.ExitCode = -1;
                        result.StdErr = "git 命令超时（60s）：git " + arguments;
                        return result;
                    }
                    result.StdOut = outTask.GetAwaiter().GetResult();
                    result.StdErr = errTask.GetAwaiter().GetResult();
                    result.ExitCode = process.ExitCode;
                }
            }
            catch (Exception ex)
            {
                result.ExitCode = -1;
                result.StdErr = "执行 git 失败: " + ex.Message;
            }
            return result;
        }

        /// <summary>路径参数加引号（Windows 下含空格/中文的路径必须包起来）。</summary>
        private static string QuotePath(string path)
        {
            return QuoteArg(path);
        }

        private static string QuoteArg(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string ReadTextSafe(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                return "（读不到文件: " + ex.Message + "）";
            }
        }
    }
}
