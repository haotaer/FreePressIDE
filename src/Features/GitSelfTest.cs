using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FreePressIde.Features
{
    /// <summary>
    /// Git 能力的无界面回归（--gittest）。
    ///
    /// 全程在系统临时目录里新建一个一次性仓库跑，绝不碰用户的工作仓库 —— 自测最忌讳
    /// "跑一次测试把人家的工作区 stash 掉了"。跑完删掉临时目录。
    /// </summary>
    public static class GitSelfTest
    {
        public static int Run(string logPath)
        {
            StringBuilder sb = new StringBuilder();
            int failed = 0;
            Action<bool, string, string> check = (ok, name, detail) =>
            {
                if (!ok)
                {
                    failed++;
                }
                sb.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name);
                if (!string.IsNullOrEmpty(detail))
                {
                    sb.AppendLine("       " + detail.Replace("\r", string.Empty).Trim());
                }
            };

            string repo = Path.Combine(Path.GetTempPath(), "freepress_gittest_" + DateTime.Now.ToString("HHmmssfff"));
            try
            {
                check(GitService.Available, "git 可执行文件", GitService.Available ? GitService.Version : "未找到 git.exe");

                Directory.CreateDirectory(repo);
                check(GitService.Init(repo).Ok, "git init", repo);

                // 提交需要身份；只写进这个临时仓库的局部配置
                GitService.Exec("config user.email \"aitest@freepress.local\"", repo);
                GitService.Exec("config user.name \"FreePress SelfTest\"", repo);

                string lisp = Path.Combine(repo, "demo.lsp");
                File.WriteAllText(lisp, "(defun c:demo ()\n  (princ \"hello\")\n  (princ)\n)\n", new UTF8Encoding(false));
                // 中文文件名：验证 -c core.quotepath=false 有没有生效（否则会变成八进制转义）
                string chinese = Path.Combine(repo, "中文文件.lsp");
                File.WriteAllText(chinese, "(princ \"中文\")\n", new UTF8Encoding(false));

                List<GitFileChange> status = GitService.Status(repo);
                bool allUntracked = status.Count == 2 && status.TrueForAll(c => c.IsUntracked);
                bool chineseOk = status.Find(c => c.Path.IndexOf("中文文件", StringComparison.Ordinal) >= 0) != null;
                check(allUntracked && chineseOk, "status（未跟踪 + 中文路径不乱码）",
                    status.Count + " 项：" + string.Join(" | ", status.ConvertAll(c => c.CodeText + " " + c.Path)));

                GitResult stage = GitService.Stage(repo, null, true);
                status = GitService.Status(repo);
                bool stagedOk = stage.Ok && status.Count == 2 && status.TrueForAll(c => c.IsStaged);
                check(stagedOk, "stage（全部暂存）", "暂存后：" + status.Count + " 项，暂存态="
                    + (status.Count > 0 ? status[0].IsStaged.ToString() : "-"));

                GitResult commit = GitService.Commit(repo, "初始提交：演示 LISP 与中文文件名\n\n第二行正文用于验证 -F - 多行提交。", false);
                List<GitService.CommitInfo> log = GitService.Log(repo, 5, null);
                bool commitOk = commit.Ok && log.Count == 1 && log[0].Subject.IndexOf("初始提交", StringComparison.Ordinal) >= 0;
                check(commitOk, "commit（多行提交信息）", commit.Ok ? log[0].Hash + " " + log[0].Subject : commit.Combined);

                // 改一行 → 工作区差异
                File.AppendAllText(lisp, "(princ \"第二版\")\n", new UTF8Encoding(false));
                status = GitService.Status(repo);
                GitFileChange modified = status.Find(c => c.Path.EndsWith("demo.lsp", StringComparison.Ordinal));
                bool modifiedOk = modified != null && modified.HasWorktreeChange;
                string diff = GitService.Diff(repo, "demo.lsp", false);
                check(modifiedOk && diff.IndexOf("第二版", StringComparison.Ordinal) > 0, "diff（工作区改动）",
                    diff.Replace("\n", " ⏎ ").Substring(0, Math.Min(160, diff.Length)));

                string blame = GitService.Blame(repo, "demo.lsp", 1, 4);
                check(blame.IndexOf("FreePress SelfTest", StringComparison.Ordinal) >= 0, "blame（逐行作者）",
                    blame.Split('\n')[0]);

                string branchBefore = GitService.CurrentBranch(repo);
                GitResult create = GitService.Checkout(repo, "feature/selftest", true);
                string branchAfter = GitService.CurrentBranch(repo);
                check(create.Ok && branchAfter == "feature/selftest", "checkout -b（新建分支）",
                    branchBefore + " → " + branchAfter);

                GitService.Checkout(repo, branchBefore, false);
                int ahead, behind;
                List<GitService.BranchInfo> branches = GitService.Branches(repo, out ahead, out behind);
                check(branches.Count >= 2 && GitService.CurrentBranch(repo) == branchBefore,
                    "branches（列分支并切回）",
                    string.Join(", ", branches.ConvertAll(b => (b.IsCurrent ? "*" : " ") + b.Name)));

                List<GitService.CommitInfo> history = GitService.FileHistory(repo, "demo.lsp", 10);
                check(history.Count >= 1, "file history（--follow）", history.Count + " 条");

                // 暂存到一半再取消：暂存区要能回到空
                GitService.Stage(repo, new[] { "demo.lsp" }, false);
                GitResult unstage = GitService.Unstage(repo, new[] { "demo.lsp" }, false);
                status = GitService.Status(repo);
                GitFileChange after = status.Find(c => c.Path.EndsWith("demo.lsp", StringComparison.Ordinal));
                check(unstage.Ok && after != null && !after.IsStaged, "unstage（取消暂存）",
                    after != null ? after.CodeText : "(找不到条目)");

                check(GitService.FindRepository(Path.Combine(repo, "demo.lsp")) == repo,
                    "FindRepository（由文件往上找仓库根）", repo);
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine("[FAIL] 异常: " + ex);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(repo))
                    {
                        // git 的对象文件是只读的，直接 Delete 会 "Access denied"
                        foreach (string file in Directory.GetFiles(repo, "*", SearchOption.AllDirectories))
                        {
                            try
                            {
                                File.SetAttributes(file, FileAttributes.Normal);
                            }
                            catch
                            {
                                // 个别文件改不了就继续，最后统一删
                            }
                        }
                        Directory.Delete(repo, true);
                    }
                    sb.AppendLine("已清理临时仓库: " + repo);
                }
                catch (Exception ex)
                {
                    sb.AppendLine("清理临时仓库失败（可手动删除）: " + repo + " · " + ex.Message);
                }
            }

            sb.AppendLine(failed == 0 ? "GITTEST: ALL PASSED" : "GITTEST: " + failed + " FAILED");
            try
            {
                File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
                // 日志写不了也不影响返回值
            }
            return failed;
        }
    }
}
